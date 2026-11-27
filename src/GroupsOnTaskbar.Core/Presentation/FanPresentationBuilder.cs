using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Placement;

namespace GroupsOnTaskbar.Core.Presentation;

public static class FanPresentationBuilder
{
    public static FanPresentation Create(
        LauncherConfiguration configuration,
        Guid groupId,
        FanLayoutResult layout,
        Func<string, bool> pathExists)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(pathExists);

        var group = configuration.Groups.SingleOrDefault(candidate => candidate.Id == groupId)
            ?? throw new KeyNotFoundException($"Group {groupId} was not found.");
        var shortcuts = group.Shortcuts
            .OrderBy(shortcut => shortcut.SortOrder)
            .ThenBy(shortcut => shortcut.Id)
            .ToArray();
        if (shortcuts.Length != layout.Items.Count)
        {
            throw new ArgumentException(
                "The fan layout item count must match the group target count.",
                nameof(layout));
        }

        var itemPlacements = Array.AsReadOnly(layout.Items.ToArray());
        var items = shortcuts
            .Select((shortcut, index) =>
            {
                var windows = shortcut.PlatformBindings?.Windows
                    ?? throw new InvalidOperationException(
                        $"Target {shortcut.Id} has no Windows binding.");
                var availability = pathExists(windows.Path)
                    ? TargetAvailability.Available
                    : TargetAvailability.Missing;
                return new FanItemPresentation(
                    shortcut.Id,
                    shortcut.DisplayName,
                    windows.Path,
                    availability,
                    itemPlacements[index]);
            })
            .ToArray();

        return new FanPresentation(
            group.Id,
            group.Name,
            Array.AsReadOnly(items),
            itemPlacements,
            configuration.LabelDisplayMode,
            layout.NoticeCardRequired);
    }
}
