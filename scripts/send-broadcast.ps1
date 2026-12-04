<#
.SYNOPSIS
    Sends (or clears) the dev broadcast message (#661): writes broadcast.id, broadcast.title,
    broadcast.message, broadcast.untilUtc and broadcast.minVersion to Remote Config in one call.

.DESCRIPTION
    The single entry point for every trigger: the Dev Broadcast workflow, a local run, and later a
    Discord /broadcast command (via the workflow). broadcast.id is the current UTC time
    (yyyyMMddTHHmmZ), so a new message always sorts after the last one and shows once to everyone.

    Credentials come from the environment, as for set-remote-config.ps1:
    UGS_SERVICE_KEY_ID, UGS_SERVICE_SECRET, UGS_PROJECT_ID. The target defaults to
    UGS_ENV_ID_DEVELOPMENT, so production builds never see it.

.EXAMPLE
    ./scripts/send-broadcast.ps1 -Title "Heads up" -Message "New build tonight" -ExpiresInHours 24
.EXAMPLE
    ./scripts/send-broadcast.ps1 -Clear
.EXAMPLE
    ./scripts/send-broadcast.ps1 -WipeAtUtc "2026-12-05 18:00" -DryRun   # tester wipe + its warning (dev-wipe.yml)
.EXAMPLE
    ./scripts/send-broadcast.ps1 -CancelWipe
.EXAMPLE
    ./scripts/send-broadcast.ps1 -Message "Test" -DryRun
#>
param(
    [string] $Title = '',
    [string] $Message = '',
    [string] $UntilUtc = '',          # ISO-8601 UTC; wins over -ExpiresInHours
    [double] $ExpiresInHours = 0,     # 0 = never expires
    [string] $MinVersion = '',
    [string] $WipeAtUtc = '',         # yyyy-MM-dd HH:mm UTC: schedules a tester wipe (TesterWipe.cs); -Message adds a note
    [switch] $CancelWipe,
    [switch] $Clear,
    [switch] $DryRun,
    [string] $EnvironmentId = $env:UGS_ENV_ID_DEVELOPMENT
)

$ErrorActionPreference = 'Stop'

if (-not $EnvironmentId) { Write-Error 'No environment id. Set UGS_ENV_ID_DEVELOPMENT or pass -EnvironmentId.'; exit 1 }
$now = (Get-Date).ToUniversalTime()
$inv = [Globalization.CultureInfo]::InvariantCulture
$wipeValue = $null   # null = leave wipe.atUtc as it is
if ($WipeAtUtc -or $CancelWipe) {
    if ($EnvironmentId -ne $env:UGS_ENV_ID_DEVELOPMENT) { Write-Error 'A tester wipe only runs in the development environment.'; exit 1 }
}
if ($CancelWipe) {
    $wipeValue = ''
    $Title = 'Progress reset cancelled'
    $Message = 'The planned reset of test progress is cancelled. Your progress is safe.'
    $ExpiresInHours = 72
} elseif ($WipeAtUtc) {
    $styles = [Globalization.DateTimeStyles]'AssumeUniversal, AdjustToUniversal'
    $at = [datetime]::MinValue
    if (-not [datetime]::TryParseExact($WipeAtUtc.Trim(), 'yyyy-MM-dd HH:mm', $inv, $styles, [ref] $at)) {
        Write-Error 'WipeAtUtc must look like 2026-12-05 18:00 (UTC).'; exit 1
    }
    # 5 minutes is the in-game poll interval; the worker asks for 10 so a slow workflow start still passes.
    if ($at -lt $now.AddMinutes(5) -or $at -gt $now.AddDays(30)) { Write-Error 'WipeAtUtc must be 5 minutes to 30 days ahead.'; exit 1 }
    $wipeValue = $at.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", $inv)
    $note = $Message.Trim()
    $Title = 'Test progress reset'
    # The game shows the bracketed time in the player's own timezone (Broadcast.LocalizeTimes).
    $Message = "All test progress resets at [$($at.ToString('yyyy-MM-dd HH:mm', $inv)) UTC]. Everyone starts a new game then. Your sign-in and settings are kept."
    if ($note) { $Message += "`n`n$note" }
    $UntilUtc = $at.AddDays(3).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", $inv)
}

if (-not $Clear -and [string]::IsNullOrWhiteSpace($Message)) { Write-Error 'Message is empty. Pass -Message, or -Clear.'; exit 1 }

if (-not $UntilUtc -and $ExpiresInHours -gt 0) {
    $UntilUtc = $now.AddHours($ExpiresInHours).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", $inv)
}

$payload = [ordered]@{
    'broadcast.id'         = $now.ToString("yyyyMMdd'T'HHmm'Z'", $inv)
    'broadcast.title'      = if ($Clear) { '' } else { $Title.Trim() }
    'broadcast.message'    = if ($Clear) { '' } else { $Message.Trim() }
    'broadcast.untilUtc'   = if ($Clear) { '' } else { $UntilUtc.Trim() }
    'broadcast.minVersion' = if ($Clear) { '' } else { $MinVersion.Trim() }
}

if ($null -ne $wipeValue) { $payload['wipe.atUtc'] = $wipeValue }

$tmpDir = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$file = Join-Path $tmpDir 'broadcast.json'
[IO.File]::WriteAllText($file, ($payload | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))

$global:LASTEXITCODE = 0
& (Join-Path $PSScriptRoot 'set-remote-config.ps1') -EnvironmentId $EnvironmentId -JsonFile $file -DryRun:$DryRun
if ($LASTEXITCODE -ne 0) { exit 1 }

$summary = "Broadcast $($payload['broadcast.id']) (clear: $Clear, until: '$UntilUtc', dry run: $DryRun)"
Write-Host $summary
if ($env:GITHUB_STEP_SUMMARY) { $summary | Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8 }
