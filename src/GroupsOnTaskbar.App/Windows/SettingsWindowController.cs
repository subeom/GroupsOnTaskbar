using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar_App;

namespace GroupsOnTaskbar.App.Windows;

public sealed class SettingsWindowController
{
    private readonly LauncherWindowController _launcherWindowController;
    private readonly IGroupStore _groupStore;
    private readonly IEntryShortcutSyncService _entryShortcutSyncService;
    private readonly Func<LauncherConfiguration> _getCurrentConfiguration;
    private readonly Func<EntryShortcutSyncResult[]> _getStartupEntryRepairResults;
    private readonly Action _clearStartupEntryRepairResults;
    private readonly Func<LauncherConfiguration, Task> _applySavedConfigurationAsync;
    private SettingsWindow? _settingsWindow;

    public SettingsWindowController(
        LauncherWindowController launcherWindowController,
        IGroupStore groupStore,
        IEntryShortcutSyncService entryShortcutSyncService,
        Func<LauncherConfiguration> getCurrentConfiguration,
        Func<EntryShortcutSyncResult[]> getStartupEntryRepairResults,
        Action clearStartupEntryRepairResults,
        Func<LauncherConfiguration, Task> applySavedConfigurationAsync)
    {
        _launcherWindowController = launcherWindowController ?? throw new ArgumentNullException(nameof(launcherWindowController));
        _groupStore = groupStore ?? throw new ArgumentNullException(nameof(groupStore));
        _entryShortcutSyncService = entryShortcutSyncService ?? throw new ArgumentNullException(nameof(entryShortcutSyncService));
        _getCurrentConfiguration = getCurrentConfiguration ?? throw new ArgumentNullException(nameof(getCurrentConfiguration));
        _getStartupEntryRepairResults = getStartupEntryRepairResults ?? throw new ArgumentNullException(nameof(getStartupEntryRepairResults));
        _clearStartupEntryRepairResults = clearStartupEntryRepairResults ?? throw new ArgumentNullException(nameof(clearStartupEntryRepairResults));
        _applySavedConfigurationAsync = applySavedConfigurationAsync ?? throw new ArgumentNullException(nameof(applySavedConfigurationAsync));
    }

    public void Open()
    {
        _launcherWindowController.SuppressDeactivationHide = true;

        try
        {
            _launcherWindowController.Hide();

            if (_settingsWindow is not null)
            {
                _settingsWindow.Activate();
                return;
            }

            var currentConfiguration = _getCurrentConfiguration();
            var session = new SettingsSession(currentConfiguration, _groupStore);
            var viewModel = new SettingsViewModel(
                session,
                _entryShortcutSyncService,
                currentConfiguration);
            viewModel.ReportEntryShortcutRepairs(
                _getStartupEntryRepairResults());
            var window = new SettingsWindow(viewModel);
            window.SaveCompletedAsync =
                args => OnSaveCompletedAsync(window, args);
            window.CancelRequested += OnCancelRequested;
            window.Closed += (_, _) => OnWindowClosed(window);

            _settingsWindow = window;
            window.Activate();
        }
        finally
        {
            _launcherWindowController.SuppressDeactivationHide = false;
        }
    }

    private async Task OnSaveCompletedAsync(
        SettingsWindow window,
        SettingsSavedEventArgs e)
    {
        if (!ReferenceEquals(window, _settingsWindow))
        {
            return;
        }

        await _applySavedConfigurationAsync(e.Configuration);
        if (!window.ViewModel.HasEntryShortcutSyncErrors)
        {
            _clearStartupEntryRepairResults();
            window.Close();
        }
    }

    private void OnCancelRequested(object? sender, EventArgs e)
    {
        _settingsWindow?.Close();
    }

    private void OnWindowClosed(SettingsWindow window)
    {
        if (!ReferenceEquals(window, _settingsWindow))
        {
            return;
        }

        if (!window.ViewModel.HasCommittedSave
            || window.ViewModel.HasPendingChanges)
        {
            window.ViewModel.Cancel();
        }

        _settingsWindow = null;
    }
}
