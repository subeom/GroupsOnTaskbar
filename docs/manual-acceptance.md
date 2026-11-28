# Manual acceptance checklist

Run these checks on a Windows 11 x64 desktop with the .NET 10 SDK installed.

## Build and launch

1. Restore, build, and test from the repository root:

   ```powershell
   dotnet restore GroupsOnTaskbar.sln
   dotnet build GroupsOnTaskbar.sln -c Release -p:Platform=x64
   dotnet test tests/GroupsOnTaskbar.Tests/GroupsOnTaskbar.Tests.csproj -c Release
   ```

2. Publish the self-contained Windows x64 output:

   ```powershell
   dotnet publish src/GroupsOnTaskbar.App/GroupsOnTaskbar.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:Platform=x64 -o artifacts/publish/win-x64
   ```

3. Launch the executable from the publish directory:

   ```powershell
   artifacts\publish\win-x64\GroupsOnTaskbar.App.exe
   ```

4. Pin the current interim entry manually by right-clicking the running icon
   on the taskbar and choosing **Pin to taskbar**.

## Taskbar behavior

- [ ] Clicking the pin opens the launcher above the clicked taskbar location.
- [ ] Clicking the pin again hides the launcher instead of opening a second one.
- [ ] No second taskbar button appears while the launcher is visible.
- [ ] `Esc` hides the launcher.
- [ ] Clicking outside the launcher hides it.

## Groups and launching

- [ ] Two groups can be created, renamed, reordered, and deleted.
- [ ] One `.exe` and one `.lnk` shortcut can be added to each group.
- [ ] Shortcuts can be reordered and removed.
- [ ] Launching a valid shortcut starts the app and then hides the launcher.
- [ ] A renamed or deleted target shows an unavailable state with Edit/Remove
      actions and does not hide the launcher.
- [ ] Configuration survives restarting the app and signing out and back in.

## Display and accessibility

- [ ] Light theme and dark theme both render correctly.
- [ ] 100%, 150%, and 200% Windows text scaling remain usable; the Taskbar
      Groups Manager scrolls instead of clipping.
- [ ] With two monitors, clicking the pin on each monitor keeps the launcher
      inside that monitor's work area.
- [ ] Keyboard only: group selection, arrow navigation, `Enter` to launch,
      Manager, Save, Cancel, and `Esc` all work with visible focus.

## Recovery

- [ ] Replacing `settings-v1.json` with invalid JSON shows the
      "Settings file cannot be read" dialog.
- [ ] **Back up and reset** creates a timestamped `.corrupt.json` file and
      starts with empty settings.
- [ ] **Exit** leaves the original file unchanged.
- [ ] Making the settings file unreadable (for example by denying access) shows
      "Settings could not be opened" and exits without overwriting the file.

## Manager state reachability

These checks apply when the Taskbar Groups Manager shortcut launches
`GroupsOnTaskbar.App.exe --manager`. They are separate from the generic group
launcher recovery dialog above.

- [ ] With no settings file, the Manager opens its normal **No groups yet**
      state instead of showing a startup dialog or exiting.
- [ ] A loaded or migrated configuration opens the normal editable Manager and
      reconciles Start entries from a fresh read held under the shortcut-sync lease.
- [ ] Corrupt JSON opens the **Settings are corrupt** state in the Manager.
- [ ] An unreadable settings path opens the **Settings are unreadable** state in
      the Manager.
- [ ] An unsupported schema opens the **Settings schema is unsupported** state
      in the Manager.
- [ ] Each locked state offers its exact Exit action, remains non-editable, and
      leaves the settings source unchanged.
- [ ] A failure to inspect load state opens the Manager runtime-unavailable state
      rather than triggering the group launcher's generic recovery or exit.

## Windows-only native UIA release gate

The portable `ManagerUiContractTests` and manager-state source tests inspect
XAML and routing contracts. They do not launch native WinUI controls and must
not be reported as native UI Automation coverage.

On an actual Windows 11 x64 desktop, run the complete native release gate
against the published executable:

```powershell
pwsh -NoProfile -File .\scripts\Verify-ManagerUi.ps1 `
  -AppPath .\artifacts\publish\win-x64\GroupsOnTaskbar.App.exe `
  -State All
```

To run only the 10-cycle save/reopen gate:

```powershell
pwsh -NoProfile -File .\scripts\Verify-ManagerUi.ps1 `
  -AppPath .\artifacts\publish\win-x64\GroupsOnTaskbar.App.exe `
  -State RoundTrip
```

The `scripts/Verify-ManagerUi.ps1` gate refuses non-Windows hosts and refuses
to run while another `GroupsOnTaskbar.App` process is active. Before staging
test data, it moves the settings, reset/journal and lock files, Start entries,
generated icons and caches, deletion ledger, and logs into an isolated
temporary gate root. It restores every moved path in `finally`, after stopping
the test process, and fails rather than reporting success if that process exits
during a save/close round trip. It temporarily stages Corrupt, Unreadable, and
UnsupportedSchema settings states and invokes each state Exit action through
native Windows UI Automation. `State All` also stages a valid v2 file, drives
groups **A** and **B**, verifies each group's two accessible app names,
reorders the second group, saves, reopens, and repeats for 10 cycles. A
successful run prints exactly `MANAGER_UIA_OK` after restoration and its final
persisted-order check.

- [ ] Task 20 native UIA gate completed successfully on a real Windows 11 x64
      host. Leave this unchecked until the command above is actually run there.

Taskbar Groups stores per-user local data under:

- Configuration: `%LOCALAPPDATA%\GroupsOnTaskbar\settings-v1.json`
- Current log: `%LOCALAPPDATA%\GroupsOnTaskbar\Logs\taskbar-groups.log`
- Previous log: `%LOCALAPPDATA%\GroupsOnTaskbar\Logs\taskbar-groups.previous.log`
