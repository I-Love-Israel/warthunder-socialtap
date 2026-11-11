# Compiles the app with the C# compiler that ships with Windows. Nothing to install.
param([string]$OutputPath, [string]$EntryPoint, [string[]]$ExtraSources = @(), [switch]$UseExampleSecrets)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc" }

# Secrets.cs holds your token and is git-ignored; create it from the template on first build.
$secrets = Join-Path $src 'Secrets.cs'
if (-not (Test-Path $secrets)) { Copy-Item (Join-Path $src 'Secrets.cs.example') $secrets }

New-Item -ItemType Directory -Force $dist | Out-Null
$out = Join-Path $dist 'WarThunderSocialTap.exe'
if ($OutputPath) { $out = $OutputPath }

$targetKind = if ($EntryPoint) { '/target:exe' } else { '/target:winexe' }
$cscArgs = @('/nologo', $targetKind, '/optimize+', "/out:$out",
             '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
             '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll', '/r:System.Security.dll')

# Windows' built-in, offline OCR (no SDK or downloaded OCR engine required).
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
foreach ($namespace in @('Foundation', 'Globalization', 'Graphics', 'Media', 'Storage')) {
    $cscArgs += '/r:' + (Join-Path $metadata "Windows.$namespace.winmd")
}
$cscArgs += '/r:' + (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll')
foreach ($assembly in @('System.Runtime')) {
    $reference = Get-ChildItem (Join-Path $env:WINDIR "Microsoft.NET\assembly\GAC_MSIL\$assembly") -Filter "$assembly.dll" -Recurse |
                 Select-Object -First 1
    if (-not $reference) { throw "Missing Windows reference: $assembly" }
    $cscArgs += '/r:' + $reference.FullName
}

# Use the War Thunder logo from your own game install as the .exe icon (it is not shipped in this repo).
$icon = @("$env:LOCALAPPDATA\WarThunder\icon.ico",
          "${env:ProgramFiles(x86)}\Steam\steamapps\common\War Thunder\icon.ico") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
if ($icon) { $cscArgs += "/win32icon:$icon" }

if ($EntryPoint) { $cscArgs += "/main:$EntryPoint" }
$cscArgs += (Get-ChildItem $src -Filter *.cs | Where-Object { -not $UseExampleSecrets -or $_.Name -ne 'Secrets.cs' } | ForEach-Object { $_.FullName })
if ($UseExampleSecrets) { $cscArgs += (Join-Path $src 'Secrets.cs.example') }
$cscArgs += $ExtraSources

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
"Built $out"
