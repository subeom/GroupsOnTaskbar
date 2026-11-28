using GroupsOnTaskbar.App.Services;

namespace GroupsOnTaskbar.Windows.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class StaTaskCollection
{
    public const string Name = "STA task worker";
}

[Collection(StaTaskCollection.Name)]
public sealed class StaTaskTests
{
    [Fact]
    public async Task RunAsync_uses_one_STA_thread_for_overlapping_requests()
    {
        var callerThreadId = Environment.CurrentManagedThreadId;
        using var workerEntered = new ManualResetEventSlim();
        using var releaseWorker = new ManualResetEventSlim();
        var first = StaTask.RunAsync(
            () =>
            {
                workerEntered.Set();
                releaseWorker.Wait();
                return CaptureThreadContext();
            });

        Task<(int ThreadId, ApartmentState Apartment)>[] remaining = [];
        try
        {
            Assert.True(workerEntered.Wait(TimeSpan.FromSeconds(10)));
            remaining = Enumerable.Range(0, 24)
                .Select(_ => StaTask.RunAsync(CaptureThreadContext))
                .ToArray();
        }
        finally
        {
            releaseWorker.Set();
        }

        var contexts = await Task.WhenAll([first, .. remaining]);

        Assert.Single(contexts.Select(context => context.ThreadId));
        Assert.All(
            contexts,
            context =>
            {
                Assert.NotEqual(callerThreadId, context.ThreadId);
                Assert.Equal(ApartmentState.STA, context.Apartment);
            });
    }

    [Fact]
    public async Task RunAsync_returns_queue_full_failure_without_waiting()
    {
        using var workerEntered = new ManualResetEventSlim();
        using var releaseWorker = new ManualResetEventSlim();
        var inFlight = StaTask.RunAsync(
            () =>
            {
                workerEntered.Set();
                releaseWorker.Wait();
                return 0;
            });
        Task<int>[] queued = [];

        try
        {
            Assert.True(workerEntered.Wait(TimeSpan.FromSeconds(10)));
            queued = Enumerable.Range(0, StaTask.BoundedCapacity)
                .Select(_ => StaTask.RunAsync(() => 1))
                .ToArray();

            var overflow = StaTask.RunAsync(() => 2);
            var exception = await Assert.ThrowsAsync<IOException>(
                async () => await overflow);

            Assert.Equal(
                "The Windows icon extraction queue is full.",
                exception.Message);
        }
        finally
        {
            releaseWorker.Set();
        }

        await inFlight;
        await Task.WhenAll(queued);
    }

    [Fact]
    public async Task RunAsync_cancels_inflight_result_and_worker_survives()
    {
        using var cancellation = new CancellationTokenSource();
        using var workerEntered = new ManualResetEventSlim();
        using var releaseWorker = new ManualResetEventSlim();
        var inFlight = StaTask.RunAsync(
            () =>
            {
                workerEntered.Set();
                releaseWorker.Wait();
                return 1;
            },
            cancellation.Token);

        try
        {
            Assert.True(workerEntered.Wait(TimeSpan.FromSeconds(10)));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await inFlight);
        }
        finally
        {
            releaseWorker.Set();
        }

        Assert.Equal(2, await StaTask.RunAsync(() => 2));
    }

    private static (int ThreadId, ApartmentState Apartment)
        CaptureThreadContext()
    {
        return (
            Environment.CurrentManagedThreadId,
            Thread.CurrentThread.GetApartmentState());
    }
}
