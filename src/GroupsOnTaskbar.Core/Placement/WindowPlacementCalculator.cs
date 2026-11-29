namespace GroupsOnTaskbar.Core.Placement;

public static class WindowPlacementCalculator
{
    public static WindowSize FitToWorkArea(
        ScreenRect workArea,
        int requestedWidth,
        int requestedHeight,
        int gap)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requestedWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requestedHeight);
        ArgumentOutOfRangeException.ThrowIfNegative(gap);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workArea.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workArea.Height);

        var maximumWidth = Math.Max(1, workArea.Width - gap);
        var maximumHeight = Math.Max(1, workArea.Height - gap);
        var scale = Math.Min(
            1d,
            Math.Min(
                maximumWidth / (double)requestedWidth,
                maximumHeight / (double)requestedHeight));

        return new WindowSize(
            Math.Max(1, (int)Math.Floor(requestedWidth * scale)),
            Math.Max(1, (int)Math.Floor(requestedHeight * scale)));
    }

    public static int ScaleLogicalPixels(int logicalPixels, int dpi)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(logicalPixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dpi);

        var physicalPixels = Math.Round(
            logicalPixels * (dpi / 96d),
            MidpointRounding.AwayFromZero);

        if (physicalPixels > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(logicalPixels),
                "The scaled window dimension exceeds the supported range.");
        }

        return Math.Max(1, (int)physicalPixels);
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

    private static TaskbarEdge InferTaskbarEdge(ScreenRect monitor, ScreenRect workArea)
    {
        var leftInset = workArea.X - monitor.X;
        var topInset = workArea.Y - monitor.Y;
        var rightInset = monitor.Right - workArea.Right;
        var bottomInset = monitor.Bottom - workArea.Bottom;

        var largestInset = 0;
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
}

public readonly record struct WindowSize(int Width, int Height);
