using System.ComponentModel;
using GroupsOnTaskbar.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace GroupsOnTaskbar_App;

public sealed partial class MainWindow : Window
{
    private ShortcutViewModel? _managedShortcut;

    public MainWindow(LauncherViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        Title = "Taskbar Groups";

        GroupRepeater.ItemsSource = ViewModel.Groups;
        ShortcutRepeater.ItemsSource = ViewModel.VisibleShortcuts;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public event EventHandler<ShortcutInvokedEventArgs>? ShortcutInvoked;

    public event EventHandler<ShortcutInvokedEventArgs>? ShortcutManagementRequested;

    public event EventHandler? SettingsRequested;

    public event EventHandler? ExitRequested;

    public LauncherViewModel ViewModel { get; }

    public ContentControl RootHost => RootHostControl;

    public KeyboardAccelerator EscapeKeyboardAccelerator => EscapeKeyboardAcceleratorControl;

    public static Visibility BoolToVisibility(bool value)
        => value ? Visibility.Visible : Visibility.Collapsed;

    public void ShowStatus(
        string title,
        string message,
        InfoBarSeverity severity,
        ShortcutViewModel? managedShortcut = null)
    {
        _managedShortcut = managedShortcut;
        StatusInfoBar.Title = title;
        StatusInfoBar.Message = message;
        StatusInfoBar.Severity = severity;
        StatusActionButton.Visibility = managedShortcut is null
            ? Visibility.Collapsed
            : Visibility.Visible;
        StatusInfoBar.IsOpen = true;
    }

    public void ClearStatus()
    {
        StatusInfoBar.IsOpen = false;
        StatusInfoBar.Title = string.Empty;
        StatusInfoBar.Message = string.Empty;
        StatusActionButton.Visibility = Visibility.Collapsed;
        _managedShortcut = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LauncherViewModel.VisibleShortcuts))
        {
            ShortcutRepeater.ItemsSource = ViewModel.VisibleShortcuts;
        }
    }

    private void OnGroupButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GroupViewModel group })
        {
            ViewModel.SelectedGroup = group;
        }
    }

    private void OnShortcutButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ShortcutViewModel shortcut })
        {
            return;
        }

        ShortcutInvoked?.Invoke(this, new ShortcutInvokedEventArgs(shortcut));
    }

    private void OnSettingsButtonClick(object sender, RoutedEventArgs e)
    {
        SettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnStatusActionButtonClick(object sender, RoutedEventArgs e)
    {
        if (_managedShortcut is not null)
        {
            ShortcutManagementRequested?.Invoke(this, new ShortcutInvokedEventArgs(_managedShortcut));
        }
    }

    private void OnExitButtonClick(object sender, RoutedEventArgs e)
    {
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }
}

public sealed class ShortcutInvokedEventArgs(ShortcutViewModel shortcut) : EventArgs
{
    public ShortcutViewModel Shortcut { get; } = shortcut;
}
