# Verifies the pinned source in an isolated Windows checkout. Never signs or uploads a file.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Source,
    [Parameter(Mandatory)][string] $Scratch
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$expectedCommit = '965f4cd54f1b3c3a384950a61218ddee67303efc'
$expectedTree = '3e8a8201a21b635132e6531e1e075295f743fb82'
$product = '0.8.0'
$fileVersion = '0.8.0.8'
$expectedCount = 1498
# SHA-256 of the ordered PASS lines, UTF-8 with LF separators and no trailing newline.
$expectedCases = 'CEFEB3E2CB5B256A6A440EB5FAA49A7859D4CE3559CA26A8DB5EE1F9AAE8127A'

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
# Check the entire ordered transcript before emitting any test names. One optional final line
# break is normalized. Unexpected output, skips, reordering or any text changes fail closed.
$expectedLog = 'D3AF0615434CECD29DCB70CBBFDCD6EABFD2A1B42D0893B6277563788131B694'
if ($lines.Count -gt 1 -and $lines[-1] -ceq '') { $lines = $lines[0..($lines.Count - 2)] }
$logBytes = [Text.Encoding]::UTF8.GetBytes([string]::Join([char]10, $lines))
$logHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($logBytes))
$cases = @($lines | Where-Object { $_ -cmatch '^PASS  ' })
$bytes = [Text.Encoding]::UTF8.GetBytes([string]::Join([char]10, $cases))
$caseHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
if ($code -ne 0 -or $errors.Length -ne 0 -or
    $lines.Count -ne 1512 -or $logHash -cne $expectedLog -or
    @($cases -cnotmatch '^PASS  [a-zA-Z0-9 ,./"\[\]_{}-]{1,110}$').Count -ne 0 -or
    $cases.Count -ne $expectedCount -or $caseHash -cne $expectedCases -or
    @($lines -ceq 'OK count=709 skipped=0').Count -ne 1 -or
    @($lines -ceq 'LOCAL_070 count=239 skipped=0').Count -ne 1 -or
    @($lines -ceq 'STABILITY_080 count=544 skipped=0').Count -ne 1 -or
    @($lines -ceq 'OK --restart-fixture completed').Count -ne 2 -or
    @($lines -ceq 'All selected offline suites completed.').Count -ne 1 -or
    @($lines -cmatch '^(FAIL|ERROR|SKIP)').Count -ne 0) {
    throw "Native verification failed. Exit $code, checks $($cases.Count), digest $caseHash."
}
Assert-Source
$app = Get-Item -LiteralPath (Join-Path $root 'build\CapacityWatch.exe')
if ($app.LastWriteTimeUtc -lt $started.AddSeconds(-1) -or $app.VersionInfo.ProductVersion -cne $product -or
    $app.VersionInfo.IsDebug -or $app.VersionInfo.OriginalFilename -cne 'CapacityWatch.exe' -or
    $app.VersionInfo.FileVersion -cne $fileVersion -or $app.VersionInfo.ProductName -cne 'OCI Capacity Watch') {
    throw 'Executable version or build date mismatch.'
}
$stream = [IO.BinaryReader]::new([IO.File]::OpenRead($app.FullName))
try {
    $stream.BaseStream.Position = 60
    $stream.BaseStream.Position = $stream.ReadUInt32()
    if ($stream.ReadUInt32() -ne 0x4550 -or $stream.ReadUInt16() -ne 0x8664) { throw 'Expected an x64 PE file.' }
} finally { $stream.Dispose() }
# Read the actual RT_MANIFEST / CREATEPROCESS_MANIFEST_RESOURCE_ID entry as data.
# The compiler for this single-language manifest emits one language under ID 1.
function Assert-WindowsIdentity([string] $Image, [string] $Manifest) {
    $version = [Reflection.AssemblyName]::GetAssemblyName($Image).Version.ToString()
    $expected = [IO.File]::ReadAllBytes($Manifest)
    if ($version -cne '0.8.0.0' -or [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($expected)) -cne
        'A54B426DD2712DD0078FCADFAA14392B6A2C241EF2992CB18F2916ADE2296299') {
        throw 'Unexpected assembly version or source manifest.'
    }
    $xml = [xml][Text.Encoding]::UTF8.GetString($expected)
    if ($xml.assembly.assemblyIdentity.name -cne 'CapacityWatch.App' -or
        $xml.assembly.assemblyIdentity.version -cne $version) {
        throw 'Windows and managed assembly identities disagree.'
    }
    $file = [IO.File]::OpenRead($Image)
    try {
        $pe = [System.Reflection.PortableExecutable.PEReader]::new($file)
        try {
            $table = $pe.PEHeaders.PEHeader.ResourceTableDirectory
            $data = [byte[]]$pe.GetSectionData($table.RelativeVirtualAddress).GetContent(0, $table.Size)
            $dir = 0
            foreach ($id in 24, 1, $null) {
                $named = [BitConverter]::ToUInt16($data, $dir + 12)
                $count = [BitConverter]::ToUInt16($data, $dir + 14)
                $first = $dir + 16 + 8 * $named
                if ($count -lt 1 -or $first + 8 * $count -gt $data.Length -or
                    ($null -eq $id -and ($count -ne 1 -or $named -ne 0))) {
                    throw 'Invalid Windows resource directory.'
                }
                $entry = $null
                for ($n = 0; $n -lt $count; $n++) {
                    $at = $first + 8 * $n
                    if ($null -eq $id -or [BitConverter]::ToUInt32($data, $at) -eq $id) {
                        if ($null -ne $entry) { throw 'Duplicate Windows manifest entry.' }
                        $entry = [BitConverter]::ToUInt32($data, $at + 4)
                    }
                }
                if ($null -eq $entry -or (($entry -ge 2147483648L) -ne ($null -ne $id))) {
                    throw 'Missing or misdirected Windows manifest entry.'
                }
                $dir = $entry -band 0x7fffffff
                if ($dir -gt $data.Length - 16) { throw 'Truncated Windows resource directory.' }
            }
            $rva = [BitConverter]::ToUInt32($data, $dir)
            $size = [BitConverter]::ToUInt32($data, $dir + 4)
            $offset = [long]$rva - $table.RelativeVirtualAddress
            if ($size -ne $expected.Length -or $offset -lt 0 -or $offset + $size -gt $data.Length -or
                [Convert]::ToBase64String($data, $offset, $size) -cne [Convert]::ToBase64String($expected)) {
                throw 'Embedded Windows manifest does not match the reviewed source.'
            }
        } finally { $pe.Dispose() }
    } finally { $file.Dispose() }
}
Assert-WindowsIdentity -Image $app.FullName -Manifest (Join-Path $root 'app.manifest')
# Print only the verified, static test labels to the job log. Never pass them to the
# step-summary file. Prefixing and the character allowlist prevent workflow commands.
for ($i = 0; $i -lt $cases.Count; $i++) {
    Write-Host ('OCW-CHECK {0:D4} {1}' -f ($i + 1), $cases[$i])
}
$exeHash = (Get-FileHash -LiteralPath $app.FullName -Algorithm SHA256).Hash
@(
    '## OCI Capacity Watch · v0.8.0 source preview · Windows x64'
    ''
    "- Product version $product"
    '- Embedded Windows manifest version 0.8.0.0 matches the managed assembly and reviewed manifest'
    "- Application commit $expectedCommit"
    "- Application tree $expectedTree"
    "- Desktop checks $expectedCount passed, 0 skipped"
    "- Test list SHA-256 $caseHash"
    "- Full desktop transcript SHA-256 $logHash"
    "- Unsigned executable SHA-256 $exeHash"
    ''
    'Source verification only. No cloud checks, signing, artifact uploads or distribution.'
)
