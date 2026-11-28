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
- [ ] 100%, 150%, and 200% Windows text scaling remain usable; Settings scrolls
      instead of clipping.
- [ ] With two monitors, clicking the pin on each monitor keeps the launcher
      inside that monitor's work area.
- [ ] Keyboard only: group selection, arrow navigation, `Enter` to launch,
      Settings, Save, Cancel, and `Esc` all work with visible focus.

## Recovery

- [ ] Replacing `settings-v1.json` with invalid JSON shows the
      "Settings file cannot be read" dialog.
- [ ] **Back up and reset** creates a timestamped `.corrupt.json` file and
      starts with empty settings.
- [ ] **Exit** leaves the original file unchanged.
- [ ] Making the settings file unreadable (for example by denying access) shows
      "Settings could not be opened" and exits without overwriting the file.

Taskbar Groups stores per-user local data under:

- Configuration: `%LOCALAPPDATA%\GroupsOnTaskbar\settings-v1.json`
- Current log: `%LOCALAPPDATA%\GroupsOnTaskbar\Logs\taskbar-groups.log`
- Previous log: `%LOCALAPPDATA%\GroupsOnTaskbar\Logs\taskbar-groups.previous.log`
