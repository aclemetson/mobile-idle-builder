param(
    [string]$Keystore = (Join-Path (Split-Path -Parent $PSScriptRoot) "secrets\mobile-idle-builder.keystore"),
    [string]$Alias = "mobile-idle-builder",
    [string]$JdkBin = "",
    [string]$Repo = "aclemetson/mobile-idle-builder",
    [switch]$SkipGitHub
)

# Gives the Android upload keystore a new password. The key inside stays the same, so Google Play is not
# involved and no upload key reset is used. See docs/runbooks/secrets.md, procedure E1.
#
# Run it yourself in a PowerShell window: it asks for the current passwords without showing them. The new
# password is copied to the clipboard once, for the password manager. Nothing is replaced until the new file
# has been opened with the new password, holds the same certificate, and has signed a test file.

$ErrorActionPreference = 'Stop'

function Read-Hidden([string]$Prompt) {
    $secure = Read-Host -Prompt $Prompt -AsSecureString
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
}

# keytool and jarsigner print notes to stderr, which Stop would turn into an error.
function Invoke-Tool([string]$Exe, [string[]]$Arguments) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $out = & $Exe @Arguments 2>&1 | ForEach-Object { "$_" } } finally { $ErrorActionPreference = $old }
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path -Leaf $Exe) failed: $($out -join ' ')" }
    return $out
}

function Get-Fingerprint([string]$File, [string]$PassVar) {
    $out = Invoke-Tool $keytool @('-J-Duser.language=en', '-list', '-v', '-keystore', $File, '-storepass:env', $PassVar, '-alias', $Alias)
    $line = $out | Where-Object { $_ -match 'SHA256:\s*([0-9A-F:]{95})' } | Select-Object -First 1
    if (-not $line) { throw "No certificate found for alias '$Alias'." }
    return ([regex]::Match($line, '[0-9A-F:]{95}')).Value
}

if (-not (Test-Path $Keystore)) { throw "Keystore not found: $Keystore" }
$Keystore = (Resolve-Path $Keystore).Path

if (-not $JdkBin) {
    $JdkBin = Get-ChildItem "C:\Program Files\Unity\Hub\Editor\*\Editor\Data\PlaybackEngines\AndroidPlayer\OpenJDK\bin" -Directory -ErrorAction SilentlyContinue |
        Select-Object -Last 1 -ExpandProperty FullName
}
if (-not $JdkBin) { throw "No Unity OpenJDK found. Pass -JdkBin." }
$keytool   = Join-Path $JdkBin "keytool.exe"
$jarsigner = Join-Path $JdkBin "jarsigner.exe"
$java      = Join-Path $JdkBin "java.exe"

# keytool can't read a PKCS12 file whose key has a different password than the file (Unity makes those), so a few
# lines of Java copy the key. Passwords come from the environment; nothing is printed.
$copyKey = @'
import java.io.*;
import java.security.*;
import java.security.cert.Certificate;

public class CopyKey {
    public static void main(String[] a) throws Exception {
        char[] store = System.getenv("MIB_OLD_STORE").toCharArray();
        char[] key = System.getenv("MIB_OLD_KEY").toCharArray();
        char[] fresh = System.getenv("MIB_NEW").toCharArray();
        KeyStore from = KeyStore.getInstance("PKCS12");
        try (InputStream in = new FileInputStream(a[0])) { from.load(in, store); }
        Key k;
        try { k = from.getKey(a[2], key); }
        catch (UnrecoverableKeyException e) { System.out.println("The KEY password is wrong."); System.exit(2); return; }
        Certificate[] chain = from.getCertificateChain(a[2]);
        if (k == null || chain == null) { System.out.println("No key found for that alias."); System.exit(3); }
        KeyStore to = KeyStore.getInstance("PKCS12");
        to.load(null, null);
        to.setKeyEntry(a[2], k, fresh, chain);
        try (OutputStream out = new FileOutputStream(a[1])) { to.store(out, fresh); }
    }
}
'@

if (-not $SkipGitHub) {
    $null = Get-Command gh -ErrorAction Stop
    $null = Invoke-Tool "gh" @('secret', 'list', '--repo', $Repo)
}

$newFile = "$Keystore.new"
$backup  = "$Keystore.old-password"
foreach ($f in $newFile, $backup) { if (Test-Path $f) { throw "$f is left from an earlier run. Check it, then move it away." } }
$work = Join-Path ([IO.Path]::GetTempPath()) ("keystore-check-" + [guid]::NewGuid().ToString('N'))

$sending = $false

try {
    $env:MIB_OLD_STORE = Read-Hidden "Current KEYSTORE password"
    $env:MIB_OLD_KEY   = Read-Hidden "Current KEY password (Enter if it is the same)"
    if (-not $env:MIB_OLD_KEY) { $env:MIB_OLD_KEY = $env:MIB_OLD_STORE }

    $before = Get-Fingerprint $Keystore 'MIB_OLD_STORE'

    # 32 letters and digits from the crypto generator, no look-alikes.
    $chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789'
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $new = New-Object Text.StringBuilder
    $b = New-Object byte[] 1
    while ($new.Length -lt 32) { $rng.GetBytes($b); if ($b[0] -lt 224) { $null = $new.Append($chars[$b[0] % 56]) } }
    $env:MIB_NEW = $new.ToString()

    # One password for both from now on.
    $null = New-Item -ItemType Directory $work
    $source = Join-Path $work "CopyKey.java"
    Set-Content -Path $source -Value $copyKey -Encoding ascii
    $null = Invoke-Tool $java @($source, $Keystore, $newFile, $Alias)

    $after = Get-Fingerprint $newFile 'MIB_NEW'
    if ($before -ne $after) { throw "The new file holds a different certificate. Nothing was replaced." }

    Set-Content -Path (Join-Path $work "a.txt") -Value "test" -Encoding ascii
    Compress-Archive -Path (Join-Path $work "a.txt") -DestinationPath (Join-Path $work "test.zip")
    $null = Invoke-Tool $jarsigner @('-keystore', $newFile, '-storepass:env', 'MIB_NEW', '-keypass:env', 'MIB_NEW', (Join-Path $work "test.zip"), $Alias)
    $verify = Invoke-Tool $jarsigner @('-verify', (Join-Path $work "test.zip"))
    if (-not ($verify -match 'jar verified')) { throw "The test signature did not verify. Nothing was replaced." }
    Write-Host "New file checked: same certificate, and it signs." -ForegroundColor Green

    Set-Clipboard -Value $env:MIB_NEW
    Write-Host ""
    Write-Host "The new password is on your clipboard. Save it in your password manager now, for both the keystore and the key."
    if ((Read-Host "Type SAVED once it is stored") -cne 'SAVED') { throw "Stopped before replacing anything." }

    Set-Clipboard -Value ' '

    if (-not $SkipGitHub) {
        $sending = $true
        $env:MIB_B64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($newFile))
        foreach ($pair in @(@('ANDROID_KEYSTORE_BASE64', 'MIB_B64'), @('ANDROID_KEYSTORE_PASS', 'MIB_NEW'), @('ANDROID_KEY_PASS', 'MIB_NEW'))) {
            # Through stdin, so the value never shows up in a process list. gh trims the line ending.
            [Environment]::GetEnvironmentVariable($pair[1]) | & gh secret set $pair[0] --repo $Repo
            if ($LASTEXITCODE -ne 0) { throw "Could not set $($pair[0]). The new file is at $newFile; run the three 'gh secret set' steps again before building." }
        }
    }

    Move-Item $Keystore $backup
    Move-Item $newFile $Keystore
    Write-Host ""
    Write-Host "Done. $Keystore has the new password." -ForegroundColor Green
    Write-Host "The old file is $backup. Delete it after the next Android build has signed and uploaded."
}
finally {
    foreach ($v in 'MIB_OLD_STORE', 'MIB_OLD_KEY', 'MIB_NEW', 'MIB_B64') { Remove-Item "Env:$v" -ErrorAction SilentlyContinue }
    if ((Test-Path $work)) { Remove-Item -Recurse -Force $work }
    # Once GitHub may have the new file, keep it. Before that it is only a leftover.
    if (-not $sending -and (Test-Path $newFile)) { Remove-Item -Force $newFile }
}
