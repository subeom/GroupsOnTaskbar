# Taskbar Groups

Taskbar Groups is a packaged WinUI 3 launcher for Windows 11. It gives you one taskbar pin that opens grouped desktop application shortcuts without injecting into Explorer.

## Prerequisites

- Windows 11
- .NET 10 SDK
- Windows Developer Mode enabled (Settings → System → For developers). Enabling it requires administrator rights.
- Administrator rights once, to trust the local development signing certificate before installing the MSIX

Install the WinUI project templates if they are not already available:

```powershell
dotnet new install Microsoft.WindowsAppSDK.WinUI.CSharp.Templates
```

## Restore, build, test, and run

From the repository root:

```powershell
dotnet restore .\GroupsOnTaskbar.sln
dotnet build .\GroupsOnTaskbar.sln -c Debug
dotnet test .\tests\GroupsOnTaskbar.Tests\GroupsOnTaskbar.Tests.csproj -c Debug
dotnet run --project .\src\GroupsOnTaskbar.App\GroupsOnTaskbar.App.csproj -c Debug -p:Platform=x64
```

`dotnet run` launches the packaged WinUI app with package identity support supplied by the Windows App SDK build tooling. Developer Mode must be enabled for local registration.

## Create a development package

Build a signed x64 MSIX package for the current user:

```powershell
.\scripts\New-DevelopmentPackage.ps1
```

The script:

- reuses or creates a code-signing certificate in `CurrentUser\My` with subject `CN=Taskbar Groups Development`
- exports only the public certificate to `.\artifacts\package\TaskbarGroupsDevelopment.cer`
- imports that public certificate into `CurrentUser\TrustedPeople`
- imports it into `LocalMachine\TrustedPeople` when run elevated, and otherwise prints the elevated command you still need to run
- publishes the WinUI app as a signed x64 MSIX
- copies the newest package to `.\artifacts\package\TaskbarGroups_<version>_x64.msix`

Windows validates MSIX signatures against machine-scoped trust. If the script reported
that the certificate is not trusted for the local machine, run this once from an
elevated PowerShell prompt:

```powershell
Import-Certificate -FilePath .\artifacts\package\TaskbarGroupsDevelopment.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
```

> **Security warning.** This step makes your machine trust a self-signed
> certificate that lives only on your computer. Any MSIX package signed with
> that same certificate will then install without further prompting, so treat
> the private key as sensitive and never share the generated `.pfx` or the
> certificate's private key. This flow is intended for local development only,
> not for distributing builds to other people. Remove the certificate when you
> are done:
>
> ```powershell
> Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Subject -eq 'CN=Taskbar Groups Development' | Remove-Item
> Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq 'CN=Taskbar Groups Development' | Remove-Item
> ```

Skipping this step makes installation fail with `0x800B0109`
("The root certificate of the signature in the app package or bundle must be trusted").

Install the generated package for the current user:

```powershell
Add-AppxPackage .\artifacts\package\TaskbarGroups_0.1.1.0_x64.msix
```

## Pin Taskbar Groups from Start

After the package is installed:

1. Open Start.
2. Search for **Taskbar Groups**.
3. Right-click the app.
4. Choose **Pin to taskbar**.

The pinned taskbar icon is the single MVP entry point for launching your configured groups.

## Startup and UI reliability

Taskbar activation no longer uses the `AppLifecycle` COM redirect that produced
intermittent `0x80004003` exits. The primary process owns a same-user named
synchronization handle, and each secondary activation increments a counted
signal that is dispatched on the WinUI queue. Activation processing is serialized
while configuration reloads, so repeated clicks cannot race window visibility.

Groups and shortcuts are rendered with explicit `ItemsRepeater` button items
instead of recycled `ListView`/`GridView` containers. The controls support
keyboard focus directly and keep selection state in the view models. The package
and list behavior still require the interactive Windows checks linked below.

Configuration, persistence, recovery, placement, launch classification, target
editing, and activation synchronization are covered by the unit-test suite.

## CI and verification

Windows CI runs the Release x64 restore, build, and unit-test project for pull
requests to `main`, pushes to `main`, and manual dispatches. It uses Windows 2025
with .NET 10 x64, cancels superseded runs, uploads build/test diagnostics for
seven days, and uses a read-only GitHub token. Release builds are self-contained
so the trimming-enabled WinUI app has the runtime pack needed for ReadyToRun.

Run the same automated checks locally:

```powershell
dotnet restore .\GroupsOnTaskbar.sln -p:Configuration=Release -p:Platform=x64
dotnet build .\GroupsOnTaskbar.sln -c Release --no-restore -p:Platform=x64
dotnet test .\tests\GroupsOnTaskbar.Tests\GroupsOnTaskbar.Tests.csproj -c Release --no-build --no-restore
```

Interactive checks that need Developer Mode and an installed package are listed
in [docs/manual-acceptance.md](docs/manual-acceptance.md).

CI does not sign or publish MSIX packages, enable Developer Mode, create or trust
certificates, or register, install, and launch the app. Those desktop and
release checks remain manual.

## Prepare and publish the development release

The checked-in manifest version is the release package version with the fourth
segment added. For the current `0.1.1.0` manifest, create verified assets with:

```powershell
.\scripts\New-ReleaseArtifacts.ps1 -Version 0.1.1
```

The script verifies the manifest version, creates the signed MSIX and public
certificate, and writes SHA-256 checksums under `artifacts\release`. A
development release uses the self-signed local certificate documented above, so
mark it as a prerelease and do not describe it as a Microsoft Store or
production-signed package.

After the intended commit is pushed and its `v0.1.1` tag exists, publish the
verified files with GitHub CLI:

```powershell
gh release create v0.1.1 `
  .\artifacts\package\TaskbarGroups_0.1.1.0_x64.msix `
  .\artifacts\package\TaskbarGroupsDevelopment.cer `
  .\artifacts\release\SHA256SUMS.txt `
  --verify-tag `
  --prerelease `
  --title "Taskbar Groups 0.1.1 (development build)" `
  --generate-notes
```

## Configuration and logs

When installed as a packaged app, Taskbar Groups stores local data under:

- Configuration: `%LOCALAPPDATA%\Packages\GroupsOnTaskbar.TaskbarGroups_*\LocalState\settings-v1.json`
- Logs: `%LOCALAPPDATA%\Packages\GroupsOnTaskbar.TaskbarGroups_*\LocalState\Logs\taskbar-groups.log`
- Previous log after rotation: `%LOCALAPPDATA%\Packages\GroupsOnTaskbar.TaskbarGroups_*\LocalState\Logs\taskbar-groups.previous.log`

The `*` portion is the package family suffix generated by Windows from the publisher identity.

## MVP limitations

The current MVP intentionally does **not** provide:

- Explorer injection or custom controls inside the Windows taskbar
- more than one taskbar pin
- shortcut types beyond `.exe` and `.lnk`
- Microsoft Store app discovery or activation by AppUserModelID
- start-at-login behavior
- system tray or notification-area integration

## License

Released under the [MIT License](LICENSE).

Project scaffolding, XAML templates, and the placeholder images under
`src/GroupsOnTaskbar.App/Assets/` were generated by the official Microsoft
`dotnet new winui` templates and remain subject to their own license terms.
Replace the placeholder artwork before distributing your own build.
