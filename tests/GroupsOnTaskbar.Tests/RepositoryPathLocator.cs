namespace GroupsOnTaskbar.Tests;

internal static class RepositoryPathLocator
{
    public static string Get(params string[] segments)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "GroupsOnTaskbar.sln")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            throw new DirectoryNotFoundException("Repository root was not found.");
        }

        return Path.Combine([directory.FullName, .. segments]);
    }
}
