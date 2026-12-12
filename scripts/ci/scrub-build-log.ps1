param(
    [Parameter(Mandatory = $true)][string]$RawLog,
    [Parameter(Mandatory = $true)][string]$OutLog
)

# Writes a copy of a Unity build log that is safe to publish, then deletes the raw one.
#
# When Gradle fails, Unity prints every environment variable of the build process into its log. The log is
# uploaded as an artifact of a public repo, and GitHub masks secrets in step output only, not in artifacts
# (2026-12-12: the keystore passwords and unrelated server passwords were readable that way).
#
# Removes the "Environment Variables:" block, and replaces the value of every secret-looking variable
# wherever else it appears. Called by build-android.ps1; on any error no log is written.

$ErrorActionPreference = 'Stop'

$text = [System.IO.File]::ReadAllText($RawLog)

# The block runs from its heading to the next blank line.
$text = [regex]::Replace($text, '(?m)^Environment Variables:[ \t]*\r?\n(?:[^\r\n]+\r?\n)*', "Environment Variables: [removed]`r`n")

$secretName = '(?i)pass(word|wd|phrase)?|token|secret|credential|webhook|api_?key|service_?key|private_?key'
foreach ($var in [Environment]::GetEnvironmentVariables().GetEnumerator()) {
    if ($var.Key -match $secretName -and "$($var.Value)".Length -ge 4) {
        $text = $text.Replace("$($var.Value)", '[removed]')
    }
}

[System.IO.File]::WriteAllText($OutLog, $text, (New-Object System.Text.UTF8Encoding($false)))
Remove-Item -Force $RawLog
Write-Host "[build] Removed environment variables from the build log."
