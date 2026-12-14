# Rotates one UGS CI service account key (docs/runbooks/secrets.md, procedure A; #534).
#
# Unity has no public API for creating or revoking service account keys, so make the new key by hand first:
#   Unity Cloud Dashboard > Administration > Service accounts > <account> > Keys > Add key
# then run, from the repo root:
#   powershell -ExecutionPolicy Bypass -File scripts/rotate-ugs-key.ps1 -Account ci-project
#
# The script asks for the new Key ID and secret, sets both GitHub secrets, runs UGS Key Check and waits for it.
# Only when the check passes does it record the date (repository variable UGS_ROTATED_<ACCOUNT>, read by the
# Secret Rotation Reminder workflow), close the open reminder issue and add a line to the runbook's rotation log.
# Deleting the old key in the dashboard stays a manual last step: do it only after the check has passed.
#
# Needs: gh, logged in as the repo owner (secrets and variables need admin rights on the repo).

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('ci-project', 'ci-development', 'ci-symbols', 'ci-qa', 'ci-ccd')]
    [string]$Account,

    # Set the secrets but do not run UGS Key Check (nothing is recorded then). For when Actions is down.
    [switch]$SkipCheck
)

$ErrorActionPreference = 'Stop'

$prefixes = @{
    'ci-project'     = 'PROJECT'
    'ci-development' = 'DEV'
    'ci-symbols'     = 'SYMBOLS'
    'ci-qa'          = 'QA'
    'ci-ccd'         = 'CCD'
}
$prefix     = $prefixes[$Account]
$idName     = 'UGS_' + $prefix + '_SERVICE_KEY_ID'
$secretName = 'UGS_' + $prefix + '_SERVICE_KEY_SECRET'
$varName    = 'UGS_ROTATED_' + ($Account.ToUpper() -replace '-', '_')
$repoRoot   = Split-Path -Parent $PSScriptRoot

function Invoke-Gh {
    # Runs gh and stops on a non-zero exit code (PowerShell 5.1 does not do that for native commands).
    # The error names only the subcommand: the arguments can hold the secret.
    $out = & gh @args
    if ($LASTEXITCODE -ne 0) { throw ('gh ' + $args[0] + ' ' + $args[1] + ' failed with exit code ' + $LASTEXITCODE) }
    return $out
}

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'gh (GitHub CLI) is not on PATH.' }

Write-Host ''
Write-Host ('Rotating the ' + $Account + ' key: GitHub secrets ' + $idName + ' / ' + $secretName)
Write-Host 'Make the new key first: Unity Cloud Dashboard > Administration > Service accounts >'
Write-Host ('  ' + $Account + ' > Keys > Add key. Keep that tab open until this script has finished.')
Write-Host ''

$keyId = (Read-Host 'New Key ID').Trim()
$secure = Read-Host 'New Secret key (hidden)' -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
    $secret = ([Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)).Trim()
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}
if ([string]::IsNullOrEmpty($keyId) -or [string]::IsNullOrEmpty($secret)) { throw 'Key ID and secret are both required.' }
if ($keyId -eq $secret) { throw 'The Key ID and the secret are the same: one of them was pasted twice.' }

Invoke-Gh secret set $idName --body $keyId | Out-Null
Invoke-Gh secret set $secretName --body $secret | Out-Null
$secret = $null
Write-Host ('Set ' + $idName + ' and ' + $secretName + '.')

if ($SkipCheck) {
    Write-Host ''
    Write-Host 'Skipped UGS Key Check, so nothing was recorded. Run Actions > UGS Key Check by hand, then rerun this'
    Write-Host 'script without -SkipCheck (or set the variable yourself) once it passes. Keep the old key until then.'
    exit 0
}

# Start UGS Key Check (it runs from main) and find the run it created.
$started = (Get-Date).ToUniversalTime().AddSeconds(-5)
Invoke-Gh workflow run ugs-key-check.yml --ref main | Out-Null
Write-Host 'Started UGS Key Check; waiting for the run to appear...'

$run = $null
for ($i = 0; $i -lt 24 -and $run -eq $null; $i++) {
    Start-Sleep -Seconds 5
    $json = Invoke-Gh run list --workflow ugs-key-check.yml --event workflow_dispatch --limit 5 --json 'databaseId,createdAt,url'
    $run = ($json | Out-String | ConvertFrom-Json) |
        Where-Object { ([DateTime]$_.createdAt).ToUniversalTime() -ge $started } |
        Select-Object -First 1
}
if ($run -eq $null) { throw 'The UGS Key Check run did not appear within 2 minutes. Check Actions; the old key is still valid.' }
Write-Host ('Run: ' + $run.url)

# Poll rather than gh run watch, which can return while the run is still going.
$deadline = (Get-Date).AddMinutes(20)
do {
    Start-Sleep -Seconds 15
    $view = (Invoke-Gh run view $run.databaseId --json 'status,conclusion') | Out-String | ConvertFrom-Json
    Write-Host ('  ' + $view.status)
} while ($view.status -ne 'completed' -and (Get-Date) -lt $deadline)

if ($view.status -ne 'completed') { throw ('UGS Key Check is still running after 20 minutes: ' + $run.url) }
if ($view.conclusion -ne 'success') {
    Write-Host ''
    Write-Host ('UGS Key Check ended with "' + $view.conclusion + '". Nothing was recorded. Do NOT delete the old key.') -ForegroundColor Red
    Write-Host ('See the log: gh run view ' + $run.databaseId + ' --log-failed')
    Write-Host 'A FAIL on this account usually means a mistyped key: rerun this script with the same new key.'
    exit 1
}
Write-Host 'UGS Key Check passed.' -ForegroundColor Green

# Record the date for the reminder workflow.
$today = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
Invoke-Gh variable set $varName --body $today | Out-Null
Write-Host ('Recorded ' + $varName + ' = ' + $today + '.')

# Close the open reminder, if any.
$title = 'Rotate UGS key: ' + $Account
# Filtered here rather than with --search: PowerShell 5.1 mangles quotes inside native-command arguments.
$issues = (Invoke-Gh issue list --state open --label ci --limit 100 --json 'number,title') | Out-String | ConvertFrom-Json
foreach ($issue in @($issues)) {
    if ($issue -ne $null -and $issue.title -eq $title) {
        Invoke-Gh issue close $issue.number --reason completed --comment ('Rotated ' + $today + '; UGS Key Check passed: ' + $run.url) | Out-Null
        Write-Host ('Closed reminder #' + $issue.number + '.')
    }
}

# Add a line to the runbook's rotation log (commit it with your next docs change).
$runbook = Join-Path $repoRoot 'docs\runbooks\secrets.md'
if (Test-Path $runbook) {
    $line = '| ' + $today + ' | UGS `' + $Account + '` key | owner | rotated with scripts/rotate-ugs-key.ps1; Key Check run ' + $run.databaseId + ' |'
    $text = [IO.File]::ReadAllText($runbook)
    if (-not $text.EndsWith("`n")) { $line = "`n" + $line }
    [IO.File]::AppendAllText($runbook, $line + "`n", (New-Object System.Text.UTF8Encoding($false)))
    Write-Host 'Added the rotation to docs/runbooks/secrets.md (uncommitted).'
}

Write-Host ''
Write-Host 'Last steps, by hand:' -ForegroundColor Yellow
Write-Host ('  1. Dashboard > Service accounts > ' + $Account + ' > Keys: delete the OLD key (not ' + $keyId + ').')
Write-Host '  2. Update the password manager entry.'
