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
    private IReadOnlyList<FanItemPresentation> _items = null!;
    private IReadOnlyList<FanItemPlacement> _itemPlacements = null!;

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
        this.Items = Items;
        this.ItemPlacements = ItemPlacements;
        this.LabelDisplayMode = LabelDisplayMode;
        this.NoticeCardRequired = NoticeCardRequired;
    }

    public Guid GroupId { get; init; }

    public string GroupName { get; init; }

    public IReadOnlyList<FanItemPresentation> Items
    {
        get => _items;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _items = Array.AsReadOnly(value.ToArray());
        }
    }

    public IReadOnlyList<FanItemPlacement> ItemPlacements
    {
        get => _itemPlacements;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _itemPlacements = Array.AsReadOnly(value.ToArray());
        }
    }

    public LabelDisplayMode LabelDisplayMode { get; init; }

    public bool NoticeCardRequired { get; init; }

    public bool Equals(FanPresentation? other)
    {
        return ReferenceEquals(this, other)
            || (other is not null
                && GroupId == other.GroupId
                && GroupName == other.GroupName
                && Items.SequenceEqual(other.Items)
                && ItemPlacements.SequenceEqual(other.ItemPlacements)
                && LabelDisplayMode == other.LabelDisplayMode
                && NoticeCardRequired == other.NoticeCardRequired);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(GroupId);
        hash.Add(GroupName);
        foreach (var item in Items)
        {
            hash.Add(item);
        }

        foreach (var placement in ItemPlacements)
        {
            hash.Add(placement);
        }

        hash.Add(LabelDisplayMode);
        hash.Add(NoticeCardRequired);
        return hash.ToHashCode();
    }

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
