[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $AppPath,

    [ValidateSet("All", "Corrupt", "Unreadable", "UnsupportedSchema")]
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
$utf8WithoutBom = [System.Text.UTF8Encoding]::new($false)
$automation = New-Object -ComObject "UIAutomationClient.CUIAutomation"
if ($null -eq $automation) {
    throw "The Windows UI Automation client could not be created."
}

$uiaProcessIdPropertyId = 30002
$uiaAutomationIdPropertyId = 30011
$uiaInvokePatternId = 10000
$treeScopeDescendants = 4

$states = if ($State -eq "All") {
    @("Corrupt", "Unreadable", "UnsupportedSchema")
}
else {
    @($State)
}

if ((Test-Path -LiteralPath $settingsPath -PathType Container)) {
    throw "The real settings path is already a directory: $settingsPath"
}
if (Test-Path -LiteralPath $resetJournalPath) {
    throw "Finish the pending settings reset before running this gate."
}

$hadOriginalSettings = Test-Path -LiteralPath $settingsPath -PathType Leaf
$originalSettingsBackupPath =
    "${settingsPath}.uia-gate-$([Guid]::NewGuid().ToString("N"))"
if ($hadOriginalSettings) {
    Move-Item `
        -LiteralPath $settingsPath `
        -Destination $originalSettingsBackupPath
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

    return $process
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
        $process.Refresh()
        if (-not $process.HasExited) {
            $process.Kill()
            $process.WaitForExit()
        }
        $process.Dispose()
        Remove-TestSettings
    }
}

try {
    foreach ($managerState in $states) {
        Test-ManagerState -Kind $managerState
    }
}
finally {
    Remove-TestSettings
    if ($hadOriginalSettings
        -and (Test-Path -LiteralPath $originalSettingsBackupPath)) {
        Move-Item `
            -LiteralPath $originalSettingsBackupPath `
            -Destination $settingsPath
    }
}
