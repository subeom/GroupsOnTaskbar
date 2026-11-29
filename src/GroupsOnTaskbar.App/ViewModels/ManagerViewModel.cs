using System.Collections.ObjectModel;
using GroupsOnTaskbar.App.Services;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GroupsOnTaskbar.App.ViewModels;

public enum ManagerState
{
    Empty,
    SelectedGroup,
    MissingTarget,
    EntryRepairRequired,
    RuntimeUnavailable,
    ConfigCorrupt,
    ConfigUnreadable,
    UnsupportedSchema
}

public enum ManagerStateAction
{
    AddGroup,
    ReselectTarget,
    RemoveTarget,
    PreviewFan,
    RepairEntry,
    OpenEntryFolder,
    Exit
}

public sealed record ManagerCommandResult(
    bool Success,
    string Message,
    Exception? Exception = null)
{
    public static ManagerCommandResult Succeeded(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new(true, message);
    }

    public static ManagerCommandResult Failed(
        string message,
        Exception? exception = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new(false, message, exception);
    }
}

public sealed record ManagerStateActionViewModel(
    ManagerStateAction Action,
    string Label,
    string AutomationId,
    bool IsEnabled = true);

public sealed class ManagerStateMessage
{
    public ManagerStateMessage(
        string title,
        string message,
        string automationId,
        IEnumerable<ManagerStateActionViewModel> actions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(automationId);
        ArgumentNullException.ThrowIfNull(actions);

        Title = title;
        Message = message;
        AutomationId = automationId;
        Actions = Array.AsReadOnly(actions.ToArray());
    }

    public string Title { get; }

    public string Message { get; }

    public string AutomationId { get; }

    public IReadOnlyList<ManagerStateActionViewModel> Actions { get; }
}

public sealed class ManagerStateViewModel
{
    public ManagerStateViewModel(
        ManagerState state,
        ManagerStateMessage message)
    {
        State = state;
        Message = message ?? throw new ArgumentNullException(nameof(message));
    }

    public ManagerState State { get; }

    public ManagerStateMessage Message { get; }

    public string Title => Message.Title;

    public string Description => Message.Message;

    public string AutomationId => Message.AutomationId;

    public IReadOnlyList<ManagerStateActionViewModel> Actions =>
        Message.Actions;
}

public sealed class ManagerViewModel : ObservableObject
{
    private readonly SettingsSession _session;
    private readonly IEntryShortcutSyncService? _entryShortcutSyncService;
    private readonly Func<string, bool> _targetExists;
    private LauncherConfiguration _entryShortcutSyncBaseline;
    private ManagerGroupItemViewModel? _selectedGroup;
    private ManagerShortcutItemViewModel? _selectedShortcut;
    private ConfigurationLoadState? _startupLoadState;
    private string? _runtimeUnavailableMessage;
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
    private bool _isReloadingPresentation;
    private bool _hasCommittedSave;

    public ManagerViewModel(SettingsSession session)
        : this(session, null, null)
    {
    }

    public ManagerViewModel(
        SettingsSession session,
        IEntryShortcutSyncService? entryShortcutSyncService,
        LauncherConfiguration? previousConfiguration = null,
        Func<string, bool>? targetExists = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _entryShortcutSyncService = entryShortcutSyncService;
        _entryShortcutSyncBaseline =
            previousConfiguration ?? session.CommittedSnapshot;
        _targetExists = targetExists ?? File.Exists;
        ReloadFromSession();
    }

    public ObservableCollection<ManagerGroupItemViewModel> Groups { get; } = [];

    public ObservableCollection<ManagerShortcutItemViewModel> Shortcuts { get; } = [];

    public ManagerGroupItemViewModel? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            _ = SelectGroup(value);
        }
    }

    public ManagerShortcutItemViewModel? SelectedShortcut
    {
        get => _selectedShortcut;
        set
        {
            _ = SelectShortcut(value);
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

            RaiseInteractionStateChanged();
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

            RaiseInteractionStateChanged();
            OnPropertyChanged(nameof(CanDiscardChanges));
        }
    }

    public bool IsInteractionLocked =>
        IsSaving || IsApplyingSavedConfiguration;

    public bool CanEditSettings =>
        !IsInteractionLocked
        && State is not ManagerState.RuntimeUnavailable
            and not ManagerState.ConfigCorrupt
            and not ManagerState.ConfigUnreadable
            and not ManagerState.UnsupportedSchema;

    public bool CanSelectItems => CanEditSettings;

    public bool CanSave => CanEditSettings;

    public bool CanPreviewFan =>
        CanEditSettings
        && SelectedGroup is not null
        && !HasPendingChanges;

    public bool CanExecuteStateAction(ManagerStateAction action)
    {
        if (IsInteractionLocked)
        {
            return false;
        }

        return action switch
        {
            ManagerStateAction.AddGroup => CanEditSettings,
            ManagerStateAction.ReselectTarget => CanReselectShortcut,
            ManagerStateAction.RemoveTarget => CanDeleteShortcut,
            ManagerStateAction.PreviewFan => CanPreviewFan,
            ManagerStateAction.RepairEntry => CanSave,
            ManagerStateAction.OpenEntryFolder => true,
            ManagerStateAction.Exit => true,
            _ => false
        };
    }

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

    public LauncherConfiguration? LastSavedConfiguration { get; private set; }

    public LauncherConfiguration CommittedSnapshot =>
        _session.CommittedSnapshot;

    public ManagerState State => ResolveState();

    public ManagerStateMessage StateMessage =>
        StateViewModel.Message;

    public ManagerStateViewModel StateViewModel =>
        CreateStateViewModel();

    public bool IsStateBannerOpen =>
        State != ManagerState.SelectedGroup;

    public InfoBarSeverity StateSeverity =>
        State switch
        {
            ManagerState.MissingTarget => InfoBarSeverity.Warning,
            ManagerState.EntryRepairRequired => InfoBarSeverity.Warning,
            ManagerState.Empty => InfoBarSeverity.Informational,
            ManagerState.RuntimeUnavailable
                or ManagerState.ConfigCorrupt
                or ManagerState.ConfigUnreadable
                or ManagerState.UnsupportedSchema
                => InfoBarSeverity.Error,
            _ => InfoBarSeverity.Informational
        };

    public Visibility SelectedGroupHostVisibility =>
        State is ManagerState.SelectedGroup
            or ManagerState.MissingTarget
            or ManagerState.EntryRepairRequired
            ? Visibility.Visible
            : Visibility.Collapsed;

    public bool CanAddGroup =>
        CanEditSettings
        && !string.IsNullOrWhiteSpace(GroupNameInput);

    public bool CanApplyGroupName =>
        CanEditSettings
        && SelectedGroup is not null
        && !string.IsNullOrWhiteSpace(GroupNameInput);

    public bool CanDeleteGroup =>
        CanEditSettings
        && SelectedGroup is not null;

    public bool CanMoveGroupUp =>
        CanEditSettings
        && SelectedGroup is not null
        && SelectedGroup.SortOrder > 0;

    public bool CanMoveGroupDown =>
        CanEditSettings
        && SelectedGroup is not null
        && SelectedGroup.SortOrder < Groups.Count - 1;

    public bool CanAddShortcut =>
        CanEditSettings
        && SelectedGroup is not null;

    public bool CanApplyShortcutName =>
        CanEditSettings
        && SelectedShortcut is not null
        && !string.IsNullOrWhiteSpace(ShortcutDisplayNameInput);

    public bool CanDeleteShortcut =>
        CanEditSettings
        && SelectedShortcut is not null;

    public bool CanMoveShortcutUp =>
        CanEditSettings
        && SelectedShortcut is not null
        && SelectedShortcut.SortOrder > 0;

    public bool CanMoveShortcutDown =>
        CanEditSettings
        && SelectedShortcut is not null
        && SelectedShortcut.SortOrder < Shortcuts.Count - 1;

    public bool CanReselectShortcut =>
        CanEditSettings
        && SelectedShortcut is not null;

    public Visibility ShortcutsEmptyStateVisibility =>
        Shortcuts.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

    public ManagerCommandResult SelectGroup(
        ManagerGroupItemViewModel? group)
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        SetSelectedGroup(group, null);
        return ManagerCommandResult.Succeeded(
            group is null
                ? "Group selection cleared."
                : $"Selected {group.Name}.");
    }

    public ManagerCommandResult SelectShortcut(
        ManagerShortcutItemViewModel? shortcut)
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        SetSelectedShortcut(shortcut);
        return ManagerCommandResult.Succeeded(
            shortcut is null
                ? "App selection cleared."
                : $"Selected {shortcut.DisplayName}.");
    }

    public void RefreshTargetAvailability()
    {
        foreach (var shortcut in Shortcuts)
        {
            shortcut.SetAvailable(_targetExists(shortcut.TargetPath));
        }

        RaiseManagerStateChanged();
    }

    public ManagerCommandResult AddGroup()
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        var addedGroupId = _session.AddGroup(GroupNameInput);
        SyncSessionError();
        if (addedGroupId is null)
        {
            return FailedSessionResult("The group could not be added.");
        }

        ReloadFromSession(addedGroupId, null);
        return ManagerCommandResult.Succeeded("Group added.");
    }

    public ManagerCommandResult ApplyGroupName()
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        if (SelectedGroup is null)
        {
            return FailSelection("Select a group to rename.");
        }

        if (!_session.RenameGroup(SelectedGroup.Id, GroupNameInput))
        {
            SyncSessionError();
            return FailedSessionResult("The group could not be renamed.");
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, SelectedShortcut?.Id);
        return ManagerCommandResult.Succeeded("Group renamed.");
    }

    public ManagerCommandResult DeleteSelectedGroup()
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        if (SelectedGroup is null)
        {
            return FailSelection("Select a group to delete.");
        }

        if (!_session.DeleteGroup(SelectedGroup.Id))
        {
            SyncSessionError();
            return FailedSessionResult("The group could not be deleted.");
        }

        SyncSessionError();
        ReloadFromSession();
        return ManagerCommandResult.Succeeded("Group deleted.");
    }

    public ManagerCommandResult MoveSelectedGroup(int offset)
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        if (SelectedGroup is null)
        {
            return FailSelection("Select a group to move.");
        }

        if (!_session.MoveGroup(SelectedGroup.Id, offset))
        {
            SyncSessionError();
            return FailedSessionResult("The group could not be moved.");
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, SelectedShortcut?.Id);
        return ManagerCommandResult.Succeeded(
            offset < 0 ? "Group moved up." : "Group moved down.");
    }

    public ManagerCommandResult AddShortcut(
        string displayName,
        string targetPath)
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        if (SelectedGroup is null)
        {
            return FailSelection(
                "Select a group before adding an app.");
        }

        var addedShortcutId = _session.AddShortcut(
            SelectedGroup.Id,
            displayName,
            targetPath);
        SyncSessionError();
        if (addedShortcutId is null)
        {
            return FailedSessionResult("The app could not be added.");
        }

        ReloadFromSession(SelectedGroup.Id, addedShortcutId);
        return ManagerCommandResult.Succeeded("App added.");
    }

    public ManagerCommandResult ApplyShortcutName()
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        if (SelectedGroup is null || SelectedShortcut is null)
        {
            return FailSelection("Select an app to rename.");
        }

        if (!_session.UpdateShortcut(
                SelectedGroup.Id,
                SelectedShortcut.Id,
                ShortcutDisplayNameInput,
                SelectedShortcut.TargetPath))
        {
            SyncSessionError();
            return FailedSessionResult("The app could not be renamed.");
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, SelectedShortcut.Id);
        return ManagerCommandResult.Succeeded("App renamed.");
    }

    public ManagerCommandResult ReselectSelectedShortcut(string targetPath)
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        if (SelectedGroup is null || SelectedShortcut is null)
        {
            return FailSelection("Select an app to reselect.");
        }

        var displayName = string.IsNullOrWhiteSpace(ShortcutDisplayNameInput)
            ? SelectedShortcut.DisplayName
            : ShortcutDisplayNameInput;
        if (!_session.UpdateShortcut(
                SelectedGroup.Id,
                SelectedShortcut.Id,
                displayName,
                targetPath))
        {
            SyncSessionError();
            return FailedSessionResult("The target could not be updated.");
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, SelectedShortcut.Id);
        return ManagerCommandResult.Succeeded("Target reselected.");
    }

    public ManagerCommandResult DeleteSelectedShortcut()
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        if (SelectedGroup is null || SelectedShortcut is null)
        {
            return FailSelection("Select an app to remove.");
        }

        if (!_session.DeleteShortcut(
                SelectedGroup.Id,
                SelectedShortcut.Id))
        {
            SyncSessionError();
            return FailedSessionResult("The app could not be removed.");
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, null);
        return ManagerCommandResult.Succeeded("App removed.");
    }

    public ManagerCommandResult MoveSelectedShortcut(int offset)
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        if (SelectedGroup is null || SelectedShortcut is null)
        {
            return FailSelection("Select an app to move.");
        }

        if (!_session.MoveShortcut(
                SelectedGroup.Id,
                SelectedShortcut.Id,
                offset))
        {
            SyncSessionError();
            return FailedSessionResult("The app could not be moved.");
        }

        SyncSessionError();
        ReloadFromSession(SelectedGroup.Id, SelectedShortcut.Id);
        return ManagerCommandResult.Succeeded(
            offset < 0 ? "App moved up." : "App moved down.");
    }

    public async Task<LauncherConfiguration> SaveAsync(
        CancellationToken cancellationToken = default)
    {
        if (State is ManagerState.RuntimeUnavailable
            or ManagerState.ConfigCorrupt
            or ManagerState.ConfigUnreadable
            or ManagerState.UnsupportedSchema)
        {
            throw new InvalidOperationException(
                "Manager editing is unavailable until the current state is resolved.");
        }

        if (IsSaving)
        {
            throw new InvalidOperationException(
                "Manager settings are already saving. Wait for the current save to finish.");
        }

        var shouldReloadFromCommittedSnapshot = false;
        Guid? committedGroupId = null;
        Guid? committedShortcutId = null;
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
                RaiseEntryShortcutStateChanged();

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
            committedGroupId = SelectedGroup?.Id;
            committedShortcutId = SelectedShortcut?.Id;
            shouldReloadFromCommittedSnapshot = true;
            HasCommittedSave = true;
            RaiseCommittedStateChanged();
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
            RaiseEntryShortcutStateChanged();
            return savedConfiguration;
        }
        finally
        {
            IsSaving = false;
            if (shouldReloadFromCommittedSnapshot)
            {
                ReloadFromSession(
                    committedGroupId,
                    committedShortcutId);
            }
        }
    }

    public async Task<ManagerCommandResult> SaveCommandAsync(
        CancellationToken cancellationToken = default)
    {
        LastSavedConfiguration = null;
        if (State is ManagerState.RuntimeUnavailable
            or ManagerState.ConfigCorrupt
            or ManagerState.ConfigUnreadable
            or ManagerState.UnsupportedSchema)
        {
            return ManagerCommandResult.Failed(
                "Manager editing is unavailable until the current state is resolved.");
        }

        try
        {
            var savedConfiguration = await SaveAsync(cancellationToken);
            LastSavedConfiguration = savedConfiguration;
            return ManagerCommandResult.Succeeded(
                HasEntryShortcutSyncErrors
                    ? "Settings saved; Start entries still need repair."
                    : "Settings saved.");
        }
        catch (Exception exception)
        {
            if (!HasErrorMessage)
            {
                SetErrorMessage(
                    "Settings could not be saved. Review the application log and try again.");
            }

            return ManagerCommandResult.Failed(
                "Settings could not be saved. Review the error banner and try again.",
                exception);
        }
    }

    public ManagerCommandResult Cancel()
    {
        if (RejectMutationWhileSaving())
        {
            return LockedResult();
        }

        if (HasCommittedSave && !HasPendingChanges)
        {
            return ManagerCommandResult.Succeeded("Manager closed.");
        }

        _session.Cancel();
        SyncSessionError();
        ReloadFromSession();
        RaiseCommittedStateChanged();
        return ManagerCommandResult.Succeeded("Changes discarded.");
    }

    public ManagerCommandResult ClearErrorMessage()
    {
        SetSessionError(null);
        SetRepairError(null);
        return ManagerCommandResult.Succeeded("Error cleared.");
    }

    public void SetErrorMessage(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        SetSessionError(message);
    }

    public void SetRuntimeUnavailable(string? message)
    {
        _runtimeUnavailableMessage =
            string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        RaiseManagerStateChanged();
    }

    public void SetStartupLoadState(
        ConfigurationLoadState? state,
        IEnumerable<EntryShortcutSyncResult>? entryShortcutRepairResults = null)
    {
        _startupLoadState = state;
        if (entryShortcutRepairResults is not null)
        {
            SetEntryShortcutRepairResults(entryShortcutRepairResults);
        }

        RaiseManagerStateChanged();
    }

    public void SetEntryShortcutRepairResults(
        IEnumerable<EntryShortcutSyncResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var failures = results
            .Where(result => !result.IsSuccess)
            .ToArray();

        LastEntryShortcutSyncResults = failures;
        RaiseEntryShortcutStateChanged();
        SetRepairError(
            failures.Length == 0
                ? null
                : $"Entry repair required. {string.Join(
                    " ",
                    failures
                        .Select(result => result.SafeMessage
                            ?? "The Start shortcut could not be synchronized.")
                        .Distinct(StringComparer.Ordinal))}");
    }

    private void ReloadFromSession(
        Guid? preferredGroupId = null,
        Guid? preferredShortcutId = null)
    {
        using var _ = new Reloading(this);
        var snapshot = _session.Snapshot;
        RaiseCommittedStateChanged();

        ReplaceCollection(
            Groups,
            snapshot.Groups.Select(
                group => new ManagerGroupItemViewModel(
                    group.Id,
                    group.Name,
                    group.SortOrder)));

        var selectedGroup =
            Groups.FirstOrDefault(group => group.Id == preferredGroupId)
            ?? Groups.FirstOrDefault(group => group.Id == SelectedGroup?.Id)
            ?? Groups.FirstOrDefault();

        SetSelectedGroup(selectedGroup, preferredShortcutId);
    }

    private void SetSelectedGroup(
        ManagerGroupItemViewModel? group,
        Guid? preferredShortcutId)
    {
        using var _ = new Reloading(this);
        if (_selectedGroup is not null)
        {
            _selectedGroup.SetSelected(false);
        }

        SetProperty(
            ref _selectedGroup,
            group,
            nameof(SelectedGroup));
        group?.SetSelected(true);
        SetGroupInputFromSnapshot(group?.Name ?? string.Empty);

        var shortcuts = _session.Snapshot.Groups
            .FirstOrDefault(
                snapshotGroup => snapshotGroup.Id == group?.Id)?
            .Shortcuts
            .Select(shortcut => new ManagerShortcutItemViewModel(
                shortcut.Id,
                shortcut.DisplayName,
                shortcut.TargetPath,
                shortcut.SortOrder,
                _targetExists(shortcut.TargetPath)))
            ?? [];

        ReplaceCollection(Shortcuts, shortcuts);

        var selectedShortcut =
            Shortcuts.FirstOrDefault(
                shortcut => shortcut.Id == preferredShortcutId)
            ?? Shortcuts.FirstOrDefault(
                shortcut => shortcut.Id == SelectedShortcut?.Id)
            ?? Shortcuts.FirstOrDefault();

        SetSelectedShortcut(selectedShortcut);
        RaiseGroupCommandStateChanged();
        RaiseShortcutCommandStateChanged();
        RaiseManagerStateChanged();
    }

    private void SetSelectedShortcut(
        ManagerShortcutItemViewModel? shortcut)
    {
        using var _ = new Reloading(this);
        if (_selectedShortcut is not null)
        {
            _selectedShortcut.SetSelected(false);
        }

        SetProperty(
            ref _selectedShortcut,
            shortcut,
            nameof(SelectedShortcut));
        shortcut?.SetSelected(true);
        SetShortcutInputFromSnapshot(shortcut);
        RaiseShortcutCommandStateChanged();
        RaiseManagerStateChanged();
    }

    private void SetGroupInputFromSnapshot(string value)
    {
        if (!_isReloadingPresentation)
        {
            throw new InvalidOperationException(
                "Group presentation input can only be reloaded internally.");
        }

        if (!SetProperty(
                ref _groupNameInput,
                value,
                nameof(GroupNameInput)))
        {
            return;
        }

        OnPropertyChanged(nameof(CanApplyGroupName));
        OnPropertyChanged(nameof(CanAddGroup));
    }

    private void SetShortcutInputFromSnapshot(
        ManagerShortcutItemViewModel? shortcut)
    {
        if (!_isReloadingPresentation)
        {
            throw new InvalidOperationException(
                "Shortcut presentation input can only be reloaded internally.");
        }

        if (SetProperty(
                ref _shortcutDisplayNameInput,
                shortcut?.DisplayName ?? string.Empty,
                nameof(ShortcutDisplayNameInput)))
        {
            OnPropertyChanged(nameof(CanApplyShortcutName));
        }

        SetProperty(
            ref _selectedShortcutTargetPath,
            shortcut?.TargetPath ?? string.Empty,
            nameof(SelectedShortcutTargetPath));
    }

    private sealed class Reloading : IDisposable
    {
        private readonly ManagerViewModel _owner;
        private readonly bool _wasReloading;
        private bool _disposed;

        public Reloading(ManagerViewModel owner)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _wasReloading = owner._isReloadingPresentation;
            owner._isReloadingPresentation = true;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _owner._isReloadingPresentation = _wasReloading;
            _disposed = true;
        }
    }

    private ManagerCommandResult FailSelection(string message)
    {
        SetSelectionError(message);
        return ManagerCommandResult.Failed(message);
    }

    private ManagerCommandResult FailedSessionResult(string fallback)
        => ManagerCommandResult.Failed(
            string.IsNullOrWhiteSpace(ErrorMessage)
                ? fallback
                : ErrorMessage);

    private void SetSelectionError(string message)
    {
        SetSessionError(message);
    }

    private void SyncSessionError()
    {
        SetSessionError(_session.ErrorMessage);
    }

    private void RaiseInteractionStateChanged()
    {
        OnPropertyChanged(nameof(IsInteractionLocked));
        OnPropertyChanged(nameof(CanEditSettings));
        OnPropertyChanged(nameof(CanSelectItems));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanPreviewFan));
        OnPropertyChanged(nameof(StateViewModel));
        RaiseGroupCommandStateChanged();
        RaiseShortcutCommandStateChanged();
    }

    private void RaiseCommittedStateChanged()
    {
        OnPropertyChanged(nameof(HasPendingChanges));
        OnPropertyChanged(nameof(CancelButtonText));
        OnPropertyChanged(nameof(CanDiscardChanges));
        OnPropertyChanged(nameof(CanPreviewFan));
        OnPropertyChanged(nameof(StateViewModel));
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
        OnPropertyChanged(nameof(CanReselectShortcut));
        OnPropertyChanged(nameof(ShortcutsEmptyStateVisibility));
    }

    private void RaiseEntryShortcutStateChanged()
    {
        OnPropertyChanged(nameof(LastEntryShortcutSyncResults));
        OnPropertyChanged(nameof(HasEntryShortcutSyncErrors));
        RaiseManagerStateChanged();
    }

    private void RaiseManagerStateChanged()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(StateViewModel));
        OnPropertyChanged(nameof(StateMessage));
        OnPropertyChanged(nameof(IsStateBannerOpen));
        OnPropertyChanged(nameof(StateSeverity));
        OnPropertyChanged(nameof(SelectedGroupHostVisibility));
        OnPropertyChanged(nameof(CanEditSettings));
        OnPropertyChanged(nameof(CanSelectItems));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanPreviewFan));
        RaiseGroupCommandStateChanged();
        RaiseShortcutCommandStateChanged();
    }

    private bool RejectMutationWhileSaving()
    {
        if (!IsInteractionLocked
            && State is not ManagerState.RuntimeUnavailable
                and not ManagerState.ConfigCorrupt
                and not ManagerState.ConfigUnreadable
                and not ManagerState.UnsupportedSchema)
        {
            return false;
        }

        SetSessionError(
            IsInteractionLocked
                ? "Settings are saving; wait for the current save to finish."
                : "Manager editing is unavailable until the current state is resolved.");
        return true;
    }

    private ManagerCommandResult LockedResult()
        => ManagerCommandResult.Failed(
            IsInteractionLocked
                ? "Settings are saving; wait for the current save to finish."
                : "Manager editing is unavailable until the current state is resolved.");

    private ManagerState ResolveState()
    {
        if (_startupLoadState is not null)
        {
            var state = _startupLoadState.Kind switch
            {
                ConfigurationLoadKind.Corrupt => ManagerState.ConfigCorrupt,
                ConfigurationLoadKind.Unreadable => ManagerState.ConfigUnreadable,
                ConfigurationLoadKind.UnsupportedSchema =>
                    ManagerState.UnsupportedSchema,
                _ => (ManagerState?)null
            };
            if (state is not null)
            {
                return state.Value;
            }
        }

        if (_runtimeUnavailableMessage is not null)
        {
            return ManagerState.RuntimeUnavailable;
        }

        if (HasEntryShortcutSyncErrors)
        {
            return ManagerState.EntryRepairRequired;
        }

        if (SelectedGroup is null)
        {
            return ManagerState.Empty;
        }

        if (SelectedShortcut is not null
            && !SelectedShortcut.IsAvailable)
        {
            return ManagerState.MissingTarget;
        }

        return ManagerState.SelectedGroup;
    }

    private ManagerStateViewModel CreateStateViewModel()
    {
        var state = State;
        return new ManagerStateViewModel(
            state,
            state switch
            {
                ManagerState.Empty => new(
                    "No groups yet",
                    "Add a group to organize app shortcuts for the taskbar.",
                    "ManagerEmptyState",
                    [
                        new(
                            ManagerStateAction.AddGroup,
                            "Add group",
                            "ManagerEmptyAddGroupButton")
                    ]),
                ManagerState.SelectedGroup => new(
                    SelectedGroup?.Name ?? "Selected group",
                    "Review the group targets, preview the fan, and save changes.",
                    "ManagerSelectedGroupState",
                    [
                        new(
                            ManagerStateAction.PreviewFan,
                            "Preview fan",
                            "ManagerPreviewFanButton",
                            CanPreviewFan)
                    ]),
                ManagerState.MissingTarget => new(
                    "Target unavailable",
                    "The selected app target is missing. Reselect the file or remove the app.",
                    "ManagerMissingTargetState",
                    [
                        new(
                            ManagerStateAction.ReselectTarget,
                            "Reselect target",
                            "ManagerReselectTargetButton"),
                        new(
                            ManagerStateAction.RemoveTarget,
                            "Remove app",
                            "ManagerRemoveMissingTargetButton")
                    ]),
                ManagerState.EntryRepairRequired => new(
                    "Start entry repair required",
                    ErrorMessage
                        ?? "One or more Start entries could not be synchronized. Repair the entry or inspect the folder.",
                    "ManagerEntryRepairRequiredState",
                    [
                        new(
                            ManagerStateAction.RepairEntry,
                            "Repair entry",
                            "ManagerRepairEntryButton"),
                        new(
                            ManagerStateAction.OpenEntryFolder,
                            "Open Start entry folder",
                            "ManagerOpenEntryFolderButton")
                    ]),
                ManagerState.RuntimeUnavailable => new(
                    "Manager runtime unavailable",
                    _runtimeUnavailableMessage
                        ?? "A required Windows runtime service is unavailable.",
                    "ManagerRuntimeUnavailableState",
                    [
                        new(
                            ManagerStateAction.Exit,
                            "Exit",
                            "ManagerRuntimeExitButton")
                    ]),
                ManagerState.ConfigCorrupt => new(
                    "Settings are corrupt",
                    "The settings file could not be validated. Recover it before continuing or exit safely.",
                    "ManagerConfigCorruptState",
                    [
                        new(
                            ManagerStateAction.Exit,
                            "Exit",
                            "ManagerCorruptExitButton")
                    ]),
                ManagerState.ConfigUnreadable => new(
                    "Settings are unreadable",
                    "The settings file is unavailable. Make it readable, then restart the Manager.",
                    "ManagerConfigUnreadableState",
                    [
                        new(
                            ManagerStateAction.Exit,
                            "Exit",
                            "ManagerUnreadableExitButton")
                    ]),
                ManagerState.UnsupportedSchema => new(
                    "Settings schema is unsupported",
                    "This app cannot open the current settings schema. Exit without replacing the file.",
                    "ManagerUnsupportedSchemaState",
                    [
                        new(
                            ManagerStateAction.Exit,
                            "Exit",
                            "ManagerUnsupportedExitButton")
                    ]),
                _ => throw new InvalidOperationException(
                    $"The Manager state '{state}' is not supported.")
            });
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
        => Math.Max(
            _sessionErrorVersion,
            _entryShortcutRepairVersion);

    private void RaiseErrorStateChanged(
        string? previous,
        long previousVersion)
    {
        if (previous == ErrorMessage
            && previousVersion == GetLatestErrorVersion())
        {
            return;
        }

        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasErrorMessage));
        RaiseManagerStateChanged();
    }

    private static void ReplaceCollection<T>(
        ObservableCollection<T> collection,
        IEnumerable<T> items)
    {
        collection.Clear();
        foreach (var item in items)
        {
            collection.Add(item);
        }
    }
}

public sealed class ManagerGroupItemViewModel : ObservableObject
{
    private bool _isSelected;

    public ManagerGroupItemViewModel(Guid id, string name, int sortOrder)
    {
        Id = id;
        Name = name;
        SortOrder = sortOrder;
    }

    public Guid Id { get; }

    public string Name { get; }

    public int SortOrder { get; }

    public bool IsSelected => _isSelected;

    public Visibility SelectionVisibility =>
        _isSelected ? Visibility.Visible : Visibility.Collapsed;

    public string AccessibleName => $"{Name} group";

    internal void SetSelected(bool value)
    {
        if (!SetProperty(ref _isSelected, value, nameof(IsSelected)))
        {
            return;
        }

        OnPropertyChanged(nameof(SelectionVisibility));
    }
}

public sealed class ManagerShortcutItemViewModel : ObservableObject
{
    private bool _isAvailable;
    private bool _isSelected;

    public ManagerShortcutItemViewModel(
        Guid id,
        string displayName,
        string targetPath,
        int sortOrder,
        bool isAvailable)
    {
        Id = id;
        DisplayName = displayName;
        TargetPath = targetPath;
        SortOrder = sortOrder;
        _isAvailable = isAvailable;
    }

    public Guid Id { get; }

    public string DisplayName { get; }

    public string TargetPath { get; }

    public int SortOrder { get; }

    public bool IsAvailable
    {
        get => _isAvailable;
        private set
        {
            if (!SetProperty(ref _isAvailable, value))
            {
                return;
            }

            OnPropertyChanged(nameof(AccessibleName));
            OnPropertyChanged(nameof(AvailabilityText));
            OnPropertyChanged(nameof(AvailabilityVisibility));
        }
    }

    public bool IsSelected => _isSelected;

    public string AccessibleName => IsAvailable
        ? $"{DisplayName} app"
        : $"{DisplayName} app, target unavailable";

    public string TargetPathHelpText => $"Target path: {TargetPath}";

    public string AvailabilityText =>
        IsAvailable ? string.Empty : "Target unavailable";

    public Visibility SelectionVisibility =>
        _isSelected ? Visibility.Visible : Visibility.Collapsed;

    public Visibility AvailabilityVisibility =>
        IsAvailable ? Visibility.Collapsed : Visibility.Visible;

    internal void SetSelected(bool value)
    {
        if (!SetProperty(ref _isSelected, value, nameof(IsSelected)))
        {
            return;
        }

        OnPropertyChanged(nameof(SelectionVisibility));
    }

    internal void SetAvailable(bool value)
    {
        IsAvailable = value;
    }
}
