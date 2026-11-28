using System.Diagnostics;
using GroupsOnTaskbar.App.Activation;
using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.App.Windows;
using GroupsOnTaskbar.Core.Activation;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Launch;
using GroupsOnTaskbar.Core.Logging;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Presentation;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GroupsOnTaskbar_App;

public partial class App : Application
{
    private MainWindow? _mainWindow;
    private LauncherWindowController? _launcherWindowController;
    private ManagerWindowController? _managerWindowController;
    private LauncherViewModel? _launcherViewModel;
    private IGroupStore? _groupStore;
    private StartupConfigurationLoader? _startupConfigurationLoader;
    private ShortcutIconService? _shortcutIconService;
    private GroupIconService? _groupIconService;
    private IEntryShortcutSyncService? _entryShortcutSyncService;
    private IAppLogger? _logger;
    private readonly SemaphoreSlim _configurationLoadGate = new(1, 1);
    private bool _isActivationHandlerRegistered;
    private bool _isExiting;
    private LauncherConfiguration _currentConfiguration = LauncherConfiguration.Empty;
    private EntryShortcutSyncResult[] _startupEntryRepairResults = [];

    public App()
    {
        InitializeComponent();

        // The launcher hides its only window between activations, so the app must
        // not shut down when the last window disappears.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        await EnsureLauncherWindowAsync();
        var pendingActivationCount = await RegisterActivationHandlerAsync();
        if (pendingActivationCount == 0)
        {
            await RouteActivationAsync(
                AppRuntimeContext.Options.GroupId);
        }
    }

    private Task EnsureLauncherWindowAsync()
    {
        if (_mainWindow is not null
            && _launcherWindowController is not null
            && _launcherViewModel is not null
            && _groupStore is not null
            && _startupConfigurationLoader is not null
            && _shortcutIconService is not null
            && _groupIconService is not null
            && _entryShortcutSyncService is not null
            && _logger is not null)
        {
            return Task.CompletedTask;
        }

        var dataRoot = GetUnpackagedDataRoot();
        _logger = new LocalFileLogger(dataRoot);
        _groupStore = new JsonGroupStore(dataRoot);
        _startupConfigurationLoader = new StartupConfigurationLoader(_groupStore);
        _shortcutIconService = new ShortcutIconService(dataRoot, _logger);
        var localApplicationData = Path.GetDirectoryName(
            dataRoot.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(localApplicationData))
        {
            throw new InvalidOperationException(
                "The local application data folder is unavailable.");
        }

        var groupIconOutputRoot = Path.Combine(
            localApplicationData,
            "Taskbar Groups",
            "Icons");
        _groupIconService = new GroupIconService(
            groupIconOutputRoot,
            _shortcutIconService);
        _entryShortcutSyncService = new EntryShortcutService(
            iconPath: Path.Combine(
                AppContext.BaseDirectory,
                "Assets",
                "AppIcon.ico"),
            groupIconProvider: _groupIconService);

        _launcherViewModel = new LauncherViewModel(_shortcutIconService);
        var launchService = new ShellAppLaunchService(new ProcessShellExecutor());

        _mainWindow = new MainWindow(_launcherViewModel);
        _mainWindow.Activate();

        _launcherWindowController = new LauncherWindowController(
            _mainWindow,
            launchService,
            () => _ = OpenManagerAsync(),
            _logger);
        _managerWindowController = new ManagerWindowController(
            _launcherWindowController,
            _groupStore,
            _entryShortcutSyncService,
            () => _currentConfiguration,
            () => _startupEntryRepairResults,
            () => _startupEntryRepairResults = [],
            async configuration => _ = await LoadLauncherConfigurationAsync(configuration),
            PreviewGroupFanAsync,
            _logger);
        _mainWindow.AppWindow.Hide();

        return Task.CompletedTask;
    }

    private static string GetUnpackagedDataRoot()
    {
        var localApplicationData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localApplicationData))
        {
            throw new InvalidOperationException(
                "The local application data folder is unavailable.");
        }

        return Path.Combine(localApplicationData, "GroupsOnTaskbar");
    }

    private async Task<int> RegisterActivationHandlerAsync()
    {
        if (_isActivationHandlerRegistered)
        {
            return 0;
        }

        var dispatcherQueue = DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException(
                "A UI DispatcherQueue is required to register the activation handler.");
        var pendingActivationCount =
            await AppRuntimeContext.SetActivationHandlerAsync(
                (request, cancellationToken) => HandleBrokerActivationAsync(
                    dispatcherQueue,
                    request,
                    cancellationToken));
        _isActivationHandlerRegistered = true;
        return pendingActivationCount;
    }

    private Task<ActivationResponse> HandleBrokerActivationAsync(
        DispatcherQueue dispatcherQueue,
        ActivationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!dispatcherQueue.TryEnqueue(
            () => _ = ProcessBrokerActivationAsync(
                request,
                cancellationToken)))
        {
            return Task.FromResult(
                ActivationResponse.Rejected(
                    request.ActivationId,
                    "The UI dispatcher is unavailable."));
        }

        return Task.FromResult(
            ActivationResponse.Acknowledged(request.ActivationId));
    }

    private async Task ProcessBrokerActivationAsync(
        ActivationRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await RouteActivationAsync(request.GroupId);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            try
            {
                if (_logger is not null)
                {
                    await _logger.WriteAsync(
                        "ActivationBroker",
                        exception);
                }
            }
            catch (Exception)
            {
            }
        }
    }

    private async Task RouteActivationAsync(Guid? requestedGroupId)
    {
        await EnsureLauncherWindowAsync();
        if (AppRuntimeContext.Options.Mode == ApplicationMode.Manager
            && requestedGroupId is null)
        {
            await OpenManagerAsync();
            return;
        }

        if (AppRuntimeContext.Options.Mode != ApplicationMode.EntryHost)
        {
            return;
        }

        await ToggleLauncherAsync(requestedGroupId);
    }

    private async Task OpenManagerAsync()
    {
        await EnsureLauncherWindowAsync();
        await _configurationLoadGate.WaitAsync();
        try
        {
            if (_isExiting
                || _groupStore is null
                || _managerWindowController is null
                || _entryShortcutSyncService is null)
            {
                return;
            }

            ConfigurationLoadState state;
            try
            {
                state = await _groupStore.LoadStateAsync();
                if (state is null)
                {
                    throw new IOException(
                        "The settings store did not return a configuration load state.");
                }
            }
            catch (Exception exception)
            {
                await OpenManagerRuntimeUnavailableAsync(exception);
                return;
            }

            LauncherConfiguration fallbackConfiguration;
            switch (state.Kind)
            {
                case ConfigurationLoadKind.Loaded
                    or ConfigurationLoadKind.MigratedFromV1:
                    if (state.Configuration is null)
                    {
                        await OpenManagerRuntimeUnavailableAsync(
                            new IOException(
                                "The settings store reported a loaded configuration without configuration data."));
                        return;
                    }

                    fallbackConfiguration = state.Configuration;
                    break;
                case ConfigurationLoadKind.Missing:
                    fallbackConfiguration = LauncherConfiguration.Empty;
                    break;
                case ConfigurationLoadKind.Corrupt
                    or ConfigurationLoadKind.Unreadable
                    or ConfigurationLoadKind.UnsupportedSchema:
                    _managerWindowController.Open(state);
                    return;
                default:
                    await OpenManagerRuntimeUnavailableAsync(
                        new InvalidOperationException(
                            $"The settings store reported an unknown load state ({(int)state.Kind})."));
                    return;
            }

            var reconciledConfiguration =
                await ReconcileManagerEntriesAsync(fallbackConfiguration);
            var refreshedState = state with
            {
                Configuration =
                    reconciledConfiguration ?? fallbackConfiguration
            };
            if (reconciledConfiguration is null)
            {
                _managerWindowController.OpenRuntimeUnavailable(
                    refreshedState,
                    "Taskbar Groups could not load the latest settings for Start entry reconciliation. Review the application log, then restart the Manager.");
                return;
            }

            _managerWindowController.Open(refreshedState);
        }
        finally
        {
            _configurationLoadGate.Release();
        }
    }

    private async Task<LauncherConfiguration?> ReconcileManagerEntriesAsync(
        LauncherConfiguration fallbackConfiguration)
    {
        ArgumentNullException.ThrowIfNull(fallbackConfiguration);
        _currentConfiguration = fallbackConfiguration;
        try
        {
            var reconcileResult =
                await _entryShortcutSyncService!
                    .ReconcileLatestAsync(
                        token => _groupStore!.LoadAsync(token));
            if (reconcileResult.Configuration is not null)
            {
                _currentConfiguration = reconcileResult.Configuration;
            }

            _startupEntryRepairResults =
                reconcileResult.SyncResults
                    .Where(result => !result.IsSuccess)
                    .ToArray();
            var repairMessages = _startupEntryRepairResults
                .Select(result => result.SafeMessage
                    ?? "A Start shortcut could not be synchronized.")
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (repairMessages.Length > 0 && _logger is not null)
            {
                try
                {
                    await _logger.WriteAsync(
                        nameof(App),
                        $"Manager entry shortcut reconciliation requires repair. {string.Join(" ", repairMessages)}");
                }
                catch (Exception)
                {
                }
            }

            return reconcileResult.Configuration;
        }
        catch (Exception exception)
        {
            if (_logger is not null)
            {
                try
                {
                    await _logger.WriteAsync(nameof(App), exception);
                }
                catch (Exception)
                {
                }
            }

            _startupEntryRepairResults =
            [
                EntryShortcutSyncResult.Failed(
                    "manager-entry-shortcut-reconcile",
                    exception,
                    "The Manager could not reconcile Start entries.")
            ];
            return null;
        }
    }

    private async Task OpenManagerRuntimeUnavailableAsync(Exception exception)
    {
        if (_logger is not null)
        {
            try
            {
                await _logger.WriteAsync(nameof(App), exception);
            }
            catch (Exception)
            {
            }
        }

        _managerWindowController!.OpenRuntimeUnavailable(
            "Taskbar Groups could not inspect the current settings state. Review the application log, then restart the Manager.");
    }

    private async Task<ManagerCommandResult> PreviewGroupFanAsync(
        Guid groupId,
        LauncherConfiguration committedSnapshot)
    {
        ArgumentNullException.ThrowIfNull(committedSnapshot);
        if (groupId == Guid.Empty)
        {
            return ManagerCommandResult.Failed(
                "A valid group is required to preview its fan.");
        }

        LauncherConfiguration currentConfiguration;
        try
        {
            await _configurationLoadGate.WaitAsync();
            try
            {
                if (_groupStore is null)
                {
                    return ManagerCommandResult.Failed(
                        "The group fan preview could not access the saved configuration.");
                }

                currentConfiguration = await _groupStore.LoadAsync();
            }
            finally
            {
                _configurationLoadGate.Release();
            }
        }
        catch (Exception exception)
        {
            return ManagerCommandResult.Failed(
                "The saved configuration could not be inspected before previewing the fan. Close/reopen the Manager and try again.",
                exception);
        }

        var previewValidation =
            ManagerPreviewConfigurationGuard.Compare(
                groupId,
                currentConfiguration,
                committedSnapshot);
        if (!previewValidation.Success)
        {
            return previewValidation;
        }

        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return ManagerCommandResult.Failed(
                "The group fan preview could not find the Taskbar Groups executable.");
        }

        var workingDirectory = Path.GetDirectoryName(executablePath);
        if (string.IsNullOrWhiteSpace(workingDirectory)
            || !Directory.Exists(workingDirectory))
        {
            return ManagerCommandResult.Failed(
                "The group fan preview could not find the Taskbar Groups installation folder.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            Arguments = $"--group {groupId:D}",
            WorkingDirectory = workingDirectory,
            UseShellExecute = true
        };
        try
        {
            using var process = await Task.FromResult(
                Process.Start(startInfo));
            return process is null
                ? ManagerCommandResult.Failed(
                    "The group fan preview request could not be started.")
                : ManagerCommandResult.Succeeded(
                    "Group fan preview request was accepted.");
        }
        catch (Exception exception)
        {
            return ManagerCommandResult.Failed(
                "The group fan preview could not be opened.",
                exception);
        }
    }

    private async Task ToggleLauncherAsync(Guid? requestedGroupId = null)
    {
        await EnsureLauncherWindowAsync();
        if (!await LoadLauncherConfigurationAsync(
            requestedGroupId: requestedGroupId))
        {
            return;
        }

        _launcherWindowController!.Toggle();
    }

    private async Task<bool> LoadLauncherConfigurationAsync(
        LauncherConfiguration? configuration = null,
        Guid? requestedGroupId = null)
    {
        var configurationWasSupplied = configuration is not null;
        await _configurationLoadGate.WaitAsync();
        try
        {
            if (_isExiting
                || _launcherViewModel is null
                || _startupConfigurationLoader is null)
            {
                return false;
            }

            if (configuration is null)
            {
                try
                {
                    var loadResult = await _startupConfigurationLoader.LoadAsync();
                    if (loadResult.Status == StartupConfigurationLoadStatus.Loaded)
                    {
                        configuration = loadResult.Configuration ?? LauncherConfiguration.Empty;
                    }
                    else if (loadResult.Recovery is not null)
                    {
                        StartupConfigurationRecoveryResult recoveryResult;

                        try
                        {
                            recoveryResult = await ShowCorruptSettingsDialogAsync(loadResult.Recovery);
                        }
                        catch (Exception exception)
                        {
                            if (_logger is not null)
                            {
                                await _logger.WriteAsync(nameof(App), exception);
                            }

                            await ShowStartupRecoveryFailureDialogAsync(exception);
                            RequestExit();
                            return false;
                        }

                        if (recoveryResult.Choice == StartupConfigurationRecoveryChoice.Exit)
                        {
                            RequestExit();
                            return false;
                        }

                        configuration = recoveryResult.Configuration ?? LauncherConfiguration.Empty;

                        if (_logger is not null)
                        {
                            await _logger.WriteAsync(
                                nameof(App),
                                $"Backed up corrupt settings to '{recoveryResult.BackupPath}'.");
                        }
                    }
                }
                catch (Exception exception)
                {
                    if (_logger is not null)
                    {
                        await _logger.WriteAsync(nameof(App), exception);
                    }

                    await ShowStartupLoadFailureDialogAsync(exception);
                    RequestExit();
                    return false;
                }
            }

            configuration ??= LauncherConfiguration.Empty;
            if (!configurationWasSupplied)
            {
                try
                {
                    var reconcileResult =
                        await _entryShortcutSyncService!
                            .ReconcileLatestAsync(
                                token => _groupStore!.LoadAsync(token));
                    if (reconcileResult.Configuration is not null)
                    {
                        configuration = reconcileResult.Configuration;
                    }

                    _startupEntryRepairResults =
                        reconcileResult.SyncResults
                            .Where(result => !result.IsSuccess)
                            .ToArray();
                    var repairMessages = reconcileResult.SyncResults
                        .Where(result => !result.IsSuccess)
                        .Select(result => result.SafeMessage
                            ?? "A Start shortcut could not be synchronized.")
                        .Distinct(StringComparer.Ordinal)
                        .ToArray();
                    if (repairMessages.Length > 0 && _logger is not null)
                    {
                        await _logger.WriteAsync(
                            nameof(App),
                            $"Entry shortcut startup reconciliation requires repair. {string.Join(" ", repairMessages)}");
                    }
                }
                catch (Exception exception)
                {
                    if (_logger is not null)
                    {
                        await _logger
                            .WriteAsync(nameof(App), exception);
                    }
                }
            }

            _currentConfiguration = configuration;
            var preferredGroupId = requestedGroupId
                ?? _launcherViewModel.SelectedGroup?.Id;
            var presentation = await Task.Run(
                () => LauncherPresentationBuilder.Create(
                    configuration,
                    preferredGroupId,
                    requestedGroupId: requestedGroupId),
                CancellationToken.None);

            await _launcherViewModel.LoadAsync(presentation);
            if (presentation.MissingRequestedGroupId is Guid missingGroupId)
            {
                _mainWindow!.ShowStatus(
                    "Group not found",
                    $"The requested group ({missingGroupId:D}) no longer exists. Open Manager to choose a current group or inspect the configuration.",
                    InfoBarSeverity.Warning);
            }
            else
            {
                _mainWindow!.ClearStatus();
            }

            return true;
        }
        finally
        {
            _configurationLoadGate.Release();
        }
    }

    private void RequestExit()
    {
        _isExiting = true;
        Application.Current.Exit();
    }

    private async Task<StartupConfigurationRecoveryResult> ShowCorruptSettingsDialogAsync(
        StartupConfigurationRecovery recovery)
    {
        ArgumentNullException.ThrowIfNull(recovery);

        if (_mainWindow is null)
        {
            return recovery.Exit();
        }

        var launcherWindowController = _launcherWindowController;
        var previousSuppressDeactivationHide =
            launcherWindowController?.SuppressDeactivationHide ?? false;
        if (launcherWindowController is not null)
        {
            launcherWindowController.SuppressDeactivationHide = true;
        }

        ContentDialogResult dialogResult;
        bool canBackUpAndReset;
        try
        {
            _mainWindow.AppWindow.Show();
            _mainWindow.Activate();

            var reasonsText = string.Join(
                Environment.NewLine,
                recovery.Reasons.Select(reason => $"• {reason}"));
            canBackUpAndReset = recovery.CanBackUpAndReset;
            var dialogGuidance = canBackUpAndReset
                ? "Taskbar Groups could not read its settings file. You can back up the unreadable file and start with empty settings, or exit the app."
                : "Taskbar Groups could not read its settings file. The file must become readable before it can be backed up and reset. Make it readable, then restart the app to reload the settings, or exit the app.";

            var dialog = new ContentDialog
            {
                Title = "Settings file cannot be read",
                CloseButtonText = "Exit",
                DefaultButton = canBackUpAndReset
                    ? ContentDialogButton.Primary
                    : ContentDialogButton.Close,
                XamlRoot = _mainWindow.RootHost.XamlRoot,
                Content = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = dialogGuidance,
                            TextWrapping = TextWrapping.WrapWholeWords
                        },
                        new TextBlock
                        {
                            Text = $"Path: {recovery.SettingsPath}",
                            TextWrapping = TextWrapping.WrapWholeWords
                        },
                        new TextBlock
                        {
                            Text = reasonsText,
                            TextWrapping = TextWrapping.WrapWholeWords
                        }
                    }
                }
            };

            if (canBackUpAndReset)
            {
                dialog.PrimaryButtonText = "Back up and reset";
            }

            dialogResult = await dialog.ShowAsync();
        }
        finally
        {
            if (launcherWindowController is not null)
            {
                launcherWindowController.SuppressDeactivationHide =
                    previousSuppressDeactivationHide;
            }
        }

        return canBackUpAndReset && dialogResult == ContentDialogResult.Primary
            ? await recovery.BackUpAndResetAsync()
            : recovery.Exit();
    }

    private async Task ShowStartupRecoveryFailureDialogAsync(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (_mainWindow is null)
        {
            return;
        }

        var launcherWindowController = _launcherWindowController;
        var previousSuppressDeactivationHide =
            launcherWindowController?.SuppressDeactivationHide ?? false;
        if (launcherWindowController is not null)
        {
            launcherWindowController.SuppressDeactivationHide = true;
        }

        try
        {
            try
            {
                _mainWindow.AppWindow.Show();
                _mainWindow.Activate();

                var sourceChangedException =
                    exception as ConfigurationSourceChangedException;
                var dialogContent = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = sourceChangedException is not null
                                ? "Taskbar Groups detected that the settings file changed after you chose to back it up and reset it. Nothing was overwritten. Exit and reopen the app, then review the file before trying recovery again."
                                : "The settings backup and reset did not complete. Taskbar Groups will exit without finishing recovery. Review the settings file and the app log before retrying.",
                            TextWrapping = TextWrapping.WrapWholeWords
                        }
                    }
                };

                var dialog = new ContentDialog
                {
                    Title = sourceChangedException is not null
                        ? "Settings changed"
                        : "Settings could not be reset",
                    CloseButtonText = "Exit",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = _mainWindow.RootHost.XamlRoot,
                    Content = dialogContent
                };

                await dialog.ShowAsync();
            }
            finally
            {
                if (launcherWindowController is not null)
                {
                    launcherWindowController.SuppressDeactivationHide =
                        previousSuppressDeactivationHide;
                }
            }
        }
        catch (Exception dialogException)
        {
            if (_logger is not null)
            {
                await _logger.WriteAsync(nameof(App), dialogException);
            }
        }
    }

    private async Task ShowStartupLoadFailureDialogAsync(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (_mainWindow is null)
        {
            return;
        }

        var launcherWindowController = _launcherWindowController;
        var previousSuppressDeactivationHide =
            launcherWindowController?.SuppressDeactivationHide ?? false;
        if (launcherWindowController is not null)
        {
            launcherWindowController.SuppressDeactivationHide = true;
        }

        try
        {
            try
            {
                _mainWindow.AppWindow.Show();
                _mainWindow.Activate();

                var dialog = new ContentDialog
                {
                    Title = "Settings could not be opened",
                    CloseButtonText = "Exit",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = _mainWindow.RootHost.XamlRoot,
                    Content = new StackPanel
                    {
                        Spacing = 8,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = "Taskbar Groups could not open its settings file, so it stopped instead of replacing your saved groups. Check that the file is accessible and start the app again.",
                                TextWrapping = TextWrapping.WrapWholeWords
                            },
                            new TextBlock
                            {
                                Text = "The application log contains diagnostic details. Your saved settings were not replaced.",
                                TextWrapping = TextWrapping.WrapWholeWords
                            }
                        }
                    }
                };

                await dialog.ShowAsync();
            }
            finally
            {
                if (launcherWindowController is not null)
                {
                    launcherWindowController.SuppressDeactivationHide =
                        previousSuppressDeactivationHide;
                }
            }
        }
        catch (Exception dialogException)
        {
            if (_logger is not null)
            {
                await _logger.WriteAsync(nameof(App), dialogException);
            }
        }
    }
}
