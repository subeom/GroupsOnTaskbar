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

    private const double HoverOrFocusLabelHeightAdjustmentDip = 16;
    private const double AlwaysLabelHeightAdjustmentDip = 32;
    private const double HiddenLabelHeightAdjustmentDip = 0;
    private const int ViewportScaleSearchIterations = 48;
    private const double AxisCoefficientEpsilon = 1e-12;
    private const double CollisionClearanceDip = 1e-7;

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

        var labelChordAdjustment = GetLabelHeightAdjustmentDip(labelMode);
        return CalculateItems(
            itemCount,
            edge,
            labelMode,
            DefaultIconSizeDip,
            BaseRadiusDip,
            OuterTierStepDip,
            MinimumItemChordDip + labelChordAdjustment);
    }

    public static FanLayoutResult CalculateForViewport(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double availableWidthDip,
        double availableHeightDip)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(itemCount);
        ValidateEdge(edge);
        ValidateLabelMode(labelMode);
        ValidatePositiveFinite(availableWidthDip, nameof(availableWidthDip));
        ValidatePositiveFinite(availableHeightDip, nameof(availableHeightDip));

        var nominal = itemCount == 0
            ? CreateNoticeCardResult(edge)
            : Calculate(itemCount, edge, labelMode);

        if (FitsViewport(nominal, availableWidthDip, availableHeightDip))
        {
            return nominal;
        }

        if (itemCount == 0)
        {
            throw CreateViewportFitException(
                itemCount,
                edge,
                labelMode,
                availableWidthDip,
                availableHeightDip,
                nominal);
        }

        FanLayoutResult? minimumLayout = null;

        for (var iconSize = DefaultIconSizeDip;
             iconSize >= MinimumIconSizeDip;
             iconSize--)
        {
            var useExpandingCompactLayout = false;

            // Fit mode uses reserved AABB separation only. A compact viewport may
            // shorten the nominal Euclidean chord while still keeping each footprint separate.
            var compactLayout = CalculateFitItems(
                itemCount,
                edge,
                labelMode,
                iconSize,
                geometryScale: 0);

            if (edge is TaskbarEdge.Left or TaskbarEdge.Right
                && !FitsViewport(compactLayout, availableWidthDip, availableHeightDip))
            {
                compactLayout = CalculateCompactStaggeredItems(
                    itemCount,
                    edge,
                    labelMode,
                    iconSize);
                useExpandingCompactLayout = true;
            }

            if (iconSize == MinimumIconSizeDip)
            {
                minimumLayout = compactLayout;
            }

            if (!FitsViewport(compactLayout, availableWidthDip, availableHeightDip))
            {
                continue;
            }

            var largestFittingScale = 0.0;
            var bestLayout = compactLayout;
            var upperScale = 1.0;
            var fullScaleLayout = CalculateScaledItems(
                itemCount,
                edge,
                labelMode,
                iconSize,
                upperScale,
                useExpandingCompactLayout ? compactLayout : null);

            if (FitsViewport(fullScaleLayout, availableWidthDip, availableHeightDip))
            {
                return fullScaleLayout;
            }

            // The compact candidate establishes the guaranteed fit; binary search maximizes
            // the shared radius/tier-step scale without changing the footprint or angles.
            for (var iteration = 0; iteration < ViewportScaleSearchIterations; iteration++)
            {
                var candidateScale = (largestFittingScale + upperScale) / 2;
                var candidate = CalculateScaledItems(
                    itemCount,
                    edge,
                    labelMode,
                    iconSize,
                    candidateScale,
                    useExpandingCompactLayout ? compactLayout : null);

                if (FitsViewport(candidate, availableWidthDip, availableHeightDip))
                {
                    largestFittingScale = candidateScale;
                    bestLayout = candidate;
                }
                else
                {
                    upperScale = candidateScale;
                }
            }

            return bestLayout;
        }

        throw CreateViewportFitException(
            itemCount,
            edge,
            labelMode,
            availableWidthDip,
            availableHeightDip,
            minimumLayout ?? throw new InvalidOperationException("A minimum supported layout was not evaluated."));
    }

    private static FanLayoutResult CalculateScaledItems(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double iconSizeDip,
        double geometryScale,
        FanLayoutResult? expandingCompactLayout = null)
    {
        if (expandingCompactLayout is not null)
        {
            return ExpandCompactItems(
                expandingCompactLayout,
                labelMode,
                geometryScale);
        }

        return CalculateFitItems(
            itemCount,
            edge,
            labelMode,
            iconSizeDip,
            geometryScale);
    }

    private static FanLayoutResult CalculateFitItems(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double iconSizeDip,
        double geometryScale)
    {
        var footprint = GetPlacementFootprint(iconSizeDip, labelMode);
        var items = new List<FanItemPlacement>(itemCount);
        var baseRadius = BaseRadiusDip * geometryScale;
        var tierStep = OuterTierStepDip * geometryScale;
        var previousRadius = 0.0;
        var tierSeparation =
            Math.Sqrt(
                (footprint.WidthDip * footprint.WidthDip) +
                (footprint.HeightDip * footprint.HeightDip)) +
            CollisionClearanceDip;

        foreach (var tier in PartitionItems(itemCount))
        {
            var angles = CreateTierAngles(tier);
            var radius = baseRadius + (tierStep * tier.Tier);

            if (tier.Tier > 0)
            {
                radius = Math.Max(radius, previousRadius + tierSeparation);
            }

            radius = MinimumAabbSeparatedTierRadius(
                radius,
                angles,
                edge,
                footprint);

            for (var tierIndex = 0; tierIndex < angles.Count; tierIndex++)
            {
                var angle = angles[tierIndex];
                var (x, y) = ToPivotCoordinates(edge, angle, radius);

                items.Add(new FanItemPlacement(
                    tier.StartIndex + tierIndex,
                    tier.Tier,
                    angle,
                    radius,
                    iconSizeDip,
                    x,
                    y));
            }

            previousRadius = radius;
        }

        items.Sort((left, right) => left.Index.CompareTo(right.Index));

        return CreateItemResult(items, footprint);
    }

    private static FanLayoutResult CalculateCompactStaggeredItems(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double iconSizeDip)
    {
        var footprint = GetPlacementFootprint(iconSizeDip, labelMode);
        var placementPlans = new List<FitItemPlan>(itemCount);

        foreach (var tier in PartitionItems(itemCount))
        {
            var angles = CreateTierAngles(tier);

            for (var tierIndex = 0; tierIndex < angles.Count; tierIndex++)
            {
                placementPlans.Add(new FitItemPlan(
                    tier.StartIndex + tierIndex,
                    tier.Tier,
                    angles[tierIndex]));
            }
        }

        placementPlans.Sort((left, right) =>
            edge is TaskbarEdge.Left or TaskbarEdge.Right
                ? CompareByAngleThenTier(left, right)
                : left.Index.CompareTo(right.Index));

        var items = new List<FanItemPlacement>(itemCount);

        foreach (var plan in placementPlans)
        {
            var radius = MinimumAabbSeparatedRadius(
                0,
                [plan.AngleDegrees],
                items,
                edge,
                footprint);
            var (x, y) = ToPivotCoordinates(edge, plan.AngleDegrees, radius);

            items.Add(new FanItemPlacement(
                plan.Index,
                plan.Tier,
                plan.AngleDegrees,
                radius,
                iconSizeDip,
                x,
                y));
        }

        items.Sort((left, right) => left.Index.CompareTo(right.Index));

        return CreateItemResult(items, footprint);
    }

    private static FanLayoutResult ExpandCompactItems(
        FanLayoutResult compactLayout,
        LabelDisplayMode labelMode,
        double geometryScale)
    {
        var expansion = 1 + geometryScale;
        var items = compactLayout.Items
            .Select(item => new FanItemPlacement(
                item.Index,
                item.Tier,
                item.AngleDegrees,
                item.RadiusDip * expansion,
                item.IconSizeDip,
                item.XDip * expansion,
                item.YDip * expansion))
            .ToArray();
        var footprint = GetPlacementFootprint(items[0].IconSizeDip, labelMode);

        return CreateItemResult(items, footprint);
    }

    private static FanLayoutResult CalculateItems(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double iconSizeDip,
        double baseRadiusDip,
        double tierStepDip,
        double minimumChordDip)
    {
        var footprint = GetPlacementFootprint(iconSizeDip, labelMode);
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
                minimumChordDip,
                previousRadius,
                edge,
                footprint,
                baseRadiusDip,
                tierStepDip);

            for (var tierIndex = 0; tierIndex < angles.Count; tierIndex++)
            {
                var angle = angles[tierIndex];
                var (x, y) = ToPivotCoordinates(edge, angle, radius);

                items.Add(new FanItemPlacement(
                    tier.StartIndex + tierIndex,
                    tier.Tier,
                    angle,
                    radius,
                    iconSizeDip,
                    x,
                    y));
            }

            previousRadius = radius;
        }

        return CreateItemResult(items, footprint);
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
        double previousRadius,
        TaskbarEdge edge,
        PlacementFootprint footprint,
        double baseRadiusDip,
        double tierStepDip)
    {
        var radius = baseRadiusDip + (tierStepDip * tier);

        if (angles.Count > 1)
        {
            var stepRadians = DegreesToRadians(angles[1] - angles[0]);
            var chordRadius = minimumChord / (2 * Math.Sin(stepRadians / 2));
            radius = Math.Max(radius, chordRadius);
        }

        if (previousRadius > 0)
        {
            radius = Math.Max(radius, previousRadius + tierStepDip);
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

        return MinimumAabbSeparatedRadius(
            radius,
            angles,
            previousItems,
            edge,
            footprint);
    }

    private static double MinimumAabbSeparatedRadius(
        double initialRadius,
        IReadOnlyList<double> angles,
        IReadOnlyList<FanItemPlacement> previousItems,
        TaskbarEdge edge,
        PlacementFootprint footprint)
    {
        var radius = MinimumAabbSeparatedTierRadius(
            initialRadius,
            angles,
            edge,
            footprint);
        var forbiddenRadiusRanges = new List<RadiusRange>();

        foreach (var angle in angles)
        {
            var unit = ToPivotCoordinates(edge, angle, 1);

            foreach (var previousItem in previousItems)
            {
                // Each axis yields an open radius interval in which that axis overlaps.
                // Their intersection is precisely where the two AABBs overlap.
                var xRange = GetOverlapRadiusRange(
                    unit.X,
                    previousItem.XDip,
                    footprint.WidthDip + CollisionClearanceDip);
                var yRange = GetOverlapRadiusRange(
                    unit.Y,
                    previousItem.YDip,
                    footprint.HeightDip + CollisionClearanceDip);

                if (xRange is not null && yRange is not null)
                {
                    var start = Math.Max(xRange.Value.Start, yRange.Value.Start);
                    var end = Math.Min(xRange.Value.End, yRange.Value.End);

                    if (start < end)
                    {
                        forbiddenRadiusRanges.Add(new RadiusRange(start, end));
                    }
                }
            }
        }

        forbiddenRadiusRanges.Sort();

        foreach (var range in forbiddenRadiusRanges)
        {
            if (range.Start < radius && radius < range.End)
            {
                radius = range.End;
            }
        }

        return radius;
    }

    private static double MinimumAabbSeparatedTierRadius(
        double initialRadius,
        IReadOnlyList<double> angles,
        TaskbarEdge edge,
        PlacementFootprint footprint)
    {
        var radius = initialRadius;

        for (var left = 0; left < angles.Count; left++)
        {
            var leftUnit = ToPivotCoordinates(edge, angles[left], 1);

            for (var right = left + 1; right < angles.Count; right++)
            {
                var rightUnit = ToPivotCoordinates(edge, angles[right], 1);
                var xComponent = Math.Abs(leftUnit.X - rightUnit.X);
                var yComponent = Math.Abs(leftUnit.Y - rightUnit.Y);
                var xRadius = xComponent > AxisCoefficientEpsilon
                    ? (footprint.WidthDip + CollisionClearanceDip) / xComponent
                    : double.PositiveInfinity;
                var yRadius = yComponent > AxisCoefficientEpsilon
                    ? (footprint.HeightDip + CollisionClearanceDip) / yComponent
                    : double.PositiveInfinity;

                radius = Math.Max(radius, Math.Min(xRadius, yRadius));
            }
        }

        return radius;
    }

    private static RadiusRange? GetOverlapRadiusRange(
        double unitCoordinate,
        double previousCoordinate,
        double footprintSize)
    {
        if (Math.Abs(unitCoordinate) <= AxisCoefficientEpsilon)
        {
            return Math.Abs(previousCoordinate) < footprintSize
                ? new RadiusRange(double.NegativeInfinity, double.PositiveInfinity)
                : null;
        }

        var first = (previousCoordinate - footprintSize) / unitCoordinate;
        var second = (previousCoordinate + footprintSize) / unitCoordinate;

        return new RadiusRange(Math.Min(first, second), Math.Max(first, second));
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
        PlacementFootprint footprint)
    {
        var minimumX = 0.0;
        var maximumX = 0.0;
        var minimumY = 0.0;
        var maximumY = 0.0;

        foreach (var item in items)
        {
            minimumX = Math.Min(minimumX, item.XDip - (footprint.WidthDip / 2));
            maximumX = Math.Max(maximumX, item.XDip + (footprint.WidthDip / 2));
            minimumY = Math.Min(minimumY, item.YDip - (footprint.HeightDip / 2));
            maximumY = Math.Max(maximumY, item.YDip + (footprint.HeightDip / 2));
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

    private static double GetLabelHeightAdjustmentDip(LabelDisplayMode labelMode)
    {
        return labelMode switch
        {
            LabelDisplayMode.Hidden => HiddenLabelHeightAdjustmentDip,
            LabelDisplayMode.HoverOrFocus => HoverOrFocusLabelHeightAdjustmentDip,
            LabelDisplayMode.Always => AlwaysLabelHeightAdjustmentDip,
            _ => throw new ArgumentOutOfRangeException(nameof(labelMode), labelMode, null)
        };
    }

    private static PlacementFootprint GetPlacementFootprint(
        double iconSizeDip,
        LabelDisplayMode labelMode)
    {
        return new PlacementFootprint(
            iconSizeDip,
            iconSizeDip + GetLabelHeightAdjustmentDip(labelMode));
    }

    private static bool FitsViewport(
        FanLayoutResult layout,
        double availableWidthDip,
        double availableHeightDip)
    {
        return layout.VisualWidthDip <= availableWidthDip
            && layout.VisualHeightDip <= availableHeightDip;
    }

    private static ArgumentException CreateViewportFitException(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double availableWidthDip,
        double availableHeightDip,
        FanLayoutResult minimumLayout)
    {
        var geometry = itemCount == 0
            ? "notice card"
            : $"{itemCount}-item fan at the minimum supported {MinimumIconSizeDip:0}-DIP icon size";

        return new ArgumentException(
            $"The {geometry} cannot fit within the {availableWidthDip:0.###} x " +
            $"{availableHeightDip:0.###} DIP viewport for a {edge} taskbar with " +
            $"{labelMode} labels. The minimum layout requires at least " +
            $"{minimumLayout.VisualWidthDip:0.###} x " +
            $"{minimumLayout.VisualHeightDip:0.###} DIP while preserving its " +
            "tier partition, angles, and non-overlapping reserved footprints.");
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

    private static void ValidatePositiveFinite(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                "The viewport dimension must be finite and positive.");
        }
    }

    private readonly record struct PlacementFootprint(
        double WidthDip,
        double HeightDip);

    private readonly record struct RadiusRange(double Start, double End)
        : IComparable<RadiusRange>
    {
        public int CompareTo(RadiusRange other)
        {
            var startComparison = Start.CompareTo(other.Start);
            return startComparison != 0
                ? startComparison
                : End.CompareTo(other.End);
        }
    }

    private readonly record struct TierPartition(
        int Tier,
        int StartIndex,
        int Count,
        double MaximumAngleDegrees);

    private readonly record struct FitItemPlan(
        int Index,
        int Tier,
        double AngleDegrees);

    private static int CompareByAngleThenTier(FitItemPlan left, FitItemPlan right)
    {
        var angleComparison = left.AngleDegrees.CompareTo(right.AngleDegrees);
        return angleComparison != 0
            ? angleComparison
            : left.Tier.CompareTo(right.Tier);
    }
}
