namespace GroupsOnTaskbar.Core.Presentation;

public sealed class LauncherVisibilityState
{
    private bool _isShowInProgress;

    public bool IsVisible { get; private set; }

    public bool HasActivatedSinceShown { get; private set; }

    public void MarkShowStarted()
    {
        _isShowInProgress = true;
        HasActivatedSinceShown = false;
    }

    public void MarkShown()
    {
        IsVisible = true;
        _isShowInProgress = false;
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
            && !pointerIsInTaskbarArea;
}
