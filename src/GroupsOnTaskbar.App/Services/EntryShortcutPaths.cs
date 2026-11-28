namespace GroupsOnTaskbar.App.Services;

public static class EntryShortcutPaths
{
    public const int MaximumFileNameLength = 255;
    public const string ManagerFileName = "Taskbar Groups Manager.lnk";

    private const string FallbackGroupName = "Taskbar Group";
    private const string LinkExtension = ".lnk";
    private static readonly char[] InvalidFileNameCharacters =
        ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    private static readonly HashSet<string> ReservedWindowsDeviceNames =
        new(
            [
                "CON", "PRN", "AUX", "NUL",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
                "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³"
            ],
            StringComparer.OrdinalIgnoreCase);

    public static string CreateFileName(Guid id, string displayName)
    {
        return CreateFileName(id, displayName, []);
    }

    public static string CreateFileName(
        Guid id,
        string displayName,
        IEnumerable<string> occupiedFileNames)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("The group ID must not be empty.", nameof(id));
        }

        ArgumentNullException.ThrowIfNull(occupiedFileNames);

        var sanitizedName = SanitizeName(displayName);
        var shortFileName = BuildFileName(
            sanitizedName,
            id.ToString("N")[..8]);
        if (!occupiedFileNames.Contains(
                shortFileName,
                StringComparer.OrdinalIgnoreCase))
        {
            return shortFileName;
        }

        var fullFileName = BuildFileName(
            sanitizedName,
            id.ToString("N"));
        if (occupiedFileNames.Contains(
                fullFileName,
                StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "A unique entry filename could not be created for the group.");
        }

        return fullFileName;
    }

    public static string ResolveStoredFileName(
        string existingFileName,
        string newDisplayName)
    {
        _ = newDisplayName;
        ArgumentException.ThrowIfNullOrWhiteSpace(existingFileName);
        return existingFileName;
    }

    public static string GetDefaultRuntimeExecutablePath(
        string? localApplicationDataRoot = null)
    {
        var root = localApplicationDataRoot
            ?? Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new InvalidOperationException(
                "The local application data folder is unavailable.");
        }

        return Path.Combine(
            root,
            "Programs",
            "Taskbar Groups",
            "GroupsOnTaskbar.App.exe");
    }

    public static string GetDefaultStartFolderPath(
        string? roamingApplicationDataRoot = null)
    {
        var root = roamingApplicationDataRoot
            ?? Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new InvalidOperationException(
                "The roaming application data folder is unavailable.");
        }

        return Path.Combine(
            root,
            "Microsoft",
            "Windows",
            "Start Menu",
            "Programs",
            "Taskbar Groups");
    }

    public static string GetShortcutPath(
        string startFolderPath,
        string entryFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startFolderPath);
        if (!IsValidFileName(entryFileName))
        {
            throw new ArgumentException(
                "The entry filename must be a valid Windows .lnk filename component.",
                nameof(entryFileName));
        }

        var root = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(startFolderPath));
        var outputPath = Path.GetFullPath(
            Path.Combine(root, entryFileName));
        var relativePath = Path.GetRelativePath(root, outputPath);
        if (Path.IsPathRooted(relativePath)
            || relativePath == ".."
            || relativePath.StartsWith(
                $"..{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The entry filename resolves outside the Start folder.",
                nameof(entryFileName));
        }

        return outputPath;
    }

    public static bool IsValidFileName(string? entryFileName)
    {
        if (string.IsNullOrWhiteSpace(entryFileName)
            || entryFileName is "." or ".."
            || !entryFileName.EndsWith(
                LinkExtension,
                StringComparison.OrdinalIgnoreCase)
            || entryFileName.Length > MaximumFileNameLength
            || entryFileName[^1] is '.' or ' '
            || entryFileName.Any(char.IsControl)
            || entryFileName.IndexOfAny(InvalidFileNameCharacters) >= 0
            || HasReservedWindowsDeviceStem(entryFileName))
        {
            return false;
        }

        return true;
    }

    private static string SanitizeName(string? displayName)
    {
        var sanitized = new string(
            (displayName ?? string.Empty)
                .Trim()
                .Select(character =>
                    char.IsControl(character)
                    || InvalidFileNameCharacters.Contains(character)
                        ? '_'
                        : character)
                .ToArray())
            .TrimEnd(' ', '.');

        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return FallbackGroupName;
        }

        return HasReservedWindowsDeviceStem(sanitized)
            ? $"{FallbackGroupName}-{sanitized}"
            : sanitized;
    }

    private static string BuildFileName(string name, string id)
    {
        var suffix = $"-{id}{LinkExtension}";
        var maximumNameLength = MaximumFileNameLength - suffix.Length;
        var length = Math.Min(name.Length, maximumNameLength);
        if (length > 0
            && char.IsHighSurrogate(name[length - 1])
            && length < name.Length
            && char.IsLowSurrogate(name[length]))
        {
            length--;
        }

        var truncatedName = name[..length].TrimEnd(' ', '.');
        if (string.IsNullOrWhiteSpace(truncatedName))
        {
            truncatedName = FallbackGroupName;
        }

        return $"{truncatedName}{suffix}";
    }

    private static bool HasReservedWindowsDeviceStem(string fileName)
    {
        var stem = fileName.EndsWith(
            LinkExtension,
            StringComparison.OrdinalIgnoreCase)
            ? fileName[..^LinkExtension.Length]
            : fileName;
        var firstDotIndex = stem.IndexOf('.');
        if (firstDotIndex >= 0)
        {
            stem = stem[..firstDotIndex];
        }

        stem = stem.TrimEnd(' ', '.');
        return ReservedWindowsDeviceNames.Contains(stem);
    }
}
