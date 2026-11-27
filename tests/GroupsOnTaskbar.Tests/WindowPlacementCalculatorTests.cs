using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Placement;

namespace GroupsOnTaskbar.Tests;

public sealed class WindowPlacementCalculatorTests
{
    public static TheoryData<int, int, double, TaskbarEdge> RealViewportCases
    {
        get
        {
            var data = new TheoryData<int, int, double, TaskbarEdge>();

            foreach (var edge in Enum.GetValues<TaskbarEdge>())
            {
                data.Add(1920, 1080, 1, edge);
                data.Add(2560, 1440, 1, edge);
                data.Add(2560, 1440, 1.5, edge);
            }

            data.Add(1920, 1080, 1.5, TaskbarEdge.Bottom);
            data.Add(1920, 1080, 1.5, TaskbarEdge.Top);
            data.Add(1920, 1080, 2, TaskbarEdge.Bottom);
            data.Add(1920, 1080, 2, TaskbarEdge.Top);
            data.Add(2560, 1440, 2, TaskbarEdge.Bottom);
            data.Add(2560, 1440, 2, TaskbarEdge.Top);
            return data;
        }
    }

    public static TheoryData<
        int,
        LabelDisplayMode,
        TaskbarEdge,
        int,
        int,
        double> ViewportFitMatrixCases
    {
        get
        {
            var data = new TheoryData<
                int,
                LabelDisplayMode,
                TaskbarEdge,
                int,
                int,
                double>();
            var itemCounts = new[] { 1, 2, 7, 8, 16, 24, 32 };
            var monitorSizes = new[]
            {
                (Width: 1920, Height: 1080),
                (Width: 2560, Height: 1440)
            };
            var scales = new[] { 1d, 1.5d, 2d };

            foreach (var monitorSize in monitorSizes)
            {
                foreach (var scale in scales)
                {
                    foreach (var edge in Enum.GetValues<TaskbarEdge>())
                    {
                        foreach (var labelMode in Enum.GetValues<LabelDisplayMode>())
                        {
                            foreach (var itemCount in itemCounts)
                            {
                                data.Add(
                                    itemCount,
                                    labelMode,
                                    edge,
                                    monitorSize.Width,
                                    monitorSize.Height,
                                    scale);
                            }
                        }
                    }
                }
            }

            return data;
        }
    }

    public static TheoryData<LabelDisplayMode, TaskbarEdge> Reserved1032Cases
    {
        get
        {
            var data = new TheoryData<LabelDisplayMode, TaskbarEdge>();

            foreach (var labelMode in Enum.GetValues<LabelDisplayMode>())
            {
                foreach (var edge in Enum.GetValues<TaskbarEdge>())
                {
                    data.Add(labelMode, edge);
                }
            }

            return data;
        }
    }

    public static TheoryData<
        LabelDisplayMode,
        TaskbarEdge,
        int,
        int,
        int,
        int> StrictAnnularSideViewportCases
    {
        get
        {
            var data = new TheoryData<
                LabelDisplayMode,
                TaskbarEdge,
                int,
                int,
                int,
                int>();

            foreach (var labelMode in Enum.GetValues<LabelDisplayMode>())
            {
                foreach (var edge in new[] { TaskbarEdge.Left, TaskbarEdge.Right })
                {
                    data.Add(labelMode, edge, 2560, 1440, 2464, 1440);
                    data.Add(labelMode, edge, 1920, 1080, 1920, 1032);
                }
            }

            return data;
        }
    }

    public static TheoryData<TaskbarEdge, ScreenRect> NegativeMonitorEdgePlacements => new()
    {
        {
            TaskbarEdge.Bottom,
            new ScreenRect(-400, 1168, 400, 200)
        },
        {
            TaskbarEdge.Top,
            new ScreenRect(-400, 0, 400, 200)
        },
        {
            TaskbarEdge.Left,
            new ScreenRect(-2560, 1168, 400, 200)
        },
        {
            TaskbarEdge.Right,
            new ScreenRect(-400, 1168, 400, 200)
        }
    };

    [Fact]
    public void Calculate_WithBottomTaskbar_ReturnsPlacementAboveTaskbar()
    {
        var placement = WindowPlacementCalculator.Calculate(
            new ScreenRect(0, 0, 1920, 1080),
            new ScreenRect(0, 0, 1920, 1040),
            960,
            1060,
            440,
            360,
            8);

        Assert.Equal(new ScreenRect(740, 672, 440, 360), placement);
    }

    [Fact]
    public void Calculate_WithTopTaskbar_PinsBelowWorkAreaTopEdge()
    {
        var placement = WindowPlacementCalculator.Calculate(
            new ScreenRect(0, 0, 1920, 1080),
            new ScreenRect(0, 40, 1920, 1040),
            960,
            20,
            440,
            360,
            8);

        Assert.Equal(new ScreenRect(740, 48, 440, 360), placement);
    }

    [Fact]
    public void Calculate_WithLeftTaskbar_PinsInsideLeftEdge()
    {
        var placement = WindowPlacementCalculator.Calculate(
            new ScreenRect(0, 0, 1920, 1080),
            new ScreenRect(48, 0, 1872, 1080),
            10,
            540,
            440,
            360,
            8);

        Assert.Equal(new ScreenRect(56, 360, 440, 360), placement);
    }

    [Fact]
    public void Calculate_WithRightTaskbar_PinsInsideRightEdge()
    {
        var placement = WindowPlacementCalculator.Calculate(
            new ScreenRect(0, 0, 1920, 1080),
            new ScreenRect(0, 0, 1872, 1080),
            1910,
            540,
            440,
            360,
            8);

        Assert.Equal(new ScreenRect(1424, 360, 440, 360), placement);
    }

    [Fact]
    public void Calculate_WhenMonitorEqualsWorkArea_UsesBottomEdgeFallback()
    {
        var placement = WindowPlacementCalculator.Calculate(
            new ScreenRect(0, 0, 1920, 1080),
            new ScreenRect(0, 0, 1920, 1080),
            960,
            1070,
            440,
            360,
            8);

        Assert.Equal(new ScreenRect(740, 712, 440, 360), placement);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1919, 0)]
    [InlineData(0, 1079)]
    [InlineData(1919, 1079)]
    public void Calculate_WhenPointerIsNearMonitorCorners_ClampsInsideWorkArea(int pointerX, int pointerY)
    {
        var workArea = new ScreenRect(48, 0, 1872, 1080);

        var placement = WindowPlacementCalculator.Calculate(
            new ScreenRect(0, 0, 1920, 1080),
            workArea,
            pointerX,
            pointerY,
            440,
            360,
            8);

        AssertInside(workArea, placement);
    }

    [Fact]
    public void Calculate_WithNonZeroOriginWorkArea_ReturnsCoordinatesInsideThatWorkArea()
    {
        var workArea = new ScreenRect(1920, 0, 2560, 1400);

        var placement = WindowPlacementCalculator.Calculate(
            new ScreenRect(1920, 0, 2560, 1440),
            workArea,
            4470,
            1410,
            640,
            480,
            12);

        Assert.Equal(new ScreenRect(3840, 908, 640, 480), placement);
        AssertInside(workArea, placement);
    }

    [Theory]
    [InlineData(0, 360, 8)]
    [InlineData(440, 0, 8)]
    [InlineData(440, 360, -1)]
    [InlineData(2000, 360, 8)]
    [InlineData(440, 1100, 8)]
    public void Calculate_WithInvalidSizesOrOversizedWindow_ThrowsArgumentOutOfRangeException(
        int windowWidth,
        int windowHeight,
        int gap)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WindowPlacementCalculator.Calculate(
                new ScreenRect(0, 0, 1920, 1080),
                new ScreenRect(0, 0, 1920, 1040),
                960,
                1060,
                windowWidth,
                windowHeight,
                gap));
    }

    [Theory]
    [InlineData(560, 460, 8)]
    [InlineData(840, 690, 12)]
    [InlineData(1120, 920, 16)]
    public void Calculate_WithRuntimeLauncherFootprint_KeepsPlacementInsideWorkArea(
        int windowWidth,
        int windowHeight,
        int gap)
    {
        var monitor = new ScreenRect(0, 0, 3840, 2160);
        var workArea = new ScreenRect(0, 0, 3840, 2080);

        var placement = WindowPlacementCalculator.Calculate(
            monitor,
            workArea,
            3830,
            2150,
            windowWidth,
            windowHeight,
            gap);

        Assert.Equal(windowWidth, placement.Width);
        Assert.Equal(windowHeight, placement.Height);
        Assert.Equal(workArea.Bottom - windowHeight - gap, placement.Y);
        AssertInside(workArea, placement);
    }

    [Fact]
    public void CalculateEnvelope_WithMixedDpiSecondaryMonitor_StaysInsidePhysicalWorkArea()
    {
        var monitor = new ScreenRect(-2560, 0, 2560, 1440);
        var workArea = new ScreenRect(-2560, 0, 2560, 1368);

        var result = WindowPlacementCalculator.CalculateEnvelope(
            monitor,
            workArea,
            cursorX: -112,
            cursorY: 1340,
            visualWidthDip: 620,
            visualHeightDip: 520,
            scale: 1.5,
            TaskbarEdge.Bottom);

        Assert.Equal(new ScreenRect(-930, 588, 930, 780), result);
        AssertInside(workArea, result);
    }

    [Theory]
    [MemberData(nameof(NegativeMonitorEdgePlacements))]
    public void CalculateEnvelope_OnNegativeCoordinateMonitor_PlacesAtKnownEdge(
        TaskbarEdge edge,
        ScreenRect expected)
    {
        var result = WindowPlacementCalculator.CalculateEnvelope(
            new ScreenRect(-2560, 0, 2560, 1440),
            new ScreenRect(-2560, 0, 2560, 1368),
            cursorX: -112,
            cursorY: 1340,
            visualWidthDip: 200,
            visualHeightDip: 100,
            scale: 2,
            edge);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(TaskbarEdge.Bottom, -2560, 1340, -2560, 1168)]
    [InlineData(TaskbarEdge.Top, 0, 10, -400, 0)]
    [InlineData(TaskbarEdge.Left, -10, -10, -2560, 0)]
    [InlineData(TaskbarEdge.Right, -2550, 1368, -400, 1168)]
    public void CalculateEnvelope_WhenCursorIsOutsideWorkArea_ClampsToWorkArea(
        TaskbarEdge edge,
        int cursorX,
        int cursorY,
        int expectedX,
        int expectedY)
    {
        var workArea = new ScreenRect(-2560, 0, 2560, 1368);

        var result = WindowPlacementCalculator.CalculateEnvelope(
            new ScreenRect(-2560, 0, 2560, 1440),
            workArea,
            cursorX,
            cursorY,
            200,
            100,
            2,
            edge);

        Assert.Equal(expectedX, result.X);
        Assert.Equal(expectedY, result.Y);
        AssertInside(workArea, result);
    }

    [Fact]
    public void CalculateEnvelope_WithoutKnownEdge_InfersPhysicalEdge()
    {
        var result = WindowPlacementCalculator.CalculateEnvelope(
            new ScreenRect(-2560, 0, 2560, 1440),
            new ScreenRect(-2560, 0, 2560, 1368),
            cursorX: -128,
            cursorY: 1400,
            visualWidthDip: 200,
            visualHeightDip: 100,
            scale: 1);

        Assert.Equal(new ScreenRect(-228, 1268, 200, 100), result);
    }

    [Fact]
    public void CalculateEnvelope_CeilsPhysicalPixelsAtMixedDpi()
    {
        var result = WindowPlacementCalculator.CalculateEnvelope(
            new ScreenRect(0, 0, 1000, 1000),
            new ScreenRect(0, 0, 1000, 1000),
            500,
            500,
            visualWidthDip: 200.1,
            visualHeightDip: 100.1,
            scale: 1.1,
            TaskbarEdge.Bottom);

        Assert.Equal(221, result.Width);
        Assert.Equal(111, result.Height);
    }

    [Theory]
    [MemberData(nameof(RealViewportCases))]
    public void CalculateEnvelope_WithViewportFittedFan_FitsRepresentativePhysicalDisplays(
        int monitorWidth,
        int monitorHeight,
        double scale,
        TaskbarEdge edge)
    {
        var monitor = new ScreenRect(0, 0, monitorWidth, monitorHeight);
        var itemCounts = new[] { 1, 2, 7, 8, 16, 24, 32 };

        foreach (var itemCount in itemCounts)
        {
            foreach (var labelMode in Enum.GetValues<LabelDisplayMode>())
            {
                var availableWidthDip = monitorWidth / scale;
                var availableHeightDip = monitorHeight / scale;

                if (!MinimumForwardAxisLayoutFits(
                        itemCount,
                        labelMode,
                        edge,
                        availableWidthDip,
                        availableHeightDip))
                {
                    AssertForwardAxisViewportMinimumIsReported(
                        itemCount,
                        labelMode,
                        edge,
                        availableWidthDip,
                        availableHeightDip);
                    continue;
                }

                var fan = FanLayoutCalculator.CalculateForViewport(
                    itemCount,
                    edge,
                    labelMode,
                    availableWidthDip,
                    availableHeightDip);
                var placement = WindowPlacementCalculator.CalculateEnvelope(
                    monitor,
                    monitor,
                    cursorX: monitorWidth / 2,
                    cursorY: monitorHeight / 2,
                    fan.VisualWidthDip,
                    fan.VisualHeightDip,
                    scale,
                    edge);

                AssertInside(monitor, placement);
                Assert.Equal(
                    (int)Math.Ceiling(fan.VisualWidthDip * scale),
                    placement.Width);
                Assert.Equal(
                    (int)Math.Ceiling(fan.VisualHeightDip * scale),
                    placement.Height);
            }
        }
    }

    [Theory]
    [MemberData(nameof(ViewportFitMatrixCases))]
    public void CalculateEnvelope_WithFittedFan_FitsCompleteViewportMatrix(
        int itemCount,
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        int monitorWidth,
        int monitorHeight,
        double scale)
    {
        var monitor = new ScreenRect(0, 0, monitorWidth, monitorHeight);
        var workArea = CreateReservedWorkArea(monitor, edge);

        if (!MinimumForwardAxisLayoutFits(
                itemCount,
                labelMode,
                edge,
                workArea.Width / scale,
                workArea.Height / scale))
        {
            AssertForwardAxisViewportMinimumIsReported(
                itemCount,
                labelMode,
                edge,
                workArea.Width / scale,
                workArea.Height / scale);
            return;
        }

        AssertFittedFanAndEnvelopeStayInside(
            monitor,
            workArea,
            itemCount,
            labelMode,
            edge,
            scale);
    }

    [Theory]
    [MemberData(nameof(StrictAnnularSideViewportCases))]
    public void CalculateEnvelope_WithFittedFan_UsesForwardTierGeometryOrReportsExactMinimum(
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        int monitorWidth,
        int monitorHeight,
        int workAreaWidth,
        int workAreaHeight)
    {
        const double scale = 2;
        var monitor = new ScreenRect(0, 0, monitorWidth, monitorHeight);
        var workArea = new ScreenRect(
            edge == TaskbarEdge.Left ? monitorWidth - workAreaWidth : 0,
            0,
            workAreaWidth,
            workAreaHeight);
        var availableWidthDip = workArea.Width / scale;
        var availableHeightDip = workArea.Height / scale;
        var (minimumWidthDip, minimumHeightDip) =
            GetMinimumAnnularSideDimensions(32, labelMode);

        if (availableWidthDip < minimumWidthDip
            || availableHeightDip < minimumHeightDip)
        {
            AssertForwardAxisViewportMinimumIsReported(
                itemCount: 32,
                labelMode,
                edge,
                availableWidthDip,
                availableHeightDip);
            return;
        }

        var fan = FanLayoutCalculator.CalculateForViewport(
            itemCount: 32,
            edge,
            labelMode,
            availableWidthDip,
            availableHeightDip);

        AssertStrictAnnularFit(
            fan,
            labelMode,
            edge,
            availableWidthDip,
            availableHeightDip);

        var placement = WindowPlacementCalculator.CalculateEnvelope(
            monitor,
            workArea,
            cursorX: monitor.Width / 2,
            cursorY: monitor.Height / 2,
            fan.VisualWidthDip,
            fan.VisualHeightDip,
            scale,
            edge);

        AssertInside(workArea, placement);
    }

    [Theory]
    [MemberData(nameof(Reserved1032Cases))]
    public void CalculateEnvelope_WithFittedFan_Fits1920x1080At2xReserved1032ForEveryEdgeAndLabelMode(
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        const double scale = 2;
        var monitor = new ScreenRect(0, 0, 1920, 1080);
        var workArea = new ScreenRect(0, 0, 1920, 1032);

        if (!MinimumForwardAxisLayoutFits(
                itemCount: 32,
                labelMode,
                edge,
                workArea.Width / scale,
                workArea.Height / scale))
        {
            AssertForwardAxisViewportMinimumIsReported(
                itemCount: 32,
                labelMode,
                edge,
                workArea.Width / scale,
                workArea.Height / scale);
            return;
        }

        AssertFittedFanAndEnvelopeStayInside(
            monitor,
            workArea,
            itemCount: 32,
            labelMode,
            edge,
            scale);
    }

    [Theory]
    [InlineData(LabelDisplayMode.Hidden)]
    [InlineData(LabelDisplayMode.HoverOrFocus)]
    [InlineData(LabelDisplayMode.Always)]
    public void CalculateEnvelope_WithFittedFan_FitsBottomWorkAreaReducedTo1032PhysicalPixels(
        LabelDisplayMode labelMode)
    {
        const double scale = 2;
        var monitor = new ScreenRect(0, 0, 1920, 1080);
        var workArea = new ScreenRect(0, 0, 1920, 1032);

        foreach (var itemCount in new[] { 24, 32 })
        {
            if (!MinimumForwardAxisLayoutFits(
                    itemCount,
                    labelMode,
                    TaskbarEdge.Bottom,
                    workArea.Width / scale,
                    workArea.Height / scale))
            {
                AssertForwardAxisViewportMinimumIsReported(
                    itemCount,
                    labelMode,
                    TaskbarEdge.Bottom,
                    workArea.Width / scale,
                    workArea.Height / scale);
                continue;
            }

            var fan = FanLayoutCalculator.CalculateForViewport(
                itemCount,
                TaskbarEdge.Bottom,
                labelMode,
                workArea.Width / scale,
                workArea.Height / scale);
            var placement = WindowPlacementCalculator.CalculateEnvelope(
                monitor,
                workArea,
                cursorX: 960,
                cursorY: 1070,
                fan.VisualWidthDip,
                fan.VisualHeightDip,
                scale,
                TaskbarEdge.Bottom);

            AssertInside(workArea, placement);
        }
    }

    [Theory]
    [InlineData(0, 100, 1)]
    [InlineData(100, 0, 1)]
    [InlineData(100, 100, 0)]
    [InlineData(100, 100, -1)]
    [InlineData(double.NaN, 100, 1)]
    [InlineData(100, double.PositiveInfinity, 1)]
    public void CalculateEnvelope_WithInvalidDimensionsOrScale_Throws(
        double visualWidthDip,
        double visualHeightDip,
        double scale)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WindowPlacementCalculator.CalculateEnvelope(
                new ScreenRect(0, 0, 1000, 1000),
                new ScreenRect(0, 0, 1000, 1000),
                500,
                500,
                visualWidthDip,
                visualHeightDip,
                scale,
                TaskbarEdge.Bottom));
    }

    [Fact]
    public void ScreenRect_PhysicalEdges_DoNotWrapOnOverflow()
    {
        var rectangle = new ScreenRect(int.MaxValue, int.MaxValue, 1, 1);

        Assert.Throws<OverflowException>(() =>
            _ = rectangle.Right);
        Assert.Throws<OverflowException>(() =>
            _ = rectangle.Bottom);
    }

    private static void AssertInside(ScreenRect bounds, ScreenRect placement)
    {
        Assert.InRange(placement.X, bounds.X, bounds.Right - placement.Width);
        Assert.InRange(placement.Y, bounds.Y, bounds.Bottom - placement.Height);
        Assert.True(placement.Right <= bounds.Right, "Placement should not overflow the work-area right edge.");
        Assert.True(placement.Bottom <= bounds.Bottom, "Placement should not overflow the work-area bottom edge.");
    }

    private static ScreenRect CreateReservedWorkArea(ScreenRect monitor, TaskbarEdge edge)
    {
        const int bottomOrTopReservationPhysical = 48;
        const int leftOrRightReservationPhysical = 72;

        return edge switch
        {
            TaskbarEdge.Bottom => new ScreenRect(
                monitor.X,
                monitor.Y,
                monitor.Width,
                monitor.Height - bottomOrTopReservationPhysical),
            TaskbarEdge.Top => new ScreenRect(
                monitor.X,
                monitor.Y + bottomOrTopReservationPhysical,
                monitor.Width,
                monitor.Height - bottomOrTopReservationPhysical),
            TaskbarEdge.Left => new ScreenRect(
                monitor.X + leftOrRightReservationPhysical,
                monitor.Y,
                monitor.Width - leftOrRightReservationPhysical,
                monitor.Height),
            TaskbarEdge.Right => new ScreenRect(
                monitor.X,
                monitor.Y,
                monitor.Width - leftOrRightReservationPhysical,
                monitor.Height),
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null)
        };
    }

    private static FanLayoutResult AssertFittedFanAndEnvelopeStayInside(
        ScreenRect monitor,
        ScreenRect workArea,
        int itemCount,
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        double scale)
    {
        var availableWidthDip = workArea.Width / scale;
        var availableHeightDip = workArea.Height / scale;
        var fan = FanLayoutCalculator.CalculateForViewport(
            itemCount,
            edge,
            labelMode,
            availableWidthDip,
            availableHeightDip);
        const double envelopeToleranceDip = 1e-8;

        Assert.Equal(itemCount, fan.Items.Count);
        Assert.All(fan.Items, item => Assert.InRange(item.IconSizeDip, 44, 58));
        Assert.InRange(
            fan.VisualWidthDip,
            0,
            availableWidthDip + envelopeToleranceDip);
        Assert.InRange(
            fan.VisualHeightDip,
            0,
            availableHeightDip + envelopeToleranceDip);
        AssertNoReservedFootprintOverlap(fan, labelMode);

        var placement = WindowPlacementCalculator.CalculateEnvelope(
            monitor,
            workArea,
            cursorX: monitor.X + (monitor.Width / 2),
            cursorY: monitor.Y + (monitor.Height / 2),
            fan.VisualWidthDip,
            fan.VisualHeightDip,
            scale,
            edge);

        AssertInside(workArea, placement);
        return fan;
    }

    private static void AssertNoReservedFootprintOverlap(
        FanLayoutResult fan,
        LabelDisplayMode labelMode)
    {
        for (var left = 0; left < fan.Items.Count; left++)
        {
            for (var right = left + 1; right < fan.Items.Count; right++)
            {
                var leftItem = fan.Items[left];
                var rightItem = fan.Items[right];
                var (width, height) = GetReservedFootprint(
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

    private static (double Width, double Height) GetReservedFootprint(
        double iconSizeDip,
        LabelDisplayMode labelMode)
    {
        var labelHeightDip = labelMode switch
        {
            LabelDisplayMode.Hidden => 0,
            LabelDisplayMode.HoverOrFocus => 16,
            LabelDisplayMode.Always => 32,
            _ => throw new ArgumentOutOfRangeException(nameof(labelMode), labelMode, null)
        };

        return (iconSizeDip, iconSizeDip + labelHeightDip);
    }

    private static void AssertStrictAnnularFit(
        FanLayoutResult fan,
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        double availableWidthDip,
        double availableHeightDip)
    {
        const double tolerance = 1e-8;
        var nominal = FanLayoutCalculator.Calculate(32, edge, labelMode);

        Assert.Equal(32, fan.Items.Count);
        Assert.All(fan.Items, item => Assert.InRange(item.IconSizeDip, 44, 58));
        Assert.InRange(fan.VisualWidthDip, 0, availableWidthDip + tolerance);
        Assert.InRange(fan.VisualHeightDip, 0, availableHeightDip + tolerance);

        for (var index = 0; index < nominal.Items.Count; index++)
        {
            Assert.Equal(nominal.Items[index].Index, fan.Items[index].Index);
            Assert.Equal(nominal.Items[index].Tier, fan.Items[index].Tier);
            Assert.InRange(
                Math.Abs(
                    nominal.Items[index].AngleDegrees -
                    fan.Items[index].AngleDegrees),
                0,
                tolerance);
        }

        foreach (var tier in fan.Items.GroupBy(item => item.Tier))
        {
            var tierRadius = tier.First().RadiusDip;

            Assert.All(
                tier,
                item => Assert.InRange(
                    Math.Abs(item.RadiusDip - tierRadius),
                    0,
                    tolerance));
        }

        AssertNoReservedFootprintOverlap(fan, labelMode);

        var (footprintWidth, footprintHeight) = GetReservedFootprint(
            fan.Items[0].IconSizeDip,
            labelMode);
        var forwardFootprint = edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? footprintWidth
            : footprintHeight;

        foreach (var currentItem in fan.Items)
        {
            foreach (var previousItem in fan.Items.Where(
                         item => item.Tier < currentItem.Tier))
            {
                var separation =
                    GetForwardCoordinate(currentItem, edge) -
                    GetForwardCoordinate(previousItem, edge);

                Assert.True(
                    separation + tolerance >= forwardFootprint,
                    $"Items {currentItem.Index} and {previousItem.Index} were only " +
                    $"{separation:0.000000000000} DIP apart on the forward axis; " +
                    $"the required footprint was {forwardFootprint:0.000000000000} DIP.");
            }
        }
    }

    private static bool MinimumForwardAxisLayoutFits(
        int itemCount,
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        double availableWidthDip,
        double availableHeightDip)
    {
        var nominal = FanLayoutCalculator.Calculate(itemCount, edge, labelMode);

        if (nominal.VisualWidthDip <= availableWidthDip
            && nominal.VisualHeightDip <= availableHeightDip)
        {
            return true;
        }

        var (minimumWidthDip, minimumHeightDip) =
            GetMinimumForwardAxisDimensions(itemCount, labelMode, edge);

        return availableWidthDip >= minimumWidthDip
            && availableHeightDip >= minimumHeightDip;
    }

    private static void AssertForwardAxisViewportMinimumIsReported(
        int itemCount,
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        double availableWidthDip,
        double availableHeightDip)
    {
        var (minimumWidthDip, minimumHeightDip) =
            GetMinimumForwardAxisDimensions(itemCount, labelMode, edge);
        var exception = Assert.Throws<ArgumentException>(() =>
            FanLayoutCalculator.CalculateForViewport(
                itemCount,
                edge,
                labelMode,
                availableWidthDip,
                availableHeightDip));

        Assert.Contains(
            $"at least {minimumWidthDip:0.000000} x {minimumHeightDip:0.000000} DIP",
            exception.Message,
            StringComparison.Ordinal);
    }

    private static (double Width, double Height) GetMinimumForwardAxisDimensions(
        int itemCount,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        return edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? GetMinimumAnnularSideDimensions(itemCount, labelMode)
            : GetMinimumHorizontalSideDimensions(itemCount, labelMode);
    }

    private static (double Width, double Height) GetMinimumAnnularSideDimensions(
        int itemCount,
        LabelDisplayMode labelMode)
    {
        return (itemCount, labelMode) switch
        {
            (1, LabelDisplayMode.Hidden) => (60, 60),
            (1, LabelDisplayMode.HoverOrFocus) => (60, 76),
            (1, LabelDisplayMode.Always) => (60, 92),
            (2, LabelDisplayMode.Hidden) => (62.433475381773, 104.000000100000),
            (2, LabelDisplayMode.HoverOrFocus) => (71.318375500406, 136.000000100000),
            (2, LabelDisplayMode.Always) => (80.203275619040, 168.000000100000),
            (7, LabelDisplayMode.Hidden) => (258.375693044526, 354.920242227275),
            (7, LabelDisplayMode.HoverOrFocus) => (338.512308514953, 478.163966429821),
            (7, LabelDisplayMode.Always) => (371.993018050880, 538.969901376021),
            (8, LabelDisplayMode.Hidden) => (273.164890624769, 514.192190210146),
            (8, LabelDisplayMode.HoverOrFocus) => (342.679396112153, 664.450945481007),
            (8, LabelDisplayMode.Always) => (407.832667484312, 806.286511093114),
            (16, LabelDisplayMode.Hidden) => (406.952333051287, 772.586252933018),
            (16, LabelDisplayMode.HoverOrFocus) => (503.007916314876, 974.105849963406),
            (16, LabelDisplayMode.Always) => (593.037118699398, 1163.986230258541),
            (24, LabelDisplayMode.Hidden) => (549.038074059310, 772.586252933018),
            (24, LabelDisplayMode.HoverOrFocus) => (682.085234562953, 974.105849963406),
            (24, LabelDisplayMode.Always) => (806.785219016735, 1163.986230258541),
            (32, LabelDisplayMode.Hidden) => (804.955120705677, 1131.988075612364),
            (32, LabelDisplayMode.HoverOrFocus) => (988.800528425095, 1404.952374449010),
            (32, LabelDisplayMode.Always) => (1161.111755494710, 1661.795124860278),
            _ => throw new ArgumentOutOfRangeException(
                nameof(itemCount),
                (itemCount, labelMode),
                "No minimum annular side dimensions are defined for this case.")
        };
    }

    private static (double Width, double Height) GetMinimumHorizontalSideDimensions(
        int itemCount,
        LabelDisplayMode labelMode)
    {
        return (itemCount, labelMode) switch
        {
            (1, LabelDisplayMode.Hidden) => (60, 38),
            (1, LabelDisplayMode.HoverOrFocus) => (60, 46),
            (1, LabelDisplayMode.Always) => (60, 54),
            (2, LabelDisplayMode.Hidden) => (104.000000100000, 62.433475381773),
            (2, LabelDisplayMode.HoverOrFocus) => (104.000000100000, 70.433475381773),
            (2, LabelDisplayMode.Always) => (104.000000100000, 78.433475381773),
            (7, LabelDisplayMode.Hidden) => (354.920242227275, 258.375693044526),
            (7, LabelDisplayMode.HoverOrFocus) => (354.920242227275, 266.375693044526),
            (7, LabelDisplayMode.Always) => (354.920242227275, 274.375693044526),
            (8, LabelDisplayMode.Hidden) => (514.192190210146, 273.164890624769),
            (8, LabelDisplayMode.HoverOrFocus) => (545.094231003972, 297.164890624769),
            (8, LabelDisplayMode.Always) => (575.996271797799, 321.164890624769),
            (16, LabelDisplayMode.Hidden) => (772.586252933018, 406.952333051287),
            (16, LabelDisplayMode.HoverOrFocus) => (846.188929107541, 453.061234228702),
            (16, LabelDisplayMode.Always) => (919.791605282065, 499.170135406117),
            (24, LabelDisplayMode.Hidden) => (772.586252933018, 549.038074059310),
            (24, LabelDisplayMode.HoverOrFocus) => (846.188929107541, 609.822940063980),
            (24, LabelDisplayMode.Always) => (919.791605282065, 670.607806068651),
            (32, LabelDisplayMode.Hidden) => (1131.988075612364, 804.955120705677),
            (32, LabelDisplayMode.HoverOrFocus) => (1264.837621567002, 908.002483518114),
            (32, LabelDisplayMode.Always) => (1397.687167521639, 1011.049846330550),
            _ => throw new ArgumentOutOfRangeException(
                nameof(itemCount),
                (itemCount, labelMode),
                "No minimum horizontal-side dimensions are defined for this case.")
        };
    }

    private static double GetForwardCoordinate(FanItemPlacement item, TaskbarEdge edge)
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
}
