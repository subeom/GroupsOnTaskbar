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
            @"\[Guid\(\s*""886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99""\s*\)\]",
            nativeSource);
        Assert.Matches(
            @"PKEY_AppUserModel_ID\s*=\s*new\([\s\S]*?9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3[\s\S]*?,\s*5\);",
            nativeSource);
    }

    [Fact]
    public void Entry_shortcut_filename_policy_has_one_Core_production_path()
    {
        var policySource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.Core",
            "Paths",
            "EntryFileNamePolicy.cs"));
        var groupSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.Core",
            "Models",
            "LauncherConfiguration.cs"));
        var editorSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.Core",
            "Configuration",
            "ConfigurationEditor.cs"));
        var migratorSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.Core",
            "Configuration",
            "V1ConfigurationMigrator.cs"));
        var appPathsSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutPaths.cs"));

        Assert.All(
            ["CLOCK$", "CONIN$", "CONOUT$", "COM¹", "LPT³"],
            reservedName => Assert.Contains(
                reservedName,
                policySource,
                StringComparison.Ordinal));
        Assert.Matches(
            @"MaximumFileNameLength\s*=\s*255",
            policySource);
        Assert.Contains(
            "char.IsControl",
            policySource,
            StringComparison.Ordinal);
        Assert.Contains(
            "EntryFileNamePolicy.CreateFileName",
            groupSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "EntryFileNamePolicy.CreateFileName",
            editorSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "EntryFileNamePolicy.CreateFileName",
            migratorSource,
            StringComparison.Ordinal);
        Assert.Matches(
            @"CreateFileName\([^)]*\)[\s\S]*?EntryFileNamePolicy\.CreateFileName",
            appPathsSource);
        Assert.Matches(
            @"IsValidFileName\([^)]*\)[\s\S]*?EntryFileNamePolicy\.IsValidFileName",
            appPathsSource);
        Assert.DoesNotContain(
            "private static string SanitizeName",
            migratorSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Entry_shortcut_runtime_and_Manager_use_installed_executable()
    {
        var serviceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutService.cs"));
        var settingsSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Windows",
            "ManagerWindowController.cs"));
        var appSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "App.xaml.cs"));
        var pathsSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutPaths.cs"));

        Assert.Contains(
            "TryGetDefaultRuntimeExecutablePath()",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"GroupsOnTaskbar.App.exe\"",
            pathsSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Environment.ProcessPath",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Matches(
            @"new EntryShortcutService\(\s*iconPath:",
            appSource);
        Assert.DoesNotContain(
            "new EntryShortcutService",
            settingsSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "_entryShortcutSyncService,",
            settingsSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Environment.ProcessPath",
            settingsSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void App_owns_group_icon_generation_for_shortcut_transactions()
    {
        var appSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "App.xaml.cs"));
        var settingsControllerSource = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "Windows",
                "ManagerWindowController.cs"));
        var groupIconSource = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "Services",
                "GroupIconService.cs"));
        var shortcutServiceCreation = appSource.IndexOf(
            "_shortcutIconService = new ShortcutIconService",
            StringComparison.Ordinal);
        var groupIconServiceCreation = appSource.IndexOf(
            "_groupIconService = new GroupIconService",
            StringComparison.Ordinal);
        var entryServiceCreation = appSource.IndexOf(
            "_entryShortcutSyncService = new EntryShortcutService",
            StringComparison.Ordinal);

        Assert.True(
            shortcutServiceCreation >= 0
            && shortcutServiceCreation < groupIconServiceCreation
            && groupIconServiceCreation < entryServiceCreation);
        Assert.Equal(
            1,
            appSource.Split(
                "_groupIconService = new GroupIconService",
                StringSplitOptions.None).Length - 1);
        Assert.Contains(
            "groupIconProvider: _groupIconService",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "&& _groupIconService is not null",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "new LauncherViewModel(_shortcutIconService)",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"Taskbar Groups\"",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"Icons\"",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"Taskbar Groups\",",
            groupIconSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "new EntryShortcutService",
            settingsControllerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "_entryShortcutSyncService,",
            settingsControllerSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Entry_shortcut_publish_has_verified_atomic_rollback_hooks()
    {
        var serviceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutService.cs"));
        var projectSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "GroupsOnTaskbar.App.csproj"));
        var finalInspection = serviceSource.IndexOf(
            "BeforeFinalVerification",
            StringComparison.Ordinal);
        var rollbackCopy = serviceSource.IndexOf(
            "File.Copy(",
            StringComparison.Ordinal);
        var publish = serviceSource.IndexOf(
            "File.Move(",
            StringComparison.Ordinal);
        var rollbackCleanup = serviceSource.IndexOf(
            "var rollbackCleanupFailure = DeleteRollbackCopy(rollbackPath)",
            StringComparison.Ordinal);

        Assert.Contains(
            "BeforeRollbackMove",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "BeforeRollbackDelete",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "File.Copy(",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "File.Move(rollbackPath",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "new AggregateException",
            serviceSource,
            StringComparison.Ordinal);
        Assert.True(finalInspection >= 0);
        Assert.True(
            rollbackCopy >= 0
            && rollbackCopy < publish
            && publish < finalInspection
            && finalInspection < rollbackCleanup);
        Assert.DoesNotContain(
            "TryDeleteTemporaryFile(rollbackPath)",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "InternalsVisibleTo Include=\"GroupsOnTaskbar.Windows.Tests\"",
            projectSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Entry_shortcut_deletion_ledger_has_verified_atomic_storage()
    {
        var serviceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutService.cs"));

        Assert.Contains(
            "\"entry-shortcut-deletions.json\"",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "SchemaVersion = 1",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "File.Move(temporaryPath, _path, overwrite: true)",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "VerifyDocument(temporaryPath, orderedEntryFileNames)",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "VerifyDocument(_path, orderedEntryFileNames)",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "EntryFileNamePolicy.IsValidGroupFileName",
            serviceSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Entry_shortcut_Manager_uses_save_transaction_before_advancing_baseline()
    {
        var settingsSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ViewModels",
            "ManagerViewModel.cs"));
        var transaction = settingsSource.IndexOf(
            ".SaveAndSyncAsync(",
            StringComparison.Ordinal);
        var save = settingsSource.IndexOf(
            "token => _session.SaveAsync(",
            transaction,
            StringComparison.Ordinal);
        var saved = settingsSource.IndexOf(
            "transaction.SavedConfiguration",
            StringComparison.Ordinal);
        var advance = settingsSource.IndexOf(
            "_entryShortcutSyncBaseline = savedConfiguration;",
            StringComparison.Ordinal);

        Assert.True(transaction >= 0 && transaction < save);
        Assert.True(save < saved && saved < advance);
        Assert.Contains(
            "throw new IOException(message);",
            settingsSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_save_preserves_existing_safe_error_message()
    {
        var viewModelSource = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "ViewModels",
                "ManagerViewModel.cs"));
        var saveHandler = viewModelSource.IndexOf(
            "public async Task<ManagerCommandResult> SaveCommandAsync",
            StringComparison.Ordinal);
        var catchStart = viewModelSource.IndexOf(
            "catch",
            saveHandler,
            StringComparison.Ordinal);
        var end = viewModelSource.IndexOf(
            "\n    public ManagerCommandResult Cancel()",
            catchStart,
            StringComparison.Ordinal);
        var catchSource =
            viewModelSource[catchStart..end];
        var repairGuard = catchSource.IndexOf(
            "!HasErrorMessage",
            StringComparison.Ordinal);
        var genericError = catchSource.IndexOf(
            "SetErrorMessage",
            StringComparison.Ordinal);

        Assert.True(
            saveHandler >= 0
            && catchStart > saveHandler
            && end > catchStart);
        Assert.True(
            repairGuard >= 0 && genericError > repairGuard);
        Assert.Contains(
            "if (!HasErrorMessage)",
            catchSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            ".Message",
            catchSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "Settings could not be saved. Review the application "
            + "log and try again.",
            catchSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Committed_Manager_cancel_closes_without_discarding()
    {
        var windowSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs"));
        var controllerSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Windows",
            "ManagerWindowController.cs"));
        var xamlSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml"));
        var viewModelSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ViewModels",
            "ManagerViewModel.cs"));

        Assert.Contains(
            "HasCommittedSave",
            viewModelSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "_session.Rebase(savedConfiguration);",
            viewModelSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "HasCommittedSave && !HasPendingChanges",
            viewModelSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "HasCommittedSave = true;",
            viewModelSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "var result = ViewModel.Cancel();",
            windowSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "if (!window.ViewModel.HasCommittedSave\n"
            + "            || window.ViewModel.HasPendingChanges)\n"
            + "        {\n"
            + "            window.ViewModel.Cancel();\n"
            + "        }",
            controllerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "Content=\"{x:Bind ViewModel.CancelButtonText, Mode=OneWay}\"",
            xamlSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Startup_entry_repairs_are_injected_into_Manager()
    {
        var appSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "App.xaml.cs"));
        var controllerSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Windows",
            "ManagerWindowController.cs"));

        Assert.Contains(
            "_startupEntryRepairResults =\n"
            + "                        reconcileResult.SyncResults",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "() => _startupEntryRepairResults",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "() => _startupEntryRepairResults = []",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "viewModel.SetStartupLoadState(\n"
            + "            startupLoadState,\n"
            + "            _getStartupEntryRepairResults());",
            controllerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "_clearStartupEntryRepairResults();",
            controllerSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Entry_shortcut_sync_uses_a_file_lease_and_non_link_artifacts()
    {
        var serviceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutService.cs"));

        Assert.Contains(
            "FileShare.None",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"entry-shortcut-sync.lock\"",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "AcquireSyncLease()",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "StageDeletionIntents(",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "\".entry-shortcut-*.tmp\"",
            serviceSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"tmp.lnk\"",
            serviceSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"rollback.lnk\"",
            serviceSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Entry_shortcut_save_transaction_and_startup_reconcile_share_App_service()
    {
        var serviceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutService.cs"));
        var interfaceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutSyncResult.cs"));
        var settingsSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ViewModels",
            "ManagerViewModel.cs"));
        var appSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "App.xaml.cs"));

        Assert.Contains(
            "SaveAndSyncAsync(",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "StageResult",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "SaveAndSyncAsync(",
            settingsSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "StageDeletionIntentsUnderLease(",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "await saveAsync(cancellationToken);",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "SyncConfigurationUnderLease(",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "ReconcileLatestAsync(",
            interfaceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "configurationWasSupplied = configuration is not null;",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "if (!configurationWasSupplied)",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "token => _groupStore!.LoadAsync(token)",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "configuration = reconcileResult.Configuration;",
            appSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            ".ReconcileAsync(configuration)",
            appSource,
            StringComparison.Ordinal);
        var launcherLoad = appSource.IndexOf(
            "private async Task<bool> LoadLauncherConfigurationAsync",
            StringComparison.Ordinal);
        var reconcile = appSource.IndexOf(
            ".ReconcileLatestAsync(",
            launcherLoad,
            StringComparison.Ordinal);
        var presentation = appSource.IndexOf(
            "_currentConfiguration = configuration;",
            launcherLoad,
            StringComparison.Ordinal);
        var suppliedGuard = appSource.IndexOf(
            "if (!configurationWasSupplied)",
            launcherLoad,
            StringComparison.Ordinal);
        Assert.True(
            suppliedGuard >= 0
            && suppliedGuard < reconcile
            && reconcile < presentation);
        Assert.Contains(
            "Entry shortcut startup reconciliation requires repair.",
            appSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void App_routes_initial_and_broker_group_ids_to_presentation()
    {
        var appSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "App.xaml.cs"));

        Assert.Contains(
            "RouteActivationAsync(\n                AppRuntimeContext.Options.GroupId)",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "RouteActivationAsync(request.GroupId)",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "Guid? requestedGroupId = null",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "var preferredGroupId = requestedGroupId\n                ?? _launcherViewModel.SelectedGroup?.Id;",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "LauncherPresentationBuilder.Create(\n                    configuration,\n                    preferredGroupId,\n                    requestedGroupId: requestedGroupId)",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "requestedGroupId: requestedGroupId",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "presentation.MissingRequestedGroupId",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"Group not found\"",
            appSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_mode_routes_initial_and_null_requests_to_Manager()
    {
        var appSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "App.xaml.cs"));

        Assert.Contains(
            "RouteActivationAsync(\n                AppRuntimeContext.Options.GroupId)",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "RouteActivationAsync(request.GroupId)",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "AppRuntimeContext.Options.Mode == ApplicationMode.Manager",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "&& requestedGroupId is null",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "AppRuntimeContext.Options.Mode != ApplicationMode.EntryHost",
            appSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "ApplicationMode.Group",
            appSource,
            StringComparison.Ordinal);
        var managerRoute = appSource.IndexOf(
            "AppRuntimeContext.Options.Mode == ApplicationMode.Manager",
            StringComparison.Ordinal);
        var entryHostGuard = appSource.IndexOf(
            "if (AppRuntimeContext.Options.Mode != ApplicationMode.EntryHost)",
            managerRoute,
            StringComparison.Ordinal);
        var openManager = appSource.IndexOf(
            "await OpenManagerAsync();",
            managerRoute,
            StringComparison.Ordinal);

        Assert.True(managerRoute >= 0);
        Assert.True(entryHostGuard > managerRoute);
        Assert.True(openManager > managerRoute);
        Assert.True(openManager < entryHostGuard);
        Assert.DoesNotContain(
            "LoadLauncherConfigurationAsync",
            appSource[managerRoute..entryHostGuard],
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "_managerWindowController.Open(_currentConfiguration)",
            appSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Group_icon_generation_offloads_image_composition_and_encoding()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "GroupIconService.cs"));
        var taskRun = source.IndexOf(
            "await Task.Run(",
            StringComparison.Ordinal);
        var composition = source.IndexOf(
            "var composite = Compose(group, assets);",
            taskRun,
            StringComparison.Ordinal);
        var writing = source.IndexOf(
            "IconImageWriter.WriteIcoAsync(",
            composition,
            StringComparison.Ordinal);

        Assert.True(taskRun >= 0);
        Assert.True(composition > taskRun);
        Assert.True(writing > composition);
    }

    [Fact]
    public void Orphan_group_selector_is_disabled_and_guarded()
    {
        var xaml = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "MainWindow.xaml"));
        var windowSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "MainWindow.xaml.cs"));
        var viewModelSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ViewModels",
            "LauncherViewModel.cs"));

        Assert.Contains(
            "IsEnabled=\"{x:Bind ViewModel.CanSelectGroup, Mode=OneWay}\"",
            xaml,
            StringComparison.Ordinal);
        Assert.Contains(
            "if (!ViewModel.CanSelectGroup)",
            windowSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "public bool CanSelectGroup => !IsMissingRequestedGroup;",
            viewModelSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_awaits_post_save_apply_under_interaction_lock()
    {
        var windowSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs"));
        var controllerSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Windows",
            "ManagerWindowController.cs"));
        var viewModelSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ViewModels",
            "ManagerViewModel.cs"));

        Assert.Contains(
            "ViewModel.IsApplyingSavedConfiguration = true;",
            windowSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "await saveCompleted(",
            windowSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "private async Task OnSaveCompletedAsync",
            controllerSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "async void OnSaveCompleted",
            controllerSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "IsSaving || IsApplyingSavedConfiguration",
            viewModelSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Entry_shortcut_recovery_artifacts_are_not_temporary_links()
    {
        var serviceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutService.cs"));

        Assert.Contains(
            "RollbackLinkExtension = \"rollback.recovery\"",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "\".entry-shortcut-*.tmp\"",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "$\".entry-shortcut-*.{RollbackLinkExtension}\"",
            serviceSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "RestoreRollbackCopy(",
            serviceSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "rollback.tmp",
            serviceSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "rollback.lnk",
            serviceSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Entry_shortcut_group_overloads_guard_manager_target()
    {
        var serviceSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Services",
            "EntryShortcutService.cs"));
        const string groupOverloadMarker =
            "public EntryShortcutSyncResult CreateOrUpdate(AppGroup group)";
        var groupOverloadStart = serviceSource.IndexOf(
            groupOverloadMarker,
            StringComparison.Ordinal);
        var pathOverloadStart = serviceSource.IndexOf(
            "public EntryShortcutSyncResult CreateOrUpdate(",
            groupOverloadStart + groupOverloadMarker.Length,
            StringComparison.Ordinal);
        var collisionGuardStart = serviceSource.IndexOf(
            "private static EntryShortcutSyncResult? "
            + "RejectManagerShortcutCollision(",
            pathOverloadStart,
            StringComparison.Ordinal);
        var groupOverload = serviceSource[
            groupOverloadStart..pathOverloadStart];
        var pathOverload = serviceSource[
            pathOverloadStart..collisionGuardStart];
        var managerOverloadsStart = serviceSource.IndexOf(
            "public EntryShortcutSyncResult CreateOrUpdateManager()",
            pathOverloadStart,
            StringComparison.Ordinal);
        var collisionGuard = serviceSource[
            collisionGuardStart..managerOverloadsStart];
        var managerOverloads = serviceSource[
            managerOverloadsStart..
            serviceSource.IndexOf(
                "public EntryShortcutSyncResult Delete(",
                managerOverloadsStart,
                StringComparison.Ordinal)];

        Assert.Contains(
            "RejectManagerShortcutCollision(",
            groupOverload,
            StringComparison.Ordinal);
        Assert.Contains(
            "RejectManagerShortcutCollision(",
            pathOverload,
            StringComparison.Ordinal);
        Assert.True(
            groupOverload.IndexOf(
                "RejectManagerShortcutCollision(",
                StringComparison.Ordinal)
            < groupOverload.IndexOf(
                "return CreateOrUpdate(",
                StringComparison.Ordinal));
        Assert.True(
            pathOverload.IndexOf(
                "RejectManagerShortcutCollision(",
                StringComparison.Ordinal)
            < pathOverload.IndexOf(
                "return CreateOrUpdateCore(",
                StringComparison.Ordinal));
        Assert.DoesNotContain(
            "RejectManagerShortcutCollision(",
            managerOverloads,
            StringComparison.Ordinal);
        Assert.Contains(
            "EntryFileNamePolicy.IsManagerFileName(entryFileName)",
            collisionGuard,
            StringComparison.Ordinal);
        Assert.Matches(
            @"EntryFileNamePolicy\.IsManagerFileName\(\s*"
            + @"Path\.GetFileName\(outputPath\)\s*\)",
            collisionGuard);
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
            @"%LOCALAPPDATA%\GroupsOnTaskbar\entry-shortcut-deletions.json",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            @"%LOCALAPPDATA%\GroupsOnTaskbar\entry-shortcut-sync.lock",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "Taskbar pinning remains a manual user action",
            readme,
            StringComparison.Ordinal);
    }
}
