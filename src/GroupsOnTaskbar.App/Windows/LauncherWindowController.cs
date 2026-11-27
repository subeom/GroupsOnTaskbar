using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.Core.Launch;
using GroupsOnTaskbar.Core.Logging;
using GroupsOnTaskbar.Core.Placement;
using GroupsOnTaskbar_App;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;

namespace GroupsOnTaskbar.App.Windows;

public sealed class LauncherWindowController
{
    private const int LogicalWindowWidth = 560;
    private const int LogicalWindowHeight = 460;
    private const int LogicalLauncherGap = 8;

    private readonly MainWindow _window;
    private readonly AppWindow _appWindow;
    private readonly ContentControl _rootHost;
    private readonly IAppLaunchService _appLaunchService;
    private readonly Action? _settingsRequestHandler;
    private readonly IAppLogger? _logger;

    private bool _isVisible;
    private bool _isLaunchInFlight;
    private long _visibilityGeneration;
    private long _launchRequestGeneration;
    private long _activeLaunchRequest;
    private CancellationTokenSource? _activeLaunchCancellation;

    public LauncherWindowController(
        MainWindow window,
        IAppLaunchService appLaunchService,
        Action? settingsRequestHandler = null,
        IAppLogger? logger = null)
    {
        _window = window;
        _appWindow = window.AppWindow;
        _rootHost = window.RootHost;
        _appLaunchService = appLaunchService;
        _settingsRequestHandler = settingsRequestHandler;
        _logger = logger;

        ConfigureWindow();
        HookEvents();
    }

    public bool SuppressDeactivationHide { get; set; }

    public void Toggle()
    {
        if (_isVisible)
        {
            Hide();
            return;
        }

        ShowAdjacentToTaskbar();
    }

    public void Hide()
    {
        CancelActiveLaunch();

        if (!_isVisible)
        {
            return;
        }

        _isVisible = false;
        _visibilityGeneration++;
        _appWindow.Hide();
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
        _window.SettingsRequested += OnSettingsRequested;
        _window.ExitRequested += OnExitRequested;
        _rootHost.KeyDown += OnRootHostKeyDown;
        _window.EscapeKeyboardAccelerator.Invoked += OnEscapeKeyboardAcceleratorInvoked;
    }

    private void ShowAdjacentToTaskbar()
    {
        if (_isVisible)
        {
            return;
        }

        var cursor = NativeMethods.GetCursorPosition();
        var displayArea = DisplayArea.GetFromPoint(cursor, DisplayAreaFallback.Nearest);
        var monitor = ToScreenRect(displayArea.OuterBounds);
        var workArea = ToScreenRect(displayArea.WorkArea);
        var scale = _rootHost.XamlRoot?.RasterizationScale ?? 1.0;
        var windowWidth = Math.Max(1, (int)Math.Round(LogicalWindowWidth * scale, MidpointRounding.AwayFromZero));
        var windowHeight = Math.Max(1, (int)Math.Round(LogicalWindowHeight * scale, MidpointRounding.AwayFromZero));
        var gap = Math.Max(0, (int)Math.Round(LogicalLauncherGap * scale, MidpointRounding.AwayFromZero));
        var placement = WindowPlacementCalculator.Calculate(
            monitor,
            workArea,
            cursor.X,
            cursor.Y,
            windowWidth,
            windowHeight,
            gap);

        _appWindow.MoveAndResize(new RectInt32(placement.X, placement.Y, placement.Width, placement.Height));
        _isVisible = true;
        _visibilityGeneration++;

        _appWindow.Show();
        _window.Activate();
        _rootHost.Focus(FocusState.Programmatic);
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated && !SuppressDeactivationHide)
        {
            Hide();
        }
    }

    private async void OnShortcutInvoked(object? sender, ShortcutInvokedEventArgs e)
    {
        if (_isLaunchInFlight || !_isVisible)
        {
            return;
        }

        var requestGeneration = ++_launchRequestGeneration;
        var visibilityGeneration = _visibilityGeneration;
        _activeLaunchRequest = requestGeneration;
        _isLaunchInFlight = true;
        var launchCancellation = new CancellationTokenSource();
        _activeLaunchCancellation = launchCancellation;

        try
        {
            var result = await _appLaunchService.LaunchAsync(
                e.Shortcut.WindowsBinding,
                launchCancellation.Token);
            if (visibilityGeneration != _visibilityGeneration || !_isVisible)
            {
                return;
            }

            if (result.Status is LaunchStatus.Started or LaunchStatus.ActivatedExisting)
            {
                _window.ClearStatus();
                Hide();
                return;
            }

            if (result.Status == LaunchStatus.AcceptedUnconfirmed)
            {
                _window.ShowStatus(
                    "Launch not confirmed",
                    result.UserMessage
                        ?? "Windows accepted the launch request, but its result could not be confirmed.",
                    InfoBarSeverity.Informational);
                return;
            }

            _window.ShowStatus(
                "Launch failed",
                result.UserMessage ?? "Windows could not start this shortcut.",
                MapSeverity(result.Status));
        }
        catch (OperationCanceledException)
            when (launchCancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            if (visibilityGeneration == _visibilityGeneration && _isVisible)
            {
                _window.ShowStatus(
                    "Launch failed",
                    "The launcher encountered an unexpected launch error. The shortcut may still be running.",
                    InfoBarSeverity.Error);
            }

            if (_logger is not null)
            {
                try
                {
                    await _logger.WriteAsync(nameof(LauncherWindowController), exception);
                }
                catch (Exception)
                {
                    // Logging is best effort and must not escape this event handler.
                }
            }
        }
        finally
        {
            if (_activeLaunchRequest == requestGeneration
                && ReferenceEquals(_activeLaunchCancellation, launchCancellation))
            {
                _activeLaunchCancellation = null;
                _isLaunchInFlight = false;
                _activeLaunchRequest = 0;
                launchCancellation.Dispose();
            }
        }
    }

    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        _settingsRequestHandler?.Invoke();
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

    private void CancelActiveLaunch()
        => _activeLaunchCancellation?.Cancel();

    private static ScreenRect ToScreenRect(RectInt32 rect)
        => new(rect.X, rect.Y, rect.Width, rect.Height);
}
