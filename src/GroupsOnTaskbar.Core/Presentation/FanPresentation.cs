using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Placement;

namespace GroupsOnTaskbar.Core.Presentation;

public enum TargetAvailability
{
    Available,
    Missing,
    Inaccessible,
    Unknown
}

public sealed record FanItemPresentation(
    Guid Id,
    string DisplayName,
    string TargetPath,
    TargetAvailability Availability,
    FanItemPlacement Placement)
{
    public bool IsAvailable => Availability == TargetAvailability.Available;
}

public sealed record FanPresentation(
    Guid GroupId,
    string GroupName,
    IReadOnlyList<FanItemPresentation> Items,
    IReadOnlyList<FanItemPlacement> ItemPlacements,
    LabelDisplayMode LabelDisplayMode,
    bool NoticeCardRequired);
