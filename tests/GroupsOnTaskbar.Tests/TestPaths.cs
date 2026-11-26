namespace GroupsOnTaskbar.Tests;

internal static class TestPaths
{
    public static string NewTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "GroupsOnTaskbar.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
