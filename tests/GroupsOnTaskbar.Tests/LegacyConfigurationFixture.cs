using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

internal static class LegacyConfigurationFixture
{
    public static LegacyLauncherConfiguration CreateTwoGroups()
        => new(
            LegacyLauncherConfiguration.SchemaVersionOne,
            [
                new LegacyAppGroup(
                    Guid.Parse("20000000-0000-0000-0000-000000000001"),
                    "Work",
                    0,
                    [
                        new LegacyAppShortcut(
                            Guid.Parse("10000000-0000-0000-0000-000000000001"),
                            "Editor",
                            @"C:\Apps\Editor.exe",
                            0)
                    ]),
                new LegacyAppGroup(
                    Guid.Parse("20000000-0000-0000-0000-000000000002"),
                    "Tools",
                    1,
                    [
                        new LegacyAppShortcut(
                            Guid.Parse("10000000-0000-0000-0000-000000000002"),
                            "Terminal",
                            @"C:\Apps\Terminal.lnk",
                            0)
                    ])
            ]);
}
