using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Placement;

namespace GroupsOnTaskbar.Tests;

public sealed class WindowPlacementCalculatorTests
{
    [Fact]
    public void FitCenteredToWorkArea_ClampsDoubleDpiManagerToDisplay()
    {
        var placement = WindowPlacementCalculator.FitCenteredToWorkArea(
            new ScreenRect(0, 0, 1920, 1080),
            desiredWidth: 2240,
            desiredHeight: 1560);

        Assert.Equal(new ScreenRect(0, 0, 1920, 1080), placement);
    }

    [Fact]
    public void FitCenteredToWorkArea_CentersWithinNegativeOriginWorkArea()
    {
        var workArea = new ScreenRect(-2560, -1440, 1920, 1080);

        var placement = WindowPlacementCalculator.FitCenteredToWorkArea(
            workArea,
            desiredWidth: 1120,
            desiredHeight: 780);

        Assert.Equal(new ScreenRect(-2160, -1290, 1120, 780), placement);
        AssertInside(workArea, placement);
    }

    [Theory]
    [InlineData(0, 100, 100, 100)]
    [InlineData(-1, 100, 100, 100)]
    [InlineData(100, 0, 100, 100)]
    [InlineData(100, -1, 100, 100)]
    [InlineData(100, 100, 0, 100)]
    [InlineData(100, 100, -1, 100)]
    [InlineData(100, 100, 100, 0)]
    [InlineData(100, 100, 100, -1)]
    public void FitCenteredToWorkArea_WithInvalidDimensions_Throws(
        int workAreaWidth,
        int workAreaHeight,
        int desiredWidth,
        int desiredHeight)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WindowPlacementCalculator.FitCenteredToWorkArea(
                new ScreenRect(0, 0, workAreaWidth, workAreaHeight),
                desiredWidth,
                desiredHeight));
    }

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
        int> CompactAabbSideViewportCases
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
                    data.Add(labelMode, edge, 2560, 1440, 2488, 1440);
                    data.Add(labelMode, edge, 1920, 1080, 1920, 1032);
                    data.Add(labelMode, edge, 1920, 1080, 1848, 1080);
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
    [InlineData(1872, 1.4)]
    [InlineData(1856, 1.75)]
    public void CalculateEnvelope_ExactQuotientRoundTrip_DoesNotAddPixel(
        int expectedWidth,
        double scale)
    {
        var workArea = new ScreenRect(0, 0, expectedWidth, 1);

        var result = WindowPlacementCalculator.CalculateEnvelope(
            workArea,
            workArea,
            cursorX: expectedWidth / 2,
            cursorY: 0,
            visualWidthDip: expectedWidth / scale,
            visualHeightDip: 1 / scale,
            scale,
            TaskbarEdge.Bottom);

        Assert.Equal(expectedWidth, result.Width);
        AssertInside(workArea, result);
    }

    [Fact]
    public void CalculateEnvelope_ExactHeightAtOneHundredSeventyFivePercent_DoesNotAddPixel()
    {
        var workArea = new ScreenRect(0, 0, 1000, 1856);

        var result = WindowPlacementCalculator.CalculateEnvelope(
            workArea,
            workArea,
            cursorX: 500,
            cursorY: 928,
            visualWidthDip: 100,
            visualHeightDip: 1856d / 1.75,
            scale: 1.75,
            TaskbarEdge.Bottom);

        Assert.Equal(1856, result.Height);
        AssertInside(workArea, result);
    }

    [Fact]
    public void CalculateEnvelope_FractionalWidthBeyondUlpTolerance_CeilsAndRejectsOverflow()
    {
        var workArea = new ScreenRect(0, 0, 1872, 1);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            WindowPlacementCalculator.CalculateEnvelope(
                workArea,
                workArea,
                cursorX: 936,
                cursorY: 0,
                visualWidthDip: 1872.0000000001,
                visualHeightDip: 1,
                scale: 1,
                TaskbarEdge.Bottom));

        Assert.Equal("visualWidthDip", exception.ParamName);
    }

    [Fact]
    public void CalculateEnvelope_FractionalWidthAboveIntMax_CeilsAndRejectsOverflowBeforeCast()
    {
        var screen = new ScreenRect(0, 0, int.MaxValue, 1);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            WindowPlacementCalculator.CalculateEnvelope(
                screen,
                screen,
                cursorX: 0,
                cursorY: 0,
                visualWidthDip: (double)int.MaxValue + 0.0001,
                visualHeightDip: 1,
                scale: 1,
                TaskbarEdge.Bottom));

        Assert.Equal("visualWidthDip", exception.ParamName);
    }

    [Fact]
    public void CalculateEnvelope_GenuinelyFractionalWidth_CeilsAndRejectsOverflow()
    {
        var visualWidthDip = 1872.01 / 1.4;
        var physicalWidth = WindowPlacementCalculator.CalculateEnvelope(
            new ScreenRect(0, 0, 1873, 1000),
            new ScreenRect(0, 0, 1873, 1000),
            cursorX: 936,
            cursorY: 500,
            visualWidthDip,
            visualHeightDip: 100,
            scale: 1.4,
            TaskbarEdge.Bottom);

        Assert.Equal(1873, physicalWidth.Width);

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            WindowPlacementCalculator.CalculateEnvelope(
                new ScreenRect(0, 0, 1872, 1000),
                new ScreenRect(0, 0, 1872, 1000),
                cursorX: 936,
                cursorY: 500,
                visualWidthDip,
                visualHeightDip: 100,
                scale: 1.4,
                TaskbarEdge.Bottom));

        Assert.Equal("visualWidthDip", exception.ParamName);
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

        AssertFittedFanAndEnvelopeStayInside(
            monitor,
            workArea,
            itemCount,
            labelMode,
            edge,
            scale);
    }

    [Theory]
    [MemberData(nameof(CompactAabbSideViewportCases))]
    public void CalculateEnvelope_WithFittedFan_UsesCompactOrTightAabbGeometry(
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
        var fan = FanLayoutCalculator.CalculateForViewport(
            itemCount: 32,
            edge,
            labelMode,
            availableWidthDip,
            availableHeightDip);

        AssertCompactOrTightAabbFit(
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
        Assert.All(
            fan.Items,
            item => Assert.True(
                item.IconSizeDip is 44 or 58,
                $"Viewport fallback used unsupported icon size " +
                $"{item.IconSizeDip:0.###} DIP."));
        Assert.InRange(
            fan.VisualWidthDip,
            0,
            availableWidthDip + envelopeToleranceDip);
        Assert.InRange(
            fan.VisualHeightDip,
            0,
            availableHeightDip + envelopeToleranceDip);
        AssertTierOrderAndAngleCaps(fan, itemCount, labelMode, edge);
        AssertPerItemPolarGeometryAndInteriorSide(fan, edge);
        AssertNoReservedFootprintOverlap(fan, labelMode, edge);
        AssertEnvelopeContainsReservedFootprints(fan, labelMode, edge);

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
        Assert.Equal((int)Math.Ceiling(fan.VisualWidthDip * scale), placement.Width);
        Assert.Equal((int)Math.Ceiling(fan.VisualHeightDip * scale), placement.Height);
        return fan;
    }

    private static void AssertNoReservedFootprintOverlap(
        FanLayoutResult fan,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        for (var left = 0; left < fan.Items.Count; left++)
        {
            for (var right = left + 1; right < fan.Items.Count; right++)
            {
                var leftItem = fan.Items[left];
                var rightItem = fan.Items[right];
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

    private static (double Width, double Height) GetReservedFootprint(
        double iconSizeDip,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        var labelAdjustmentDip = labelMode switch
        {
            LabelDisplayMode.Hidden => 0,
            LabelDisplayMode.HoverOrFocus => 16,
            LabelDisplayMode.Always => 32,
            _ => throw new ArgumentOutOfRangeException(nameof(labelMode), labelMode, null)
        };

        return edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? (iconSizeDip + labelAdjustmentDip, iconSizeDip)
            : (iconSizeDip, iconSizeDip + labelAdjustmentDip);
    }

    private static void AssertCompactOrTightAabbFit(
        FanLayoutResult fan,
        LabelDisplayMode labelMode,
        TaskbarEdge edge,
        double availableWidthDip,
        double availableHeightDip)
    {
        const double tolerance = 1e-8;
        var nominal = FanLayoutCalculator.Calculate(32, edge, labelMode);

        Assert.Equal(32, fan.Items.Count);
        Assert.All(
            fan.Items,
            item => Assert.True(
                item.IconSizeDip is 44 or 58,
                $"Viewport fallback used unsupported icon size " +
                $"{item.IconSizeDip:0.###} DIP."));
        Assert.InRange(fan.VisualWidthDip, 0, availableWidthDip + tolerance);
        Assert.InRange(fan.VisualHeightDip, 0, availableHeightDip + tolerance);
        AssertTierOrderAndAngleCaps(fan, 32, labelMode, edge);
        AssertPerItemPolarGeometryAndInteriorSide(fan, edge);

        if (UsesUniformTierRadii(fan))
        {
            AssertUniformTierRadii(fan);
        }
        else
        {
            AssertTightTierRows(fan, labelMode, edge);
        }

        AssertNoReservedFootprintOverlap(fan, labelMode, edge);
        AssertEnvelopeContainsReservedFootprints(fan, labelMode, edge);
        Assert.Contains(
            fan.Items,
            item => Math.Abs(
                item.AngleDegrees -
                nominal.Items[item.Index].AngleDegrees) > tolerance);
    }

    private static void AssertUniformTierRadii(FanLayoutResult fan)
    {
        const double tolerance = 1e-8;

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
    }

    private static bool UsesUniformTierRadii(FanLayoutResult fan)
    {
        const double tolerance = 1e-8;

        return fan.Items
            .GroupBy(item => item.Tier)
            .All(tier =>
            {
                var radius = tier.First().RadiusDip;
                return tier.All(
                    item => Math.Abs(item.RadiusDip - radius) <= tolerance);
            });
    }

    private static void AssertTightTierRows(
        FanLayoutResult fan,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        const double tolerance = 1e-8;
        var (footprintWidth, footprintHeight) = GetReservedFootprint(
            fan.Items[0].IconSizeDip,
            labelMode,
            edge);
        var forwardFootprint = edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? footprintWidth
            : footprintHeight;
        var lateralFootprint = edge is TaskbarEdge.Left or TaskbarEdge.Right
            ? footprintHeight
            : footprintWidth;
        var tiers = fan.Items.GroupBy(item => item.Tier).ToArray();

        foreach (var tier in tiers)
        {
            var tierItems = tier.OrderBy(item => item.Index).ToArray();
            var forward = GetForwardCoordinate(tierItems[0], edge);

            Assert.All(
                tierItems,
                item => Assert.InRange(
                    Math.Abs(GetForwardCoordinate(item, edge) - forward),
                    0,
                    tolerance));

            for (var index = 1; index < tierItems.Length; index++)
            {
                var previousLateral =
                    edge is TaskbarEdge.Left or TaskbarEdge.Right
                        ? tierItems[index - 1].YDip
                        : tierItems[index - 1].XDip;
                var currentLateral =
                    edge is TaskbarEdge.Left or TaskbarEdge.Right
                        ? tierItems[index].YDip
                        : tierItems[index].XDip;

                Assert.InRange(
                    currentLateral - previousLateral,
                    lateralFootprint - tolerance,
                    double.PositiveInfinity);
            }
        }

        for (var tierIndex = 1; tierIndex < tiers.Length; tierIndex++)
        {
            var previousForward = GetForwardCoordinate(
                tiers[tierIndex - 1].First(),
                edge);
            var currentForward = GetForwardCoordinate(
                tiers[tierIndex].First(),
                edge);

            Assert.InRange(
                currentForward - previousForward,
                forwardFootprint - tolerance,
                double.PositiveInfinity);
        }
    }

    private static void AssertTierOrderAndAngleCaps(
        FanLayoutResult fan,
        int itemCount,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        var nominal = FanLayoutCalculator.Calculate(itemCount, edge, labelMode);

        Assert.Equal(nominal.Items.Count, fan.Items.Count);

        for (var index = 0; index < nominal.Items.Count; index++)
        {
            Assert.Equal(nominal.Items[index].Index, fan.Items[index].Index);
            Assert.Equal(nominal.Items[index].Tier, fan.Items[index].Tier);

            var angleLimit = itemCount <= 7
                ? 42
                : fan.Items[index].Tier == 0
                    ? 38
                    : 44;

            Assert.InRange(
                Math.Abs(fan.Items[index].AngleDegrees),
                0,
                angleLimit);
        }
    }

    private static void AssertPerItemPolarGeometryAndInteriorSide(
        FanLayoutResult fan,
        TaskbarEdge edge)
    {
        const double tolerance = 1e-8;

        Assert.All(fan.Items, item =>
        {
            var forward = GetForwardCoordinate(item, edge);
            var lateral = edge is TaskbarEdge.Left or TaskbarEdge.Right
                ? item.YDip
                : item.XDip;
            var expectedAngle = Math.Atan2(lateral, forward) * 180 / Math.PI;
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

    private static void AssertEnvelopeContainsReservedFootprints(
        FanLayoutResult fan,
        LabelDisplayMode labelMode,
        TaskbarEdge edge)
    {
        foreach (var item in fan.Items)
        {
            var x = fan.PivotXOffsetDip + item.XDip;
            var y = fan.PivotYOffsetDip + item.YDip;
            var (width, height) = GetReservedFootprint(
                item.IconSizeDip,
                labelMode,
                edge);

            Assert.InRange(x - (width / 2), 0, fan.VisualWidthDip);
            Assert.InRange(x + (width / 2), 0, fan.VisualWidthDip);
            Assert.InRange(y - (height / 2), 0, fan.VisualHeightDip);
            Assert.InRange(y + (height / 2), 0, fan.VisualHeightDip);
        }
    }
}
