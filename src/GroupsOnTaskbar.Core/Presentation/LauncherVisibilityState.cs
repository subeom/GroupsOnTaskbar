namespace GroupsOnTaskbar.Core.Presentation;

public sealed class LauncherVisibilityState
{
    private static readonly TimeSpan DefaultShowGracePeriod = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _showGracePeriod;
    private bool _isShowInProgress;
    private DateTimeOffset _shownAtUtc;

    public LauncherVisibilityState(
        TimeProvider? timeProvider = null,
        TimeSpan? showGracePeriod = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _showGracePeriod = showGracePeriod ?? DefaultShowGracePeriod;

        ArgumentOutOfRangeException.ThrowIfLessThan(_showGracePeriod, TimeSpan.Zero);
    }

    public bool IsVisible { get; private set; }

    public bool HasActivatedSinceShown { get; private set; }

    public LauncherToggleAction GetToggleAction(bool windowIsVisible)
        => windowIsVisible
            ? LauncherToggleAction.Hide
            : LauncherToggleAction.Show;

    public void MarkShowStarted()
    {
        _isShowInProgress = true;
        HasActivatedSinceShown = false;
    }

    public void MarkShown()
    {
        IsVisible = true;
        _isShowInProgress = false;
        _shownAtUtc = _timeProvider.GetUtcNow();
    }

    public void MarkActivated()
    {
        if (IsVisible || _isShowInProgress)
        {
            HasActivatedSinceShown = true;
        }
    }

    public void MarkHidden()
    {
        IsVisible = false;
        _isShowInProgress = false;
        HasActivatedSinceShown = false;
    }

    public bool ShouldHideOnDeactivation(bool suppressDeactivationHide, bool pointerIsInTaskbarArea)
        => IsVisible
            && HasActivatedSinceShown
            && !suppressDeactivationHide
            && !pointerIsInTaskbarArea
            && _timeProvider.GetUtcNow() - _shownAtUtc >= _showGracePeriod;
}

public enum LauncherToggleAction
{
    Show,
    Hide
}
