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
    ./scripts/send-broadcast.ps1 -Message "Test" -DryRun
#>
param(
    [string] $Title = '',
    [string] $Message = '',
    [string] $UntilUtc = '',          # ISO-8601 UTC; wins over -ExpiresInHours
    [double] $ExpiresInHours = 0,     # 0 = never expires
    [string] $MinVersion = '',
    [switch] $Clear,
    [switch] $DryRun,
    [string] $EnvironmentId = $env:UGS_ENV_ID_DEVELOPMENT
)

$ErrorActionPreference = 'Stop'

if (-not $EnvironmentId) { Write-Error 'No environment id. Set UGS_ENV_ID_DEVELOPMENT or pass -EnvironmentId.'; exit 1 }
if (-not $Clear -and [string]::IsNullOrWhiteSpace($Message)) { Write-Error 'Message is empty. Pass -Message, or -Clear.'; exit 1 }

$now = (Get-Date).ToUniversalTime()
$inv = [Globalization.CultureInfo]::InvariantCulture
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

$tmpDir = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$file = Join-Path $tmpDir 'broadcast.json'
[IO.File]::WriteAllText($file, ($payload | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))

$global:LASTEXITCODE = 0
& (Join-Path $PSScriptRoot 'set-remote-config.ps1') -EnvironmentId $EnvironmentId -JsonFile $file -DryRun:$DryRun
if ($LASTEXITCODE -ne 0) { exit 1 }

$summary = "Broadcast $($payload['broadcast.id']) (clear: $Clear, until: '$UntilUtc', dry run: $DryRun)"
Write-Host $summary
if ($env:GITHUB_STEP_SUMMARY) { $summary | Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8 }
