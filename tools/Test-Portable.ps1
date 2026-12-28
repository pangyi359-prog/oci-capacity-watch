# Maintainer smoke test. No installation, profile reads, OCI calls or notifications.
[CmdletBinding(DefaultParameterSetName='Release')]
param(
    [Parameter(Mandatory=$true)][string]$Archive,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256,
    [Parameter(Mandatory=$true,ParameterSetName='Release')]
    [ValidatePattern('^[a-fA-F0-9]{40}$')][string]$PublisherThumbprint,
    [Parameter(Mandatory=$true,ParameterSetName='Review')][switch]$LocalReview
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not [Environment]::Is64BitProcess) { throw 'Use x64 PowerShell.' }
if ($PSCmdlet.ParameterSetName -eq 'Review' -and -not $LocalReview) { throw 'Invalid review request.' }
$archivePath = (Resolve-Path -LiteralPath $Archive).ProviderPath
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $archivePath).Hash -ne $Sha256) { throw 'ZIP SHA-256 mismatch.' }
$workspace = Join-Path ([IO.Path]::GetTempPath()) ('OCW ' + [char]0x6D4B + [char]0x8BD5 + ' ' + [Guid]::NewGuid().ToString('N').Substring(0,8))
if (Test-Path -LiteralPath $workspace) { throw 'Use an empty scratch directory.' }
$null = New-Item -ItemType Directory -Path $workspace
$root = Join-Path $workspace 'App'
$null = New-Item -ItemType Directory -Path $root
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
$paths = @{}
try {
    [long]$size = 0
    foreach ($entry in $zip.Entries) {
        $key = $entry.FullName
        $size += $entry.Length
        if ($paths.ContainsKey($key) -or $entry.Length -gt 64MB -or $size -gt 180MB -or
            $key -notmatch '\A[A-Za-z0-9_.-]+(/[A-Za-z0-9_.-]+)*\z' -or
            $key -match '(^|/)\.{1,2}(/|$)' -or $key -match '\.(/|$)' -or
            ($key -match '\.exe$' -and $key -cnotin @('CapacityWatch.exe','ocw-runtime/python.exe'))) {
            throw 'Unexpected archive entry.'
        }
        $path = [IO.Path]::GetFullPath((Join-Path $root $key))
        if (-not $path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase) -or $path.Length -gt 245) {
            throw 'Use a short local scratch directory.'
        }
        $paths[$key] = $path
        $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$path,$false)
    }
} finally { $zip.Dispose() }
$manifest = Join-Path $root 'SHA256SUMS.txt'
$seen = @{}
foreach ($line in [IO.File]::ReadAllLines($manifest)) {
    if ($line -cnotmatch '\A([0-9a-f]{64})  (.+)\z') {throw 'Invalid manifest row.'}
    $key = $Matches[2]
    $hash = $Matches[1]
    if ($seen.ContainsKey($key) -or $key -eq 'SHA256SUMS.txt' -or -not $paths.ContainsKey($key)) {throw 'Unexpected manifest entry.'}
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $paths[$key]).Hash -ne $hash) {throw 'Component mismatch.'}
    $seen[$key] = $true
}
if ($paths.Count -ne $seen.Count + 1) {throw 'Missing manifest rows.'}
foreach ($key in @('CapacityWatch.exe','ocw-runtime/python.exe','licenses/SOURCES.txt','START-HERE.txt','BUILD.txt')) {
    if (-not $seen.ContainsKey($key)) {throw 'Incomplete portable edition.'}
}
$exe = $paths['CapacityWatch.exe']
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
if ($version.FileVersion -ne '0.6.0.0') {throw 'Unexpected executable version.'}
if ($version.ProductVersion -cne '0.6.0-beta.1' -or
    ([IO.File]::ReadAllLines($paths['BUILD.txt'])[0] -cne 'Version 0.6.0-beta.1')) {throw 'Unexpected beta identity.'}
if ($paths.Keys -match '(?i)(^|/)vcruntime[^/]*\.dll$') {throw 'Unexpected VC runtime redistribution.'}
foreach ($key in @('licenses/sources/crc32c-2.8.tar.gz','licenses/sources/certifi-2026.11.20.tar.gz','docs/THIRD-PARTY.md')) {
    if (-not $seen.ContainsKey($key)) {throw 'Missing source or attribution.'}
}
$signature = 'NOT_VALIDATED_LOCAL_REVIEW'
if (-not $LocalReview) {
    $signed = Get-AuthenticodeSignature -LiteralPath $exe
    if ($signed.Status -ne 'Valid' -or $signed.SignerCertificate.Thumbprint -ne $PublisherThumbprint -or
        $null -eq $signed.TimeStamperCertificate) {throw 'Publisher or timestamp verification failed.'}
    $signature = 'VALID_WITH_TIMESTAMP'
}
$info = New-Object Diagnostics.ProcessStartInfo
$info.FileName = $exe
$info.Arguments = '--self-check'
$info.WorkingDirectory = $workspace
$info.CreateNoWindow = $true
$info.UseShellExecute = $false
$info.EnvironmentVariables.Clear()
foreach ($k in @('SystemRoot','WINDIR','PROGRAMDATA','PROGRAMFILES')) {
    $info.EnvironmentVariables[$k] = [Environment]::GetEnvironmentVariable($k)
}
foreach ($k in @('USERPROFILE','LOCALAPPDATA','APPDATA','TEMP','TMP')) {
    $info.EnvironmentVariables[$k] = $workspace
}
$info.EnvironmentVariables['PATH'] = [Environment]::SystemDirectory
$timer = [Diagnostics.Stopwatch]::StartNew()
$child = [Diagnostics.Process]::Start($info)
try {
    if (-not $child.WaitForExit(120000)) {throw 'Package test timed out.'}
    if ($child.ExitCode -ne 0) {throw ('Offline check failed: ' + $child.ExitCode)}
} finally { $child.Dispose() }
[ordered]@{
    ArchiveSHA256=$Sha256
    ExtractedFolder=$root
    Entries=$paths.Count
    FileVersion=$version.FileVersion
    Signature=$signature
    SelfCheck=0
    Cloud='NOT_TESTED'
    CleanWindows='REQUIRES_EXTERNAL_CONFIRMATION'
    Seconds=[Math]::Round($timer.Elapsed.TotalSeconds,2)
    Utc=[DateTimeOffset]::UtcNow.ToString('o')
} | ConvertTo-Json
