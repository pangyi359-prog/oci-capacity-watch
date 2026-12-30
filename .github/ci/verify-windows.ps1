# Verifies a clean, fixed public source tree. This script has no network or release step.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Source,
    [Parameter(Mandatory)][string] $Scratch
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$expectedCommit = '666fbd0c3167ef0280711c1babb1874c4653009b'
$expectedTree = '01116be4775e1005d40032103a36a5362c474fb5'
$product = '0.6.0-beta.1'
$fileVersion = '0.6.0.0'
$expectedCount = 715
# SHA-256 of the ordered PASS lines, UTF-8 with LF separators and no trailing newline.
$expectedCases = '6C1B14BCD1D836C933ED217B123EF0BE78189E93C8919FDE279907BC26DFBB60'

if (-not $IsWindows -or -not [Environment]::Is64BitProcess) { throw 'Use x64 PowerShell 7 on Windows.' }
$root = (Resolve-Path -LiteralPath $Source).ProviderPath
$tempRoot = (Resolve-Path -LiteralPath $Scratch).ProviderPath
function Read-Revision([string[]] $Flags) {
    $result = & git --no-optional-locks -C $root @Flags
    if ($LASTEXITCODE -ne 0) { throw 'Could not verify Git input.' }
    return $result
}
function Assert-Source {
    if ((Read-Revision @('rev-parse','HEAD')) -cne $expectedCommit -or
        (Read-Revision @('rev-parse','HEAD^{tree}')) -cne $expectedTree -or
        (Read-Revision @('status','--porcelain=v1','--untracked-files=all'))) {
        throw 'Unapproved or modified source.'
    }
}
Assert-Source
if ((Test-Path -LiteralPath (Join-Path $root 'build')) -or
    (Read-Revision @('ls-files','--others','--ignored','--exclude-standard'))) {
    throw 'Use a new checkout without previous products.'
}
# The .NET Framework disk-error fixture creates nested synthetic directory names.
# Give it a fresh short root without changing Windows long path policy.
$profileRoot = Join-Path $tempRoot ([IO.Path]::GetRandomFileName())
if ($profileRoot.Length -gt 82 -or (Test-Path -LiteralPath $profileRoot)) {
    throw 'Provide a short, private scratch directory with space for nested test paths.'
}
[void](New-Item -Path $profileRoot -ItemType Directory -ErrorAction Stop)
$proc = [Diagnostics.ProcessStartInfo]::new()
$proc.FileName = Join-Path ([Environment]::SystemDirectory) 'cmd.exe'
$proc.WorkingDirectory = $root
$proc.UseShellExecute = $false
$proc.CreateNoWindow = $true
$proc.Arguments = '/d /c test.cmd'
$proc.RedirectStandardOutput = $true
$proc.RedirectStandardError = $true
$proc.StandardOutputEncoding = [Text.Encoding]::UTF8
$proc.StandardErrorEncoding = [Text.Encoding]::UTF8
# Do not pass runner tokens, file-command paths, the checkout environment or any profiles to tests.
$proc.Environment.Clear()
foreach ($n in 'SystemRoot','ComSpec','ProgramFiles','ProgramFiles(x86)','ProgramW6432','ProgramData','WINDIR',
                  'PATHEXT','SystemDrive','NUMBER_OF_PROCESSORS','PROCESSOR_ARCHITECTURE','OS') {
    $v = [Environment]::GetEnvironmentVariable($n)
    if ($v) { $proc.Environment[$n] = $v }
}
foreach ($n in 'USERPROFILE','HOME','APPDATA','LOCALAPPDATA','TEMP','TMP') { $proc.Environment[$n] = $profileRoot }
$proc.Environment['PATH'] = [Environment]::SystemDirectory + ';' + $env:WINDIR + ';' +
    (Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0')
$proc.Environment['PIP_NO_INDEX'] = '1'
$proc.Environment['PYTHONDONTWRITEBYTECODE'] = '1'
$started = [DateTime]::UtcNow
$child = [Diagnostics.Process]::Start($proc)
try {
    $stdout = $child.StandardOutput.ReadToEndAsync()
    $stderr = $child.StandardError.ReadToEndAsync()
    if (-not $child.WaitForExit(600000)) {
        $child.Kill($true)
        throw 'Native build timed out.'
    }
    $lines = $stdout.GetAwaiter().GetResult() -split '\r?\n'
    $errors = $stderr.GetAwaiter().GetResult()
    $code = $child.ExitCode
} finally { $child.Dispose() }
# Print only the fixed-format summary. Do not expose paths or interpret test output as workflow commands.
$cases = @($lines | Where-Object { $_ -cmatch '^PASS  ' })
$bytes = [Text.Encoding]::UTF8.GetBytes([string]::Join([char]10, $cases))
$caseHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
if ($code -ne 0 -or $errors.Trim().Length -ne 0 -or
    $cases.Count -ne $expectedCount -or $caseHash -cne $expectedCases -or
    @($lines -ceq 'OK count=709 skipped=0').Count -ne 1 -or
    @($lines -ceq 'OK --restart-fixture completed').Count -ne 2 -or
    @($lines -ceq 'All selected offline suites completed.').Count -ne 1 -or
    @($lines -cmatch '^(FAIL|ERROR|SKIP)').Count -ne 0) {
    throw "Native verification failed. Exit $code, checks $($cases.Count), digest $caseHash."
}
Assert-Source
$app = Get-Item -LiteralPath (Join-Path $root 'build\CapacityWatch.exe')
if ($app.LastWriteTimeUtc -lt $started.AddSeconds(-1) -or $app.VersionInfo.ProductVersion -cne $product -or
    $app.VersionInfo.FileVersion -cne $fileVersion -or $app.VersionInfo.ProductName -cne 'OCI Capacity Watch') {
    throw 'Executable version or build date mismatch.'
}
$stream = [IO.BinaryReader]::new([IO.File]::OpenRead($app.FullName))
try {
    $stream.BaseStream.Position = 60
    $stream.BaseStream.Position = $stream.ReadUInt32()
    if ($stream.ReadUInt32() -ne 0x4550 -or $stream.ReadUInt16() -ne 0x8664) { throw 'Expected an x64 PE file.' }
} finally { $stream.Dispose() }
$exeHash = (Get-FileHash -LiteralPath $app.FullName -Algorithm SHA256).Hash
@(
    '## OCI Capacity Watch · Windows x64'
    ''
    "- Product version $product"
    "- Application commit $expectedCommit"
    "- Application tree $expectedTree"
    "- Desktop checks $expectedCount passed, 0 skipped"
    "- Test list SHA-256 $caseHash"
    "- Unsigned executable SHA-256 $exeHash"
    ''
    'Verification only. The binary stays on the temporary runner. No cloud tests, signing or distribution.'
)
