using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Status;

namespace GroupsOnTaskbar.Tests;

public sealed class RunningStatusCalculatorTests
{
    private static readonly DateTimeOffset CapturedAtUtc =
        new(2026, 11, 27, 12, 34, 56, TimeSpan.Zero);

    [Fact]
    public void Started_process_id_is_confirmed_before_path_match()
    {
        var target = WindowsShortcut(@"C:\Apps\Editor.exe");
        var snapshot = new ProcessSnapshot(
            RunningProcessIds: new HashSet<int> { 88 },
            ExecutablePathsByProcessId: new Dictionary<int, string>(),
            CapturedAtUtc);

        var status = RunningStatusCalculator.Calculate(
            target,
            snapshot,
            expectedProcessId: 88);

        AssertStatus(
            status,
            AppLiveStatusKind.RunningConfirmed,
            88,
            "Running");
    }

    [Fact]
    public void Expected_running_process_id_wins_over_an_exact_path_match_for_another_process()
    {
        var target = WindowsShortcut(@"C:\Apps\Editor.exe");
        var snapshot = Snapshot(
            [41, 88],
            new Dictionary<int, string>
            {
                [41] = @"C:\Apps\Editor.exe",
                [88] = @"C:\Apps\Other.exe"
            });

        var status = RunningStatusCalculator.Calculate(
            target,
            snapshot,
            expectedProcessId: 88);

        AssertStatus(
            status,
            AppLiveStatusKind.RunningConfirmed,
            88,
            "Running");
    }

    [Fact]
    public void Expected_running_process_id_confirms_target_without_a_Windows_binding()
    {
        var target = new AppShortcut(
            Guid.NewGuid(),
            "Mac app",
            0,
            new TargetPlatformBindings(
                Windows: null,
                MacOs: new MacOsTargetBinding(
                    "/Applications/Mac.app",
                    "example.mac",
                    null)));
        var snapshot = Snapshot([77], []);

        var status = RunningStatusCalculator.Calculate(target, snapshot, 77);

        AssertStatus(
            status,
            AppLiveStatusKind.RunningConfirmed,
            77,
            "Running");
    }

    [Fact]
    public void Exact_normalized_executable_path_confirms_a_running_process()
    {
        var target = WindowsShortcut(@"C:\Apps\Publisher\Editor.exe");
        var snapshot = Snapshot(
            [41],
            new Dictionary<int, string>
            {
                [41] = @"c:/apps/publisher/./EDITOR.EXE"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.RunningConfirmed,
            41,
            "Running");
    }

    [Fact]
    public void Exact_path_matches_use_the_lowest_process_id_across_candidates()
    {
        var target = Shortcut(
            new WindowsTargetBinding(
                WindowsTargetKind.Executable,
                @"C:\Apps\Alias.exe",
                @"C:\Physical\Editor.exe",
                null));
        var snapshot = Snapshot(
            [51, 62],
            new Dictionary<int, string>
            {
                [51] = @"C:\Apps\Alias.exe",
                [62] = @"C:\Physical\Editor.exe"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.RunningConfirmed,
            51,
            "Running");
    }

    [Theory]
    [InlineData("relative-path.exe")]
    [InlineData(@"C:\Old\Editor.lnk")]
    public void Last_verified_resolved_executable_path_confirms_with_a_malformed_or_stale_binding_path(
        string bindingPath)
    {
        var target = Shortcut(
            new WindowsTargetBinding(
                WindowsTargetKind.Executable,
                bindingPath,
                @"C:\Physical\Editor.exe",
                null));
        var snapshot = Snapshot(
            [62],
            new Dictionary<int, string>
            {
                [62] = @"c:\physical\.\EDITOR.EXE"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.RunningConfirmed,
            62,
            "Running");
    }

    [Fact]
    public void Shell_link_uses_its_last_verified_resolved_path()
    {
        var target = Shortcut(
            new WindowsTargetBinding(
                WindowsTargetKind.ShellLink,
                @"C:\Links\Editor.lnk",
                @"C:\Program Files\Editor\Editor.exe",
                null));
        var snapshot = Snapshot(
            [12],
            new Dictionary<int, string>
            {
                [12] = @"c:\program files\editor\editor.EXE"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.RunningConfirmed,
            12,
            "Running");
    }

    [Fact]
    public void Last_verified_link_path_does_not_count_as_a_process_executable()
    {
        var target = Shortcut(
            new WindowsTargetBinding(
                WindowsTargetKind.ShellLink,
                @"C:\Links\Editor.lnk",
                @"C:\Links\Resolved.lnk",
                null));
        var snapshot = Snapshot(
            [12],
            new Dictionary<int, string>
            {
                [12] = @"C:\Links\Resolved.lnk"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.NotRunning,
            null,
            "Not running");
    }

    [Fact]
    public void Shell_link_path_does_not_count_as_a_process_executable()
    {
        var target = Shortcut(
            new WindowsTargetBinding(
                WindowsTargetKind.ShellLink,
                @"C:\Links\Editor.lnk",
                null,
                null));
        var snapshot = Snapshot(
            [12],
            new Dictionary<int, string>
            {
                [12] = @"C:\Links\Editor.lnk"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.NotRunning,
            null,
            "Not running");
    }

    [Fact]
    public void Packaged_application_link_path_does_not_count_as_a_process_executable()
    {
        var target = Shortcut(
            new WindowsTargetBinding(
                WindowsTargetKind.PackagedApplication,
                @"C:\Apps\Package.lnk",
                null,
                "Contoso.Package!App",
                "Contoso.Package_8wekyb3d8bbwe"));
        var snapshot = Snapshot(
            [12],
            new Dictionary<int, string>
            {
                [12] = @"C:\Apps\Package.lnk"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.NotRunning,
            null,
            "Not running");
    }

    [Fact]
    public void Packaged_application_executable_path_can_confirm_a_running_process()
    {
        var target = Shortcut(
            new WindowsTargetBinding(
                WindowsTargetKind.PackagedApplication,
                @"C:\Apps\Package.exe",
                null,
                "Contoso.Package!App",
                "Contoso.Package_8wekyb3d8bbwe"));
        var snapshot = Snapshot(
            [12],
            new Dictionary<int, string>
            {
                [12] = @"c:\apps\.\PACKAGE.EXE"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.RunningConfirmed,
            12,
            "Running");
    }

    [Fact]
    public void Packaged_application_can_confirm_by_its_verified_resolved_executable_path()
    {
        var target = Shortcut(
            new WindowsTargetBinding(
                WindowsTargetKind.PackagedApplication,
                @"C:\Apps\Package.lnk",
                @"C:\Program Files\Package\Package.exe",
                "Contoso.Package!App",
                "Contoso.Package_8wekyb3d8bbwe"));
        var snapshot = Snapshot(
            [23],
            new Dictionary<int, string>
            {
                [23] = @"c:\program files\package\package.EXE"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.RunningConfirmed,
            23,
            "Running");
    }

    [Fact]
    public void Executable_path_for_a_process_outside_the_running_set_is_not_confirmed()
    {
        var target = WindowsShortcut(@"C:\Apps\Editor.exe");
        var snapshot = Snapshot(
            [41],
            new Dictionary<int, string>
            {
                [52] = @"C:\Apps\Editor.exe"
            });

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.NotRunning,
            null,
            "Not running");
    }

    [Fact]
    public void Expected_process_id_that_has_not_appeared_is_recently_started()
    {
        var target = WindowsShortcut(@"C:\Apps\Editor.exe");
        var snapshot = Snapshot([], []);

        var status = RunningStatusCalculator.Calculate(target, snapshot, 88);

        AssertStatus(
            status,
            AppLiveStatusKind.RecentlyStarted,
            88,
            "Recently started");
    }

    [Fact]
    public void Inaccessible_process_is_Unknown_not_stopped()
    {
        var target = WindowsShortcut(@"C:\Apps\Editor.exe");
        var snapshot = ProcessSnapshot.Empty(CapturedAtUtc) with
        {
            HasIncompletePermissionAccess = true
        };

        var status = RunningStatusCalculator.Calculate(target, snapshot);

        AssertStatus(
            status,
            AppLiveStatusKind.Unknown,
            null,
            "Running status is unavailable");
    }

    [Fact]
    public void Incomplete_snapshot_takes_precedence_over_a_recent_launch_hint()
    {
        var target = WindowsShortcut(@"C:\Apps\Editor.exe");
        var snapshot = Snapshot([], [], hasIncompletePermissionAccess: true);

        var status = RunningStatusCalculator.Calculate(target, snapshot, 88);

        AssertStatus(
            status,
            AppLiveStatusKind.Unknown,
            null,
            "Running status is unavailable");
    }

    [Fact]
    public void Missing_Windows_binding_is_unavailable()
    {
        var target = new AppShortcut(
            Guid.NewGuid(),
            "Mac app",
            0,
            new TargetPlatformBindings(
                Windows: null,
                MacOs: new MacOsTargetBinding(
                    "/Applications/Mac.app",
                    "example.mac",
                    null)));

        var status = RunningStatusCalculator.Calculate(
            target,
            Snapshot([], [], hasIncompletePermissionAccess: true));

        AssertStatus(
            status,
            AppLiveStatusKind.Unavailable,
            null,
            "Target unavailable");
    }

    [Theory]
    [InlineData(WindowsTargetKind.Executable, @"C:\Apps\Editor.lnk")]
    [InlineData(WindowsTargetKind.ShellLink, @"C:\Apps\Editor.exe")]
    [InlineData((WindowsTargetKind)99, @"C:\Apps\Editor.exe")]
    public void Invalid_Windows_target_is_unavailable(
        WindowsTargetKind kind,
        string path)
    {
        var target = Shortcut(
            new WindowsTargetBinding(
                kind,
                path,
                null,
                null));

        var status = RunningStatusCalculator.Calculate(target, Snapshot([], []));

        AssertStatus(
            status,
            AppLiveStatusKind.Unavailable,
            null,
            "Target unavailable");
    }

    [Fact]
    public void Invalid_expected_process_id_is_ignored()
    {
        var target = WindowsShortcut(@"C:\Apps\Editor.exe");

        var status = RunningStatusCalculator.Calculate(
            target,
            Snapshot([], []),
            expectedProcessId: 0);

        AssertStatus(
            status,
            AppLiveStatusKind.NotRunning,
            null,
            "Not running");
    }

    [Fact]
    public void Process_snapshot_copies_its_input_collections()
    {
        var runningProcessIds = new HashSet<int> { 41 };
        var executablePaths = new Dictionary<int, string>
        {
            [41] = @"C:\Apps\Editor.exe"
        };
        var snapshot = new ProcessSnapshot(
            runningProcessIds,
            executablePaths,
            CapturedAtUtc);

        runningProcessIds.Add(52);
        executablePaths[41] = @"C:\Apps\Other.exe";
        executablePaths[52] = @"C:\Apps\Another.exe";

        Assert.Equal([41], snapshot.RunningProcessIds);
        Assert.Single(snapshot.ExecutablePathsByProcessId);
        Assert.Equal(
            @"C:\Apps\Editor.exe",
            snapshot.ExecutablePathsByProcessId[41]);
    }

    [Fact]
    public void Process_snapshot_with_replacements_copies_the_new_collections()
    {
        var runningProcessIds = new HashSet<int> { 52 };
        var executablePaths = new Dictionary<int, string>
        {
            [52] = @"C:\Apps\Replacement.exe"
        };

        var snapshot = ProcessSnapshot.Empty(CapturedAtUtc) with
        {
            RunningProcessIds = runningProcessIds,
            ExecutablePathsByProcessId = executablePaths
        };

        runningProcessIds.Add(63);
        executablePaths[52] = @"C:\Apps\Changed.exe";

        Assert.Equal([52], snapshot.RunningProcessIds);
        Assert.Equal(
            @"C:\Apps\Replacement.exe",
            snapshot.ExecutablePathsByProcessId[52]);
    }

    [Theory]
    [InlineData(AppLiveStatusKind.RunningConfirmed, null)]
    [InlineData(AppLiveStatusKind.RecentlyStarted, null)]
    [InlineData(AppLiveStatusKind.NotRunning, 41)]
    [InlineData(AppLiveStatusKind.Unknown, 41)]
    [InlineData(AppLiveStatusKind.Unavailable, 41)]
    public void App_live_status_rejects_contradictory_process_ids(
        AppLiveStatusKind kind,
        int? processId)
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new AppLiveStatus(kind, processId, CapturedAtUtc, "Status"));
    }

    private static ProcessSnapshot Snapshot(
        int[] runningProcessIds,
        Dictionary<int, string> executablePathsByProcessId,
        bool hasIncompletePermissionAccess = false)
        => new(
            new HashSet<int>(runningProcessIds),
            executablePathsByProcessId,
            CapturedAtUtc,
            hasIncompletePermissionAccess);

    private static AppShortcut WindowsShortcut(string path)
        => TestConfiguration.WindowsShortcut(
            Guid.NewGuid(),
            "Editor",
            path);

    private static AppShortcut Shortcut(WindowsTargetBinding binding)
        => new(
            Guid.NewGuid(),
            "Editor",
            0,
            new TargetPlatformBindings(binding, null));

    private static void AssertStatus(
        AppLiveStatus status,
        AppLiveStatusKind kind,
        int? processId,
        string accessibilityText)
    {
        Assert.Equal(kind, status.Kind);
        Assert.Equal(processId, status.ProcessId);
        Assert.Equal(CapturedAtUtc, status.ObservedAtUtc);
        Assert.Equal(accessibilityText, status.AccessibilityText);
    }
}
