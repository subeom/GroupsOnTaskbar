using System.Collections.ObjectModel;
using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using Microsoft.UI.Xaml;

namespace GroupsOnTaskbar.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsSession _session;
    private readonly IEntryShortcutSyncService? _entryShortcutSyncService;
    private LauncherConfiguration _entryShortcutSyncBaseline;
    private SettingsGroupItemViewModel? _selectedGroup;
    private SettingsShortcutItemViewModel? _selectedShortcut;
    private string _groupNameInput = string.Empty;
    private string _shortcutDisplayNameInput = string.Empty;
    private string _selectedShortcutTargetPath = string.Empty;
    private string? _sessionErrorMessage;
    private long _sessionErrorVersion;
    private string? _entryShortcutRepairMessage;
    private long _entryShortcutRepairVersion;
    private long _latestErrorVersion;
    private bool _isSaving;
    private bool _isApplyingSavedConfiguration;
    private bool _hasCommittedSave;

    public SettingsViewModel(SettingsSession session)
        : this(session, null, null)
    {
    }

    public SettingsViewModel(
        SettingsSession session,
        IEntryShortcutSyncService? entryShortcutSyncService,
        LauncherConfiguration? previousConfiguration = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _entryShortcutSyncService = entryShortcutSyncService;
        _entryShortcutSyncBaseline = previousConfiguration ?? session.Snapshot;
        ReloadFromSession();
    }

    public ObservableCollection<SettingsGroupItemViewModel> Groups { get; } = [];

    public ObservableCollection<SettingsShortcutItemViewModel> Shortcuts { get; } = [];

    public SettingsGroupItemViewModel? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (RejectMutationWhileSaving())
            {
                return;
            }

            SetSelectedGroup(value, null);
        }
    }

    public SettingsShortcutItemViewModel? SelectedShortcut
    {
        get => _selectedShortcut;
        set
        {
            if (RejectMutationWhileSaving())
            {
                return;
            }

            SetSelectedShortcut(value);
        }
    }

    public string GroupNameInput
    {
        get => _groupNameInput;
        set
        {
            if (RejectMutationWhileSaving())
            {
                return;
            }

            if (!SetProperty(ref _groupNameInput, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanApplyGroupName));
            OnPropertyChanged(nameof(CanAddGroup));
        }
    }

    public string ShortcutDisplayNameInput
    {
        get => _shortcutDisplayNameInput;
        set
        {
            if (RejectMutationWhileSaving())
            {
                return;
            }

            if (!SetProperty(ref _shortcutDisplayNameInput, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanApplyShortcutName));
        }
    }

    public string SelectedShortcutTargetPath
    {
        get => _selectedShortcutTargetPath;
        private set => SetProperty(ref _selectedShortcutTargetPath, value);
    }

    public string? ErrorMessage
    {
        get
        {
            if (_sessionErrorMessage is null)
            {
                return _entryShortcutRepairMessage;
            }

            if (_entryShortcutRepairMessage is null)
            {
                return _sessionErrorMessage;
            }

            return _sessionErrorVersion > _entryShortcutRepairVersion
                ? _sessionErrorMessage
                : _entryShortcutRepairMessage;
        }
    }

    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (!SetProperty(ref _isSaving, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsInteractionLocked));
            OnPropertyChanged(nameof(CanEditSettings));
            OnPropertyChanged(nameof(CanSelectItems));
            OnPropertyChanged(nameof(CanSave));
            RaiseGroupCommandStateChanged();
            RaiseShortcutCommandStateChanged();
        }
    }

    public bool IsApplyingSavedConfiguration
    {
        get => _isApplyingSavedConfiguration;
        set
        {
            if (!SetProperty(ref _isApplyingSavedConfiguration, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsInteractionLocked));
            OnPropertyChanged(nameof(CanEditSettings));
            OnPropertyChanged(nameof(CanSelectItems));
            OnPropertyChanged(nameof(CanSave));
            RaiseGroupCommandStateChanged();
            RaiseShortcutCommandStateChanged();
            OnPropertyChanged(nameof(CanDiscardChanges));
        }
    }

    public bool IsInteractionLocked =>
        IsSaving || IsApplyingSavedConfiguration;

    public bool CanEditSettings => !IsInteractionLocked;

    public bool CanSelectItems => CanEditSettings;

    public bool CanSave => CanEditSettings;

    public bool HasCommittedSave
    {
        get => _hasCommittedSave;
        private set
        {
            if (!SetProperty(ref _hasCommittedSave, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CancelButtonText));
            OnPropertyChanged(nameof(CanDiscardChanges));
        }
    }

    public bool HasPendingChanges => _session.HasPendingChanges;

    public string CancelButtonText =>
        HasCommittedSave && !HasPendingChanges ? "Close" : "Cancel";

    public bool CanDiscardChanges => HasPendingChanges || !HasCommittedSave;

    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool HasEntryShortcutSyncErrors =>
        LastEntryShortcutSyncResults.Any(
            result => !result.IsSuccess);

    public EntryShortcutSyncResult[] LastEntryShortcutSyncResults { get; private set; } = [];

    public bool CanAddGroup => CanEditSettings && !string.IsNullOrWhiteSpace(GroupNameInput);

    public bool CanApplyGroupName => CanEditSettings
        && SelectedGroup is not null
        && !string.IsNullOrWhiteSpace(GroupNameInput);

    public bool CanDeleteGroup => CanEditSettings && SelectedGroup is not null;

    public bool CanMoveGroupUp => CanEditSettings
        && SelectedGroup is not null
        && SelectedGroup.SortOrder > 0;

    public bool CanMoveGroupDown => CanEditSettings
        && SelectedGroup is not null
        && SelectedGroup.SortOrder < Groups.Count - 1;

    public bool CanAddShortcut => CanEditSettings && SelectedGroup is not null;

    public bool CanApplyShortcutName => CanEditSettings
        && SelectedShortcut is not null
        && !string.IsNullOrWhiteSpace(ShortcutDisplayNameInput);

    public bool CanDeleteShortcut => CanEditSettings && SelectedShortcut is not null;

    public bool CanMoveShortcutUp => CanEditSettings
        && SelectedShortcut is not null
        && SelectedShortcut.SortOrder > 0;

    public bool CanMoveShortcutDown => CanEditSettings
        && SelectedShortcut is not null
        && SelectedShortcut.SortOrder < Shortcuts.Count - 1;

    public Visibility ShortcutsEmptyStateVisibility =>
        Shortcuts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public void AddGroup()
    {
        if (RejectMutationWhileSaving())
        {
            return;
        }

        var addedGroupId = _session.AddGroup(GroupNameInput);
        SyncSessionError();
        if (addedGroupId is null)
        {
            return;
        }

        ReloadFromSession(addedGroupId, null);
    }

    public void ApplyGroupName()
    {
        if (RejectMutationWhileSaving())
        {
            return;
        }

        if (SelectedGroup is null)
        {
            SetSelectionError("Select a group to rename.");
            return;
        }

        if (!_session.RenameGroup(SelectedGroup.Id, GroupNameInput))
        {
            SyncSessionError();
            return;
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, SelectedShortcut?.Id);
    }

    public void DeleteSelectedGroup()
    {
        if (RejectMutationWhileSaving())
        {
            return;
        }

        if (SelectedGroup is null)
        {
            SetSelectionError("Select a group to delete.");
            return;
        }

        if (!_session.DeleteGroup(SelectedGroup.Id))
        {
            SyncSessionError();
            return;
        }

        SyncSessionError();
        ReloadFromSession();
    }

    public void MoveSelectedGroup(int offset)
    {
        if (RejectMutationWhileSaving())
        {
            return;
        }

        if (SelectedGroup is null)
        {
            SetSelectionError("Select a group to move.");
            return;
        }

        if (!_session.MoveGroup(SelectedGroup.Id, offset))
        {
            SyncSessionError();
            return;
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, SelectedShortcut?.Id);
    }

    public void AddShortcut(string displayName, string targetPath)
    {
        if (RejectMutationWhileSaving())
        {
            return;
        }

        if (SelectedGroup is null)
        {
            SetSelectionError("Select a group before adding an app.");
            return;
        }

        var addedShortcutId = _session.AddShortcut(SelectedGroup.Id, displayName, targetPath);
        SyncSessionError();
        if (addedShortcutId is null)
        {
            return;
        }

        ReloadFromSession(SelectedGroup.Id, addedShortcutId);
    }

    public void ApplyShortcutName()
    {
        if (RejectMutationWhileSaving())
        {
            return;
        }

        if (SelectedGroup is null || SelectedShortcut is null)
        {
            SetSelectionError("Select an app to rename.");
            return;
        }

        if (!_session.UpdateShortcut(
                SelectedGroup.Id,
                SelectedShortcut.Id,
                ShortcutDisplayNameInput,
                SelectedShortcut.TargetPath))
        {
            SyncSessionError();
            return;
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, SelectedShortcut.Id);
    }

    public void DeleteSelectedShortcut()
    {
        if (RejectMutationWhileSaving())
        {
            return;
        }

        if (SelectedGroup is null || SelectedShortcut is null)
        {
            SetSelectionError("Select an app to remove.");
            return;
        }

        if (!_session.DeleteShortcut(SelectedGroup.Id, SelectedShortcut.Id))
        {
            SyncSessionError();
            return;
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, null);
    }

    public void MoveSelectedShortcut(int offset)
    {
        if (RejectMutationWhileSaving())
        {
            return;
        }

        if (SelectedGroup is null || SelectedShortcut is null)
        {
            SetSelectionError("Select an app to move.");
            return;
        }

        if (!_session.MoveShortcut(SelectedGroup.Id, SelectedShortcut.Id, offset))
        {
            SyncSessionError();
            return;
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, SelectedShortcut.Id);
    }

    public async Task<LauncherConfiguration> SaveAsync(CancellationToken cancellationToken = default)
    {
        if (IsSaving)
        {
            throw new InvalidOperationException(
                "Settings are already saving. Wait for the current save to finish.");
        }

        IsSaving = true;
        try
        {
            var previousConfiguration = _entryShortcutSyncBaseline;
            var nextConfiguration = _session.Snapshot;
            LauncherConfiguration savedConfiguration;
            if (_entryShortcutSyncService is null)
            {
                try
                {
                    savedConfiguration = await _session.SaveAsync(
                        previousConfiguration,
                        nextConfiguration,
                        cancellationToken);
                }
                catch
                {
                    SyncSessionError();
                    throw;
                }
            }
            else
            {
                EntryShortcutTransactionResult transaction;
                try
                {
                    transaction = await _entryShortcutSyncService
                        .SaveAndSyncAsync(
                            previousConfiguration,
                            nextConfiguration,
                            token => _session.SaveAsync(
                                previousConfiguration,
                                nextConfiguration,
                                token),
                            cancellationToken);
                }
                catch
                {
                    SyncSessionError();
                    throw;
                }

                LastEntryShortcutSyncResults =
                    transaction.StageResult.IsSuccess
                        ? transaction.SyncResults
                        : [transaction.StageResult];
                OnPropertyChanged(nameof(LastEntryShortcutSyncResults));
                OnPropertyChanged(nameof(HasEntryShortcutSyncErrors));

                if (!transaction.StageResult.IsSuccess)
                {
                    var message = transaction.StageResult.SafeMessage
                        ?? "Pending Start shortcut deletions could not be recorded.";
                    SetRepairError(
                        $"Entry repair required. {message}");
                    throw new IOException(message);
                }

                savedConfiguration = transaction.SavedConfiguration
                    ?? throw new InvalidOperationException(
                        "The entry shortcut transaction did not return a saved configuration.");
            }

            _entryShortcutSyncBaseline = savedConfiguration;
            _session.Rebase(savedConfiguration);
            HasCommittedSave = true;
            OnPropertyChanged(nameof(HasPendingChanges));
            OnPropertyChanged(nameof(CancelButtonText));
            OnPropertyChanged(nameof(CanDiscardChanges));
            SyncSessionError();
            if (_entryShortcutSyncService is not null)
            {
                var failureMessages = LastEntryShortcutSyncResults
                    .Where(result => !result.IsSuccess)
                    .Select(result => result.SafeMessage
                        ?? "The Start shortcut could not be synchronized.")
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                if (failureMessages.Length > 0)
                {
                    SetRepairError(
                        $"Entry repair required. {string.Join(" ", failureMessages)}");
                    return savedConfiguration;
                }
            }

            SetRepairError(null);
            LastEntryShortcutSyncResults = [];
            OnPropertyChanged(nameof(LastEntryShortcutSyncResults));
            OnPropertyChanged(nameof(HasEntryShortcutSyncErrors));
            return savedConfiguration;
        }
        finally
        {
            IsSaving = false;
        }
    }

    public void Cancel()
    {
        if (RejectMutationWhileSaving())
        {
            return;
        }

        if (HasCommittedSave && !HasPendingChanges)
        {
            return;
        }

        _session.Cancel();
        SyncSessionError();
        ReloadFromSession();
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(CancelButtonText));
        OnPropertyChanged(nameof(CanDiscardChanges));
    }

    public void ClearErrorMessage()
    {
        SetSessionError(null);
        SetRepairError(null);
    }

    public void SetErrorMessage(string message)
    {
        SetSessionError(message);
    }

    public void ReportEntryShortcutRepairs(
        IEnumerable<EntryShortcutSyncResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var failures = results
            .Where(result => !result.IsSuccess)
            .ToArray();
        if (failures.Length == 0)
        {
            return;
        }

        LastEntryShortcutSyncResults = failures;
        OnPropertyChanged(nameof(LastEntryShortcutSyncResults));
        OnPropertyChanged(nameof(HasEntryShortcutSyncErrors));
        SetRepairError(
            $"Entry repair required. {string.Join(
                " ",
                failures
                    .Select(result => result.SafeMessage
                        ?? "The Start shortcut could not be synchronized.")
                    .Distinct(StringComparer.Ordinal))}");
    }

    private void ReloadFromSession(Guid? preferredGroupId = null, Guid? preferredShortcutId = null)
    {
        var snapshot = _session.Snapshot;
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(CancelButtonText));
        OnPropertyChanged(nameof(CanDiscardChanges));

        ReplaceCollection(
            Groups,
            snapshot.Groups.Select(group => new SettingsGroupItemViewModel(group.Id, group.Name, group.SortOrder)));

        var selectedGroup = Groups.FirstOrDefault(group => group.Id == preferredGroupId)
            ?? Groups.FirstOrDefault(group => group.Id == SelectedGroup?.Id)
            ?? Groups.FirstOrDefault();

        SetSelectedGroup(selectedGroup, preferredShortcutId);
    }

    private void SetSelectedGroup(SettingsGroupItemViewModel? group, Guid? preferredShortcutId)
    {
        SetProperty(ref _selectedGroup, group, nameof(SelectedGroup));
        GroupNameInput = group?.Name ?? string.Empty;

        var shortcuts = _session.Snapshot.Groups
            .FirstOrDefault(snapshotGroup => snapshotGroup.Id == group?.Id)?
            .Shortcuts
            .Select(shortcut => new SettingsShortcutItemViewModel(
                shortcut.Id,
                shortcut.DisplayName,
                shortcut.TargetPath,
                shortcut.SortOrder,
                File.Exists(shortcut.TargetPath)))
            ?? [];

        ReplaceCollection(Shortcuts, shortcuts);

        var selectedShortcut = Shortcuts.FirstOrDefault(shortcut => shortcut.Id == preferredShortcutId)
            ?? Shortcuts.FirstOrDefault(shortcut => shortcut.Id == SelectedShortcut?.Id)
            ?? Shortcuts.FirstOrDefault();

        SetSelectedShortcut(selectedShortcut);
        RaiseGroupCommandStateChanged();
        RaiseShortcutCommandStateChanged();
    }

    private void SetSelectedShortcut(SettingsShortcutItemViewModel? shortcut)
    {
        SetProperty(ref _selectedShortcut, shortcut, nameof(SelectedShortcut));
        ShortcutDisplayNameInput = shortcut?.DisplayName ?? string.Empty;
        SelectedShortcutTargetPath = shortcut?.TargetPath ?? string.Empty;
        RaiseShortcutCommandStateChanged();
    }

    private void SetSelectionError(string message)
    {
        SetSessionError(message);
    }

    private void SyncSessionError()
    {
        SetSessionError(_session.ErrorMessage);
    }

    private void RaiseGroupCommandStateChanged()
    {
        OnPropertyChanged(nameof(CanAddGroup));
        OnPropertyChanged(nameof(CanApplyGroupName));
        OnPropertyChanged(nameof(CanDeleteGroup));
        OnPropertyChanged(nameof(CanMoveGroupUp));
        OnPropertyChanged(nameof(CanMoveGroupDown));
        OnPropertyChanged(nameof(CanAddShortcut));
    }

    private void RaiseShortcutCommandStateChanged()
    {
        OnPropertyChanged(nameof(CanApplyShortcutName));
        OnPropertyChanged(nameof(CanDeleteShortcut));
        OnPropertyChanged(nameof(CanMoveShortcutUp));
        OnPropertyChanged(nameof(CanMoveShortcutDown));
        OnPropertyChanged(nameof(ShortcutsEmptyStateVisibility));
    }

    private bool RejectMutationWhileSaving()
    {
        if (!IsInteractionLocked)
        {
            return false;
        }

        SetSessionError("Settings are saving; wait for the current save to finish.");
        return true;
    }

    private void SetSessionError(string? message)
    {
        var previous = ErrorMessage;
        var previousVersion = GetLatestErrorVersion();

        _sessionErrorMessage = message;
        _sessionErrorVersion = message is null
            ? 0
            : ++_latestErrorVersion;
        RaiseErrorStateChanged(previous, previousVersion);
    }

    private void SetRepairError(string? message)
    {
        var previous = ErrorMessage;
        var previousVersion = GetLatestErrorVersion();

        _entryShortcutRepairMessage = message;
        _entryShortcutRepairVersion = message is null
            ? 0
            : ++_latestErrorVersion;
        RaiseErrorStateChanged(previous, previousVersion);
    }

    private long GetLatestErrorVersion()
    {
        return Math.Max(
            _sessionErrorVersion,
            _entryShortcutRepairVersion);
    }

    private void RaiseErrorStateChanged(string? previous, long previousVersion)
    {
        if (previous == ErrorMessage
            && previousVersion == GetLatestErrorVersion())
        {
            return;
        }

        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasErrorMessage));
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> collection, IEnumerable<T> items)
    {
        collection.Clear();

        foreach (var item in items)
        {
            collection.Add(item);
        }
    }
}

public sealed class SettingsGroupItemViewModel(Guid id, string name, int sortOrder)
{
    public Guid Id { get; } = id;

    public string Name { get; } = name;

    public int SortOrder { get; } = sortOrder;

    public string AccessibleName => $"{Name} group";
}

public sealed class SettingsShortcutItemViewModel(
    Guid id,
    string displayName,
    string targetPath,
    int sortOrder,
    bool isAvailable)
{
    public Guid Id { get; } = id;

    public string DisplayName { get; } = displayName;

    public string TargetPath { get; } = targetPath;

    public int SortOrder { get; } = sortOrder;

    public bool IsAvailable { get; } = isAvailable;

    public string AccessibleName => IsAvailable
        ? $"{DisplayName} app"
        : $"{DisplayName} app, target unavailable";

    public string TargetPathHelpText => $"Target path: {TargetPath}";

    public string AvailabilityText => IsAvailable ? string.Empty : "Target unavailable";

    public Visibility AvailabilityVisibility => IsAvailable ? Visibility.Collapsed : Visibility.Visible;
}
