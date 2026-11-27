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

    private const double HoverOrFocusLabelAdjustmentDip = 16;
    private const double AlwaysLabelAdjustmentDip = 32;
    private const double HiddenLabelAdjustmentDip = 0;
    private const int ViewportExpansionSearchIterations = 48;
    private const int CompactTierSearchIterations = 48;
    private const int CompactTierBracketDoublings = 32;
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

        var labelChordAdjustment = GetLabelAdjustmentDip(labelMode);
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

        if (itemCount == 0)
        {
            var noticeCard = CreateNoticeCardResult(edge);

            if (FitsViewport(
                    noticeCard,
                    availableWidthDip,
                    availableHeightDip))
            {
                return noticeCard;
            }

            throw CreateViewportFitException(
                itemCount,
                edge,
                labelMode,
                availableWidthDip,
                availableHeightDip,
                noticeCard);
        }

        FanLayoutResult? minimumLayout = null;

        for (var iconSize = DefaultIconSizeDip;
             iconSize >= MinimumIconSizeDip;
             iconSize--)
        {
            var nominalLayout = CalculateForNominalIconSize(
                itemCount,
                edge,
                labelMode,
                iconSize);
            var fittingCandidates = new List<ExpandedViewportCandidate>(2);
            var tightLayout = CalculateTightItems(
                itemCount,
                edge,
                labelMode,
                iconSize);

            if (FitsViewport(
                    tightLayout,
                    availableWidthDip,
                    availableHeightDip)
                && TryCalculateMaximumExpansion(
                    tightLayout,
                    nominalLayout,
                    out var tightMaximumExpansion))
            {
                fittingCandidates.Add(
                    MaximizeViewportExpansion(
                        tightLayout,
                        labelMode,
                        edge,
                        availableWidthDip,
                        availableHeightDip,
                        tightMaximumExpansion));
            }

            var compactLayout = CalculateFitItems(
                itemCount,
                edge,
                labelMode,
                iconSize);

            if (FitsViewport(
                    compactLayout,
                    availableWidthDip,
                    availableHeightDip)
                && TryCalculateMaximumExpansion(
                    compactLayout,
                    nominalLayout,
                    out var compactMaximumExpansion))
            {
                fittingCandidates.Add(
                    MaximizeViewportExpansion(
                        compactLayout,
                        labelMode,
                        edge,
                        availableWidthDip,
                        availableHeightDip,
                        compactMaximumExpansion));
            }

            if (fittingCandidates.Count > 0)
            {
                if (iconSize == DefaultIconSizeDip
                    && FitsViewport(
                        nominalLayout,
                        availableWidthDip,
                        availableHeightDip)
                    && fittingCandidates.All(candidate =>
                        ComponentwiseDominates(
                            nominalLayout,
                            candidate.Layout)))
                {
                    return nominalLayout;
                }

                return SelectBestViewportCandidate(
                    fittingCandidates,
                    availableWidthDip,
                    availableHeightDip);
            }

            if (iconSize == MinimumIconSizeDip)
            {
                minimumLayout = tightLayout;
            }
        }

        throw CreateViewportFitException(
            itemCount,
            edge,
            labelMode,
            availableWidthDip,
            availableHeightDip,
            minimumLayout ?? throw new InvalidOperationException("A minimum supported layout was not evaluated."));
    }

    private static ExpandedViewportCandidate MaximizeViewportExpansion(
        FanLayoutResult layout,
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        double availableWidthDip,
        double availableHeightDip,
        double? maximumExpansion = null)
    {
        if (layout.Items.All(
                item => item.XDip == 0
                    && item.YDip == 0
                    && item.RadiusDip == 0))
        {
            return new ExpandedViewportCandidate(layout, 1);
        }

        if (maximumExpansion is not null
            && (!double.IsFinite(maximumExpansion.Value)
                || maximumExpansion.Value < 1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumExpansion),
                maximumExpansion,
                "The maximum viewport expansion must be finite and at least one.");
        }

        var largestFittingExpansion = 1.0;
        var bestLayout = layout;
        var firstFailingExpansion = maximumExpansion ?? 2.0;
        var firstFailingLayout = ExpandFromPivot(
            layout,
            labelMode,
            edge,
            firstFailingExpansion);

        if (maximumExpansion is not null
            && FitsViewport(
                firstFailingLayout,
                availableWidthDip,
                availableHeightDip))
        {
            return new ExpandedViewportCandidate(
                firstFailingLayout,
                firstFailingExpansion);
        }

        while (maximumExpansion is null
               && FitsViewport(
                   firstFailingLayout,
                   availableWidthDip,
                   availableHeightDip))
        {
            largestFittingExpansion = firstFailingExpansion;
            bestLayout = firstFailingLayout;
            firstFailingExpansion *= 2;
            firstFailingLayout = ExpandFromPivot(
                layout,
                labelMode,
                edge,
                firstFailingExpansion);
        }

        // The base candidate establishes a guaranteed collision-free fit. The
        // envelope is monotonic as every coordinate and radius expands from the pivot.
        for (var iteration = 0;
             iteration < ViewportExpansionSearchIterations;
             iteration++)
        {
            var candidateExpansion =
                (largestFittingExpansion + firstFailingExpansion) / 2;
            var candidate = ExpandFromPivot(
                layout,
                labelMode,
                edge,
                candidateExpansion);

            if (FitsViewport(candidate, availableWidthDip, availableHeightDip))
            {
                largestFittingExpansion = candidateExpansion;
                bestLayout = candidate;
            }
            else
            {
                firstFailingExpansion = candidateExpansion;
            }
        }

        return new ExpandedViewportCandidate(
            bestLayout,
            largestFittingExpansion);
    }

    private static FanLayoutResult SelectBestViewportCandidate(
        IReadOnlyList<ExpandedViewportCandidate> candidates,
        double availableWidthDip,
        double availableHeightDip)
    {
        return candidates
            .OrderByDescending(candidate =>
                candidate.Layout.VisualWidthDip
                * candidate.Layout.VisualHeightDip)
            .ThenBy(candidate =>
                CalculateNormalizedViewportSlack(
                    candidate.Layout,
                    availableWidthDip,
                    availableHeightDip))
            .ThenByDescending(candidate => candidate.Expansion)
            .First()
            .Layout;
    }

    private static double CalculateNormalizedViewportSlack(
        FanLayoutResult layout,
        double availableWidthDip,
        double availableHeightDip)
    {
        return ((availableWidthDip - layout.VisualWidthDip) / availableWidthDip)
            + ((availableHeightDip - layout.VisualHeightDip) / availableHeightDip);
    }

    private static bool TryCalculateMaximumExpansion(
        FanLayoutResult layout,
        FanLayoutResult nominalLayout,
        out double maximumExpansion)
    {
        var maximumRadius = layout.Items.Max(item => item.RadiusDip);
        var nominalMaximumRadius = nominalLayout.Items.Max(item => item.RadiusDip);

        if (maximumRadius <= 0 || nominalMaximumRadius <= 0)
        {
            maximumExpansion = 1;
            return layout.Items.All(
                item => item.XDip == 0
                    && item.YDip == 0
                    && item.RadiusDip == 0);
        }

        if (maximumRadius > nominalMaximumRadius)
        {
            maximumExpansion = 1;
            return false;
        }

        maximumExpansion = nominalMaximumRadius / maximumRadius;
        return double.IsFinite(maximumExpansion)
            && maximumExpansion >= 1;
    }

    private static bool ComponentwiseDominates(
        FanLayoutResult nominalLayout,
        FanLayoutResult candidateLayout)
    {
        return nominalLayout.VisualWidthDip >= candidateLayout.VisualWidthDip
            && nominalLayout.VisualHeightDip >= candidateLayout.VisualHeightDip;
    }

    private static FanLayoutResult CalculateForNominalIconSize(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double iconSizeDip)
    {
        var labelChordAdjustment = GetLabelAdjustmentDip(labelMode);
        return CalculateItems(
            itemCount,
            edge,
            labelMode,
            iconSizeDip,
            BaseRadiusDip,
            OuterTierStepDip,
            MinimumItemChordDip + labelChordAdjustment);
    }

    private static FanLayoutResult CalculateFitItems(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double iconSizeDip)
    {
        var footprint = GetPlacementFootprint(iconSizeDip, labelMode, edge);
        var items = new List<FanItemPlacement>(itemCount);

        foreach (var tier in PartitionItems(itemCount))
        {
            var result = CalculateCompactTier(
                tier,
                items,
                edge,
                footprint);

            for (var tierIndex = 0; tierIndex < result.Angles.Count; tierIndex++)
            {
                var angle = result.Angles[tierIndex];
                var (x, y) = ToPivotCoordinates(edge, angle, result.Radius);

                items.Add(new FanItemPlacement(
                    tier.StartIndex + tierIndex,
                    tier.Tier,
                    angle,
                    result.Radius,
                    iconSizeDip,
                    x,
                    y));
            }
        }

        items.Sort((left, right) => left.Index.CompareTo(right.Index));

        return CreateItemResult(items, footprint);
    }

    private static FanLayoutResult CalculateTightItems(
        int itemCount,
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double iconSizeDip)
    {
        var footprint = GetPlacementFootprint(iconSizeDip, labelMode, edge);
        var lateralFootprint = edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? footprint.HeightDip
            : footprint.WidthDip;
        var forwardFootprint = edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? footprint.WidthDip
            : footprint.HeightDip;
        var items = new List<FanItemPlacement>(itemCount);
        double? previousForward = null;

        foreach (var tier in PartitionItems(itemCount))
        {
            var maximumLateral = (tier.Count - 1)
                * (lateralFootprint + CollisionClearanceDip)
                / 2;
            var forwardForAngle = tier.Count == 1
                ? (forwardFootprint / 2) + CollisionClearanceDip
                : (maximumLateral / Math.Tan(
                    DegreesToRadians(tier.MaximumAngleDegrees)))
                    + CollisionClearanceDip;
            var forward = forwardForAngle;

            if (previousForward is not null)
            {
                forward = Math.Max(
                    forward,
                    previousForward.Value
                    + forwardFootprint
                    + CollisionClearanceDip);
            }

            for (var tierIndex = 0; tierIndex < tier.Count; tierIndex++)
            {
                var lateral = ((2 * tierIndex) - tier.Count + 1)
                    * (lateralFootprint + CollisionClearanceDip)
                    / 2;
                var radius = Math.Sqrt(
                    (forward * forward) + (lateral * lateral));
                var angle = radius == 0
                    ? 0
                    : RadiansToDegrees(Math.Atan2(lateral, forward));
                var (x, y) = ToTightPivotCoordinates(
                    edge,
                    forward,
                    lateral);

                items.Add(new FanItemPlacement(
                    tier.StartIndex + tierIndex,
                    tier.Tier,
                    angle,
                    radius,
                    iconSizeDip,
                    x,
                    y));
            }

            previousForward = forward;
        }

        items.Sort((left, right) => left.Index.CompareTo(right.Index));

        return CreateItemResult(items, footprint);
    }

    private static (double X, double Y) ToTightPivotCoordinates(
        TaskbarEdge edge,
        double forward,
        double lateral)
    {
        return edge switch
        {
            TaskbarEdge.Bottom => (lateral, -forward),
            TaskbarEdge.Top => (lateral, forward),
            TaskbarEdge.Left => (forward, lateral),
            TaskbarEdge.Right => (-forward, lateral),
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null)
        };
    }

    private static FanLayoutResult ExpandFromPivot(
        FanLayoutResult compactLayout,
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        double expansion)
    {
        var footprint = GetPlacementFootprint(
            compactLayout.Items[0].IconSizeDip,
            labelMode,
            edge);
        var expandedItems = new List<FanItemPlacement>(compactLayout.Items.Count);

        foreach (var item in compactLayout.Items)
        {
            expandedItems.Add(new FanItemPlacement(
                item.Index,
                item.Tier,
                item.AngleDegrees,
                item.RadiusDip * expansion,
                item.IconSizeDip,
                item.XDip * expansion,
                item.YDip * expansion));
        }

        var footprintIsSafe = AreAabbSeparated(
            expandedItems,
            footprint);

        if (!footprintIsSafe)
        {
            throw new InvalidOperationException(
                "Uniform viewport expansion unexpectedly introduced an AABB collision.");
        }

        return CreateItemResult(expandedItems, footprint);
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
        var footprint = GetPlacementFootprint(iconSizeDip, labelMode, edge);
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

    private static FitTierResult CalculateCompactTier(
        TierPartition tier,
        IReadOnlyList<FanItemPlacement> previousItems,
        TaskbarEdge edge,
        PlacementFootprint footprint)
    {
        var maximumAngles = CreateTierAngles(tier);
        var forwardFootprint = edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? footprint.WidthDip
            : footprint.HeightDip;
        var minimumRadius = tier.Count == 1
            ? (forwardFootprint / 2) + CollisionClearanceDip
            : MinimumAabbSeparatedTierRadius(
                    initialRadius: 0,
                    maximumAngles,
                    edge,
                    footprint)
                + CollisionClearanceDip;
        var minimumResult = CreateFitTierAtRadius(
            tier,
            minimumRadius,
            edge,
            footprint);

        if (IsCompactTierAcceptable(
                minimumResult,
                previousItems,
                edge,
                footprint))
        {
            return minimumResult;
        }

        var maximumPreviousForwardCoordinate = previousItems.Count == 0
            ? 0
            : previousItems.Max(
                item => GetForwardCoordinate(item, edge));
        var minimumForwardCoefficient = Math.Cos(
            DegreesToRadians(tier.MaximumAngleDegrees));
        var upperRadius = Math.Max(
            Math.Max(
                minimumRadius,
                (maximumPreviousForwardCoordinate
                    + forwardFootprint
                    + (2 * CollisionClearanceDip))
                / minimumForwardCoefficient),
            minimumRadius > 0
                ? minimumRadius * 2
                : forwardFootprint);
        var upperResult = CreatePushedCompactTier(
            tier,
            upperRadius,
            maximumAngles,
            edge,
            footprint);

        for (var doubling = 0;
             doubling < CompactTierBracketDoublings
             && !IsCompactTierAcceptable(
                 upperResult,
                 previousItems,
                 edge,
                 footprint);
             doubling++)
        {
            upperRadius = upperRadius > 0
                ? upperRadius * 2
                : forwardFootprint + (2 * CollisionClearanceDip);
            upperResult = CreatePushedCompactTier(
                tier,
                upperRadius,
                maximumAngles,
                edge,
                footprint);
        }

        if (!IsCompactTierAcceptable(
                upperResult,
                previousItems,
                edge,
                footprint))
        {
            throw new InvalidOperationException(
                "Could not bracket an AABB-separated compact tier radius.");
        }

        var lowerRadius = minimumRadius;

        for (var iteration = 0;
             iteration < CompactTierSearchIterations;
             iteration++)
        {
            var candidateRadius = (lowerRadius + upperRadius) / 2;
            var candidateResult = CreatePushedCompactTier(
                tier,
                candidateRadius,
                maximumAngles,
                edge,
                footprint);

            if (IsCompactTierAcceptable(
                    candidateResult,
                    previousItems,
                    edge,
                    footprint))
            {
                upperRadius = candidateRadius;
                upperResult = candidateResult;
            }
            else
            {
                lowerRadius = candidateRadius;
            }
        }

        return upperResult;
    }

    private static FitTierResult CreatePushedCompactTier(
        TierPartition tier,
        double radius,
        IReadOnlyList<double> maximumAngles,
        TaskbarEdge edge,
        PlacementFootprint footprint)
    {
        // Sparse outer tiers can use their full capped span to separate from
        // earlier tiers laterally instead of consuming a footprint forward.
        return tier.Count <= 2
            ? new FitTierResult(radius, maximumAngles)
            : CreateFitTierAtRadius(tier, radius, edge, footprint);
    }

    private static bool IsCompactTierAcceptable(
        FitTierResult tier,
        IReadOnlyList<FanItemPlacement> previousItems,
        TaskbarEdge edge,
        PlacementFootprint footprint)
    {
        if (previousItems.Count == 0)
        {
            return true;
        }

        if (!IsAabbSeparatedFrom(
                tier,
                previousItems,
                edge,
                footprint))
        {
            return false;
        }

        var minimumCurrentForwardCoordinate = tier.Angles.Min(
            angle =>
            {
                var coordinates = ToPivotCoordinates(
                    edge,
                    angle,
                    tier.Radius);
                return GetForwardCoordinate(
                    coordinates.X,
                    coordinates.Y,
                    edge);
            });
        var maximumPreviousForwardCoordinate = previousItems.Max(
            item => GetForwardCoordinate(item, edge));

        return minimumCurrentForwardCoordinate
            >= maximumPreviousForwardCoordinate + CollisionClearanceDip;
    }

    private static FitTierResult CreateFitTierAtRadius(
        TierPartition tier,
        double radius,
        TaskbarEdge edge,
        PlacementFootprint footprint)
    {
        if (tier.Count == 1)
        {
            return new FitTierResult(radius, [0]);
        }

        var maximumStep =
            (2 * tier.MaximumAngleDegrees) / (tier.Count - 1);
        var smallestSeparatedStep = 0.0;
        var largestSeparatedStep = maximumStep;

        if (!IsTierAabbSeparated(
                radius,
                CreateCenteredTierAngles(tier.Count, largestSeparatedStep),
                edge,
                footprint))
        {
            throw new InvalidOperationException(
                "The maximum compact tier angle span is not AABB-separated at the anchor radius.");
        }

        for (var iteration = 0;
             iteration < CompactTierSearchIterations;
             iteration++)
        {
            var candidateStep =
                (smallestSeparatedStep + largestSeparatedStep) / 2;
            var candidateAngles = CreateCenteredTierAngles(
                tier.Count,
                candidateStep);

            if (IsTierAabbSeparated(
                    radius,
                    candidateAngles,
                    edge,
                    footprint))
            {
                largestSeparatedStep = candidateStep;
            }
            else
            {
                smallestSeparatedStep = candidateStep;
            }
        }

        return new FitTierResult(
            radius,
            CreateCenteredTierAngles(tier.Count, largestSeparatedStep));
    }

    private static IReadOnlyList<double> CreateCenteredTierAngles(
        int count,
        double stepDegrees)
    {
        var angles = new double[count];
        var halfSpan = stepDegrees * (count - 1) / 2;

        for (var index = 0; index < count; index++)
        {
            angles[index] = -halfSpan + (stepDegrees * index);
        }

        return angles;
    }

    private static bool IsTierAabbSeparated(
        double radius,
        IReadOnlyList<double> angles,
        TaskbarEdge edge,
        PlacementFootprint footprint)
    {
        for (var left = 0; left < angles.Count; left++)
        {
            var leftCoordinates = ToPivotCoordinates(
                edge,
                angles[left],
                radius);

            for (var right = left + 1; right < angles.Count; right++)
            {
                var rightCoordinates = ToPivotCoordinates(
                    edge,
                    angles[right],
                    radius);

                if (!AreAabbSeparated(
                        leftCoordinates.X,
                        leftCoordinates.Y,
                        rightCoordinates.X,
                        rightCoordinates.Y,
                        footprint))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsAabbSeparatedFrom(
        FitTierResult tier,
        IReadOnlyList<FanItemPlacement> previousItems,
        TaskbarEdge edge,
        PlacementFootprint footprint)
    {
        foreach (var angle in tier.Angles)
        {
            var (x, y) = ToPivotCoordinates(edge, angle, tier.Radius);

            foreach (var previousItem in previousItems)
            {
                if (!AreAabbSeparated(
                        x,
                        y,
                        previousItem.XDip,
                        previousItem.YDip,
                        footprint))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool AreAabbSeparated(
        IReadOnlyList<FanItemPlacement> items,
        PlacementFootprint footprint)
    {
        for (var left = 0; left < items.Count; left++)
        {
            for (var right = left + 1; right < items.Count; right++)
            {
                if (!AreAabbSeparated(
                        items[left].XDip,
                        items[left].YDip,
                        items[right].XDip,
                        items[right].YDip,
                        footprint))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool AreAabbSeparated(
        double leftX,
        double leftY,
        double rightX,
        double rightY,
        PlacementFootprint footprint)
    {
        return Math.Abs(leftX - rightX)
                >= footprint.WidthDip + CollisionClearanceDip
            || Math.Abs(leftY - rightY)
                >= footprint.HeightDip + CollisionClearanceDip;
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

        radius = MinimumAabbSeparatedRadius(
            radius,
            angles,
            previousItems,
            edge,
            footprint);

        if (previousItems.Count > 0)
        {
            var maximumPreviousForwardCoordinate = previousItems.Max(
                item => GetForwardCoordinate(item, edge));
            var minimumForwardCoefficient = angles.Min(
                angle => Math.Cos(DegreesToRadians(Math.Abs(angle))));
            var orderedForwardCoordinate =
                maximumPreviousForwardCoordinate + CollisionClearanceDip;

            while (radius * minimumForwardCoefficient
                   <= orderedForwardCoordinate)
            {
                radius = Math.BitIncrement(Math.Max(
                    radius,
                    orderedForwardCoordinate / minimumForwardCoefficient));
                radius = MinimumAabbSeparatedRadius(
                    radius,
                    angles,
                    previousItems,
                    edge,
                    footprint);
            }
        }

        return radius;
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

    private static double GetForwardCoordinate(
        FanItemPlacement item,
        TaskbarEdge edge)
    {
        return GetForwardCoordinate(item.XDip, item.YDip, edge);
    }

    private static double GetForwardCoordinate(
        double x,
        double y,
        TaskbarEdge edge)
    {
        return edge switch
        {
            TaskbarEdge.Bottom => -y,
            TaskbarEdge.Top => y,
            TaskbarEdge.Left => x,
            TaskbarEdge.Right => -x,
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

    private static double GetLabelAdjustmentDip(LabelDisplayMode labelMode)
    {
        return labelMode switch
        {
            LabelDisplayMode.Hidden => HiddenLabelAdjustmentDip,
            LabelDisplayMode.HoverOrFocus => HoverOrFocusLabelAdjustmentDip,
            LabelDisplayMode.Always => AlwaysLabelAdjustmentDip,
            _ => throw new ArgumentOutOfRangeException(nameof(labelMode), labelMode, null)
        };
    }

    private static PlacementFootprint GetPlacementFootprint(
        double iconSizeDip,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        var labelAdjustmentDip = GetLabelAdjustmentDip(labelMode);

        return edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? new PlacementFootprint(
                iconSizeDip + labelAdjustmentDip,
                iconSizeDip)
            : new PlacementFootprint(
                iconSizeDip,
                iconSizeDip + labelAdjustmentDip);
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
            $"{minimumLayout.VisualWidthDip:0.000000} x " +
            $"{minimumLayout.VisualHeightDip:0.000000} DIP while preserving its " +
            "tier partition, angle caps, compact or tight AABB separation, and " +
            "non-overlapping reserved footprints.");
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180;

    private static double RadiansToDegrees(double radians) => radians * 180 / Math.PI;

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

    private readonly record struct FitTierResult(
        double Radius,
        IReadOnlyList<double> Angles);

    private readonly record struct ExpandedViewportCandidate(
        FanLayoutResult Layout,
        double Expansion);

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
}
