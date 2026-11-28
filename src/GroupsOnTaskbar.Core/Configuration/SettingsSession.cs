using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Configuration;

public sealed class SettingsSession
{
    private readonly IGroupStore _groupStore;
    private readonly Func<string, bool> _fileExists;
    private readonly LauncherConfiguration _originalSnapshot;
    private LauncherConfiguration _committedSnapshot;
    private ConfigurationEditor _editor;

    public SettingsSession(
        LauncherConfiguration configuration,
        IGroupStore groupStore,
        Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _groupStore = groupStore ?? throw new ArgumentNullException(nameof(groupStore));
        _fileExists = fileExists ?? File.Exists;
        _editor = new ConfigurationEditor(configuration, _fileExists);
        _originalSnapshot = CloneConfiguration(_editor.Snapshot);
        _committedSnapshot = CloneConfiguration(_originalSnapshot);
    }

    public string? ErrorMessage { get; private set; }

    public LauncherConfiguration Snapshot => _editor.Snapshot;

    public LauncherConfiguration OriginalSnapshot =>
        CloneConfiguration(_originalSnapshot);

    public LauncherConfiguration CommittedSnapshot =>
        CloneConfiguration(_committedSnapshot);

    public LauncherConfiguration CommittedConfiguration =>
        CommittedSnapshot;

    public bool HasPendingChanges =>
        !Snapshot.Equals(_committedSnapshot);

    public Guid? AddGroup(string name)
        => ExecuteGuidMutation(() => _editor.AddGroup(name));

    public bool RenameGroup(Guid groupId, string name)
        => ExecuteBooleanMutation(() =>
        {
            _editor.RenameGroup(groupId, name);
            return true;
        });

    public bool DeleteGroup(Guid groupId)
        => ExecuteBooleanMutation(() =>
        {
            _editor.DeleteGroup(groupId);
            return true;
        });

    public bool MoveGroup(Guid groupId, int offset)
        => ExecuteBooleanMutation(() =>
        {
            _editor.MoveGroup(groupId, offset);
            return true;
        });

    public Guid? AddShortcut(Guid groupId, string displayName, string targetPath)
        => ExecuteGuidMutation(() => _editor.AddShortcut(groupId, displayName, targetPath));

    public bool UpdateShortcut(Guid groupId, Guid shortcutId, string displayName, string targetPath)
        => ExecuteBooleanMutation(() =>
        {
            _editor.UpdateShortcut(groupId, shortcutId, displayName, targetPath);
            return true;
        });

    public bool DeleteShortcut(Guid groupId, Guid shortcutId)
        => ExecuteBooleanMutation(() =>
        {
            _editor.DeleteShortcut(groupId, shortcutId);
            return true;
        });

    public bool MoveShortcut(Guid groupId, Guid shortcutId, int offset)
        => ExecuteBooleanMutation(() =>
        {
            _editor.MoveShortcut(groupId, shortcutId, offset);
            return true;
        });

    public void Cancel()
    {
        _editor = new ConfigurationEditor(_committedSnapshot, _fileExists);
        ClearError();
    }

    public void Rebase(LauncherConfiguration committedConfiguration)
    {
        ArgumentNullException.ThrowIfNull(committedConfiguration);
        _editor = new ConfigurationEditor(
            committedConfiguration,
            _fileExists);
        _committedSnapshot = CloneConfiguration(_editor.Snapshot);
        ClearError();
    }

    public Task<LauncherConfiguration> SaveAsync(
        CancellationToken cancellationToken = default)
        => SaveAsync(_committedSnapshot, cancellationToken);

    public Task<LauncherConfiguration> SaveAsync(
        LauncherConfiguration expectedConfiguration,
        CancellationToken cancellationToken = default)
        => SaveAsync(
            expectedConfiguration,
            _editor.Snapshot,
            cancellationToken);

    public async Task<LauncherConfiguration> SaveAsync(
        LauncherConfiguration expectedConfiguration,
        LauncherConfiguration currentSnapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedConfiguration);
        ArgumentNullException.ThrowIfNull(currentSnapshot);
        ClearError();

        try
        {
            return await _groupStore
                .SaveAndGetIfUnchangedAsync(
                    expectedConfiguration,
                    currentSnapshot,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            ErrorMessage = exception.Message;
            throw;
        }
    }

    private Guid? ExecuteGuidMutation(Func<Guid> mutation)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        try
        {
            var result = mutation();
            ClearError();
            return result;
        }
        catch (ArgumentException exception)
        {
            ErrorMessage = ToUserFacingMessage(exception);
            return null;
        }
        catch (KeyNotFoundException exception)
        {
            ErrorMessage = exception.Message;
            return null;
        }
    }

    private bool ExecuteBooleanMutation(Func<bool> mutation)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        try
        {
            var result = mutation();
            ClearError();
            return result;
        }
        catch (ArgumentException exception)
        {
            ErrorMessage = ToUserFacingMessage(exception);
            return false;
        }
        catch (KeyNotFoundException exception)
        {
            ErrorMessage = exception.Message;
            return false;
        }
    }

    private void ClearError()
    {
        ErrorMessage = null;
    }

    private static LauncherConfiguration CloneConfiguration(
        LauncherConfiguration configuration)
    {
        return configuration with
        {
            Groups = configuration.Groups
                .Select(group => group with
                {
                    Shortcuts = group.Shortcuts
                        .Select(shortcut => shortcut with
                        {
                            PlatformBindings =
                                shortcut.PlatformBindings with { }
                        })
                        .ToArray()
                })
                .ToArray(),
            FeatureContractVersions =
                [.. configuration.FeatureContractVersions]
        };
    }

    private static string ToUserFacingMessage(ArgumentException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (string.IsNullOrWhiteSpace(exception.ParamName))
        {
            return exception.Message;
        }

        var suffix = $" (Parameter '{exception.ParamName}')";
        return exception.Message.EndsWith(suffix, StringComparison.Ordinal)
            ? exception.Message[..^suffix.Length]
            : exception.Message;
    }
}
