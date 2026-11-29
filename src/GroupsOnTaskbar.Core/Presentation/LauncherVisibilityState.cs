namespace GroupsOnTaskbar.Core.Presentation;

public sealed class LauncherVisibilityState
{
    public bool IsVisible { get; private set; }

    public void MarkShown()
    {
        IsVisible = true;
    }

    public void MarkHidden()
    {
        IsVisible = false;
    }

    public bool ShouldHideOnDeactivation(bool suppressDeactivationHide, bool pointerIsInTaskbarArea)
        => IsVisible && !suppressDeactivationHide && !pointerIsInTaskbarArea;
}
