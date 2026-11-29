using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.Tests;

public sealed class SameUserActivationSignalTests
{
    [Fact]
    public void Acquire_NotifiesOwnerForEachSecondaryActivation()
    {
        var instanceName = $"GroupsOnTaskbar.Tests.{Guid.NewGuid():N}";
        using var owner = SameUserActivationSignal.Acquire(instanceName);
        SameUserActivationSignal? secondary = null;
        var secondaryThread = new Thread(() => secondary = SameUserActivationSignal.Acquire(instanceName));
        secondaryThread.Start();
        Assert.True(secondaryThread.Join(TimeSpan.FromSeconds(5)));
        using var connectedSecondary = secondary;

        Assert.True(owner.IsOwner);
        Assert.NotNull(connectedSecondary);
        Assert.False(connectedSecondary.IsOwner);

        Assert.True(connectedSecondary.TryNotifyOwner());
        Assert.True(connectedSecondary.TryNotifyOwner());
        Assert.True(connectedSecondary.TryNotifyOwner());

        Assert.True(owner.WaitForActivation(1_000, CancellationToken.None));
        Assert.True(owner.WaitForActivation(1_000, CancellationToken.None));
        Assert.True(owner.WaitForActivation(1_000, CancellationToken.None));
        Assert.False(owner.WaitForActivation(10, CancellationToken.None));
    }

    [Fact]
    public void Acquire_AfterOwnerIsReleased_AllowsANewOwner()
    {
        var instanceName = $"GroupsOnTaskbar.Tests.{Guid.NewGuid():N}";

        var firstOwner = SameUserActivationSignal.Acquire(instanceName);
        Assert.True(firstOwner.IsOwner);
        firstOwner.Dispose();

        using var replacementOwner = SameUserActivationSignal.Acquire(instanceName);

        Assert.True(replacementOwner.IsOwner);
    }
}
