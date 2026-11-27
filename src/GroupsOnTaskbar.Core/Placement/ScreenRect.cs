namespace GroupsOnTaskbar.Core.Placement;

public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public int Right => checked(X + Width);

    public int Bottom => checked(Y + Height);
}
