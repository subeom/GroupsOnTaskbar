using GroupsOnTaskbar.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace GroupsOnTaskbar.App.ViewModels;

public sealed class ShortcutViewModel : ObservableObject
{
    private ImageSource? _icon;

    public ShortcutViewModel(
        Guid id,
        string displayName,
        string targetPath,
        bool isAvailable)
        : this(
            id,
            displayName,
            CreateWindowsBinding(targetPath),
            isAvailable)
    {
    }

    public ShortcutViewModel(
        Guid id,
        string displayName,
        WindowsTargetBinding windowsBinding,
        bool isAvailable)
    {
        ArgumentNullException.ThrowIfNull(windowsBinding);

        Id = id;
        DisplayName = displayName;
        WindowsBinding = windowsBinding;
        TargetPath = windowsBinding.Path;
        IsAvailable = isAvailable;
    }

    public Guid Id { get; }

    public string DisplayName { get; }

    public string TargetPath { get; }

    public WindowsTargetBinding WindowsBinding { get; }

    public bool IsAvailable { get; }

    public string AvailabilityText => IsAvailable ? string.Empty : "Target unavailable";

    public string AccessibleName => IsAvailable
        ? DisplayName
        : $"{DisplayName}, target unavailable";

    public string TargetPathHelpText => $"Target path: {TargetPath}";

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (!SetProperty(ref _icon, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IconFallbackVisibility));
            OnPropertyChanged(nameof(TileOpacity));
        }
    }

    public Visibility IconFallbackVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;

    public Visibility AvailabilityVisibility => IsAvailable ? Visibility.Collapsed : Visibility.Visible;

    public double TileOpacity => IsAvailable ? 1.0 : 0.65;

    private static WindowsTargetBinding CreateWindowsBinding(string targetPath)
    {
        var kind = targetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? WindowsTargetKind.ShellLink
            : WindowsTargetKind.Executable;

        return new WindowsTargetBinding(kind, targetPath, null, null);
    }
}
