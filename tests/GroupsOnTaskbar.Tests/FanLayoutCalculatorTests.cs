using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Placement;

namespace GroupsOnTaskbar.Tests;

public sealed class FanLayoutCalculatorTests
{
    public static TheoryData<int, int, int> TierCases => new()
    {
        { 1, 1, 0 },
        { 2, 2, 0 },
        { 7, 7, 0 },
        { 8, 6, 1 },
        { 14, 6, 1 },
        { 16, 6, 2 },
        { 24, 6, 2 },
        { 32, 6, 3 }
    };

    public static TheoryData<int> EverySupportedCount
    {
        get
        {
            var data = new TheoryData<int>();

            foreach (var count in Enumerable.Range(1, 24))
            {
                data.Add(count);
            }

            return data;
        }
    }

    public static TheoryData<TaskbarEdge> TaskbarEdges => new()
    {
        TaskbarEdge.Bottom,
        TaskbarEdge.Top,
        TaskbarEdge.Left,
        TaskbarEdge.Right
    };

    public static TheoryData<TaskbarEdge, LabelDisplayMode> FootprintCases
    {
        get
        {
            var data = new TheoryData<TaskbarEdge, LabelDisplayMode>();

            foreach (var edge in Enum.GetValues<TaskbarEdge>())
            {
                foreach (var labelMode in Enum.GetValues<LabelDisplayMode>())
                {
                    data.Add(edge, labelMode);
                }
            }

            return data;
        }
    }

    public static TheoryData<int, LabelDisplayMode, TaskbarEdge> DenseFootprintCases
    {
        get
        {
            var data = new TheoryData<int, LabelDisplayMode, TaskbarEdge>();

            foreach (var itemCount in new[] { 8, 16, 24, 32 })
            {
                foreach (var labelMode in Enum.GetValues<LabelDisplayMode>())
                {
                    foreach (var edge in Enum.GetValues<TaskbarEdge>())
                    {
                        data.Add(itemCount, labelMode, edge);
                    }
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(TierCases))]
    public void Calculate_PartitionsItemsWithoutOmission(
        int itemCount,
        int firstTierCapacity,
        int maxTier)
    {
        var result = FanLayoutCalculator.Calculate(
            itemCount,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus);

        Assert.Equal(itemCount, result.Items.Count);
        Assert.Equal(firstTierCapacity, result.Items.Count(item => item.Tier == 0));
        Assert.Equal(maxTier, result.Items.Max(item => item.Tier));
        Assert.All(result.Items, item => Assert.InRange(item.IconSizeDip, 44, 58));
        Assert.Equal(
            Enumerable.Range(0, itemCount),
            result.Items.Select(item => item.Index).Order());

        foreach (var item in result.Items)
        {
            var angleLimit = itemCount <= 7
                ? 42
                : item.Tier == 0
                    ? 38
                    : 44;

            Assert.InRange(Math.Abs(item.AngleDegrees), 0, angleLimit);
        }
    }

    [Theory]
    [MemberData(nameof(EverySupportedCount))]
    public void Calculate_ForEveryCount_RetainsEachItemAndUsesItsGeometryPhase(int itemCount)
    {
        var result = FanLayoutCalculator.Calculate(
            itemCount,
            TaskbarEdge.Bottom,
            LabelDisplayMode.Hidden);

        Assert.Equal(itemCount, result.Items.Count);
        Assert.Equal(itemCount, result.Items.Select(item => item.Index).Distinct().Count());

        var angleLimit = itemCount <= 7 ? 42 : 38;

        Assert.All(
            result.Items.Where(item => item.Tier == 0),
            item => Assert.InRange(Math.Abs(item.AngleDegrees), 0, angleLimit));
        Assert.All(
            result.Items.Where(item => item.Tier > 0),
            item => Assert.InRange(Math.Abs(item.AngleDegrees), 0, 44));
    }

    [Fact]
    public void Calculate_WithOneItem_UsesCenterlineAndBaseRadius()
    {
        var item = Assert.Single(
            FanLayoutCalculator.Calculate(
                1,
                TaskbarEdge.Bottom,
                LabelDisplayMode.Hidden).Items);

        Assert.Equal(0, item.AngleDegrees);
        Assert.Equal(240, item.RadiusDip);
        Assert.Equal(0, item.XDip);
        Assert.Equal(-240, item.YDip);
    }

    [Fact]
    public void Calculate_WithOneBottomHoverItem_PreservesOriginalNominalEnvelope()
    {
        var result = FanLayoutCalculator.Calculate(
            1,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus);
        var item = Assert.Single(result.Items);

        Assert.Equal(58, item.IconSizeDip);
        Assert.Equal(240, item.RadiusDip);
        Assert.Equal(90, result.VisualWidthDip);
        Assert.Equal(293, result.VisualHeightDip);
        Assert.Equal(45, result.PivotXOffsetDip);
        Assert.Equal(285, result.PivotYOffsetDip);
    }

    [Theory]
    [MemberData(nameof(FootprintCases))]
    public void CalculateForViewport_WithSingleItemNearNominalFit_RetainsFanAnchor(
        TaskbarEdge edge,
        LabelDisplayMode labelMode)
    {
        var nominal = FanLayoutCalculator.Calculate(1, edge, labelMode);
        var nominalItem = Assert.Single(nominal.Items);
        var availableWidthDip =
            edge is TaskbarEdge.Left or TaskbarEdge.Right
                ? nominal.VisualWidthDip - 0.1
                : 100;
        var availableHeightDip =
            edge is TaskbarEdge.Top or TaskbarEdge.Bottom
                ? nominal.VisualHeightDip - 0.1
                : 100;

        var result = FanLayoutCalculator.CalculateForViewport(
            1,
            edge,
            labelMode,
            availableWidthDip,
            availableHeightDip);
        var item = Assert.Single(result.Items);

        Assert.Equal(240, nominalItem.RadiusDip);
        AssertViewportFit(
            result,
            labelMode,
            edge,
            1,
            availableWidthDip,
            availableHeightDip);
        Assert.Equal(44, item.IconSizeDip);
        Assert.Equal(0, item.Tier);
        Assert.Equal(0, item.AngleDegrees);
        AssertClose(240, item.RadiusDip);
        Assert.True(GetForwardCoordinate(item, edge) > 0);
    }

    [Theory]
    [MemberData(nameof(FootprintCases))]
    public void CalculateForViewport_WithGenerousSingleItem_RetainsExactNominalGeometry(
        TaskbarEdge edge,
        LabelDisplayMode labelMode)
    {
        var nominal = FanLayoutCalculator.Calculate(1, edge, labelMode);
        var result = FanLayoutCalculator.CalculateForViewport(
            1,
            edge,
            labelMode,
            availableWidthDip: 2000,
            availableHeightDip: 2000);
        var nominalItem = Assert.Single(nominal.Items);
        var item = Assert.Single(result.Items);

        AssertViewportFit(result, labelMode, edge, 1, 2000, 2000);
        Assert.Equal(58, item.IconSizeDip);
        Assert.Equal(240, item.RadiusDip);
        Assert.Equal(nominalItem, item);
        Assert.Equal(nominal.PivotXOffsetDip, result.PivotXOffsetDip);
        Assert.Equal(nominal.PivotYOffsetDip, result.PivotYOffsetDip);
        Assert.Equal(nominal.VisualWidthDip, result.VisualWidthDip);
        Assert.Equal(nominal.VisualHeightDip, result.VisualHeightDip);

        if (labelMode == LabelDisplayMode.Hidden)
        {
            if (edge is TaskbarEdge.Left or TaskbarEdge.Right)
            {
                Assert.Equal(285, result.VisualWidthDip);
                Assert.Equal(74, result.VisualHeightDip);
            }
            else
            {
                Assert.Equal(74, result.VisualWidthDip);
                Assert.Equal(285, result.VisualHeightDip);
            }
        }
    }

    [Theory]
    [InlineData(7)]
    [InlineData(14)]
    [InlineData(24)]
    public void Calculate_WithDenseCounts_MaintainsSafeItemChords(int itemCount)
    {
        AssertSafeChords(itemCount, LabelDisplayMode.Hidden, 82);
        AssertSafeChords(itemCount, LabelDisplayMode.HoverOrFocus, 98);
        AssertSafeChords(itemCount, LabelDisplayMode.Always, 114);
    }

    [Theory]
    [MemberData(nameof(DenseFootprintCases))]
    public void Calculate_WithDenseCounts_SeparatesReservedAabbFootprints(
        int itemCount,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        var result = FanLayoutCalculator.Calculate(itemCount, edge, labelMode);

        Assert.All(result.Items, item => Assert.InRange(item.IconSizeDip, 44, 58));
        AssertNoNominalReservedFootprintOverlap(result, labelMode);
    }

    [Theory]
    [MemberData(nameof(FootprintCases))]
    public void Calculate_WithEightItems_StrictlyOrdersNominalTiersForward(
        TaskbarEdge edge,
        LabelDisplayMode labelMode)
    {
        var result = FanLayoutCalculator.Calculate(8, edge, labelMode);

        AssertUniformTierRadii(result);
        AssertStrictAnnularTierOrdering(result, edge);
    }

    [Theory]
    [MemberData(nameof(FootprintCases))]
    public void CalculateForViewport_WithGenerousSpace_StrictlyOrdersViewportTiersForward(
        TaskbarEdge edge,
        LabelDisplayMode labelMode)
    {
        var result = FanLayoutCalculator.CalculateForViewport(
            8,
            edge,
            labelMode,
            availableWidthDip: 2000,
            availableHeightDip: 2000);

        AssertViewportFit(result, labelMode, edge, 8, 2000, 2000);
        Assert.All(result.Items, item => Assert.Equal(44, item.IconSizeDip));
        AssertStrictAnnularTierOrdering(result, edge);
    }

    [Theory]
    [MemberData(nameof(FootprintCases))]
    public void Calculate_WithOneItem_UsesExactNominalSquareFootprintEnvelope(
        TaskbarEdge edge,
        LabelDisplayMode labelMode)
    {
        var result = FanLayoutCalculator.Calculate(1, edge, labelMode);
        var item = Assert.Single(result.Items);
        var footprintDip =
            DefaultIconSizeDip + GetLabelAdjustmentDip(labelMode);
        var halfFootprintDip = footprintDip / 2;
        var isHorizontalEdge =
            edge is TaskbarEdge.Top or TaskbarEdge.Bottom;
        var expectedWidthDip = isHorizontalEdge
            ? footprintDip + (2 * VisualEnvelopePaddingDip)
            : BaseRadiusDip
                + halfFootprintDip
                + (2 * VisualEnvelopePaddingDip);
        var expectedHeightDip = isHorizontalEdge
            ? BaseRadiusDip
                + halfFootprintDip
                + (2 * VisualEnvelopePaddingDip)
            : footprintDip + (2 * VisualEnvelopePaddingDip);
        var expectedPivotXOffsetDip = edge switch
        {
            TaskbarEdge.Bottom or TaskbarEdge.Top
                => halfFootprintDip + VisualEnvelopePaddingDip,
            TaskbarEdge.Left => VisualEnvelopePaddingDip,
            TaskbarEdge.Right
                => BaseRadiusDip
                    + halfFootprintDip
                    + VisualEnvelopePaddingDip,
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null)
        };
        var expectedPivotYOffsetDip = edge switch
        {
            TaskbarEdge.Bottom
                => BaseRadiusDip
                    + halfFootprintDip
                    + VisualEnvelopePaddingDip,
            TaskbarEdge.Top => VisualEnvelopePaddingDip,
            TaskbarEdge.Left or TaskbarEdge.Right
                => halfFootprintDip + VisualEnvelopePaddingDip,
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null)
        };

        Assert.Equal(DefaultIconSizeDip, item.IconSizeDip);
        Assert.Equal(BaseRadiusDip, item.RadiusDip);
        Assert.Equal(0, item.AngleDegrees);
        Assert.Equal(expectedWidthDip, result.VisualWidthDip);
        Assert.Equal(expectedHeightDip, result.VisualHeightDip);
        Assert.Equal(expectedPivotXOffsetDip, result.PivotXOffsetDip);
        Assert.Equal(expectedPivotYOffsetDip, result.PivotYOffsetDip);
        AssertEnvelopeContainsNominalReservedFootprints(result, labelMode);
    }

    [Theory]
    [MemberData(nameof(DenseFootprintCases))]
    public void CalculateForViewport_WithCompactDisplayArea_PreservesPlanAndSeparatesFootprints(
        int itemCount,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        var result = FanLayoutCalculator.CalculateForViewport(
            itemCount,
            edge,
            labelMode,
            availableWidthDip: 1280,
            availableHeightDip: 1700);

        AssertViewportFit(result, labelMode, edge, itemCount, 1280, 1700);
    }

    [Theory]
    [InlineData(LabelDisplayMode.Hidden)]
    [InlineData(LabelDisplayMode.HoverOrFocus)]
    [InlineData(LabelDisplayMode.Always)]
    public void CalculateForViewport_DenseItems_FitBottomAtTwoHundredPercent(
        LabelDisplayMode labelMode)
    {
        foreach (var itemCount in new[] { 24, 32 })
        {
            foreach (var availableHeightDip in new[] { 720d, 696d })
            {
                var result = FanLayoutCalculator.CalculateForViewport(
                    itemCount,
                    TaskbarEdge.Bottom,
                    labelMode,
                    availableWidthDip: 1232,
                    availableHeightDip);
                AssertViewportFit(
                    result,
                    labelMode,
                    TaskbarEdge.Bottom,
                    itemCount,
                    1232,
                    availableHeightDip);

                if (labelMode == LabelDisplayMode.Always
                    && availableHeightDip == 696)
                {
                    Assert.All(
                        result.Items,
                        item => Assert.InRange(item.IconSizeDip, 44, 58));
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(TaskbarEdges))]
    public void CalculateForViewport_WithEightItems_UsesFittingTierGeometry(
        TaskbarEdge edge)
    {
        foreach (var labelMode in Enum.GetValues<LabelDisplayMode>())
        {
            var result = FanLayoutCalculator.CalculateForViewport(
                itemCount: 8,
                edge,
                labelMode,
                availableWidthDip: 800,
                availableHeightDip: 900);

            AssertViewportFit(result, labelMode, edge, 8, 800, 900);

            if (UsesUniformTierRadii(result))
            {
                AssertUniformTierRadii(result);
            }
            else
            {
                AssertTightTierRows(result, labelMode, edge);
            }
        }
    }

    [Theory]
    [InlineData(TaskbarEdge.Bottom, 600, 300)]
    [InlineData(TaskbarEdge.Top, 600, 300)]
    [InlineData(TaskbarEdge.Left, 300, 600)]
    [InlineData(TaskbarEdge.Right, 300, 600)]
    public void CalculateForViewport_EightItems_KeepsOuterTiersForward(
        TaskbarEdge edge,
        double availableWidthDip,
        double availableHeightDip)
    {
        var result = FanLayoutCalculator.CalculateForViewport(
            8,
            edge,
            LabelDisplayMode.Hidden,
            availableWidthDip,
            availableHeightDip);

        AssertViewportFit(
            result,
            LabelDisplayMode.Hidden,
            edge,
            8,
            availableWidthDip,
            availableHeightDip);
        if (UsesUniformTierRadii(result))
        {
            AssertUniformTierRadii(result);
        }
        else
        {
            AssertTightTierRows(result, LabelDisplayMode.Hidden, edge);
        }

        Assert.All(result.Items, item => Assert.Equal(44, item.IconSizeDip));
        AssertAnnularTierOrdering(result, edge);
    }

    [Fact]
    public void CalculateForViewport_ThirtyTwoItems_ViewportGrowthRetainsIconSize()
    {
        const double smallerWidthDip = 591;
        const double smallerHeightDip = 421;
        const double largerWidthDip = 592;
        const double largerHeightDip = 422;

        var smaller = FanLayoutCalculator.CalculateForViewport(
            32,
            TaskbarEdge.Bottom,
            LabelDisplayMode.Hidden,
            smallerWidthDip,
            smallerHeightDip);
        var larger = FanLayoutCalculator.CalculateForViewport(
            32,
            TaskbarEdge.Bottom,
            LabelDisplayMode.Hidden,
            largerWidthDip,
            largerHeightDip);

        AssertViewportFit(
            smaller,
            LabelDisplayMode.Hidden,
            TaskbarEdge.Bottom,
            32,
            smallerWidthDip,
            smallerHeightDip);
        AssertViewportFit(
            smaller,
            LabelDisplayMode.Hidden,
            TaskbarEdge.Bottom,
            32,
            largerWidthDip,
            largerHeightDip);
        AssertViewportFit(
            larger,
            LabelDisplayMode.Hidden,
            TaskbarEdge.Bottom,
            32,
            largerWidthDip,
            largerHeightDip);
        Assert.True(
            larger.Items[0].IconSizeDip >= smaller.Items[0].IconSizeDip,
            $"Growing 591 x 421 to 592 x 422 reduced icon size from " +
            $"{smaller.Items[0].IconSizeDip:0.###} to " +
            $"{larger.Items[0].IconSizeDip:0.###} DIP.");
    }

    [Theory]
    [MemberData(nameof(FootprintCases))]
    public void CalculateForViewport_ViewportGrowthDoesNotReduceIconSize(
        TaskbarEdge edge,
        LabelDisplayMode labelMode)
    {
        var labelAdjustment = labelMode switch
        {
            LabelDisplayMode.Hidden => 0,
            LabelDisplayMode.HoverOrFocus => 16,
            LabelDisplayMode.Always => 32,
            _ => throw new ArgumentOutOfRangeException(nameof(labelMode), labelMode, null)
        };
        var smallerLateralExtentDip = 591;
        var smallerForwardExtentDip = 421 + labelAdjustment;
        var (smallerWidthDip, smallerHeightDip) =
            edge is TaskbarEdge.Left or TaskbarEdge.Right
                ? (smallerForwardExtentDip, smallerLateralExtentDip)
                : (smallerLateralExtentDip, smallerForwardExtentDip);
        var smaller = FanLayoutCalculator.CalculateForViewport(
            32,
            edge,
            labelMode,
            smallerWidthDip,
            smallerHeightDip);
        var larger = FanLayoutCalculator.CalculateForViewport(
            32,
            edge,
            labelMode,
            smallerWidthDip + 1,
            smallerHeightDip + 1);

        AssertViewportFit(
            smaller,
            labelMode,
            edge,
            32,
            smallerWidthDip,
            smallerHeightDip);
        AssertViewportFit(
            smaller,
            labelMode,
            edge,
            32,
            smallerWidthDip + 1,
            smallerHeightDip + 1);
        AssertViewportFit(
            larger,
            labelMode,
            edge,
            32,
            smallerWidthDip + 1,
            smallerHeightDip + 1);
        Assert.True(
            larger.Items[0].IconSizeDip >= smaller.Items[0].IconSizeDip,
            $"Growing the viewport reduced icon size from " +
            $"{smaller.Items[0].IconSizeDip:0.###} to " +
            $"{larger.Items[0].IconSizeDip:0.###} DIP for {edge}/{labelMode}.");
    }

    [Theory]
    [InlineData(LabelDisplayMode.Hidden)]
    [InlineData(LabelDisplayMode.HoverOrFocus)]
    [InlineData(LabelDisplayMode.Always)]
    public void CalculateForViewport_WithThirtyTwoItems_FitsSideAtTwoHundredPercent(
        LabelDisplayMode labelMode)
    {
        foreach (var edge in new[] { TaskbarEdge.Left, TaskbarEdge.Right })
        {
            var result = FanLayoutCalculator.CalculateForViewport(
                32,
                edge,
                labelMode,
                availableWidthDip: 1232,
                availableHeightDip: 720);

            AssertViewportFit(result, labelMode, edge, 32, 1232, 720);
        }
    }

    [Theory]
    [InlineData(0, 540)]
    [InlineData(960, 0)]
    [InlineData(-1, 540)]
    [InlineData(960, -1)]
    [InlineData(double.NaN, 540)]
    [InlineData(960, double.PositiveInfinity)]
    public void CalculateForViewport_WithInvalidDimensions_Throws(
        double availableWidthDip,
        double availableHeightDip)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FanLayoutCalculator.CalculateForViewport(
                32,
                TaskbarEdge.Bottom,
                LabelDisplayMode.Always,
                availableWidthDip,
                availableHeightDip));
    }

    [Fact]
    public void CalculateForViewport_WhenNoAllowedLayoutFits_ThrowsWithMeasuredMinimum()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            FanLayoutCalculator.CalculateForViewport(
                32,
                TaskbarEdge.Bottom,
                LabelDisplayMode.Always,
                availableWidthDip: 100,
                availableHeightDip: 100));

        Assert.Contains("cannot fit", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("44", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CalculateForViewport_EightItemBottomHover_FitsImmediatelyAboveCompactMinimum()
    {
        const double availableWidthDip = 545.095231003972;
        const double availableHeightDip = 297.165890624769;

        var result = FanLayoutCalculator.CalculateForViewport(
            8,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            availableWidthDip,
            availableHeightDip);

        AssertViewportFit(
            result,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            8,
            availableWidthDip,
            availableHeightDip);
    }

    [Theory]
    [InlineData(TaskbarEdge.Bottom, LabelDisplayMode.Hidden, 280.0010005, 222.794580061224)]
    [InlineData(TaskbarEdge.Bottom, LabelDisplayMode.HoverOrFocus, 280.0010005, 246.794580061224)]
    [InlineData(TaskbarEdge.Bottom, LabelDisplayMode.Always, 280.0010005, 270.794580061224)]
    [InlineData(TaskbarEdge.Top, LabelDisplayMode.Hidden, 280.0010005, 222.794580061224)]
    [InlineData(TaskbarEdge.Top, LabelDisplayMode.HoverOrFocus, 280.0010005, 246.794580061224)]
    [InlineData(TaskbarEdge.Top, LabelDisplayMode.Always, 280.0010005, 270.794580061224)]
    [InlineData(TaskbarEdge.Left, LabelDisplayMode.Hidden, 222.794580061224, 280.0010005)]
    [InlineData(TaskbarEdge.Left, LabelDisplayMode.HoverOrFocus, 246.794580061224, 280.0010005)]
    [InlineData(TaskbarEdge.Left, LabelDisplayMode.Always, 270.794580061224, 280.0010005)]
    [InlineData(TaskbarEdge.Right, LabelDisplayMode.Hidden, 222.794580061224, 280.0010005)]
    [InlineData(TaskbarEdge.Right, LabelDisplayMode.HoverOrFocus, 246.794580061224, 280.0010005)]
    [InlineData(TaskbarEdge.Right, LabelDisplayMode.Always, 270.794580061224, 280.0010005)]
    public void CalculateForViewport_EightItems_FitImmediatelyAboveTightMinimum(
        TaskbarEdge edge,
        LabelDisplayMode labelMode,
        double availableWidthDip,
        double availableHeightDip)
    {
        var result = FanLayoutCalculator.CalculateForViewport(
            8,
            edge,
            labelMode,
            availableWidthDip,
            availableHeightDip);

        AssertViewportFit(
            result,
            labelMode,
            edge,
            8,
            availableWidthDip,
            availableHeightDip);
        Assert.All(result.Items, item => Assert.Equal(44, item.IconSizeDip));
        AssertTightTierRows(
            result,
            labelMode,
            edge);
    }

    [Fact]
    public void CalculateForViewport_EightItemBottomHover_AroundCompactBoundary_UsesMonotonicGeometry()
    {
        const double compactWidthDip = 545.094231003972;
        const double compactHeightDip = 297.164890624769;
        double? previousWidth = null;
        double? previousHeight = null;

        foreach (var increment in new[] { 0.001, 0.01, 0.1, 1, 10 })
        {
            var availableWidthDip = compactWidthDip + increment;
            var availableHeightDip = compactHeightDip + increment;
            var result = FanLayoutCalculator.CalculateForViewport(
                8,
                TaskbarEdge.Bottom,
                LabelDisplayMode.HoverOrFocus,
                availableWidthDip,
                availableHeightDip);

            AssertViewportFit(
                result,
                LabelDisplayMode.HoverOrFocus,
                TaskbarEdge.Bottom,
                8,
                availableWidthDip,
                availableHeightDip);

            if (previousWidth is not null)
            {
                Assert.True(result.VisualWidthDip + 1e-8 >= previousWidth);
                Assert.True(result.VisualHeightDip + 1e-8 >= previousHeight);
            }

            previousWidth = result.VisualWidthDip;
            previousHeight = result.VisualHeightDip;
        }
    }

    [Fact]
    public void CalculateForViewport_EightItemBottomAlways_HeightGrowthUsesStableMinimumFallback()
    {
        const double availableWidthDip = 580;
        var shorter = FanLayoutCalculator.CalculateForViewport(
            8,
            TaskbarEdge.Bottom,
            LabelDisplayMode.Always,
            availableWidthDip,
            availableHeightDip: 560);
        var taller = FanLayoutCalculator.CalculateForViewport(
            8,
            TaskbarEdge.Bottom,
            LabelDisplayMode.Always,
            availableWidthDip,
            availableHeightDip: 565);

        AssertViewportFit(
            shorter,
            LabelDisplayMode.Always,
            TaskbarEdge.Bottom,
            8,
            availableWidthDip,
            560);
        AssertViewportFit(
            taller,
            LabelDisplayMode.Always,
            TaskbarEdge.Bottom,
            8,
            availableWidthDip,
            565);
        Assert.All(shorter.Items, item => Assert.Equal(44, item.IconSizeDip));
        Assert.All(taller.Items, item => Assert.Equal(44, item.IconSizeDip));
        Assert.True(
            taller.VisualWidthDip + 1e-8 >= shorter.VisualWidthDip,
            $"Growing height contracted width from " +
            $"{shorter.VisualWidthDip:0.########} to " +
            $"{taller.VisualWidthDip:0.########} DIP.");
        Assert.True(
            taller.VisualHeightDip + 1e-8 >= shorter.VisualHeightDip,
            $"Growing height contracted height from " +
            $"{shorter.VisualHeightDip:0.########} to " +
            $"{taller.VisualHeightDip:0.########} DIP.");
    }

    [Fact]
    public void CalculateForViewport_EightItemBottomHover_FittedRadiiStayWithinNominal44TierCaps()
    {
        const double availableWidthDip = 580;
        const double availableHeightDip = 480;
        const double innerTierChordDip = 98;
        var innerTierNominal44RadiusCapDip =
            innerTierChordDip
            / (2 * Math.Sin(7.6 * Math.PI / 180));
        var outerTierNominal44RadiusCapDip =
            innerTierNominal44RadiusCapDip + 108;
        var result = FanLayoutCalculator.CalculateForViewport(
            8,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            availableWidthDip,
            availableHeightDip);

        AssertViewportFit(
            result,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            8,
            availableWidthDip,
            availableHeightDip);
        Assert.All(result.Items, item => Assert.Equal(44, item.IconSizeDip));

        foreach (var item in result.Items)
        {
            var nominal44RadiusCapDip = item.Tier == 0
                ? innerTierNominal44RadiusCapDip
                : outerTierNominal44RadiusCapDip;

            Assert.InRange(
                item.RadiusDip,
                double.Epsilon,
                nominal44RadiusCapDip + 1e-8);
        }
    }

    [Fact]
    public void CalculateForViewport_SixteenItemBottomHover_WidthBoundary_DoesNotContract()
    {
        const double priorWidthDip = 400;
        const double laterWidthDip = 400.001;
        const double availableHeightDip = 340;
        const double toleranceDip = 1e-8;
        var prior = FanLayoutCalculator.CalculateForViewport(
            16,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            priorWidthDip,
            availableHeightDip);
        var later = FanLayoutCalculator.CalculateForViewport(
            16,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            laterWidthDip,
            availableHeightDip);

        AssertViewportFit(
            prior,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            16,
            priorWidthDip,
            availableHeightDip);
        AssertViewportFit(
            later,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            16,
            laterWidthDip,
            availableHeightDip);
        Assert.All(prior.Items, item => Assert.Equal(44, item.IconSizeDip));
        Assert.All(later.Items, item => Assert.Equal(44, item.IconSizeDip));
        Assert.True(
            later.Items[0].IconSizeDip + toleranceDip >= prior.Items[0].IconSizeDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} reduced icon size from " +
            $"{prior.Items[0].IconSizeDip:0.###} to " +
            $"{later.Items[0].IconSizeDip:0.###} DIP.");
        Assert.True(
            later.VisualWidthDip + toleranceDip >= prior.VisualWidthDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} contracted width from " +
            $"{prior.VisualWidthDip:0.########} to " +
            $"{later.VisualWidthDip:0.########} DIP.");
        Assert.True(
            later.VisualHeightDip + toleranceDip >= prior.VisualHeightDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} contracted height from " +
            $"{prior.VisualHeightDip:0.########} to " +
            $"{later.VisualHeightDip:0.########} DIP.");
    }

    [Theory]
    [InlineData(339.99)]
    [InlineData(340)]
    [InlineData(340.01)]
    public void CalculateForViewport_SixteenItemBottomHover_WidthSweep_DoesNotContract(
        double availableHeightDip)
    {
        const double toleranceDip = 1e-8;
        FanLayoutResult? previous = null;

        foreach (var availableWidthDip in new[] { 399.99, 400, 400.001, 400.01 })
        {
            var result = FanLayoutCalculator.CalculateForViewport(
                16,
                TaskbarEdge.Bottom,
                LabelDisplayMode.HoverOrFocus,
                availableWidthDip,
                availableHeightDip);

            AssertViewportFit(
                result,
                LabelDisplayMode.HoverOrFocus,
                TaskbarEdge.Bottom,
                16,
                availableWidthDip,
                availableHeightDip);
            Assert.All(result.Items, item => Assert.Equal(44, item.IconSizeDip));

            if (previous is not null)
            {
                Assert.True(
                    result.Items[0].IconSizeDip + toleranceDip >= previous.Items[0].IconSizeDip,
                    $"Growing width at height {availableHeightDip:0.###} reduced icon size " +
                    $"from {previous.Items[0].IconSizeDip:0.###} to " +
                    $"{result.Items[0].IconSizeDip:0.###} DIP.");
                Assert.True(
                    result.VisualWidthDip + toleranceDip >= previous.VisualWidthDip,
                    $"Growing width at height {availableHeightDip:0.###} contracted width " +
                    $"from {previous.VisualWidthDip:0.########} to " +
                    $"{result.VisualWidthDip:0.########} DIP.");
                Assert.True(
                    result.VisualHeightDip + toleranceDip >= previous.VisualHeightDip,
                    $"Growing width at height {availableHeightDip:0.###} contracted height " +
                    $"from {previous.VisualHeightDip:0.########} to " +
                    $"{result.VisualHeightDip:0.########} DIP.");
            }

            previous = result;
        }
    }

    [Theory]
    [InlineData(399.99)]
    [InlineData(400)]
    [InlineData(400.001)]
    [InlineData(400.01)]
    public void CalculateForViewport_SixteenItemBottomHover_HeightSweep_DoesNotContract(
        double availableWidthDip)
    {
        const double toleranceDip = 1e-8;
        FanLayoutResult? previous = null;

        foreach (var availableHeightDip in new[] { 339.99, 340, 340.01 })
        {
            var result = FanLayoutCalculator.CalculateForViewport(
                16,
                TaskbarEdge.Bottom,
                LabelDisplayMode.HoverOrFocus,
                availableWidthDip,
                availableHeightDip);

            AssertViewportFit(
                result,
                LabelDisplayMode.HoverOrFocus,
                TaskbarEdge.Bottom,
                16,
                availableWidthDip,
                availableHeightDip);
            Assert.All(result.Items, item => Assert.Equal(44, item.IconSizeDip));

            if (previous is not null)
            {
                Assert.True(
                    result.Items[0].IconSizeDip + toleranceDip >= previous.Items[0].IconSizeDip,
                    $"Growing height at width {availableWidthDip:0.###} reduced icon size " +
                    $"from {previous.Items[0].IconSizeDip:0.###} to " +
                    $"{result.Items[0].IconSizeDip:0.###} DIP.");
                Assert.True(
                    result.VisualWidthDip + toleranceDip >= previous.VisualWidthDip,
                    $"Growing height at width {availableWidthDip:0.###} contracted width " +
                    $"from {previous.VisualWidthDip:0.########} to " +
                    $"{result.VisualWidthDip:0.########} DIP.");
                Assert.True(
                    result.VisualHeightDip + toleranceDip >= previous.VisualHeightDip,
                    $"Growing height at width {availableWidthDip:0.###} contracted height " +
                    $"from {previous.VisualHeightDip:0.########} to " +
                    $"{result.VisualHeightDip:0.########} DIP.");
            }

            previous = result;
        }
    }

    [Fact]
    public void CalculateForViewport_SixteenItemBottomHover_RetainsMinimumFallbackUntilNominalDominates()
    {
        const double availableHeightDip = 320;
        const double toleranceDip = 1e-8;
        var prior = FanLayoutCalculator.CalculateForViewport(
            16,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            availableWidthDip: 380,
            availableHeightDip);
        var later = FanLayoutCalculator.CalculateForViewport(
            16,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            availableWidthDip: 390,
            availableHeightDip);

        AssertViewportFit(
            prior,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            16,
            380,
            availableHeightDip);
        AssertViewportFit(
            later,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            16,
            390,
            availableHeightDip);
        Assert.All(prior.Items, item => Assert.Equal(44, item.IconSizeDip));
        Assert.All(later.Items, item => Assert.Equal(44, item.IconSizeDip));
        Assert.True(later.VisualWidthDip + toleranceDip >= prior.VisualWidthDip);
        Assert.True(later.VisualHeightDip + toleranceDip >= prior.VisualHeightDip);
    }

    [Fact]
    public void CalculateForViewport_EightItemBottomHidden_WidthBoundary_DoesNotCollapseHeight()
    {
        const double priorWidthDip = 560.687;
        const double laterWidthDip = 560.688;
        const double availableHeightDip = 480;
        const double toleranceDip = 1e-8;
        var prior = FanLayoutCalculator.CalculateForViewport(
            8,
            TaskbarEdge.Bottom,
            LabelDisplayMode.Hidden,
            priorWidthDip,
            availableHeightDip);
        var later = FanLayoutCalculator.CalculateForViewport(
            8,
            TaskbarEdge.Bottom,
            LabelDisplayMode.Hidden,
            laterWidthDip,
            availableHeightDip);

        AssertViewportFit(
            prior,
            LabelDisplayMode.Hidden,
            TaskbarEdge.Bottom,
            8,
            priorWidthDip,
            availableHeightDip);
        AssertViewportFit(
            prior,
            LabelDisplayMode.Hidden,
            TaskbarEdge.Bottom,
            8,
            laterWidthDip,
            availableHeightDip);
        AssertViewportFit(
            later,
            LabelDisplayMode.Hidden,
            TaskbarEdge.Bottom,
            8,
            laterWidthDip,
            availableHeightDip);
        Assert.True(
            later.Items[0].IconSizeDip + toleranceDip >= prior.Items[0].IconSizeDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} reduced icon size from " +
            $"{prior.Items[0].IconSizeDip:0.###} to " +
            $"{later.Items[0].IconSizeDip:0.###} DIP.");
        Assert.True(
            later.VisualWidthDip + toleranceDip >= prior.VisualWidthDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} collapsed width from " +
            $"{prior.VisualWidthDip:0.########} to " +
            $"{later.VisualWidthDip:0.########} DIP.");
        Assert.True(
            later.VisualHeightDip + toleranceDip >= prior.VisualHeightDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} collapsed height from " +
            $"{prior.VisualHeightDip:0.########} to " +
            $"{later.VisualHeightDip:0.########} DIP.");
    }

    [Fact]
    public void CalculateForViewport_EightItemBottomHover_HeightGrowth_DoesNotCollapseEnvelope()
    {
        const double availableWidthDip = 1000;
        const double priorHeightDip = 312.5;
        const double laterHeightDip = 315;
        const double toleranceDip = 1e-8;
        var prior = FanLayoutCalculator.CalculateForViewport(
            8,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            availableWidthDip,
            priorHeightDip);
        var later = FanLayoutCalculator.CalculateForViewport(
            8,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            availableWidthDip,
            laterHeightDip);

        AssertViewportFit(
            prior,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            8,
            availableWidthDip,
            priorHeightDip);
        AssertViewportFit(
            later,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            8,
            availableWidthDip,
            laterHeightDip);
        Assert.True(
            later.Items[0].IconSizeDip + toleranceDip >= prior.Items[0].IconSizeDip,
            $"Growing height from {priorHeightDip:0.###} to " +
            $"{laterHeightDip:0.###} reduced icon size from " +
            $"{prior.Items[0].IconSizeDip:0.###} to " +
            $"{later.Items[0].IconSizeDip:0.###} DIP.");
        Assert.True(
            later.VisualWidthDip + toleranceDip >= prior.VisualWidthDip,
            $"Growing height from {priorHeightDip:0.###} to " +
            $"{laterHeightDip:0.###} collapsed width from " +
            $"{prior.VisualWidthDip:0.########} to " +
            $"{later.VisualWidthDip:0.########} DIP.");
        Assert.True(
            later.VisualHeightDip + toleranceDip >= prior.VisualHeightDip,
            $"Growing height from {priorHeightDip:0.###} to " +
            $"{laterHeightDip:0.###} collapsed height from " +
            $"{prior.VisualHeightDip:0.########} to " +
            $"{later.VisualHeightDip:0.########} DIP.");
    }

    [Theory]
    [InlineData(7, 530, 535)]
    [InlineData(8, 560, 565)]
    public void CalculateForViewport_BottomHoverWidthGrowth_DoesNotCollapseEnvelope(
        int itemCount,
        double priorWidthDip,
        double laterWidthDip)
    {
        const double availableHeightDip = 350;
        const double toleranceDip = 1e-8;
        var prior = FanLayoutCalculator.CalculateForViewport(
            itemCount,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            priorWidthDip,
            availableHeightDip);
        var later = FanLayoutCalculator.CalculateForViewport(
            itemCount,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            laterWidthDip,
            availableHeightDip);

        AssertViewportFit(
            prior,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            itemCount,
            priorWidthDip,
            availableHeightDip);
        AssertViewportFit(
            later,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            itemCount,
            laterWidthDip,
            availableHeightDip);

        if (itemCount <= 7)
        {
            AssertUniformTierRadii(prior);
            AssertUniformTierRadii(later);
        }
        else
        {
            AssertTightTierRows(
                prior,
                LabelDisplayMode.HoverOrFocus,
                TaskbarEdge.Bottom);
            AssertTightTierRows(
                later,
                LabelDisplayMode.HoverOrFocus,
                TaskbarEdge.Bottom);
        }

        Assert.True(
            later.Items[0].IconSizeDip + toleranceDip >= prior.Items[0].IconSizeDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} for {itemCount} items reduced icon size from " +
            $"{prior.Items[0].IconSizeDip:0.###} to " +
            $"{later.Items[0].IconSizeDip:0.###} DIP.");
        Assert.True(
            later.VisualWidthDip + toleranceDip >= prior.VisualWidthDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} for {itemCount} items collapsed width from " +
            $"{prior.VisualWidthDip:0.########} to " +
            $"{later.VisualWidthDip:0.########} DIP.");
        Assert.True(
            later.VisualHeightDip + toleranceDip >= prior.VisualHeightDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} for {itemCount} items collapsed height from " +
            $"{prior.VisualHeightDip:0.########} to " +
            $"{later.VisualHeightDip:0.########} DIP.");
        Assert.All(prior.Items, item => Assert.Equal(44, item.IconSizeDip));
        Assert.All(later.Items, item => Assert.Equal(44, item.IconSizeDip));
    }

    [Fact]
    public void CalculateForViewport_SevenItemBottomHover_WidthGrowth_DoesNotCollapseEnvelope()
    {
        const double priorWidthDip = 640;
        const double laterWidthDip = 645;
        const double availableHeightDip = 420;
        const double toleranceDip = 1e-8;
        var prior = FanLayoutCalculator.CalculateForViewport(
            7,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            priorWidthDip,
            availableHeightDip);
        var later = FanLayoutCalculator.CalculateForViewport(
            7,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            laterWidthDip,
            availableHeightDip);

        AssertViewportFit(
            prior,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            7,
            priorWidthDip,
            availableHeightDip);
        AssertViewportFit(
            later,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            7,
            laterWidthDip,
            availableHeightDip);
        Assert.True(
            later.Items[0].IconSizeDip >= prior.Items[0].IconSizeDip,
            $"Growing width reduced icon size from " +
            $"{prior.Items[0].IconSizeDip:0.###} to " +
            $"{later.Items[0].IconSizeDip:0.###} DIP.");
        Assert.True(
            later.VisualWidthDip + toleranceDip >= prior.VisualWidthDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} collapsed width from " +
            $"{prior.VisualWidthDip:0.########} to " +
            $"{later.VisualWidthDip:0.########} DIP.");
        Assert.True(
            later.VisualHeightDip + toleranceDip >= prior.VisualHeightDip,
            $"Growing width from {priorWidthDip:0.###} to " +
            $"{laterWidthDip:0.###} collapsed height from " +
            $"{prior.VisualHeightDip:0.########} to " +
            $"{later.VisualHeightDip:0.########} DIP.");
    }

    [Fact]
    public void CalculateForViewport_SevenItemBottomHover_HeightGrowth_DoesNotCollapseEnvelope()
    {
        const double availableWidthDip = 640;
        const double priorHeightDip = 455;
        const double laterHeightDip = 456;
        const double toleranceDip = 1e-8;
        var prior = FanLayoutCalculator.CalculateForViewport(
            7,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            availableWidthDip,
            priorHeightDip);
        var later = FanLayoutCalculator.CalculateForViewport(
            7,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus,
            availableWidthDip,
            laterHeightDip);

        AssertViewportFit(
            prior,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            7,
            availableWidthDip,
            priorHeightDip);
        AssertViewportFit(
            later,
            LabelDisplayMode.HoverOrFocus,
            TaskbarEdge.Bottom,
            7,
            availableWidthDip,
            laterHeightDip);
        Assert.True(
            later.Items[0].IconSizeDip + toleranceDip >= prior.Items[0].IconSizeDip,
            $"Growing height from {priorHeightDip:0.###} to " +
            $"{laterHeightDip:0.###} reduced icon size from " +
            $"{prior.Items[0].IconSizeDip:0.###} to " +
            $"{later.Items[0].IconSizeDip:0.###} DIP.");
        Assert.True(
            later.VisualWidthDip + toleranceDip >= prior.VisualWidthDip,
            $"Growing height from {priorHeightDip:0.###} to " +
            $"{laterHeightDip:0.###} collapsed width from " +
            $"{prior.VisualWidthDip:0.########} to " +
            $"{later.VisualWidthDip:0.########} DIP.");
        Assert.True(
            later.VisualHeightDip + toleranceDip >= prior.VisualHeightDip,
            $"Growing height from {priorHeightDip:0.###} to " +
            $"{laterHeightDip:0.###} collapsed height from " +
            $"{prior.VisualHeightDip:0.########} to " +
            $"{later.VisualHeightDip:0.########} DIP.");
    }

    [Fact]
    public void CalculateForViewport_WithGenerousSpace_PreservesStableGeometry()
    {
        const int itemCount = 32;
        const TaskbarEdge edge = TaskbarEdge.Left;
        const LabelDisplayMode labelMode = LabelDisplayMode.Always;
        var result = FanLayoutCalculator.CalculateForViewport(
            itemCount,
            edge,
            labelMode,
            availableWidthDip: 2000,
            availableHeightDip: 2000);

        AssertViewportFit(result, labelMode, edge, itemCount, 2000, 2000);
        Assert.Equal(
            Enumerable.Range(0, itemCount),
            result.Items.Select(item => item.Index));
        Assert.All(
            result.Items,
            item => Assert.Equal(DefaultIconSizeDip, item.IconSizeDip));
        Assert.All(
            result.Items,
            item => Assert.InRange(
                Math.Abs(item.AngleDegrees),
                0,
                item.Tier == 0 ? 38 : 44));
        AssertStrictAnnularTierOrdering(result, edge);
    }

    [Theory]
    [MemberData(nameof(TaskbarEdges))]
    public void Calculate_PlacesItemsOnTheInteriorSideOfEachTaskbarEdge(TaskbarEdge edge)
    {
        var result = FanLayoutCalculator.Calculate(
            3,
            edge,
            LabelDisplayMode.HoverOrFocus);

        Assert.All(result.Items, item =>
        {
            AssertClose(
                item.RadiusDip,
                Math.Sqrt((item.XDip * item.XDip) + (item.YDip * item.YDip)));

            switch (edge)
            {
                case TaskbarEdge.Bottom:
                    Assert.InRange(item.YDip, double.NegativeInfinity, 0);
                    break;
                case TaskbarEdge.Top:
                    Assert.InRange(item.YDip, 0, double.PositiveInfinity);
                    break;
                case TaskbarEdge.Left:
                    Assert.InRange(item.XDip, 0, double.PositiveInfinity);
                    break;
                case TaskbarEdge.Right:
                    Assert.InRange(item.XDip, double.NegativeInfinity, 0);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(edge), edge, null);
            }
        });
    }

    [Theory]
    [InlineData(LabelDisplayMode.Hidden)]
    [InlineData(LabelDisplayMode.HoverOrFocus)]
    [InlineData(LabelDisplayMode.Always)]
    public void Calculate_EnvelopeContainsIconAndReservedLabelExtents(
        LabelDisplayMode labelMode)
    {
        foreach (var edge in Enum.GetValues<TaskbarEdge>())
        {
            var result = FanLayoutCalculator.Calculate(24, edge, labelMode);
            var (footprintWidth, footprintHeight) = GetNominalReservedFootprint(
                result.Items[0].IconSizeDip,
                labelMode);
            var minimumX = Math.Min(0, result.Items.Min(
                item => item.XDip - (footprintWidth / 2)));
            var maximumX = Math.Max(0, result.Items.Max(
                item => item.XDip + (footprintWidth / 2)));
            var minimumY = Math.Min(0, result.Items.Min(
                item => item.YDip - (footprintHeight / 2)));
            var maximumY = Math.Max(0, result.Items.Max(
                item => item.YDip + (footprintHeight / 2)));

            Assert.True(result.VisualWidthDip > 0);
            Assert.True(result.VisualHeightDip > 0);
            Assert.InRange(result.PivotXOffsetDip, 0, result.VisualWidthDip);
            Assert.InRange(result.PivotYOffsetDip, 0, result.VisualHeightDip);
            AssertClose(-minimumX + 8, result.PivotXOffsetDip);
            AssertClose(-minimumY + 8, result.PivotYOffsetDip);
            AssertClose(maximumX - minimumX + 16, result.VisualWidthDip);
            AssertClose(maximumY - minimumY + 16, result.VisualHeightDip);

            foreach (var item in result.Items)
            {
                var x = result.PivotXOffsetDip + item.XDip;
                var y = result.PivotYOffsetDip + item.YDip;
                var (width, height) = GetNominalReservedFootprint(
                    item.IconSizeDip,
                    labelMode);

                Assert.InRange(x - (width / 2), 0, result.VisualWidthDip);
                Assert.InRange(x + (width / 2), 0, result.VisualWidthDip);
                Assert.InRange(y - (height / 2), 0, result.VisualHeightDip);
                Assert.InRange(y + (height / 2), 0, result.VisualHeightDip);
            }
        }
    }

    [Theory]
    [MemberData(nameof(TaskbarEdges))]
    public void Calculate_WithEmptyGroup_ReturnsNoticeCardEnvelope(TaskbarEdge edge)
    {
        var result = FanLayoutCalculator.Calculate(0, edge, LabelDisplayMode.HoverOrFocus);

        Assert.Empty(result.Items);
        Assert.True(result.NoticeCardRequired);
        Assert.True(result.VisualWidthDip > 0);
        Assert.True(result.VisualHeightDip > 0);
        Assert.InRange(result.PivotXOffsetDip, 0, result.VisualWidthDip);
        Assert.InRange(result.PivotYOffsetDip, 0, result.VisualHeightDip);
    }

    [Fact]
    public void Calculate_WithNegativeItemCount_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FanLayoutCalculator.Calculate(
                -1,
                TaskbarEdge.Bottom,
                LabelDisplayMode.HoverOrFocus));
    }

    private static void AssertSafeChords(
        int itemCount,
        LabelDisplayMode labelMode,
        double minimumChordDip)
    {
        var result = FanLayoutCalculator.Calculate(itemCount, TaskbarEdge.Bottom, labelMode);

        for (var left = 0; left < result.Items.Count; left++)
        {
            for (var right = left + 1; right < result.Items.Count; right++)
            {
                var x = result.Items[right].XDip - result.Items[left].XDip;
                var y = result.Items[right].YDip - result.Items[left].YDip;
                var distance = Math.Sqrt((x * x) + (y * y));

                Assert.InRange(distance, minimumChordDip - 1e-8, double.PositiveInfinity);
            }
        }
    }

    private static void AssertViewportFit(
        FanLayoutResult result,
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        int itemCount,
        double availableWidthDip,
        double availableHeightDip)
    {
        var nominal = FanLayoutCalculator.Calculate(itemCount, edge, labelMode);

        Assert.Equal(itemCount, result.Items.Count);
        Assert.Equal(nominal.Items.Count, result.Items.Count);
        Assert.All(
            result.Items,
            item => Assert.True(
                item.IconSizeDip is 44 or 58,
                $"Viewport fallback used unsupported icon size " +
                $"{item.IconSizeDip:0.###} DIP."));
        Assert.InRange(result.VisualWidthDip, 0, availableWidthDip);
        Assert.InRange(result.VisualHeightDip, 0, availableHeightDip);
        AssertPreservesPlanWithinTierCaps(nominal, result);
        AssertPerItemPolarGeometryAndInteriorSide(result, edge);
        AssertNoReservedFootprintOverlap(result, labelMode, edge);
        AssertEnvelopeContainsReservedFootprints(result, labelMode, edge);
    }

    private static void AssertPreservesPlanWithinTierCaps(
        FanLayoutResult nominal,
        FanLayoutResult actual)
    {
        for (var index = 0; index < nominal.Items.Count; index++)
        {
            Assert.Equal(nominal.Items[index].Index, actual.Items[index].Index);
            Assert.Equal(nominal.Items[index].Tier, actual.Items[index].Tier);
            var angleLimit = nominal.Items.Count <= 7
                ? 42
                : nominal.Items[index].Tier == 0
                    ? 38
                    : 44;

            Assert.InRange(
                Math.Abs(actual.Items[index].AngleDegrees),
                0,
                angleLimit);
        }
    }

    private static void AssertNoReservedFootprintOverlap(
        FanLayoutResult result,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        for (var left = 0; left < result.Items.Count; left++)
        {
            for (var right = left + 1; right < result.Items.Count; right++)
            {
                var leftItem = result.Items[left];
                var rightItem = result.Items[right];
                var (width, height) = GetReservedFootprint(
                    leftItem.IconSizeDip,
                    labelMode,
                    edge);
                var xSeparation = Math.Abs(rightItem.XDip - leftItem.XDip);
                var ySeparation = Math.Abs(rightItem.YDip - leftItem.YDip);

                Assert.True(
                    xSeparation >= width - 1e-8 || ySeparation >= height - 1e-8,
                    $"Items {leftItem.Index} and {rightItem.Index} overlap by reserved bounds.");
            }
        }
    }

    private static void AssertNoNominalReservedFootprintOverlap(
        FanLayoutResult result,
        LabelDisplayMode labelMode)
    {
        for (var left = 0; left < result.Items.Count; left++)
        {
            for (var right = left + 1; right < result.Items.Count; right++)
            {
                var leftItem = result.Items[left];
                var rightItem = result.Items[right];
                var (width, height) = GetNominalReservedFootprint(
                    leftItem.IconSizeDip,
                    labelMode);
                var xSeparation = Math.Abs(rightItem.XDip - leftItem.XDip);
                var ySeparation = Math.Abs(rightItem.YDip - leftItem.YDip);

                Assert.True(
                    xSeparation >= width - 1e-8 || ySeparation >= height - 1e-8,
                    $"Items {leftItem.Index} and {rightItem.Index} overlap by reserved bounds.");
            }
        }
    }

    private static void AssertUniformTierRadii(FanLayoutResult result)
    {
        const double tolerance = 1e-8;
        var orderedItems = result.Items.OrderBy(item => item.Index).ToArray();

        foreach (var tier in orderedItems.GroupBy(item => item.Tier))
        {
            var radius = tier.First().RadiusDip;

            Assert.All(
                tier,
                item => Assert.InRange(
                    Math.Abs(item.RadiusDip - radius),
                    0,
                    tolerance));
        }
    }

    private static bool UsesUniformTierRadii(FanLayoutResult result)
    {
        const double tolerance = 1e-8;

        return result.Items
            .GroupBy(item => item.Tier)
            .All(tier =>
            {
                var radius = tier.First().RadiusDip;
                return tier.All(
                    item => Math.Abs(item.RadiusDip - radius) <= tolerance);
            });
    }

    private static void AssertAnnularTierOrdering(
        FanLayoutResult result,
        TaskbarEdge edge)
    {
        const double collisionClearanceDip = 1e-7;
        var tiers = result.Items
            .OrderBy(item => item.Index)
            .GroupBy(item => item.Tier)
            .Select(tier => tier.ToArray())
            .ToArray();

        for (var tierIndex = 1; tierIndex < tiers.Length; tierIndex++)
        {
            var previousMaximumForward = result.Items
                .Where(item => item.Tier < tierIndex)
                .Max(item => GetForwardCoordinate(item, edge));
            var currentMinimumForward = tiers[tierIndex]
                .Min(item => GetForwardCoordinate(item, edge));
            var forwardGap = currentMinimumForward - previousMaximumForward;

            Assert.True(
                forwardGap >= collisionClearanceDip,
                $"Tier {tierIndex} forward gap {forwardGap:R} is below " +
                $"{collisionClearanceDip:R} DIP.");
        }
    }

    private static void AssertStrictAnnularTierOrdering(
        FanLayoutResult result,
        TaskbarEdge edge)
    {
        const double collisionClearanceDip = 1e-7;
        var tiers = result.Items
            .OrderBy(item => item.Index)
            .GroupBy(item => item.Tier)
            .Select(tier => tier.ToArray())
            .ToArray();

        for (var tierIndex = 1; tierIndex < tiers.Length; tierIndex++)
        {
            var previousMaximumForward = result.Items
                .Where(item => item.Tier < tierIndex)
                .Max(item => GetForwardCoordinate(item, edge));
            var currentMinimumForward = tiers[tierIndex]
                .Min(item => GetForwardCoordinate(item, edge));

            Assert.True(
                currentMinimumForward >
                    previousMaximumForward + collisionClearanceDip,
                $"Tier {tierIndex} minimum forward " +
                $"{currentMinimumForward:R} is not strictly beyond " +
                $"previous maximum {previousMaximumForward:R} plus " +
                $"{collisionClearanceDip:R} DIP.");
        }
    }

    private static void AssertTightTierRows(
        FanLayoutResult result,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        const double tolerance = 1e-8;
        var orderedItems = result.Items.OrderBy(item => item.Index).ToArray();
        var (footprintWidth, footprintHeight) = GetReservedFootprint(
            orderedItems[0].IconSizeDip,
            labelMode,
            edge);
        var lateralFootprint = edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? footprintHeight
            : footprintWidth;
        var forwardFootprint = edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? footprintWidth
            : footprintHeight;
        var tierList = orderedItems.GroupBy(item => item.Tier).ToArray();

        foreach (var tier in tierList)
        {
            var tierItems = tier.OrderBy(item => item.Index).ToArray();
            var forwardCoordinates = tierItems
                .Select(item => GetForwardCoordinate(item, edge))
                .ToArray();

            Assert.All(
                forwardCoordinates,
                coordinate => Assert.InRange(
                    Math.Abs(coordinate - forwardCoordinates[0]),
                    0,
                    tolerance));

            var lateralCoordinates = tierItems
                .Select(item => GetLateralCoordinate(item, edge))
                .ToArray();

            for (var index = 1; index < lateralCoordinates.Length; index++)
            {
                var separation =
                    lateralCoordinates[index] - lateralCoordinates[index - 1];

                Assert.InRange(
                    separation,
                    lateralFootprint - tolerance,
                    double.PositiveInfinity);

                Assert.InRange(
                    Math.Abs(
                        separation
                        - (lateralCoordinates[1] - lateralCoordinates[0])),
                    0,
                    tolerance);
            }
        }

        for (var tierIndex = 1; tierIndex < tierList.Length; tierIndex++)
        {
            var previousForward = GetForwardCoordinate(
                tierList[tierIndex - 1].First(),
                edge);
            var currentForward = GetForwardCoordinate(
                tierList[tierIndex].First(),
                edge);

            Assert.InRange(
                currentForward - previousForward,
                forwardFootprint - tolerance,
                double.PositiveInfinity);
        }

        Assert.Contains(
            tierList,
            tier => tier.Select(item => item.RadiusDip).Distinct().Count() > 1);
    }

    private static void AssertPerItemPolarGeometryAndInteriorSide(
        FanLayoutResult result,
        TaskbarEdge edge)
    {
        const double tolerance = 1e-8;

        Assert.All(result.Items, item =>
        {
            var forward = GetForwardCoordinate(item, edge);
            var lateral = GetLateralCoordinate(item, edge);
            var expectedAngle = RadiansToDegrees(Math.Atan2(lateral, forward));
            var expectedRadius = Math.Sqrt(
                (item.XDip * item.XDip) + (item.YDip * item.YDip));

            Assert.InRange(forward, -tolerance, double.PositiveInfinity);
            Assert.InRange(
                Math.Abs(item.AngleDegrees - expectedAngle),
                0,
                tolerance);
            Assert.InRange(
                Math.Abs(item.RadiusDip - expectedRadius),
                0,
                tolerance);
        });
    }

    private static double GetForwardCoordinate(
        FanItemPlacement item,
        TaskbarEdge edge)
    {
        return edge switch
        {
            TaskbarEdge.Bottom => -item.YDip,
            TaskbarEdge.Top => item.YDip,
            TaskbarEdge.Left => item.XDip,
            TaskbarEdge.Right => -item.XDip,
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null)
        };
    }

    private static double GetLateralCoordinate(
        FanItemPlacement item,
        TaskbarEdge edge)
    {
        return edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? item.YDip
            : item.XDip;
    }

    private static void AssertEnvelopeContainsReservedFootprints(
        FanLayoutResult result,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        foreach (var item in result.Items)
        {
            var x = result.PivotXOffsetDip + item.XDip;
            var y = result.PivotYOffsetDip + item.YDip;
            var (width, height) = GetReservedFootprint(
                item.IconSizeDip,
                labelMode,
                edge);

            Assert.InRange(x - (width / 2), 0, result.VisualWidthDip);
            Assert.InRange(x + (width / 2), 0, result.VisualWidthDip);
            Assert.InRange(y - (height / 2), 0, result.VisualHeightDip);
            Assert.InRange(y + (height / 2), 0, result.VisualHeightDip);
        }
    }

    private static void AssertEnvelopeContainsNominalReservedFootprints(
        FanLayoutResult result,
        LabelDisplayMode labelMode)
    {
        foreach (var item in result.Items)
        {
            var x = result.PivotXOffsetDip + item.XDip;
            var y = result.PivotYOffsetDip + item.YDip;
            var (width, height) = GetNominalReservedFootprint(
                item.IconSizeDip,
                labelMode);

            Assert.InRange(x - (width / 2), 0, result.VisualWidthDip);
            Assert.InRange(x + (width / 2), 0, result.VisualWidthDip);
            Assert.InRange(y - (height / 2), 0, result.VisualHeightDip);
            Assert.InRange(y + (height / 2), 0, result.VisualHeightDip);
        }
    }

    private static double GetLabelAdjustmentDip(LabelDisplayMode labelMode)
    {
        return labelMode switch
        {
            LabelDisplayMode.Hidden => 0,
            LabelDisplayMode.HoverOrFocus => 16,
            LabelDisplayMode.Always => 32,
            _ => throw new ArgumentOutOfRangeException(nameof(labelMode), labelMode, null)
        };
    }

    private static (double Width, double Height) GetNominalReservedFootprint(
        double iconSizeDip,
        LabelDisplayMode labelMode)
    {
        var footprintDip = iconSizeDip + GetLabelAdjustmentDip(labelMode);
        return (footprintDip, footprintDip);
    }

    private static (double Width, double Height) GetReservedFootprint(
        double iconSizeDip,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        var labelAdjustmentDip = GetLabelAdjustmentDip(labelMode);

        return edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? (iconSizeDip + labelAdjustmentDip, iconSizeDip)
            : (iconSizeDip, iconSizeDip + labelAdjustmentDip);
    }

    private static void AssertClose(double expected, double actual)
    {
        Assert.InRange(Math.Abs(expected - actual), 0, 1e-8);
    }

    private static double RadiansToDegrees(double radians) => radians * 180 / Math.PI;

    private const double DefaultIconSizeDip = 58;
    private const double BaseRadiusDip = 240;
    private const double VisualEnvelopePaddingDip = 8;
}
