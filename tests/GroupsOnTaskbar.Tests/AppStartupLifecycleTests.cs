namespace GroupsOnTaskbar.Tests;

public sealed class AppStartupLifecycleTests
{
    [Fact]
    public void MainWindow_IsInitializedBeforeControllerCapturesItsHandle()
    {
        var appSource = File.ReadAllText(Path.Combine(
            RepositoryRoot,
            "src",
            "GroupsOnTaskbar.App",
            "App.xaml.cs"));

        var initializeWindowIndex = appSource.IndexOf(
            "_mainWindow.Activate();",
            StringComparison.Ordinal);
        var initializeControllerIndex = appSource.IndexOf(
            "_launcherWindowController = new LauncherWindowController",
            StringComparison.Ordinal);
        var hideWindowIndex = appSource.IndexOf(
            "_mainWindow.AppWindow.Hide();",
            StringComparison.Ordinal);

        Assert.True(initializeWindowIndex >= 0);
        Assert.True(hideWindowIndex > initializeWindowIndex);
        Assert.True(initializeControllerIndex > hideWindowIndex);
    }

    [Fact]
    public void Toggle_UsesNativeVisibilityInsteadOfCachedState()
    {
        var controllerSource = File.ReadAllText(Path.Combine(
            RepositoryRoot,
            "src",
            "GroupsOnTaskbar.App",
            "Windows",
            "LauncherWindowController.cs"));

        Assert.Contains(
            "_visibilityState.GetToggleAction(IsWindowVisible)",
            controllerSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "_visibilityState.GetToggleAction(_visibilityState.IsVisible)",
            controllerSource,
            StringComparison.Ordinal);
    }

    private static string RepositoryRoot
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "GroupsOnTaskbar.sln")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate the repository root.");
        }
    }
}
