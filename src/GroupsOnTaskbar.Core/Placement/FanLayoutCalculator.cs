using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Placement;

public static class FanLayoutCalculator
{
    private const double BaseRadiusDip = 240;
    private const double OuterTierStepDip = 108;
    private const double MinimumItemChordDip = 82;
    private const double DefaultIconSizeDip = 58;
    private const double MinimumIconSizeDip = 44;
    private const double SingleTierMaximumAngleDegrees = 42;
    private const double InnerTierMaximumAngleDegrees = 38;
    private const double OuterTierMaximumAngleDegrees = 44;
    private const double VisualEnvelopePaddingDip = 8;

    private const double HoverOrFocusLabelChordAdjustmentDip = 16;
    private const double AlwaysLabelChordAdjustmentDip = 32;
    private const double HiddenLabelChordAdjustmentDip = 0;

    private const double EmptyNoticeCardWidthDip = 240;
    private const double EmptyNoticeCardHeightDip = 96;
    private const double EmptyNoticeCardPivotGapDip = 16;

    public static FanLayoutResult Calculate(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(itemCount);
        ValidateEdge(edge);
        ValidateLabelMode(labelMode);

        if (itemCount == 0)
        {
            return CreateNoticeCardResult(edge);
        }

        var labelChordAdjustment = GetLabelChordAdjustmentDip(labelMode);
        var minimumChord = MinimumItemChordDip + labelChordAdjustment;
        var iconSize = Math.Max(MinimumIconSizeDip, DefaultIconSizeDip);
        var reservedHalfExtent = (iconSize / 2) + (labelChordAdjustment / 2);
        var tiers = PartitionItems(itemCount);
        var items = new List<FanItemPlacement>(itemCount);
        var previousRadius = 0.0;

        foreach (var tier in tiers)
        {
            var angles = CreateTierAngles(tier);
            var radius = CalculateTierRadius(
                tier.Tier,
                angles,
                items,
                minimumChord,
                previousRadius);

            for (var tierIndex = 0; tierIndex < angles.Count; tierIndex++)
            {
                var angle = angles[tierIndex];
                var (x, y) = ToPivotCoordinates(edge, angle, radius);

                items.Add(new FanItemPlacement(
                    tier.StartIndex + tierIndex,
                    tier.Tier,
                    angle,
                    radius,
                    iconSize,
                    x,
                    y));
            }

            previousRadius = radius;
        }

        return CreateItemResult(items, reservedHalfExtent);
    }

    private static IReadOnlyList<TierPartition> PartitionItems(int itemCount)
    {
        if (itemCount <= 7)
        {
            return
            [
                new TierPartition(
                    0,
                    0,
                    itemCount,
                    SingleTierMaximumAngleDegrees)
            ];
        }

        var tiers = new List<TierPartition>();
        var nextIndex = 0;
        var tierCount = Math.Min(6, itemCount);
        tiers.Add(new TierPartition(
            0,
            nextIndex,
            tierCount,
            InnerTierMaximumAngleDegrees));
        nextIndex += tierCount;

        for (var tier = 1; nextIndex < itemCount; tier++)
        {
            var capacity = 8 + (2 * (tier - 1));
            tierCount = Math.Min(capacity, itemCount - nextIndex);
            tiers.Add(new TierPartition(
                tier,
                nextIndex,
                tierCount,
                OuterTierMaximumAngleDegrees));
            nextIndex += tierCount;
        }

        return tiers;
    }

    private static IReadOnlyList<double> CreateTierAngles(TierPartition tier)
    {
        if (tier.Count == 1)
        {
            return [0];
        }

        var angles = new double[tier.Count];
        var step = (2 * tier.MaximumAngleDegrees) / (tier.Count - 1);

        for (var index = 0; index < tier.Count; index++)
        {
            angles[index] = -tier.MaximumAngleDegrees + (step * index);
        }

        return angles;
    }

    private static double CalculateTierRadius(
        int tier,
        IReadOnlyList<double> angles,
        IReadOnlyList<FanItemPlacement> previousItems,
        double minimumChord,
        double previousRadius)
    {
        var radius = BaseRadiusDip + (OuterTierStepDip * tier);

        if (angles.Count > 1)
        {
            var stepRadians = DegreesToRadians(angles[1] - angles[0]);
            var chordRadius = minimumChord / (2 * Math.Sin(stepRadians / 2));
            radius = Math.Max(radius, chordRadius);
        }

        if (previousRadius > 0)
        {
            radius = Math.Max(radius, previousRadius + OuterTierStepDip);
        }

        foreach (var previousItem in previousItems)
        {
            foreach (var angle in angles)
            {
                radius = Math.Max(
                    radius,
                    MinimumRadiusFromOuterPoint(
                        previousItem.RadiusDip,
                        previousItem.AngleDegrees,
                        angle,
                        minimumChord));
            }
        }

        return radius;
    }

    private static double MinimumRadiusFromOuterPoint(
        double innerRadius,
        double innerAngleDegrees,
        double outerAngleDegrees,
        double minimumChord)
    {
        var angleDelta = DegreesToRadians(outerAngleDegrees - innerAngleDegrees);
        var radialComponent = innerRadius * Math.Cos(angleDelta);
        var tangentComponent = innerRadius * Math.Sin(angleDelta);
        var discriminant =
            (minimumChord * minimumChord) -
            (tangentComponent * tangentComponent);

        if (discriminant <= 0)
        {
            return 0;
        }

        return radialComponent + Math.Sqrt(discriminant);
    }

    private static (double X, double Y) ToPivotCoordinates(
        TaskbarEdge edge,
        double angleDegrees,
        double radius)
    {
        var angle = DegreesToRadians(angleDegrees);
        var lateral = radius * Math.Sin(angle);
        var forward = radius * Math.Cos(angle);

        return edge switch
        {
            TaskbarEdge.Bottom => (lateral, -forward),
            TaskbarEdge.Top => (lateral, forward),
            TaskbarEdge.Left => (forward, lateral),
            TaskbarEdge.Right => (-forward, lateral),
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null)
        };
    }

    private static FanLayoutResult CreateItemResult(
        IReadOnlyList<FanItemPlacement> items,
        double reservedHalfExtent)
    {
        var minimumX = 0.0;
        var maximumX = 0.0;
        var minimumY = 0.0;
        var maximumY = 0.0;

        foreach (var item in items)
        {
            minimumX = Math.Min(minimumX, item.XDip - reservedHalfExtent);
            maximumX = Math.Max(maximumX, item.XDip + reservedHalfExtent);
            minimumY = Math.Min(minimumY, item.YDip - reservedHalfExtent);
            maximumY = Math.Max(maximumY, item.YDip + reservedHalfExtent);
        }

        return CreateResultFromBounds(
            items,
            noticeCardRequired: false,
            minimumX,
            minimumY,
            maximumX,
            maximumY);
    }

    private static FanLayoutResult CreateNoticeCardResult(TaskbarEdge edge)
    {
        var minimumX = -EmptyNoticeCardWidthDip / 2;
        var maximumX = EmptyNoticeCardWidthDip / 2;
        var minimumY = -EmptyNoticeCardHeightDip / 2;
        var maximumY = EmptyNoticeCardHeightDip / 2;

        switch (edge)
        {
            case TaskbarEdge.Bottom:
                minimumY = -(EmptyNoticeCardHeightDip + EmptyNoticeCardPivotGapDip);
                maximumY = -EmptyNoticeCardPivotGapDip;
                break;
            case TaskbarEdge.Top:
                minimumY = EmptyNoticeCardPivotGapDip;
                maximumY = EmptyNoticeCardHeightDip + EmptyNoticeCardPivotGapDip;
                break;
            case TaskbarEdge.Left:
                minimumX = EmptyNoticeCardPivotGapDip;
                maximumX = EmptyNoticeCardWidthDip + EmptyNoticeCardPivotGapDip;
                break;
            case TaskbarEdge.Right:
                minimumX = -(EmptyNoticeCardWidthDip + EmptyNoticeCardPivotGapDip);
                maximumX = -EmptyNoticeCardPivotGapDip;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(edge), edge, null);
        }

        return CreateResultFromBounds(
            Array.Empty<FanItemPlacement>(),
            noticeCardRequired: true,
            Math.Min(0, minimumX),
            Math.Min(0, minimumY),
            Math.Max(0, maximumX),
            Math.Max(0, maximumY));
    }

    private static FanLayoutResult CreateResultFromBounds(
        IReadOnlyList<FanItemPlacement> items,
        bool noticeCardRequired,
        double minimumX,
        double minimumY,
        double maximumX,
        double maximumY)
    {
        minimumX -= VisualEnvelopePaddingDip;
        maximumX += VisualEnvelopePaddingDip;
        minimumY -= VisualEnvelopePaddingDip;
        maximumY += VisualEnvelopePaddingDip;

        return new FanLayoutResult(
            items,
            noticeCardRequired,
            -minimumX,
            -minimumY,
            maximumX - minimumX,
            maximumY - minimumY);
    }

    private static double GetLabelChordAdjustmentDip(LabelDisplayMode labelMode)
    {
        return labelMode switch
        {
            LabelDisplayMode.Hidden => HiddenLabelChordAdjustmentDip,
            LabelDisplayMode.HoverOrFocus => HoverOrFocusLabelChordAdjustmentDip,
            LabelDisplayMode.Always => AlwaysLabelChordAdjustmentDip,
            _ => throw new ArgumentOutOfRangeException(nameof(labelMode), labelMode, null)
        };
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180;

    private static void ValidateEdge(TaskbarEdge edge)
    {
        if (!Enum.IsDefined(edge))
        {
            throw new ArgumentOutOfRangeException(nameof(edge), edge, null);
        }
    }

    private static void ValidateLabelMode(LabelDisplayMode labelMode)
    {
        if (!Enum.IsDefined(labelMode))
        {
            throw new ArgumentOutOfRangeException(nameof(labelMode), labelMode, null);
        }
    }

    private readonly record struct TierPartition(
        int Tier,
        int StartIndex,
        int Count,
        double MaximumAngleDegrees);
}
