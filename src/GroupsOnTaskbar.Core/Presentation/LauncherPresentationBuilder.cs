using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Presentation;

public static class LauncherPresentationBuilder
{
    public static LauncherPresentation Create(
        LauncherConfiguration configuration,
        Guid? previousSelectedGroupId = null,
        Func<string, bool>? fileExists = null,
        Guid? requestedGroupId = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var targetExists = fileExists ?? File.Exists;
        var projectedGroups = configuration.Groups
            .OrderBy(group => group.SortOrder)
            .ThenBy(group => group.Id)
            .Select(group =>
            {
                var shortcuts = group.Shortcuts
                    .OrderBy(shortcut => shortcut.SortOrder)
                    .ThenBy(shortcut => shortcut.Id)
                    .Select(shortcut =>
                    {
                        var windows = shortcut.PlatformBindings?.Windows
                            ?? throw new InvalidOperationException(
                                $"Target {shortcut.Id} has no Windows binding.");
                        return new ShortcutPresentation(
                            shortcut.Id,
                            shortcut.DisplayName,
                            windows,
                            targetExists(windows.Path));
                    })
                    .ToArray();
                return new GroupPresentation(
                    group.Id,
                    group.Name,
                    group.EntryFileName,
                    Array.AsReadOnly(shortcuts));
            })
            .ToArray();

        var groups = Array.AsReadOnly(projectedGroups);
        if (requestedGroupId is Guid explicitGroupId
            && !configuration.Groups.Any(
                group => group.Id == explicitGroupId))
        {
            return new LauncherPresentation(
                groups,
                SelectedGroupId: null,
                MissingRequestedGroupId: explicitGroupId);
        }

        var selectedGroupId = ResolveSelectedGroupId(
            configuration.Groups,
            requestedGroupId ?? previousSelectedGroupId);
        return new LauncherPresentation(
            groups,
            selectedGroupId);
    }

    public static Guid? ResolveSelectedGroupId(
        IReadOnlyList<AppGroup> groups,
        Guid? previousSelectedGroupId)
    {
        ArgumentNullException.ThrowIfNull(groups);

        if (groups.Count == 0)
        {
            return null;
        }

        if (previousSelectedGroupId is Guid groupId
            && groups.Any(group => group.Id == groupId))
        {
            return groupId;
        }

        return groups
            .OrderBy(group => group.SortOrder)
            .ThenBy(group => group.Id)
            .First()
            .Id;
    }
}
