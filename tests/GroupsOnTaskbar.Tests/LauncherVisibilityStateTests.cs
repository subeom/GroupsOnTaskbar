using GroupsOnTaskbar.Core.Presentation;

namespace GroupsOnTaskbar.Tests;

public sealed class LauncherVisibilityStateTests
{
    [Fact]
    public void ShouldHideOnDeactivation_BeforeWindowIsMarkedShown_ReturnsFalse()
    {
        var state = new LauncherVisibilityState();

        Assert.False(state.ShouldHideOnDeactivation(
            suppressDeactivationHide: false,
            pointerIsInTaskbarArea: false));
    }

    [Fact]
    public void ShouldHideOnDeactivation_HandlesDesktopAndTaskbarSeparately()
    {
        var state = new LauncherVisibilityState();
        state.MarkShown();

        Assert.True(state.ShouldHideOnDeactivation(
            suppressDeactivationHide: false,
            pointerIsInTaskbarArea: false));
        Assert.False(state.ShouldHideOnDeactivation(
            suppressDeactivationHide: false,
            pointerIsInTaskbarArea: true));
        Assert.False(state.ShouldHideOnDeactivation(
            suppressDeactivationHide: true,
            pointerIsInTaskbarArea: false));
    }
}
