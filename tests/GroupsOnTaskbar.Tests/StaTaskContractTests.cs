using GroupsOnTaskbar.App.Services;

namespace GroupsOnTaskbar.Tests;

public sealed class StaTaskContractTests
{
    [Fact]
    public void Sta_worker_limits_are_portable_and_explicit()
    {
        Assert.Equal(64, StaTask.BoundedCapacity);
        Assert.Equal(1, StaTask.WorkerCount);
        Assert.Equal(
            OperatingSystem.IsWindows(),
            StaTask.IsWindows);
    }

    [Fact]
    public async Task RunAsync_returns_values_and_faults_actions_portably()
    {
        var value = await StaTask.RunAsync(() => 42);
        var expected = new InvalidOperationException("expected failure");

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await StaTask.RunAsync<int>(
                () => throw expected));

        Assert.Equal(42, value);
        Assert.Same(expected, actual);
    }

    [Fact]
    public async Task RunAsync_honors_a_pre_canceled_token()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await StaTask.RunAsync(
                () => 1,
                cancellation.Token));
    }
}
