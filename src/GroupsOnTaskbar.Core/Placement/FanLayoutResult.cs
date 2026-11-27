namespace GroupsOnTaskbar.Core.Placement;

public sealed record FanLayoutResult(
    IReadOnlyList<FanItemPlacement> Items,
    bool NoticeCardRequired,
    double PivotXOffsetDip,
    double PivotYOffsetDip,
    double VisualWidthDip,
    double VisualHeightDip);
