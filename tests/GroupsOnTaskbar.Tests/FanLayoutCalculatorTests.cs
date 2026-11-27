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
        { 24, 6, 2 }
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
    [InlineData(LabelDisplayMode.Hidden, 29)]
    [InlineData(LabelDisplayMode.HoverOrFocus, 37)]
    [InlineData(LabelDisplayMode.Always, 45)]
    public void Calculate_EnvelopeContainsIconAndReservedLabelExtents(
        LabelDisplayMode labelMode,
        double reservedHalfExtentDip)
    {
        foreach (var edge in Enum.GetValues<TaskbarEdge>())
        {
            var result = FanLayoutCalculator.Calculate(24, edge, labelMode);

            Assert.True(result.VisualWidthDip > 0);
            Assert.True(result.VisualHeightDip > 0);
            Assert.InRange(result.PivotXOffsetDip, 0, result.VisualWidthDip);
            Assert.InRange(result.PivotYOffsetDip, 0, result.VisualHeightDip);

            foreach (var item in result.Items)
            {
                var x = result.PivotXOffsetDip + item.XDip;
                var y = result.PivotYOffsetDip + item.YDip;

                Assert.InRange(x - reservedHalfExtentDip, 0, result.VisualWidthDip);
                Assert.InRange(x + reservedHalfExtentDip, 0, result.VisualWidthDip);
                Assert.InRange(y - reservedHalfExtentDip, 0, result.VisualHeightDip);
                Assert.InRange(y + reservedHalfExtentDip, 0, result.VisualHeightDip);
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

    private static void AssertClose(double expected, double actual)
    {
        Assert.InRange(Math.Abs(expected - actual), 0, 1e-8);
    }
}
