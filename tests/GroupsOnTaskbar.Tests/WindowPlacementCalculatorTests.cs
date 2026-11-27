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
                var fan = FanLayoutCalculator.CalculateForViewport(
                    itemCount,
                    edge,
                    labelMode,
                    monitorWidth / scale,
                    monitorHeight / scale);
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
}
