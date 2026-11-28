[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $AppPath,

    [ValidateSet(
        "All",
        "Corrupt",
        "Unreadable",
        "UnsupportedSchema",
        "RoundTrip")]
    [string] $State = "All"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if (-not [OperatingSystem]::IsWindows()) {
    throw "This native UIA gate requires Windows."
}

$resolvedAppPath = (Resolve-Path -LiteralPath $AppPath).Path
if (-not (Test-Path -LiteralPath $resolvedAppPath -PathType Leaf)) {
    throw "The published application path is not a file: $resolvedAppPath"
}

$activeManagerProcess = Get-Process `
    -Name "GroupsOnTaskbar.App" `
    -ErrorAction SilentlyContinue
if ($null -ne $activeManagerProcess) {
    throw "Close every GroupsOnTaskbar.App process before running this gate."
}

$localAppData = [Environment]::GetFolderPath(
    [Environment+SpecialFolder]::LocalApplicationData)
if ([string]::IsNullOrWhiteSpace($localAppData)) {
    throw "The Windows local application data folder was not found."
}

$dataRoot = Join-Path $localAppData "GroupsOnTaskbar"
$settingsPath = Join-Path $dataRoot "settings-v1.json"
$resetJournalPath = "${settingsPath}.reset-pending.json"
$writerLockPath = "${settingsPath}.lock"
$deletionLedgerPath = Join-Path $dataRoot "entry-shortcut-deletions.json"
$syncLeasePath = Join-Path $dataRoot "entry-shortcut-sync.lock"
$iconCachePath = Join-Path $dataRoot "IconCache"
$logsPath = Join-Path $dataRoot "Logs"

$roamingAppData = [Environment]::GetFolderPath(
    [Environment+SpecialFolder]::ApplicationData)
if ([string]::IsNullOrWhiteSpace($roamingAppData)) {
    throw "The Windows roaming application data folder was not found."
}

$startFolderPath = Join-Path `
    $roamingAppData `
    "Microsoft\Windows\Start Menu\Programs\Taskbar Groups"
$iconOutputPath = Join-Path `
    $localAppData `
    "Taskbar Groups\Icons"
$managerUiCreatedParentPaths = @(
    @(
        $dataRoot,
        (Join-Path $localAppData "Taskbar Groups")
    ) | Where-Object {
        -not (Test-Path -LiteralPath $_)
    }
)

if ([string]::IsNullOrWhiteSpace($env:TEMP)) {
    throw "The Windows temporary folder was not found."
}

$managerUiGateRoot = Join-Path `
    $env:TEMP `
    "TaskbarGroups-ManagerUi-$([Guid]::NewGuid().ToString("N"))"
$managerUiBackupRoot = Join-Path $managerUiGateRoot "backup"
$movedManagerUiPaths =
    [System.Collections.Generic.List[object]]::new()
$gateProcessIds =
    [System.Collections.Generic.HashSet[int]]::new()
$utf8WithoutBom = [System.Text.UTF8Encoding]::new($false)
$automation = $null

$uiaProcessIdPropertyId = 30002
$uiaControlTypePropertyId = 30003
$uiaNamePropertyId = 30005
$uiaIsEnabledPropertyId = 30010
$uiaAutomationIdPropertyId = 30011
$uiaButtonControlTypeId = 50000
$uiaInvokePatternId = 10000
$treeScopeDescendants = 4

$states = if ($State -eq "All") {
    @("Corrupt", "Unreadable", "UnsupportedSchema", "RoundTrip")
}
else {
    @($State)
}

function Move-ManagerUiPath {
    param(
        [string] $SourcePath,
        [string] $DestinationPath
    )

    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        try {
            Move-Item `
                -LiteralPath $SourcePath `
                -Destination $DestinationPath
            return
        }
        catch {
            $isTransient = $_.Exception -is [IO.IOException] `
                -or $_.Exception -is [UnauthorizedAccessException]
            if (-not $isTransient
                -or $timer.Elapsed.TotalSeconds -ge 10) {
                throw
            }

            Start-Sleep -Milliseconds 100
        }
    }
}

function Move-IfExists {
    param([string] $Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        return
    }

    $null = New-Item `
        -Path $managerUiBackupRoot `
        -ItemType Directory `
        -Force
    $itemName = [IO.Path]::GetFileName($Path)
    $backupPath = Join-Path `
        $managerUiBackupRoot `
        "$($movedManagerUiPaths.Count.ToString("D4"))-$itemName"
    Move-ManagerUiPath `
        -SourcePath $Path `
        -DestinationPath $backupPath
    $null = $movedManagerUiPaths.Add([pscustomobject] @{
        OriginalPath = $Path
        BackupPath = $backupPath
    })
}

function Get-ManagerUiDataRootArtifacts {
    if (-not (Test-Path -LiteralPath $dataRoot -PathType Container)) {
        return @()
    }

    return @(
        foreach ($pattern in @(
            "settings-v1.pre-reset-*.json",
            ".settings-v1.json.*.tmp",
            ".entry-shortcut-deletions.json.*.tmp"
        )) {
            Get-ChildItem `
                -LiteralPath $dataRoot `
                -Filter $pattern `
                -File `
                -Force
        }
    )
}

function Save-ManagerUiExternalState {
    $paths = @(
        $settingsPath,
        $resetJournalPath,
        $writerLockPath,
        $deletionLedgerPath,
        $syncLeasePath,
        $iconCachePath,
        $logsPath,
        $startFolderPath,
        $iconOutputPath
    )
    foreach ($path in $paths) {
        Move-IfExists -Path $path
    }

    $dataRootArtifacts = @(Get-ManagerUiDataRootArtifacts)
    foreach ($dataRootArtifact in $dataRootArtifacts) {
        Move-IfExists -Path $dataRootArtifact.FullName
    }
}

function Restore-MovedPath {
    param([object] $MovedPath)

    if (-not (Test-Path -LiteralPath $MovedPath.BackupPath)) {
        throw "The Manager UIA backup is missing: $($MovedPath.BackupPath)"
    }

    if (Test-Path -LiteralPath $MovedPath.OriginalPath) {
        throw "The original Manager UIA path is occupied and cannot be restored: $($MovedPath.OriginalPath)"
    }

    $originalParent = Split-Path `
        -LiteralPath $MovedPath.OriginalPath `
        -Parent
    $null = New-Item `
        -Path $originalParent `
        -ItemType Directory `
        -Force
    Move-ManagerUiPath `
        -SourcePath $MovedPath.BackupPath `
        -DestinationPath $MovedPath.OriginalPath
}

function Remove-ManagerUiTestPath {
    param([string] $Path)

    if (Test-Path -LiteralPath $Path) {
        Remove-Item `
            -LiteralPath $Path `
            -Recurse `
            -Force
    }
}

function Remove-ManagerUiTestState {
    $removalErrors = @()
    $paths = @(
        $settingsPath,
        $resetJournalPath,
        $writerLockPath,
        $deletionLedgerPath,
        $syncLeasePath,
        $iconCachePath,
        $logsPath,
        $startFolderPath,
        $iconOutputPath
    )
    foreach ($path in $paths) {
        try {
            Remove-ManagerUiTestPath -Path $path
        }
        catch {
            $removalErrors += $_
        }
    }

    $dataRootArtifacts = @(Get-ManagerUiDataRootArtifacts)
    foreach ($dataRootArtifact in $dataRootArtifacts) {
        try {
            Remove-ManagerUiTestPath -Path $dataRootArtifact.FullName
        }
        catch {
            $removalErrors += $_
        }
    }

    if ($removalErrors.Count -gt 0) {
        $removalMessages = @(
            $removalErrors
            | ForEach-Object { $_.Exception.Message }
            | Select-Object -Unique
        )
        throw "Failed to remove Manager UIA test state: $($removalMessages -join '; ')"
    }
}

function Restore-ManagerUiExternalState {
    $restoreErrors = @()
    for (
        $index = $movedManagerUiPaths.Count - 1;
        $index -ge 0;
        $index--
    ) {
        try {
            Restore-MovedPath `
                -MovedPath $movedManagerUiPaths[$index]
        }
        catch {
            $restoreErrors += $_
        }
    }

    if ($restoreErrors.Count -gt 0) {
        $restoreMessages = @(
            $restoreErrors
            | ForEach-Object { $_.Exception.Message }
            | Select-Object -Unique
        )
        throw "Failed to restore Manager UIA external state: $($restoreMessages -join '; ')"
    }
}

function Remove-NewEmptyManagerUiParents {
    $parentErrors = @()
    for (
        $index = $managerUiCreatedParentPaths.Count - 1;
        $index -ge 0;
        $index--
    ) {
        $parentPath = [string]$managerUiCreatedParentPaths[$index]
        if (-not (Test-Path -LiteralPath $parentPath -PathType Container)) {
            continue
        }

        try {
            $children = @(Get-ChildItem `
                -LiteralPath $parentPath `
                -Force)
            if ($children.Count -gt 0) {
                throw "New Manager UIA parent path is not empty: $parentPath"
            }

            Remove-Item `
                -LiteralPath $parentPath `
                -Force
        }
        catch {
            $parentErrors += $_
        }
    }

    if ($parentErrors.Count -gt 0) {
        $parentMessages = @(
            $parentErrors
            | ForEach-Object { $_.Exception.Message }
            | Select-Object -Unique
        )
        throw "Failed to remove new Manager UIA parent paths: $($parentMessages -join '; ')"
    }
}

function Remove-TestSettings {
    if (Test-Path -LiteralPath $settingsPath) {
        Remove-Item `
            -LiteralPath $settingsPath `
            -Recurse `
            -Force
    }
}

function Set-TestSettings {
    param([string] $Kind)

    Remove-TestSettings
    $null = New-Item `
        -Path $dataRoot `
        -ItemType Directory `
        -Force

    switch ($Kind) {
        "Corrupt" {
            [IO.File]::WriteAllText(
                $settingsPath,
                "{",
                $utf8WithoutBom)
        }
        "Unreadable" {
            $null = New-Item `
                -Path $settingsPath `
                -ItemType Directory `
                -Force
        }
        "UnsupportedSchema" {
            [IO.File]::WriteAllText(
                $settingsPath,
                '{"schemaVersion":999}',
                $utf8WithoutBom)
        }
        default {
            throw "Unsupported Manager state: $Kind"
        }
    }
}

function New-RoundTripShortcut {
    param(
        [string] $DisplayName,
        [int] $SortOrder,
        [string] $TargetPath
    )

    return [pscustomobject] @{
        id = [Guid]::NewGuid().ToString("D")
        displayName = $DisplayName
        sortOrder = $SortOrder
        platformBindings = [pscustomobject] @{
            windows = [pscustomobject] @{
                kind = 0
                path = $TargetPath
                lastVerifiedResolvedPath = $null
                appUserModelId = $null
                packageFamilyName = $null
            }
            macOs = $null
        }
    }
}

function Set-RoundTripSettings {
    Remove-TestSettings
    $null = New-Item `
        -Path $dataRoot `
        -ItemType Directory `
        -Force

    $candidatePaths = @(
        (Join-Path $env:WINDIR "System32\notepad.exe"),
        (Join-Path $env:WINDIR "System32\cmd.exe")
    ) | Where-Object {
        Test-Path -LiteralPath $_ -PathType Leaf
    } | Select-Object -Unique
    if (@($candidatePaths).Count -lt 2) {
        throw "The native UIA round trip requires existing Windows System32 notepad.exe and cmd.exe targets."
    }

    $targetPaths = @($candidatePaths | Select-Object -First 2)
    $configuration = [pscustomobject] @{
        schemaVersion = 2
        groups = @(
            [pscustomobject] @{
                id = [Guid]::NewGuid().ToString("D")
                name = "A"
                sortOrder = 0
                entryFileName = "Taskbar Groups UIA A.lnk"
                shortcuts = @(
                    (New-RoundTripShortcut `
                        -DisplayName "A1" `
                        -SortOrder 0 `
                        -TargetPath $targetPaths[0]),
                    (New-RoundTripShortcut `
                        -DisplayName "A2" `
                        -SortOrder 1 `
                        -TargetPath $targetPaths[1])
                )
                icon = [pscustomobject] @{
                    backgroundPreset = "charcoal"
                }
            },
            [pscustomobject] @{
                id = [Guid]::NewGuid().ToString("D")
                name = "B"
                sortOrder = 1
                entryFileName = "Taskbar Groups UIA B.lnk"
                shortcuts = @(
                    (New-RoundTripShortcut `
                        -DisplayName "B1" `
                        -SortOrder 0 `
                        -TargetPath $targetPaths[0]),
                    (New-RoundTripShortcut `
                        -DisplayName "B2" `
                        -SortOrder 1 `
                        -TargetPath $targetPaths[1])
                )
                icon = [pscustomobject] @{
                    backgroundPreset = "charcoal"
                }
            }
        )
        labelDisplayMode = 0
        showAttentionBadge = $true
        featureContractVersions = @()
    }

    $settingsJson = $configuration | ConvertTo-Json -Depth 12
    [IO.File]::WriteAllText(
        $settingsPath,
        $settingsJson,
        $utf8WithoutBom)
}

function New-UiCondition {
    param(
        [int] $PropertyId,
        [object] $Value,
        [System.Diagnostics.Process] $Process
    )

    $propertyCondition = $automation.CreatePropertyCondition(
        $PropertyId,
        $Value)
    if ($null -eq $Process) {
        return $propertyCondition
    }

    $processCondition = $automation.CreatePropertyCondition(
        $uiaProcessIdPropertyId,
        [int] $Process.Id)
    return $automation.CreateAndCondition(
        $propertyCondition,
        $processCondition)
}

function Find-UiElement {
    param(
        [object] $Scope,
        [int] $PropertyId,
        [object] $Value,
        [System.Diagnostics.Process] $Process
    )

    $condition = New-UiCondition `
        -PropertyId $PropertyId `
        -Value $Value `
        -Process $Process
    return $Scope.FindFirst($treeScopeDescendants, $condition)
}

function Wait-UiElement {
    param(
        [object] $Scope,
        [string] $AutomationId,
        [System.Diagnostics.Process] $Process,
        [int] $TimeoutSeconds = 20
    )

    $idCondition = $automation.CreatePropertyCondition(
        $uiaAutomationIdPropertyId,
        $AutomationId)
    $condition = $idCondition
    if ($null -ne $Process) {
        $processCondition = $automation.CreatePropertyCondition(
            $uiaProcessIdPropertyId,
            [int] $Process.Id)
        $condition = $automation.CreateAndCondition(
            $idCondition,
            $processCondition)
    }

    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        if ($null -ne $Process) {
            $Process.Refresh()
            if ($Process.HasExited) {
                throw "Manager exited before '$AutomationId' became available."
            }
        }

        $element = $Scope.FindFirst($treeScopeDescendants, $condition)
        if ($null -ne $element) {
            return $element
        }

        Start-Sleep -Milliseconds 100
    }

    throw "UI Automation element '$AutomationId' was not found within $TimeoutSeconds seconds."
}

function Invoke-UiButton {
    param([object] $Button)

    $pattern = $Button.GetCurrentPattern($uiaInvokePatternId)
    if ($null -eq $pattern) {
        throw "The UI Automation Invoke pattern is unavailable."
    }

    $pattern.Invoke()
}

function Get-UiProperty {
    param(
        [object] $Element,
        [int] $PropertyId
    )

    return $Element.GetCurrentPropertyValue($PropertyId)
}

function Get-UiButtonChildOrder {
    param(
        [object] $Scope,
        [string[]] $ExpectedNames
    )

    $names = @($ExpectedNames)
    if ($names.Count -eq 0) {
        return @()
    }

    $nameCondition = $automation.CreatePropertyCondition(
        $uiaNamePropertyId,
        $names[0])
    for ($index = 1; $index -lt $names.Count; $index++) {
        $nameCondition = $automation.CreateOrCondition(
            $nameCondition,
            $automation.CreatePropertyCondition(
                $uiaNamePropertyId,
                $names[$index]))
    }

    $buttonCondition = $automation.CreatePropertyCondition(
        $uiaControlTypePropertyId,
        $uiaButtonControlTypeId)
    $condition = $automation.CreateAndCondition(
        $buttonCondition,
        $nameCondition)
    $elements = $Scope.FindAll($treeScopeDescendants, $condition)
    $actualNames = @()
    for ($index = 0; $index -lt $elements.Length; $index++) {
        $actualNames += [string](Get-UiProperty `
            -Element $elements.GetElement($index) `
            -PropertyId $uiaNamePropertyId)
    }

    return $actualNames
}

function Assert-UiNames {
    param(
        [string[]] $Expected,
        [string[]] $Actual,
        [string] $Description
    )

    $expectedNames = @($Expected)
    $actualNames = @($Actual)
    $matches = $expectedNames.Count -eq $actualNames.Count
    if ($matches) {
        for ($index = 0; $index -lt $expectedNames.Count; $index++) {
            if ($expectedNames[$index] -cne $actualNames[$index]) {
                $matches = $false
                break
            }
        }
    }

    if (-not $matches) {
        throw "$Description expected '$($expectedNames -join ',')' but UIA reported '$($actualNames -join ',')'."
    }
}

function Wait-UiButtonChildOrder {
    param(
        [object] $Scope,
        [string[]] $ExpectedNames,
        [System.Diagnostics.Process] $Process,
        [int] $TimeoutSeconds = 20
    )

    $expected = @($ExpectedNames)
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    $actual = @()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $Process.Refresh()
        if ($Process.HasExited) {
            throw "Manager exited before button order '$($expected -join ',')' became available."
        }

        $actual = @(Get-UiButtonChildOrder `
            -Scope $Scope `
            -ExpectedNames $expected)
        if ($actual.Count -eq $expected.Count) {
            $matches = $true
            for ($index = 0; $index -lt $expected.Count; $index++) {
                if ($actual[$index] -cne $expected[$index]) {
                    $matches = $false
                    break
                }
            }

            if ($matches) {
                return $actual
            }
        }

        Start-Sleep -Milliseconds 100
    }

    throw "Button order '$($expected -join ',')' was not found within $TimeoutSeconds seconds. Last UIA order: '$($actual -join ',')'."
}

function Wait-UiButtonByName {
    param(
        [object] $Scope,
        [string] $Name,
        [System.Diagnostics.Process] $Process,
        [int] $TimeoutSeconds = 20
    )

    $nameCondition = New-UiCondition `
        -PropertyId $uiaNamePropertyId `
        -Value $Name `
        -Process $Process
    $buttonCondition = $automation.CreatePropertyCondition(
        $uiaControlTypePropertyId,
        $uiaButtonControlTypeId)
    $condition = $automation.CreateAndCondition(
        $nameCondition,
        $buttonCondition)
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $Process.Refresh()
        if ($Process.HasExited) {
            throw "Manager exited before button '$Name' became available."
        }

        $element = $Scope.FindFirst($treeScopeDescendants, $condition)
        if ($null -ne $element) {
            return $element
        }

        Start-Sleep -Milliseconds 100
    }

    throw "UI Automation button '$Name' was not found within $TimeoutSeconds seconds."
}

function Wait-UiButtonEnabled {
    param(
        [object] $Button,
        [System.Diagnostics.Process] $Process,
        [int] $TimeoutSeconds = 20
    )

    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $Process.Refresh()
        if ($Process.HasExited) {
            throw "Manager exited before the UI Automation button became enabled."
        }

        try {
            if ([bool](Get-UiProperty `
                -Element $Button `
                -PropertyId $uiaIsEnabledPropertyId)) {
                return $Button
            }
        }
        catch {
        }

        Start-Sleep -Milliseconds 100
    }

    throw "The UI Automation button was not enabled within $TimeoutSeconds seconds."
}

function Assert-ManagerProcessAlive {
    param(
        [System.Diagnostics.Process] $Process,
        [string] $Operation
    )

    $Process.Refresh()
    if ($Process.HasExited) {
        throw "Manager exited $Operation."
    }
}

function Wait-UiElementMissing {
    param(
        [object] $Scope,
        [string] $AutomationId,
        [System.Diagnostics.Process] $Process,
        [int] $TimeoutSeconds = 20,
        [switch] $FailOnProcessExit
    )

    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $Process.Refresh()
        if ($Process.HasExited) {
            if ($FailOnProcessExit) {
                throw "Manager exited before UI Automation element '$AutomationId' disappeared."
            }

            return
        }

        $element = Find-UiElement `
            -Scope $Scope `
            -PropertyId $uiaAutomationIdPropertyId `
            -Value $AutomationId `
            -Process $Process
        if ($null -eq $element) {
            if ($FailOnProcessExit) {
                Assert-ManagerProcessAlive `
                    -Process $Process `
                    -Operation "while UI Automation element '$AutomationId' disappeared"
            }

            return
        }

        Start-Sleep -Milliseconds 100
    }

    throw "UI Automation element '$AutomationId' remained open after $TimeoutSeconds seconds."
}

function Wait-ManagerSaveCompletion {
    param(
        [object] $ManagerRoot,
        [object] $SaveButton,
        [System.Diagnostics.Process] $Process,
        [int] $TimeoutSeconds = 30,
        [bool] $RequireAlive = $true
    )

    Start-Sleep -Milliseconds 100
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $Process.Refresh()
        if ($Process.HasExited) {
            if ($RequireAlive) {
                throw "Manager exited while the round-trip save was being completed."
            }

            return
        }

        $desktop = $automation.GetRootElement()
        $openRoot = Find-UiElement `
            -Scope $desktop `
            -PropertyId $uiaAutomationIdPropertyId `
            -Value "ManagerRoot" `
            -Process $Process
        if ($null -eq $openRoot) {
            if ($RequireAlive) {
                Assert-ManagerProcessAlive `
                    -Process $Process `
                    -Operation "after the Manager window closed for save completion"
            }

            return
        }

        $isSaveComplete = $false
        try {
            $isSaveComplete = [bool](Get-UiProperty `
                -Element $SaveButton `
                -PropertyId $uiaIsEnabledPropertyId)
        }
        catch {
            $saveButton = Find-UiElement `
                -Scope $ManagerRoot `
                -PropertyId $uiaAutomationIdPropertyId `
                -Value "ManagerSaveButton" `
                -Process $Process
            $isSaveComplete = $null -eq $saveButton `
                -or [bool](Get-UiProperty `
                    -Element $saveButton `
                    -PropertyId $uiaIsEnabledPropertyId)
        }

        if ($isSaveComplete) {
            if ($RequireAlive) {
                Assert-ManagerProcessAlive `
                    -Process $Process `
                    -Operation "after the Manager save settled"
            }

            return
        }

        Start-Sleep -Milliseconds 100
    }

    throw "Manager save did not settle within $TimeoutSeconds seconds."
}

function Assert-TestSettingsUnchanged {
    param([string] $Kind)

    if ($Kind -eq "Unreadable") {
        if (-not (
            Test-Path -LiteralPath $settingsPath -PathType Container)) {
            throw "The Manager changed the staged unreadable settings path."
        }

        return
    }

    $expectedText = if ($Kind -eq "Corrupt") {
        "{"
    }
    else {
        '{"schemaVersion":999}'
    }
    $actualText = [IO.File]::ReadAllText($settingsPath, $utf8WithoutBom)
    if ($actualText -cne $expectedText) {
        throw "The Manager changed the staged $Kind settings file."
    }
}

function Start-Manager {
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $resolvedAppPath
    $startInfo.Arguments = "--manager"
    $startInfo.WorkingDirectory = Split-Path `
        -LiteralPath $resolvedAppPath `
        -Parent
    $startInfo.UseShellExecute = $false
    $process = [System.Diagnostics.Process]::Start($startInfo)
    if ($null -eq $process) {
        throw "The Manager process did not start."
    }

    $null = $gateProcessIds.Add([int]$process.Id)
    return $process
}

function Stop-Manager {
    param([System.Diagnostics.Process] $Process)

    $processId = [int]$Process.Id
    try {
        $Process.Refresh()
        if (-not $Process.HasExited) {
            $Process.Kill()
            if (-not $Process.WaitForExit(10000)) {
                throw "Manager process $processId did not terminate."
            }
        }

        $null = $gateProcessIds.Remove($processId)
    }
    finally {
        $Process.Dispose()
    }
}

function Stop-TrackedManagerProcesses {
    $stopErrors = @()
    foreach ($processId in @($gateProcessIds)) {
        try {
            $trackedProcess = Get-Process `
                -Id $processId `
                -ErrorAction SilentlyContinue
            if ($null -eq $trackedProcess) {
                $null = $gateProcessIds.Remove($processId)
                continue
            }

            if ($trackedProcess.ProcessName
                -eq "GroupsOnTaskbar.App") {
                Stop-Manager -Process $trackedProcess
            }
            else {
                $stopErrors += "Tracked process $processId is still alive as '$($trackedProcess.ProcessName)'."
                $trackedProcess.Dispose()
            }
        }
        catch {
            $stopErrors += "Failed to stop tracked Manager process ${processId}: $($_.Exception.Message)"
        }
    }

    $aliveProcessIds = @()
    foreach ($processId in @($gateProcessIds)) {
        $trackedProcess = Get-Process `
            -Id $processId `
            -ErrorAction SilentlyContinue
        if ($null -ne $trackedProcess) {
            $aliveProcessIds += [int]$trackedProcess.Id
            $trackedProcess.Dispose()
        }
        else {
            $null = $gateProcessIds.Remove($processId)
        }
    }

    if ($aliveProcessIds.Count -gt 0) {
        $stopErrors += "Tracked Manager processes are still alive: $($aliveProcessIds -join ', ')"
    }

    if ($stopErrors.Count -gt 0) {
        throw ($stopErrors -join "; ")
    }
}

function StopManagerProcessesOrThrow {
    Stop-TrackedManagerProcesses

    $aliveProcessIds = @()
    foreach ($processId in @($gateProcessIds)) {
        $trackedProcess = Get-Process `
            -Id $processId `
            -ErrorAction SilentlyContinue
        if ($null -ne $trackedProcess) {
            $aliveProcessIds += [int]$trackedProcess.Id
            $trackedProcess.Dispose()
        }
    }

    if ($aliveProcessIds.Count -gt 0) {
        throw "Tracked Manager processes are still alive: $($aliveProcessIds -join ', ')"
    }
}

function Test-ManagerState {
    param([string] $Kind)

    $expectations = @{
        "Corrupt" = @(
            "ManagerConfigCorruptState",
            "ManagerCorruptExitButton"
        )
        "Unreadable" = @(
            "ManagerConfigUnreadableState",
            "ManagerUnreadableExitButton"
        )
        "UnsupportedSchema" = @(
            "ManagerUnsupportedSchemaState",
            "ManagerUnsupportedExitButton"
        )
    }

    Set-TestSettings -Kind $Kind
    $process = Start-Manager
    try {
        $desktop = $automation.GetRootElement()
        $managerRoot = Wait-UiElement `
            -Scope $desktop `
            -AutomationId "ManagerRoot" `
            -Process $process
        $null = Wait-UiElement `
            -Scope $managerRoot `
            -AutomationId "ManagerStateBanner" `
            -Process $process
        $null = Wait-UiElement `
            -Scope $managerRoot `
            -AutomationId $expectations[$Kind][0] `
            -Process $process
        $exitButton = Wait-UiElement `
            -Scope $managerRoot `
            -AutomationId $expectations[$Kind][1] `
            -Process $process
        Invoke-UiButton -Button $exitButton

        if (-not $process.WaitForExit(15000)) {
            throw "Manager did not exit after the $Kind state action."
        }

        if ($process.ExitCode -ne 0) {
            throw "Manager exited with code $($process.ExitCode) for $Kind."
        }

        Assert-TestSettingsUnchanged -Kind $Kind
        Write-Host "Verified native Manager UIA state: $Kind"
    }
    finally {
        Stop-Manager -Process $process
        Remove-TestSettings
    }
}

function Close-ManagerAfterSave {
    param([System.Diagnostics.Process] $Process)

    $desktop = $automation.GetRootElement()
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 20) {
        $Process.Refresh()
        if ($Process.HasExited) {
            throw "Manager exited while the round trip was closing its window."
        }

        $managerRoot = Find-UiElement `
            -Scope $desktop `
            -PropertyId $uiaAutomationIdPropertyId `
            -Value "ManagerRoot" `
            -Process $Process
        if ($null -eq $managerRoot) {
            Assert-ManagerProcessAlive `
                -Process $Process `
                -Operation "after the Manager window closed"
            return
        }

        $cancelButton = Find-UiElement `
            -Scope $managerRoot `
            -PropertyId $uiaAutomationIdPropertyId `
            -Value "ManagerCancelButton" `
            -Process $Process
        if ($null -eq $cancelButton) {
            Start-Sleep -Milliseconds 100
            continue
        }

        try {
            $isEnabled = [bool](Get-UiProperty `
                -Element $cancelButton `
                -PropertyId $uiaIsEnabledPropertyId)
            $buttonName = [string](Get-UiProperty `
                -Element $cancelButton `
                -PropertyId $uiaNamePropertyId)
        }
        catch {
            Start-Sleep -Milliseconds 100
            continue
        }

        if ($isEnabled -and $buttonName -ceq "Close") {
            Invoke-UiButton -Button $cancelButton
            Wait-UiElementMissing `
                -Scope $desktop `
                -AutomationId "ManagerRoot" `
                -Process $Process `
                -TimeoutSeconds 20 `
                -FailOnProcessExit
            Assert-ManagerProcessAlive `
                -Process $Process `
                -Operation "after the Manager Close action"
            return
        }

        Start-Sleep -Milliseconds 100
    }

    throw "The Manager Cancel button did not become the Close action after save."
}

function Assert-PersistedGroupOrder {
    param([string[]] $ExpectedOrder)

    $expected = @($ExpectedOrder)
    $savedConfiguration = [IO.File]::ReadAllText(
        $settingsPath,
        $utf8WithoutBom) | ConvertFrom-Json
    $savedGroups = @($savedConfiguration.groups)
    $actualNames = @(
        $savedGroups | ForEach-Object { [string]$_.name }
    )
    Assert-UiNames `
        -Expected $expected `
        -Actual $actualNames `
        -Description "Persisted group order"

    for ($index = 0; $index -lt $savedGroups.Count; $index++) {
        if ([int]$savedGroups[$index].sortOrder -ne $index) {
            throw "Persisted group '$($savedGroups[$index].name)' has sortOrder $($savedGroups[$index].sortOrder); expected $index."
        }
    }
}

function Test-ManagerRoundTrip {
    Set-RoundTripSettings
    $expectedOrder = @("A", "B")

    try {
        for ($cycle = 1; $cycle -le 10; $cycle++) {
            $process = Start-Manager
            try {
                $desktop = $automation.GetRootElement()
                $managerRoot = Wait-UiElement `
                    -Scope $desktop `
                    -AutomationId "ManagerRoot" `
                    -Process $process
                $groupsRepeater = Wait-UiElement `
                    -Scope $managerRoot `
                    -AutomationId "ManagerGroupsRepeater" `
                    -Process $process
                $shortcutsRepeater = Wait-UiElement `
                    -Scope $managerRoot `
                    -AutomationId "ManagerShortcutsRepeater" `
                    -Process $process
                $null = Wait-UiButtonChildOrder `
                    -Scope $groupsRepeater `
                    -ExpectedNames $expectedOrder `
                    -Process $process

                if ($cycle -eq 1) {
                    $groupA = Wait-UiButtonByName `
                        -Scope $groupsRepeater `
                        -Name "A" `
                        -Process $process
                    Invoke-UiButton -Button $groupA
                    $null = Wait-UiButtonChildOrder `
                        -Scope $shortcutsRepeater `
                        -ExpectedNames @("A1 app", "A2 app") `
                        -Process $process
                    $groupB = Wait-UiButtonByName `
                        -Scope $groupsRepeater `
                        -Name "B" `
                        -Process $process
                    Invoke-UiButton -Button $groupB
                    $null = Wait-UiButtonChildOrder `
                        -Scope $shortcutsRepeater `
                        -ExpectedNames @("B1 app", "B2 app") `
                        -Process $process
                }

                $groupToMove = [string]$expectedOrder[1]
                $selectedGroupButton = Wait-UiButtonByName `
                    -Scope $groupsRepeater `
                    -Name $groupToMove `
                    -Process $process
                Invoke-UiButton -Button $selectedGroupButton
                $shortcutNames = @(
                    "$($groupToMove)1 app",
                    "$($groupToMove)2 app"
                )
                $actualShortcutNames = @(Wait-UiButtonChildOrder `
                    -Scope $shortcutsRepeater `
                    -ExpectedNames $shortcutNames `
                    -Process $process)
                Assert-UiNames `
                    -Expected $shortcutNames `
                    -Actual $actualShortcutNames `
                    -Description "Shortcuts for group $groupToMove"

                $moveUpButton = Wait-UiElement `
                    -Scope $managerRoot `
                    -AutomationId "ManagerMoveGroupUpButton" `
                    -Process $process
                $null = Wait-UiButtonEnabled `
                    -Button $moveUpButton `
                    -Process $process
                Invoke-UiButton -Button $moveUpButton

                $reordered = @(
                    $expectedOrder[1],
                    $expectedOrder[0]
                )
                $null = Wait-UiButtonChildOrder `
                    -Scope $groupsRepeater `
                    -ExpectedNames $reordered `
                    -Process $process

                $saveButton = Wait-UiElement `
                    -Scope $managerRoot `
                    -AutomationId "ManagerSaveButton" `
                    -Process $process
                $null = Wait-UiButtonEnabled `
                    -Button $saveButton `
                    -Process $process
                Invoke-UiButton -Button $saveButton
                Wait-ManagerSaveCompletion `
                    -ManagerRoot $managerRoot `
                    -SaveButton $saveButton `
                    -Process $process `
                    -RequireAlive $true

                $expectedOrder = $reordered
                Close-ManagerAfterSave -Process $process
                Write-Host "Verified native Manager UIA save/reopen cycle $cycle/10: $($reordered -join ',')"
            }
            finally {
                Stop-Manager -Process $process
            }
        }

        Assert-PersistedGroupOrder -ExpectedOrder $expectedOrder
        Write-Host "Verified native Manager UIA round trip: 10 cycles"
    }
    finally {
        Remove-TestSettings
    }
}

$managerUiStateSaved = $false
$managerUiGateSucceeded = $false
try {
    $null = New-Item `
        -Path $managerUiGateRoot `
        -ItemType Directory `
        -Force
    Save-ManagerUiExternalState
    $managerUiStateSaved = $true

    $automation = New-Object -ComObject "UIAutomationClient.CUIAutomation"
    if ($null -eq $automation) {
        throw "The Windows UI Automation client could not be created."
    }

    foreach ($managerState in $states) {
        if ($managerState -eq "RoundTrip") {
            Test-ManagerRoundTrip
        }
        else {
            Test-ManagerState -Kind $managerState
        }
    }

    $managerUiGateSucceeded = $true
}
finally {
    $cleanupSafe = $false
    $cleanupErrors = @()
    try {
        StopManagerProcessesOrThrow
        $cleanupSafe = $true
    }
    catch {
        Write-Warning "Manager UIA cleanup stopped because tracked processes are still alive."
        Write-Warning "Manager UIA backup root: $managerUiBackupRoot"
        foreach ($movedPath in $movedManagerUiPaths) {
            Write-Warning "Manager UIA backup: $($movedPath.OriginalPath) -> $($movedPath.BackupPath)"
        }

        throw
    }

    if ($cleanupSafe) {
        if ($managerUiStateSaved) {
            try {
                Remove-ManagerUiTestState
            }
            catch {
                $cleanupErrors += $_
            }
        }

        try {
            Restore-ManagerUiExternalState
        }
        catch {
            $cleanupErrors += $_
        }

        if ($managerUiStateSaved) {
            try {
                Remove-NewEmptyManagerUiParents
            }
            catch {
                $cleanupErrors += $_
            }
        }

        if ($cleanupErrors.Count -eq 0
            -and (Test-Path -LiteralPath $managerUiGateRoot)) {
            Remove-Item `
                -LiteralPath $managerUiGateRoot `
                -Recurse `
                -Force
        }
    }

    if ($cleanupErrors.Count -gt 0) {
        $cleanupMessages = @(
            $cleanupErrors
            | ForEach-Object { $_.Exception.Message }
            | Select-Object -Unique
        )
        throw "Failed to clean up the Manager UIA gate: $($cleanupMessages -join '; ')"
    }
}

if ($managerUiGateSucceeded) {
    Write-Host "MANAGER_UIA_OK"
}
