using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Text;
using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.Core.Activation;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.App.Services;

public sealed class EntryShortcutService : IEntryShortcutSyncService
{
    internal const string TemporaryLinkExtension = "tmp.lnk";
    internal const string RollbackLinkExtension = "rollback.lnk";

    private const int StringBufferCapacity = 32768;
    private const uint SlgpRawPath = 0x4;
    private const uint StorageModeRead = 0;
    private const int PropertyNotFound = unchecked((int)0x80070490);

    private readonly string? _executablePath;
    private readonly string? _iconPath;
    private readonly string? _startFolderPath;
    private readonly EntryShortcutServiceTestHooks? _testHooks;

    public EntryShortcutService(
        string? executablePath = null,
        string? iconPath = null,
        string? startFolderPath = null)
        : this(
            executablePath,
            iconPath,
            startFolderPath,
            testHooks: null)
    {
    }

    internal EntryShortcutService(
        string? executablePath,
        string? iconPath,
        string? startFolderPath,
        EntryShortcutServiceTestHooks? testHooks)
    {
        _executablePath = NormalizeOptionalPath(
            executablePath
            ?? TryGetDefaultRuntimeExecutablePath());
        _iconPath = NormalizeOptionalPath(
            iconPath
            ?? Path.Combine(
                AppContext.BaseDirectory,
                "Assets",
                "AppIcon.ico"));
        _startFolderPath = NormalizeOptionalPath(
            startFolderPath
            ?? TryGetDefaultStartFolderPath());
        _testHooks = testHooks;
    }

    public string ExecutablePath => _executablePath ?? string.Empty;

    public string IconPath => _iconPath ?? string.Empty;

    public string StartFolderPath => _startFolderPath ?? string.Empty;

    public EntryShortcutSyncResult CreateOrUpdate(AppGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (_startFolderPath is null)
        {
            return EntryShortcutSyncResult.Failed(
                group.EntryFileName,
                new InvalidOperationException(
                    "The roaming application data folder is unavailable."));
        }

        return CreateOrUpdate(
            EntryShortcutPaths.GetShortcutPath(
                _startFolderPath,
                group.EntryFileName),
            _executablePath ?? string.Empty,
            group,
            _iconPath ?? string.Empty);
    }

    public EntryShortcutSyncResult CreateOrUpdate(
        string outputPath,
        string executablePath,
        AppGroup group,
        string? iconPath = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        var expected = new EntryShortcutDefinition(
            group.Name,
            $"--group {group.Id:D}",
            GroupAumid.For(group.Id));
        return CreateOrUpdateCore(
            outputPath,
            executablePath,
            expected,
            iconPath ?? _iconPath ?? string.Empty);
    }

    public EntryShortcutSyncResult CreateOrUpdateManager()
    {
        if (_startFolderPath is null)
        {
            return EntryShortcutSyncResult.Failed(
                EntryShortcutPaths.ManagerFileName,
                new InvalidOperationException(
                    "The roaming application data folder is unavailable."));
        }

        return CreateOrUpdateManager(
            EntryShortcutPaths.GetShortcutPath(
                _startFolderPath,
                EntryShortcutPaths.ManagerFileName),
            _executablePath ?? string.Empty,
            _iconPath ?? string.Empty);
    }

    public EntryShortcutSyncResult CreateOrUpdateManager(
        string outputPath,
        string executablePath,
        string? iconPath = null)
    {
        return CreateOrUpdateCore(
            outputPath,
            executablePath,
            new EntryShortcutDefinition(
                "Taskbar Groups Manager",
                "--manager",
                GroupAumid.Manager),
            iconPath ?? _iconPath ?? string.Empty);
    }

    public EntryShortcutSyncResult Delete(string entryFileName)
    {
        if (!EntryShortcutPaths.IsValidFileName(entryFileName))
        {
            throw new ArgumentException(
                "The entry filename must be a valid Windows .lnk filename component.",
                nameof(entryFileName));
        }

        if (_startFolderPath is null)
        {
            return EntryShortcutSyncResult.Failed(
                entryFileName,
                new InvalidOperationException(
                    "The roaming application data folder is unavailable."));
        }

        var outputPath = EntryShortcutPaths.GetShortcutPath(
            _startFolderPath,
            entryFileName);

        try
        {
            if (!File.Exists(outputPath))
            {
                return EntryShortcutSyncResult.Unchanged(outputPath);
            }

            File.Delete(outputPath);
            return EntryShortcutSyncResult.Updated(outputPath);
        }
        catch (UnauthorizedAccessException exception)
        {
            return EntryShortcutSyncResult.Failed(outputPath, exception);
        }
        catch (IOException exception)
        {
            return EntryShortcutSyncResult.Failed(outputPath, exception);
        }
    }

    public EntryShortcutSyncResult[] SyncConfiguration(
        LauncherConfiguration previous,
        LauncherConfiguration current,
        Func<AppGroup, string>? iconProvider = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);

        var results = new List<EntryShortcutSyncResult>
        {
            CreateOrUpdateManager()
        };

        foreach (var group in current.Groups.OrderBy(group => group.SortOrder))
        {
            var iconPath = iconProvider?.Invoke(group) ?? _iconPath;
            if (_startFolderPath is null)
            {
                results.Add(
                    EntryShortcutSyncResult.Failed(
                        group.EntryFileName,
                        new InvalidOperationException(
                            "The roaming application data folder is unavailable.")));
                continue;
            }

            results.Add(
                CreateOrUpdate(
                    EntryShortcutPaths.GetShortcutPath(
                        _startFolderPath,
                        group.EntryFileName),
                    _executablePath ?? string.Empty,
                    group,
                    iconPath ?? string.Empty));
        }

        var currentFileNames = current.Groups
            .Select(group => group.EntryFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in previous.Groups.OrderBy(group => group.SortOrder))
        {
            if (!currentFileNames.Contains(group.EntryFileName))
            {
                results.Add(Delete(group.EntryFileName));
            }
        }

        return [.. results];
    }

    public EntryShortcutInspection Inspect(string shortcutPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shortcutPath);
        var normalizedPath = Path.GetFullPath(shortcutPath);
        if (!File.Exists(normalizedPath))
        {
            return EntryShortcutInspection.Missing(normalizedPath);
        }

        object? shellLinkObject = null;
        try
        {
            shellLinkObject = NativeMethods.CreateShellLink();
            var shellLink = (NativeMethods.IShellLinkW)shellLinkObject;
            var persistFile = (NativeMethods.IPersistFile)shellLinkObject;
            var propertyStore = (NativeMethods.IPropertyStore)shellLinkObject;
            NativeMethods.ThrowIfFailed(
                persistFile.Load(normalizedPath, StorageModeRead),
                "Loading the Shell Link");

            return new EntryShortcutInspection(
                Exists: true,
                Path: normalizedPath,
                TargetPath: GetShellLinkText(
                    shellLink,
                    (link, buffer) => link.GetPath(
                        buffer,
                        buffer.Capacity,
                        IntPtr.Zero,
                        SlgpRawPath)),
                Arguments: GetShellLinkText(
                    shellLink,
                    (link, buffer) => link.GetArguments(
                        buffer,
                        buffer.Capacity)),
                WorkingDirectory: GetShellLinkText(
                    shellLink,
                    (link, buffer) => link.GetWorkingDirectory(
                        buffer,
                        buffer.Capacity)),
                IconPath: GetIconPath(
                    shellLink,
                    out var iconIndex),
                IconIndex: iconIndex,
                Description: GetShellLinkText(
                    shellLink,
                    (link, buffer) => link.GetDescription(
                        buffer,
                        buffer.Capacity)),
                AppUserModelId: GetAppUserModelId(propertyStore));
        }
        finally
        {
            NativeMethods.ReleaseComObject(shellLinkObject);
        }
    }

    private EntryShortcutSyncResult CreateOrUpdateCore(
        string outputPath,
        string executablePath,
        EntryShortcutDefinition definition,
        string iconPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var normalizedOutputPath = Path.GetFullPath(outputPath);
        var normalizedExecutablePath = NormalizeOptionalPath(executablePath);
        var normalizedIconPath = NormalizeOptionalPath(iconPath);
        string? temporaryPath = null;
        string? rollbackPath = null;

        if (normalizedExecutablePath is null
            || !IsExecutable(normalizedExecutablePath))
        {
            return EntryShortcutSyncResult.RepairRequired(
                normalizedOutputPath,
                "The configured application executable is unavailable.",
                new FileNotFoundException(
                    "The application executable was not found.",
                    normalizedExecutablePath ?? executablePath));
        }

        if (normalizedIconPath is null
            || !IsIcon(normalizedIconPath))
        {
            return EntryShortcutSyncResult.RepairRequired(
                normalizedOutputPath,
                "The configured Start shortcut icon is unavailable.",
                new FileNotFoundException(
                    "The Start shortcut icon was not found.",
                    normalizedIconPath ?? iconPath));
        }

        var expected = new EntryShortcutInspection(
            Exists: true,
            Path: normalizedOutputPath,
            TargetPath: normalizedExecutablePath,
            Arguments: definition.Arguments,
            WorkingDirectory: GetWorkingDirectory(normalizedExecutablePath),
            IconPath: normalizedIconPath,
            IconIndex: 0,
            Description: definition.Description,
            AppUserModelId: definition.AppUserModelId);
        var outputDirectory = Path.GetDirectoryName(normalizedOutputPath)
            ?? throw new ArgumentException(
                "The shortcut output must have a parent directory.",
                nameof(outputPath));

        try
        {
            Directory.CreateDirectory(outputDirectory);
            var existed = File.Exists(normalizedOutputPath);
            if (existed
                && Inspect(normalizedOutputPath).Matches(expected))
            {
                return EntryShortcutSyncResult.Unchanged(
                    normalizedOutputPath);
            }

            temporaryPath = Path.Combine(
                outputDirectory,
                $".entry-shortcut-{Guid.NewGuid():N}.{TemporaryLinkExtension}");
            WriteShortcut(
                temporaryPath,
                normalizedExecutablePath,
                definition,
                normalizedIconPath);
            var temporaryInspection = Inspect(temporaryPath);
            if (!temporaryInspection.Matches(expected with
                {
                    Path = temporaryPath
                }))
            {
                return EntryShortcutSyncResult.RepairRequired(
                    normalizedOutputPath,
                    "Windows created a Start shortcut that did not match the entry contract.");
            }

            if (existed)
            {
                rollbackPath = Path.Combine(
                    outputDirectory,
                    $".entry-shortcut-{Guid.NewGuid():N}.{RollbackLinkExtension}");
                File.Copy(normalizedOutputPath, rollbackPath);
            }

            File.Move(
                temporaryPath,
                normalizedOutputPath,
                overwrite: true);
            temporaryPath = null;

            try
            {
                _testHooks?.BeforeFinalVerification?.Invoke(
                    normalizedOutputPath);
                if (!Inspect(normalizedOutputPath).Matches(expected))
                {
                    var verificationFailure = new InvalidOperationException(
                        "The installed Start shortcut did not match the entry contract.");
                    var rollbackFailure = RollbackPublishedFile(
                        normalizedOutputPath,
                        existed,
                        rollbackPath);
                    if (rollbackFailure is not null)
                    {
                        return CreateRollbackFailureResult(
                            normalizedOutputPath,
                            verificationFailure,
                            rollbackFailure);
                    }

                    return EntryShortcutSyncResult.RepairRequired(
                        normalizedOutputPath,
                        "The installed Start shortcut did not match the entry contract.",
                        verificationFailure);
                }
            }
            catch (Exception exception)
            {
                var rollbackFailure = RollbackPublishedFile(
                    normalizedOutputPath,
                    existed,
                    rollbackPath);
                if (rollbackFailure is not null)
                {
                    return CreateRollbackFailureResult(
                        normalizedOutputPath,
                        exception,
                        rollbackFailure);
                }

                if (!IsKnownShortcutException(exception))
                {
                    ExceptionDispatchInfo.Capture(exception).Throw();
                    throw;
                }

                return EntryShortcutSyncResult.Failed(
                    normalizedOutputPath,
                    exception);
            }

            TryDeleteTemporaryFile(rollbackPath);
            return existed
                ? EntryShortcutSyncResult.Updated(normalizedOutputPath)
                : EntryShortcutSyncResult.Created(normalizedOutputPath);
        }
        catch (UnauthorizedAccessException exception)
        {
            return EntryShortcutSyncResult.Failed(
                normalizedOutputPath,
                exception);
        }
        catch (FileNotFoundException exception)
        {
            return EntryShortcutSyncResult.RepairRequired(
                normalizedOutputPath,
                "A required Start shortcut input became unavailable.",
                exception);
        }
        catch (IOException exception)
        {
            return EntryShortcutSyncResult.Failed(
                normalizedOutputPath,
                exception);
        }
        catch (COMException exception)
        {
            return EntryShortcutSyncResult.Failed(
                normalizedOutputPath,
                exception);
        }
        finally
        {
            TryDeleteTemporaryFile(temporaryPath);
        }
    }

    private Exception? RollbackPublishedFile(
        string outputPath,
        bool hadPreviousOutput,
        string? rollbackPath)
    {
        try
        {
            if (!hadPreviousOutput)
            {
                File.Delete(outputPath);
                return null;
            }

            if (rollbackPath is null)
            {
                throw new IOException(
                    "The previous shortcut rollback copy is unavailable.");
            }

            _testHooks?.BeforeRollbackMove?.Invoke(
                rollbackPath,
                outputPath);
            File.Move(rollbackPath, outputPath, overwrite: true);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static EntryShortcutSyncResult CreateRollbackFailureResult(
        string outputPath,
        Exception verificationFailure,
        Exception rollbackFailure)
    {
        return EntryShortcutSyncResult.Failed(
            outputPath,
            new AggregateException(
                "Start shortcut verification and rollback failed.",
                verificationFailure,
                rollbackFailure),
            "Start shortcut verification failed and rollback recovery failed; "
            + "the rollback copy was preserved when available.");
    }

    private static bool IsKnownShortcutException(Exception exception)
        => exception is UnauthorizedAccessException
            or FileNotFoundException
            or IOException
            or COMException;

    private static void WriteShortcut(
        string outputPath,
        string executablePath,
        EntryShortcutDefinition definition,
        string iconPath)
    {
        object? shellLinkObject = null;
        try
        {
            shellLinkObject = NativeMethods.CreateShellLink();
            var shellLink = (NativeMethods.IShellLinkW)shellLinkObject;
            var persistFile = (NativeMethods.IPersistFile)shellLinkObject;
            var propertyStore = (NativeMethods.IPropertyStore)shellLinkObject;

            NativeMethods.ThrowIfFailed(
                shellLink.SetPath(executablePath),
                "Setting the Shell Link path");
            NativeMethods.ThrowIfFailed(
                shellLink.SetArguments(definition.Arguments),
                "Setting the Shell Link arguments");
            NativeMethods.ThrowIfFailed(
                shellLink.SetWorkingDirectory(
                    GetWorkingDirectory(executablePath)),
                "Setting the Shell Link working directory");
            NativeMethods.ThrowIfFailed(
                shellLink.SetIconLocation(iconPath, 0),
                "Setting the Shell Link icon");
            NativeMethods.ThrowIfFailed(
                shellLink.SetDescription(definition.Description),
                "Setting the Shell Link description");
            SetAppUserModelId(
                propertyStore,
                definition.AppUserModelId);
            NativeMethods.ThrowIfFailed(
                propertyStore.Commit(),
                "Committing the Shell Link properties");

            if (!File.Exists(executablePath)
                || !File.Exists(iconPath))
            {
                throw new FileNotFoundException(
                    "A Shell Link input became unavailable before save.");
            }

            NativeMethods.ThrowIfFailed(
                persistFile.Save(outputPath, remember: false),
                "Saving the Shell Link");
        }
        finally
        {
            NativeMethods.ReleaseComObject(shellLinkObject);
        }
    }

    private static void SetAppUserModelId(
        NativeMethods.IPropertyStore propertyStore,
        string appUserModelId)
    {
        var propertyKey = NativeMethods.PKEY_AppUserModel_ID;
        var propertyValue =
            NativeMethods.CreateStringPropVariant(appUserModelId);
        try
        {
            NativeMethods.ThrowIfFailed(
                propertyStore.SetValue(
                    ref propertyKey,
                    ref propertyValue),
                "Setting the Shell Link AppUserModelID");
        }
        finally
        {
            NativeMethods.ClearPropVariant(ref propertyValue);
        }
    }

    private static string? GetAppUserModelId(
        NativeMethods.IPropertyStore propertyStore)
    {
        var propertyKey = NativeMethods.PKEY_AppUserModel_ID;
        var propertyValue = new NativeMethods.PROPVARIANT();
        var result = propertyStore.GetValue(
            ref propertyKey,
            out propertyValue);
        try
        {
            if (result == PropertyNotFound)
            {
                return null;
            }

            NativeMethods.ThrowIfFailed(
                result,
                "Reading the Shell Link AppUserModelID");
            return NativeMethods.GetString(propertyValue);
        }
        finally
        {
            NativeMethods.ClearPropVariant(ref propertyValue);
        }
    }

    private static string GetShellLinkText(
        NativeMethods.IShellLinkW shellLink,
        Func<NativeMethods.IShellLinkW, StringBuilder, int> getter)
    {
        var buffer = new StringBuilder(StringBufferCapacity);
        NativeMethods.ThrowIfFailed(
            getter(shellLink, buffer),
            "Reading a Shell Link field");
        return buffer.ToString();
    }

    private static string GetIconPath(
        NativeMethods.IShellLinkW shellLink,
        out int iconIndex)
    {
        var buffer = new StringBuilder(StringBufferCapacity);
        NativeMethods.ThrowIfFailed(
            shellLink.GetIconLocation(
                buffer,
                buffer.Capacity,
                out iconIndex),
            "Reading the Shell Link icon");
        return buffer.ToString();
    }

    private static bool IsExecutable(string path)
    {
        return File.Exists(path)
            && Path.IsPathFullyQualified(path)
            && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsIcon(string path)
    {
        return File.Exists(path)
            && Path.IsPathFullyQualified(path)
            && path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetWorkingDirectory(string executablePath)
        => Path.GetDirectoryName(executablePath)
            ?? throw new ArgumentException(
                "The executable must have a parent directory.",
                nameof(executablePath));

    private static void TryDeleteTemporaryFile(string? temporaryPath)
    {
        if (temporaryPath is null)
        {
            return;
        }

        try
        {
            File.Delete(temporaryPath);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string? NormalizeOptionalPath(string? path)
        => string.IsNullOrWhiteSpace(path)
            ? null
            : Path.GetFullPath(path);

    private static string? TryGetDefaultRuntimeExecutablePath()
    {
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(root)
            ? null
            : EntryShortcutPaths.GetDefaultRuntimeExecutablePath(root);
    }

    private static string? TryGetDefaultStartFolderPath()
    {
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrWhiteSpace(root)
            ? null
            : EntryShortcutPaths.GetDefaultStartFolderPath(root);
    }

    private readonly record struct EntryShortcutDefinition(
        string Description,
        string Arguments,
        string AppUserModelId);
}

internal sealed class EntryShortcutServiceTestHooks
{
    public Action<string>? BeforeFinalVerification { get; init; }

    public Action<string, string>? BeforeRollbackMove { get; init; }
}

public readonly record struct EntryShortcutInspection(
    bool Exists,
    string Path,
    string? TargetPath,
    string? Arguments,
    string? WorkingDirectory,
    string? IconPath,
    int IconIndex,
    string? Description,
    string? AppUserModelId)
{
    public static EntryShortcutInspection Missing(string path)
        => new(
            Exists: false,
            Path: path,
            TargetPath: null,
            Arguments: null,
            WorkingDirectory: null,
            IconPath: null,
            IconIndex: 0,
            Description: null,
            AppUserModelId: null);

    internal bool Matches(EntryShortcutInspection expected)
    {
        return Exists
            && expected.Exists
            && string.Equals(
                Path,
                expected.Path,
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                TargetPath,
                expected.TargetPath,
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                Arguments,
                expected.Arguments,
                StringComparison.Ordinal)
            && string.Equals(
                WorkingDirectory,
                expected.WorkingDirectory,
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                IconPath,
                expected.IconPath,
                StringComparison.OrdinalIgnoreCase)
            && IconIndex == expected.IconIndex
            && string.Equals(
                Description,
                expected.Description,
                StringComparison.Ordinal)
            && string.Equals(
                AppUserModelId,
                expected.AppUserModelId,
                StringComparison.Ordinal);
    }
}
