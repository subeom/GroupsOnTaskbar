namespace GroupsOnTaskbar.Core.Placement;

public static class WindowPlacementCalculator
{
    public static ScreenRect FitCenteredToWorkArea(
        ScreenRect workArea,
        int desiredWidth,
        int desiredHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(desiredWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(desiredHeight);
        ThrowIfInvalidWorkArea(workArea);

        var width = Math.Min(desiredWidth, workArea.Width);
        var height = Math.Min(desiredHeight, workArea.Height);
        var x = (long)workArea.X + ((workArea.Width - width) / 2L);
        var y = (long)workArea.Y + ((workArea.Height - height) / 2L);

        return new ScreenRect((int)x, (int)y, width, height);
    }

    public static ScreenRect Calculate(
        ScreenRect monitor,
        ScreenRect workArea,
        int pointerX,
        int pointerY,
        int windowWidth,
        int windowHeight,
        int gap)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowHeight);
        ArgumentOutOfRangeException.ThrowIfNegative(gap);

        if (windowWidth > workArea.Width)
        {
            throw new ArgumentOutOfRangeException(nameof(windowWidth), "The requested window width must fit inside the work area.");
        }

        if (windowHeight > workArea.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(windowHeight), "The requested window height must fit inside the work area.");
        }

        var edge = InferTaskbarEdge(monitor, workArea);

        var x = edge switch
        {
            TaskbarEdge.Left => workArea.X + gap,
            TaskbarEdge.Right => workArea.Right - gap - windowWidth,
            _ => pointerX - (windowWidth / 2)
        };

        var y = edge switch
        {
            TaskbarEdge.Top => workArea.Y + gap,
            TaskbarEdge.Bottom => workArea.Bottom - gap - windowHeight,
            _ => pointerY - (windowHeight / 2)
        };

        x = Math.Clamp(x, workArea.X, workArea.Right - windowWidth);
        y = Math.Clamp(y, workArea.Y, workArea.Bottom - windowHeight);

        return new ScreenRect(x, y, windowWidth, windowHeight);
    }

    public static ScreenRect CalculateEnvelope(
        ScreenRect monitor,
        ScreenRect workArea,
        int cursorX,
        int cursorY,
        double visualWidthDip,
        double visualHeightDip,
        double scale,
        TaskbarEdge? knownEdge = null)
    {
        ValidatePositiveFinite(visualWidthDip, nameof(visualWidthDip));
        ValidatePositiveFinite(visualHeightDip, nameof(visualHeightDip));
        ValidatePositiveFinite(scale, nameof(scale));
        ThrowIfInvalidWorkArea(workArea);

        var width = CeilingPhysicalPixels(
            visualWidthDip,
            scale,
            nameof(visualWidthDip));
        var height = CeilingPhysicalPixels(
            visualHeightDip,
            scale,
            nameof(visualHeightDip));

        if (width > workArea.Width)
        {
            throw new ArgumentOutOfRangeException(
                nameof(visualWidthDip),
                "The visual width must fit inside the work area at the requested scale.");
        }

        if (height > workArea.Height)
        {
            throw new ArgumentOutOfRangeException(
                nameof(visualHeightDip),
                "The visual height must fit inside the work area at the requested scale.");
        }

        var edge = knownEdge ?? InferTaskbarEdge(monitor, workArea);

        if (!Enum.IsDefined(edge))
        {
            throw new ArgumentOutOfRangeException(nameof(knownEdge), knownEdge, null);
        }

        var x = edge switch
        {
            TaskbarEdge.Left => (long)workArea.X,
            TaskbarEdge.Right => (long)workArea.Right - width,
            _ => (long)cursorX - (width / 2L)
        };

        var y = edge switch
        {
            TaskbarEdge.Top => (long)workArea.Y,
            TaskbarEdge.Bottom => (long)workArea.Bottom - height,
            _ => (long)cursorY - (height / 2L)
        };

        x = Math.Clamp(x, workArea.X, (long)workArea.Right - width);
        y = Math.Clamp(y, workArea.Y, (long)workArea.Bottom - height);

        return new ScreenRect((int)x, (int)y, width, height);
    }

    private static TaskbarEdge InferTaskbarEdge(ScreenRect monitor, ScreenRect workArea)
    {
        var leftInset = (long)workArea.X - monitor.X;
        var topInset = (long)workArea.Y - monitor.Y;
        var rightInset = (long)monitor.Right - workArea.Right;
        var bottomInset = (long)monitor.Bottom - workArea.Bottom;

        var largestInset = 0L;
        var edge = TaskbarEdge.Bottom;

        if (leftInset > largestInset)
        {
            largestInset = leftInset;
            edge = TaskbarEdge.Left;
        }

        if (topInset > largestInset)
        {
            largestInset = topInset;
            edge = TaskbarEdge.Top;
        }

        if (rightInset > largestInset)
        {
            largestInset = rightInset;
            edge = TaskbarEdge.Right;
        }

        if (bottomInset > largestInset)
        {
            edge = TaskbarEdge.Bottom;
        }

        return edge;
    }

    private static void ValidatePositiveFinite(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, null);
        }
    }

    private static int CeilingPhysicalPixels(
        double dip,
        double scale,
        string parameterName)
    {
        ValidatePositiveFinite(dip, parameterName);
        ValidatePositiveFinite(scale, nameof(scale));

        var product = dip * scale;

        if (!double.IsFinite(product))
        {
            throw new ArgumentOutOfRangeException(parameterName, dip, null);
        }

        var nearest = Math.Round(product);
        var tolerance = FourUlpTolerance(product);
        var physicalSize = Math.Abs(product - nearest) <= tolerance
            ? nearest
            : Math.Ceiling(product);

        if (!double.IsFinite(physicalSize) || physicalSize > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(parameterName, dip, null);
        }

        return checked((int)Math.Max(1, physicalSize));
    }

    private static double FourUlpTolerance(double value)
    {
        var magnitude = Math.Abs(value);
        var next = Math.BitIncrement(magnitude);
        var ulp = double.IsFinite(next)
            ? next - magnitude
            : magnitude - Math.BitDecrement(magnitude);

        return ulp * 4;
    }

    private static void ThrowIfInvalidWorkArea(ScreenRect workArea)
    {
        if (workArea.Width <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(workArea),
                "The work area width must be positive.");
        }

        if (workArea.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(workArea),
                "The work area height must be positive.");
        }

        _ = workArea.Right;
        _ = workArea.Bottom;
    }
}
