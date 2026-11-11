$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$testDir = Join-Path ([IO.Path]::GetTempPath()) ('wtst-tests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testDir | Out-Null
$oldDataDir = $env:WTST_DATA_DIR
try {
    $env:WTST_DATA_DIR = $testDir
    $exe = Join-Path $testDir 'StatusTests.exe'
    & (Join-Path $root 'build.ps1') -OutputPath $exe -EntryPoint WarThunderSocialTap.StatusTests -ExtraSources (Join-Path $PSScriptRoot 'StatusTests.cs') -UseExampleSecrets
    & $exe
    if ($LASTEXITCODE -ne 0) { throw 'Status checks failed' }
} finally {
    $env:WTST_DATA_DIR = $oldDataDir
    $resolved = [IO.Path]::GetFullPath($testDir)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if ($resolved.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
