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
    public async Task RunAsync_waits_for_saturated_capacity_and_completes_all()
    {
        using var workerEntered = new ManualResetEventSlim();
        using var releaseWorker = new ManualResetEventSlim();
        var inFlight = StaTask.RunAsync(
            () =>
            {
                workerEntered.Set();
                releaseWorker.Wait();
                return CaptureThreadContext();
            });
        Task<(int ThreadId, ApartmentState Apartment)>[] queued = [];

        try
        {
            Assert.True(workerEntered.Wait(TimeSpan.FromSeconds(10)));
            queued = Enumerable.Range(0, 100)
                .Select(_ => StaTask.RunAsync(CaptureThreadContext))
                .ToArray();

            Assert.All(queued, task => Assert.False(task.IsCompleted));
        }
        finally
        {
            releaseWorker.Set();
        }

        var contexts = await Task.WhenAll([inFlight, .. queued]);
        Assert.Single(contexts.Select(context => context.ThreadId));
        Assert.All(
            contexts,
            context => Assert.Equal(
                ApartmentState.STA,
                context.Apartment));
    }

    [Fact]
    public async Task RunAsync_cancels_before_enqueue_while_waiting_for_capacity()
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
            queued = Enumerable.Range(0, StaTask.BoundedCapacity - 1)
                .Select(_ => StaTask.RunAsync(() => 1))
                .ToArray();
            using var cancellation = new CancellationTokenSource();
            var ran = false;
            var waiting = StaTask.RunAsync(
                () =>
                {
                    ran = true;
                    return 2;
                },
                cancellation.Token);

            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await waiting);
            Assert.False(ran);
        }
        finally
        {
            releaseWorker.Set();
        }

        await inFlight;
        await Task.WhenAll(queued);
    }

    [Fact]
    public async Task RunAsync_skips_canceled_queued_work_and_releases_capacity()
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
        var ran = false;
        Task<int> queued;

        try
        {
            Assert.True(workerEntered.Wait(TimeSpan.FromSeconds(10)));
            using var cancellation = new CancellationTokenSource();
            queued = StaTask.RunAsync(
                () =>
                {
                    ran = true;
                    return 1;
                },
                cancellation.Token);

            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await queued);
        }
        finally
        {
            releaseWorker.Set();
        }

        await inFlight;
        Assert.False(ran);
        Assert.Equal(2, await StaTask.RunAsync(() => 2));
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
