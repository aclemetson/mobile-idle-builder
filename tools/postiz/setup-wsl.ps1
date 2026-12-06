# Sets up Postiz on the Windows server (server-windows) inside WSL2.
# Run over RDP in an elevated Windows PowerShell, from a copy of tools\postiz:
#   powershell -ExecutionPolicy Bypass -File .\setup-wsl.ps1
# Safe to run again; each step skips work that is already done.
# Runbook: docs/runbooks/postiz-self-host.md
# ASCII only: Windows PowerShell 5.1 misreads non-ASCII characters in scripts.

$ErrorActionPreference = 'Stop'
$Distro = 'Ubuntu-24.04'
$TaskName = 'Postiz WSL keep-alive'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path

function Write-Step($text) { Write-Host ''; Write-Host "== $text" -ForegroundColor Cyan }

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this from an elevated (Run as administrator) PowerShell window.'
}

Write-Step 'WSL and Ubuntu'
$distros = @()
try { $distros = (wsl.exe --list --quiet) -replace "`0", '' | Where-Object { $_ -ne '' } } catch { }
if ($distros -notcontains $Distro) {
    # No --no-launch: that downloads the distro without registering it, so `wsl -d` can't find it.
    # The first launch asks for a Linux user name and password; type exit afterwards.
    wsl.exe --install -d $Distro
    Write-Host ''
    Write-Host 'If Windows asked for a restart, restart, then run this script again.'
    Write-Host "If Ubuntu opened and you created a user, type exit there (if still open) and run this script again."
    exit 0
}
wsl.exe --set-default-version 2 | Out-Null

$linuxUser = (wsl.exe -d $Distro -- whoami).Trim()
if ($linuxUser -eq 'root' -or -not $linuxUser) {
    throw "Open $Distro once with:  wsl -d $Distro  and create a normal Linux user, then run this script again."
}
Write-Host "Linux user: $linuxUser"

Write-Step 'systemd in WSL (Docker needs it)'
$wslConf = wsl.exe -d $Distro -u root -- sh -c 'cat /etc/wsl.conf 2>/dev/null || true'
if (-not ($wslConf -match 'systemd\s*=\s*true')) {
    wsl.exe -d $Distro -u root -- sh -c 'printf "\n[boot]\nsystemd=true\n" >> /etc/wsl.conf'
    wsl.exe --terminate $Distro
    Write-Host 'enabled'
} else {
    Write-Host 'already on'
}

Write-Step 'WSL memory cap (leaves the rest for Unity builds)'
$wslConfig = Join-Path $env:USERPROFILE '.wslconfig'
if (-not (Test-Path $wslConfig)) {
    "[wsl2]`r`nmemory=4GB`r`nprocessors=2`r`n" | Set-Content -Path $wslConfig -Encoding ascii
    wsl.exe --shutdown
    Write-Host "wrote $wslConfig (4 GB, 2 cores)"
} else {
    Write-Host "$wslConfig already exists; left as is. Check it caps memory (about 4GB is enough)."
}

Write-Step 'Keep WSL running at boot, logged on or not'
if (-not (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue)) {
    $cred = Get-Credential -UserName "$env:USERDOMAIN\$env:USERNAME" -Message 'Windows password, so the task can start WSL at boot'
    $action = New-ScheduledTaskAction -Execute 'wsl.exe' -Argument "-d $Distro --exec /bin/sleep infinity"
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -User $cred.UserName -Password $cred.GetNetworkCredential().Password -RunLevel Highest | Out-Null
    Write-Host "registered '$TaskName'"
} else {
    Write-Host "'$TaskName' already registered"
}
Start-ScheduledTask -TaskName $TaskName

Write-Step 'Install or update Postiz inside WSL'
$installPath = (wsl.exe -d $Distro -- wslpath -a ((Join-Path $Here 'install.sh') -replace '\\', '/')).Trim()
wsl.exe -d $Distro -- bash $installPath
$code = $LASTEXITCODE
if ($code -eq 2) {
    Write-Host ''
    Write-Host "Edit the settings with:  wsl -d $Distro -- nano ~/postiz/.env"
    Write-Host 'Then run this script again.'
} elseif ($code -ne 0) {
    throw "install.sh failed with exit code $code"
}
