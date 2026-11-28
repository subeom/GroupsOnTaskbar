using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.App.Services;

public static class EntryShortcutPaths
{
    public const int MaximumFileNameLength =
        EntryFileNamePolicy.MaximumFileNameLength;
    public const string ManagerFileName =
        EntryFileNamePolicy.ManagerFileName;

    public static string CreateFileName(Guid id, string displayName)
        => EntryFileNamePolicy.CreateFileName(id, displayName);

    public static string CreateFileName(
        Guid id,
        string displayName,
        IEnumerable<string> occupiedFileNames)
        => EntryFileNamePolicy.CreateFileName(
            id,
            displayName,
            occupiedFileNames);

    public static string ResolveStoredFileName(
        string existingFileName,
        string newDisplayName)
        => EntryFileNamePolicy.ResolveStoredFileName(
            existingFileName,
            newDisplayName);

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
        => EntryFileNamePolicy.IsValidFileName(entryFileName);
}
