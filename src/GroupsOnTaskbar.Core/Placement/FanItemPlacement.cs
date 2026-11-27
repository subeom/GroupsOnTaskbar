namespace GroupsOnTaskbar.Core.Placement;

public readonly record struct FanItemPlacement(
    int Index,
    int Tier,
    double AngleDegrees,
    double RadiusDip,
    double IconSizeDip,
    double XDip,
    double YDip);
