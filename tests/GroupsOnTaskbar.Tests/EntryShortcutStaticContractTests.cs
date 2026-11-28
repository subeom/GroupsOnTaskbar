namespace GroupsOnTaskbar.Tests;

public sealed class EntryShortcutStaticContractTests
{
    [Fact]
    public void Entry_shortcuts_use_supported_Shell_Link_COM_contracts()
    {
        var serviceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutService.cs"));
        var nativeSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Interop",
            "NativeMethods.cs"));
        var combinedSource = serviceSource + Environment.NewLine + nativeSource;

        var requiredContracts = new[]
        {
            "00021401-0000-0000-C000-000000000046",
            "IShellLinkW",
            "SetPath",
            "SetArguments",
            "SetWorkingDirectory",
            "SetIconLocation",
            "SetDescription",
            "IPersistFile",
            "Load",
            "Save",
            "IPropertyStore",
            "GetValue",
            "SetValue",
            "PKEY_AppUserModel_ID",
            "9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3",
            "PROPVARIANT",
            "PropVariantClear"
        };
        Assert.All(
            requiredContracts,
            contract => Assert.Contains(
                contract,
                combinedSource,
                StringComparison.Ordinal));
        Assert.Matches(
            @"PKEY_AppUserModel_ID\s*=\s*new\([\s\S]*?9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3[\s\S]*?,\s*5\);",
            nativeSource);
    }

    [Fact]
    public void Entry_shortcut_sync_never_automates_taskbar_pinning()
    {
        var appSource = Directory
            .EnumerateFiles(
                RepositoryPathLocator.Get(
                    "src",
                    "GroupsOnTaskbar.App"),
                "*.cs",
                SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .ToArray();
        var forbiddenTerms = new[]
        {
            "ITaskbarList",
            "IApplicationDestinations",
            "TaskbarPin",
            "PinCurrent"
        };

        Assert.All(
            appSource,
            source => Assert.All(
                forbiddenTerms,
                term => Assert.DoesNotContain(
                    term,
                    source,
                    StringComparison.Ordinal)));
    }

    [Fact]
    public void Entry_shortcut_locations_and_pin_boundary_are_documented()
    {
        var readme = File.ReadAllText(
            RepositoryPathLocator.Get("README.md"));

        Assert.Contains(
            @"%APPDATA%\Microsoft\Windows\Start Menu\Programs\Taskbar Groups",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            @"%LOCALAPPDATA%\Programs\Taskbar Groups\GroupsOnTaskbar.App.exe",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "Taskbar pinning remains a manual user action",
            readme,
            StringComparison.Ordinal);
    }
}
