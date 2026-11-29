using System.Diagnostics;
using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Logging;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar_App;
using Microsoft.UI.Xaml;

namespace GroupsOnTaskbar.App.Windows;

public sealed class ManagerWindowController
{
    private readonly LauncherWindowController _launcherWindowController;
    private readonly IGroupStore _groupStore;
    private readonly IEntryShortcutSyncService _entryShortcutSyncService;
    private readonly Func<LauncherConfiguration> _getCurrentConfiguration;
    private readonly Func<EntryShortcutSyncResult[]> _getStartupEntryRepairResults;
    private readonly Action _clearStartupEntryRepairResults;
    private readonly Func<LauncherConfiguration, Task> _applySavedConfigurationAsync;
    private readonly Func<Guid, LauncherConfiguration, Task<ManagerCommandResult>>
        _previewFanAsync;
    private readonly IAppLogger? _logger;
    private ManagerWindow? _managerWindow;

    public ManagerWindowController(
        LauncherWindowController launcherWindowController,
        IGroupStore groupStore,
        IEntryShortcutSyncService entryShortcutSyncService,
        Func<LauncherConfiguration> getCurrentConfiguration,
        Func<EntryShortcutSyncResult[]> getStartupEntryRepairResults,
        Action clearStartupEntryRepairResults,
        Func<LauncherConfiguration, Task> applySavedConfigurationAsync,
        Func<Guid, LauncherConfiguration, Task<ManagerCommandResult>>
            previewFanAsync,
        IAppLogger? logger = null)
    {
        _launcherWindowController = launcherWindowController
            ?? throw new ArgumentNullException(
                nameof(launcherWindowController));
        _groupStore = groupStore
            ?? throw new ArgumentNullException(nameof(groupStore));
        _entryShortcutSyncService = entryShortcutSyncService
            ?? throw new ArgumentNullException(
                nameof(entryShortcutSyncService));
        _getCurrentConfiguration = getCurrentConfiguration
            ?? throw new ArgumentNullException(
                nameof(getCurrentConfiguration));
        _getStartupEntryRepairResults = getStartupEntryRepairResults
            ?? throw new ArgumentNullException(
                nameof(getStartupEntryRepairResults));
        _clearStartupEntryRepairResults = clearStartupEntryRepairResults
            ?? throw new ArgumentNullException(
                nameof(clearStartupEntryRepairResults));
        _applySavedConfigurationAsync = applySavedConfigurationAsync
            ?? throw new ArgumentNullException(
                nameof(applySavedConfigurationAsync));
        _previewFanAsync = previewFanAsync
            ?? throw new ArgumentNullException(nameof(previewFanAsync));
        _logger = logger;
    }

    public void Open()
        => Open(startupLoadState: null);

    public void Open(ConfigurationLoadState? startupLoadState = null)
        => OpenCore(startupLoadState, runtimeUnavailableMessage: null);

    public void OpenRuntimeUnavailable(string? message)
        => OpenRuntimeUnavailable(startupLoadState: null, message);

    public void OpenRuntimeUnavailable(
        ConfigurationLoadState? startupLoadState,
        string? message)
        => OpenCore(startupLoadState, message);

    private void OpenCore(
        ConfigurationLoadState? startupLoadState,
        string? runtimeUnavailableMessage)
    {
        _launcherWindowController.SuppressDeactivationHide = true;

        try
        {
            _launcherWindowController.Hide();

            var currentConfiguration = _getCurrentConfiguration();
            var existingWindow = _managerWindow;
            if (existingWindow is not null)
            {
                var shouldRebuild =
                    runtimeUnavailableMessage is null
                    && ManagerWindowStateTransition.ShouldRebuildManagerViewModel(
                        existingWindow.ViewModel.State,
                        startupLoadState,
                        currentConfiguration,
                        existingWindow.ViewModel);
                if (shouldRebuild)
                {
                    existingWindow.Close();
                    if (ReferenceEquals(existingWindow, _managerWindow))
                    {
                        OnWindowClosed(existingWindow);
                    }
                }
                else
                {
                    string? blockedTransitionMessage = null;
                    if (runtimeUnavailableMessage is null)
                    {
                        blockedTransitionMessage =
                            ManagerWindowStateTransition
                                .GetBlockedTransitionMessage(
                                    existingWindow.ViewModel.State,
                                    startupLoadState,
                                    currentConfiguration,
                                    existingWindow.ViewModel);
                    }

                    SetManagerState(
                        existingWindow.ViewModel,
                        startupLoadState,
                        runtimeUnavailableMessage);
                    if (blockedTransitionMessage is not null)
                    {
                        existingWindow.ViewModel.SetErrorMessage(
                            blockedTransitionMessage);
                    }

                    if (ManagerWindowStateTransition
                        .ShouldRefreshTargetAvailability(
                            existingWindow.ViewModel.State,
                            startupLoadState,
                            currentConfiguration,
                            existingWindow.ViewModel,
                            runtimeUnavailableMessage))
                    {
                        existingWindow.ViewModel
                            .RefreshTargetAvailability();
                    }

                    existingWindow.Activate();
                    return;
                }
            }

            var session = new SettingsSession(
                currentConfiguration,
                _groupStore);
            var viewModel = new ManagerViewModel(
                session,
                _entryShortcutSyncService,
                currentConfiguration);
            SetManagerState(
                viewModel,
                startupLoadState,
                runtimeUnavailableMessage);
            var window = new ManagerWindow(viewModel);
            window.SaveCompletedAsync =
                args => OnSaveCompletedAsync(window, args);
            window.PreviewFanHandlerAsync = _previewFanAsync;
            window.RepairEntryHandlerAsync =
                window.RepairEntriesAsync;
            window.OpenEntryFolderHandlerAsync =
                OpenEntryFolderAsync;
            window.ReportExceptionAsync =
                LogManagerExceptionAsync;
            window.CancelRequested += OnCancelRequested;
            window.ExitRequested += OnExitRequested;
            window.Closed += (_, _) => OnWindowClosed(window);

            _managerWindow = window;
            window.Activate();
        }
        finally
        {
            _launcherWindowController.SuppressDeactivationHide = false;
        }
    }

    private void SetManagerState(
        ManagerViewModel viewModel,
        ConfigurationLoadState? startupLoadState,
        string? runtimeUnavailableMessage)
    {
        viewModel.SetStartupLoadState(
            startupLoadState,
            _getStartupEntryRepairResults());
        viewModel.SetRuntimeUnavailable(runtimeUnavailableMessage);
    }

    private async Task OnSaveCompletedAsync(
        ManagerWindow window,
        ManagerSavedEventArgs e)
    {
        if (!ReferenceEquals(window, _managerWindow))
        {
            return;
        }

        await _applySavedConfigurationAsync(e.Configuration);
        if (!window.ViewModel.HasEntryShortcutSyncErrors)
        {
            _clearStartupEntryRepairResults();
            window.RequestCloseAfterSave();
        }
    }

    private Task<ManagerCommandResult> OpenEntryFolderAsync()
    {
        try
        {
            var entryFolder =
                EntryShortcutPaths.GetDefaultStartFolderPath();
            Directory.CreateDirectory(entryFolder);
            using var process = Process.Start(
                new ProcessStartInfo
                {
                    FileName = entryFolder,
                    UseShellExecute = true
                });
            return Task.FromResult(
                ManagerCommandResult.Succeeded(
                    process is null
                        ? "The Start entry folder request was accepted."
                        : "The Start entry folder was opened."));
        }
        catch (Exception exception)
        {
            return Task.FromResult(
                ManagerCommandResult.Failed(
                    "The Start entry folder could not be opened.",
                    exception));
        }
    }

    private async Task LogManagerExceptionAsync(Exception exception)
    {
        if (_logger is null)
        {
            return;
        }

        try
        {
            await _logger.WriteAsync(
                nameof(ManagerWindowController),
                exception);
        }
        catch (Exception)
        {
        }
    }

    private void OnCancelRequested(object? sender, EventArgs e)
        => _managerWindow?.Close();

    private static void OnExitRequested(object? sender, EventArgs e)
        => Application.Current.Exit();

    private void OnWindowClosed(ManagerWindow window)
    {
        if (!ReferenceEquals(window, _managerWindow))
        {
            return;
        }

        if (!window.ViewModel.HasCommittedSave
            || window.ViewModel.HasPendingChanges)
        {
            window.ViewModel.Cancel();
        }

        _managerWindow = null;
    }
}
