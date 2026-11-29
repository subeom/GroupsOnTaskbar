using System.ComponentModel;
using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Launch;
using GroupsOnTaskbar.Core.Placement;
using GroupsOnTaskbar.Core.Presentation;
using GroupsOnTaskbar_App;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace GroupsOnTaskbar.App.Windows;

public sealed class LauncherWindowController
{
    private const int LogicalWindowWidth = 560;
    private const int LogicalWindowHeight = 460;
    private const int LogicalLauncherGap = 8;
    private const int EdgeFallbackPixels = 24;
    private static readonly TimeSpan DeactivationHideDelay = TimeSpan.FromMilliseconds(300);

    private readonly MainWindow _window;
    private readonly AppWindow _appWindow;
    private readonly ContentControl _rootHost;
    private readonly IAppLaunchService _appLaunchService;
    private readonly Action<Guid?>? _settingsRequestHandler;
    private readonly LauncherVisibilityState _visibilityState = new();
    private readonly IntPtr _windowHandle;

    private CancellationTokenSource? _pendingDeactivationHide;

    public LauncherWindowController(
        MainWindow window,
        IAppLaunchService appLaunchService,
        Action<Guid?>? settingsRequestHandler = null)
    {
        _window = window;
        _appWindow = window.AppWindow;
        _rootHost = window.RootHost;
        _appLaunchService = appLaunchService;
        _settingsRequestHandler = settingsRequestHandler;
        _windowHandle = WindowNative.GetWindowHandle(window);

        ConfigureWindow();
        HookEvents();
    }

    public bool SuppressDeactivationHide { get; set; }

    public void PrepareForActivation()
    {
        CancelPendingDeactivationHide();
    }

    public void Toggle()
    {
        if (_visibilityState.GetToggleAction(IsWindowVisible()) == LauncherToggleAction.Hide)
        {
            Hide();
            return;
        }

        ShowAdjacentToTaskbar();
    }

    public void Hide()
    {
        CancelPendingDeactivationHide();
        _appWindow.Hide();
        _visibilityState.MarkHidden();
    }

    private void ConfigureWindow()
    {
        _window.ExtendsContentIntoTitleBar = false;
        _window.SetTitleBar(null);

        _appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);

        if (_appWindow.Presenter is not OverlappedPresenter presenter)
        {
            throw new InvalidOperationException("The launcher window requires an overlapped presenter.");
        }

        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;

        _appWindow.IsShownInSwitchers = false;
    }

    private void HookEvents()
    {
        _window.Activated += OnWindowActivated;
        _window.ShortcutInvoked += OnShortcutInvoked;
        _window.ShortcutManagementRequested += OnShortcutManagementRequested;
        _window.SettingsRequested += OnSettingsRequested;
        _window.ExitRequested += OnExitRequested;
        _rootHost.KeyDown += OnRootHostKeyDown;
        _window.EscapeKeyboardAccelerator.Invoked += OnEscapeKeyboardAcceleratorInvoked;
    }

    private void ShowAdjacentToTaskbar()
    {
        CancelPendingDeactivationHide();
        _visibilityState.MarkShowStarted();

        try
        {
            var cursor = NativeMethods.GetCursorPosition();
            var displayArea = DisplayArea.GetFromPoint(cursor, DisplayAreaFallback.Nearest);
            var monitor = ToScreenRect(displayArea.OuterBounds);
            var workArea = ToScreenRect(displayArea.WorkArea);
            var dpi = NativeMethods.GetEffectiveDpi(cursor);
            var windowWidth = WindowPlacementCalculator.ScaleLogicalPixels(LogicalWindowWidth, dpi);
            var windowHeight = WindowPlacementCalculator.ScaleLogicalPixels(LogicalWindowHeight, dpi);
            var gap = WindowPlacementCalculator.ScaleLogicalPixels(LogicalLauncherGap, dpi);
            var fittedSize = WindowPlacementCalculator.FitToWorkArea(
                workArea,
                windowWidth,
                windowHeight,
                gap);
            var placement = WindowPlacementCalculator.Calculate(
                monitor,
                workArea,
                cursor.X,
                cursor.Y,
                fittedSize.Width,
                fittedSize.Height,
                gap);

            _appWindow.MoveAndResize(new RectInt32(placement.X, placement.Y, placement.Width, placement.Height));
            _appWindow.Show();
            NativeMethods.ShowWindow(_windowHandle);
            _window.Activate();
            _rootHost.Focus(FocusState.Programmatic);

            if (!IsWindowVisible())
            {
                throw new InvalidOperationException(
                    "Windows did not make the Taskbar Groups launcher window visible.");
            }

            _visibilityState.MarkShown();
        }
        catch
        {
            _visibilityState.MarkHidden();
            throw;
        }
    }

    private async void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
        {
            _visibilityState.MarkActivated();
            CancelPendingDeactivationHide();
            return;
        }

        if (!IsWindowVisible())
        {
            _visibilityState.MarkHidden();
            return;
        }

        CancelPendingDeactivationHide();
        if (!_visibilityState.ShouldHideOnDeactivation(
                SuppressDeactivationHide,
                IsPointerInTaskbarArea()))
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _pendingDeactivationHide = cancellation;

        try
        {
            await Task.Delay(DeactivationHideDelay, cancellation.Token);
            if (_visibilityState.ShouldHideOnDeactivation(
                    SuppressDeactivationHide,
                    IsPointerInTaskbarArea()))
            {
                Hide();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_pendingDeactivationHide, cancellation))
            {
                _pendingDeactivationHide = null;
            }

            cancellation.Dispose();
        }
    }

    private void CancelPendingDeactivationHide()
    {
        _pendingDeactivationHide?.Cancel();
        _pendingDeactivationHide = null;
    }

    private bool IsWindowVisible()
        => NativeMethods.IsWindowVisible(_windowHandle);

    private static bool IsPointerInTaskbarArea()
    {
        try
        {
            var cursor = NativeMethods.GetCursorPosition();
            var displayArea = DisplayArea.GetFromPoint(cursor, DisplayAreaFallback.Nearest);
            var monitor = displayArea.OuterBounds;
            var workArea = displayArea.WorkArea;

            if (cursor.X < workArea.X
                || cursor.Y < workArea.Y
                || cursor.X >= workArea.X + workArea.Width
                || cursor.Y >= workArea.Y + workArea.Height)
            {
                return true;
            }

            return monitor.Width == workArea.Width
                && monitor.Height == workArea.Height
                && (cursor.X < monitor.X + EdgeFallbackPixels
                    || cursor.Y < monitor.Y + EdgeFallbackPixels
                    || cursor.X >= monitor.X + monitor.Width - EdgeFallbackPixels
                    || cursor.Y >= monitor.Y + monitor.Height - EdgeFallbackPixels);
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private void OnShortcutInvoked(object? sender, ShortcutInvokedEventArgs e)
    {
        if (!e.Shortcut.IsAvailable)
        {
            ShowUnavailableShortcutStatus(e.Shortcut);
            return;
        }

        var result = _appLaunchService.Launch(e.Shortcut.TargetPath);
        if (result.Status == LaunchStatus.Started)
        {
            _window.ClearStatus();
            Hide();
            return;
        }

        _window.ShowStatus(
            "Launch failed",
            result.UserMessage ?? "Windows could not start this shortcut.",
            MapSeverity(result.Status),
            result.Status == LaunchStatus.TargetMissing ? e.Shortcut : null);
    }

    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        _settingsRequestHandler?.Invoke(null);
    }

    private void OnShortcutManagementRequested(object? sender, ShortcutInvokedEventArgs e)
    {
        _settingsRequestHandler?.Invoke(e.Shortcut.Id);
    }

    private void ShowUnavailableShortcutStatus(ShortcutViewModel shortcut)
    {
        _window.ShowStatus(
            "Target unavailable",
            "This shortcut's target no longer exists. Choose a replacement file or remove the shortcut in Settings.",
            InfoBarSeverity.Warning,
            shortcut);
    }

    private static void OnExitRequested(object? sender, EventArgs e)
    {
        Application.Current.Exit();
    }

    private void OnRootHostKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Escape)
        {
            return;
        }

        Hide();
        args.Handled = true;
    }

    private void OnEscapeKeyboardAcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        Hide();
        args.Handled = true;
    }

    private static InfoBarSeverity MapSeverity(LaunchStatus status)
        => status == LaunchStatus.TargetMissing ? InfoBarSeverity.Warning : InfoBarSeverity.Error;

    private static ScreenRect ToScreenRect(RectInt32 rect)
        => new(rect.X, rect.Y, rect.Width, rect.Height);
}
