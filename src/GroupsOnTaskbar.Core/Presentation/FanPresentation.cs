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

public sealed record FanPresentation
{
    public FanPresentation(
        Guid GroupId,
        string GroupName,
        IReadOnlyList<FanItemPresentation> Items,
        IReadOnlyList<FanItemPlacement> ItemPlacements,
        LabelDisplayMode LabelDisplayMode,
        bool NoticeCardRequired)
    {
        ArgumentNullException.ThrowIfNull(Items);
        ArgumentNullException.ThrowIfNull(ItemPlacements);

        this.GroupId = GroupId;
        this.GroupName = GroupName;
        this.Items = Array.AsReadOnly(Items.ToArray());
        this.ItemPlacements = Array.AsReadOnly(ItemPlacements.ToArray());
        this.LabelDisplayMode = LabelDisplayMode;
        this.NoticeCardRequired = NoticeCardRequired;
    }

    public Guid GroupId { get; init; }

    public string GroupName { get; init; }

    public IReadOnlyList<FanItemPresentation> Items { get; }

    public IReadOnlyList<FanItemPlacement> ItemPlacements { get; }

    public LabelDisplayMode LabelDisplayMode { get; init; }

    public bool NoticeCardRequired { get; init; }

    public void Deconstruct(
        out Guid GroupId,
        out string GroupName,
        out IReadOnlyList<FanItemPresentation> Items,
        out IReadOnlyList<FanItemPlacement> ItemPlacements,
        out LabelDisplayMode LabelDisplayMode,
        out bool NoticeCardRequired)
    {
        GroupId = this.GroupId;
        GroupName = this.GroupName;
        Items = this.Items;
        ItemPlacements = this.ItemPlacements;
        LabelDisplayMode = this.LabelDisplayMode;
        NoticeCardRequired = this.NoticeCardRequired;
    }
}
