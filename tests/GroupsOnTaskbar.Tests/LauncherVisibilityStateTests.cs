using GroupsOnTaskbar.Core.Presentation;

namespace GroupsOnTaskbar.Tests;

public sealed class LauncherVisibilityStateTests
{
    [Fact]
    public void GetToggleAction_UsesPhysicalWindowVisibilityInsteadOfCachedState()
    {
        var state = new LauncherVisibilityState();
        state.MarkShowStarted();
        state.MarkShown();

        Assert.Equal(
            LauncherToggleAction.Show,
            state.GetToggleAction(windowIsVisible: false));

        state.MarkHidden();

        Assert.Equal(
            LauncherToggleAction.Hide,
            state.GetToggleAction(windowIsVisible: true));
    }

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
        var state = new LauncherVisibilityState(showGracePeriod: TimeSpan.Zero);
        state.MarkShowStarted();
        state.MarkShown();
        state.MarkActivated();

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

    [Fact]
    public void ShouldHideOnDeactivation_WhenShownWithoutActivation_ReturnsFalse()
    {
        var state = new LauncherVisibilityState();
        state.MarkShowStarted();
        state.MarkShown();

        Assert.False(state.ShouldHideOnDeactivation(
            suppressDeactivationHide: false,
            pointerIsInTaskbarArea: false));
    }

    [Fact]
    public void MarkActivated_DuringShow_PreservesActivationForLaterDeactivation()
    {
        var state = new LauncherVisibilityState(showGracePeriod: TimeSpan.Zero);
        state.MarkShowStarted();
        state.MarkActivated();
        state.MarkShown();

        Assert.True(state.ShouldHideOnDeactivation(
            suppressDeactivationHide: false,
            pointerIsInTaskbarArea: false));
    }

    [Fact]
    public void ShouldHideOnDeactivation_DuringStartupGrace_ReturnsFalse()
    {
        var timeProvider = new MutableTimeProvider();
        var state = new LauncherVisibilityState(
            timeProvider,
            TimeSpan.FromSeconds(1));
        state.MarkShowStarted();
        state.MarkActivated();
        state.MarkShown();

        Assert.False(state.ShouldHideOnDeactivation(
            suppressDeactivationHide: false,
            pointerIsInTaskbarArea: false));

        timeProvider.Advance(TimeSpan.FromSeconds(1));

        Assert.True(state.ShouldHideOnDeactivation(
            suppressDeactivationHide: false,
            pointerIsInTaskbarArea: false));
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.Parse("2026-11-29T00:00:00Z");

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration)
        {
            _utcNow += duration;
        }
    }
}
