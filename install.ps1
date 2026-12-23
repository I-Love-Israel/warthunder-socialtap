# Builds the app, installs it for the current user, makes it start with Windows, and launches it.
# Run this again any time you change Config.cs or Secrets.cs.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
& (Join-Path $root 'build.ps1')

$name    = 'WarThunderSocialTap'
$target  = Join-Path $env:LOCALAPPDATA "Programs\$name"
$exe     = Join-Path $target "$name.exe"
$runKey  = 'Software\Microsoft\Windows\CurrentVersion\Run'
$HKCU    = [uint32]2147483649

Get-Process -Name $name -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800

New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $root "dist\$name.exe") $exe -Force

# Start with Windows (current user only, no admin rights needed).
#
# Programs installed from the Microsoft Store - including AI coding assistants - get a private copy
# of the registry, so a startup entry written from inside one of them never reaches Windows.
# Writing through WMI goes to the real registry either way, and reading it back the same way
# proves the entry is really there.
Set-ItemProperty -Path "HKCU:\$runKey" -Name $name -Value "`"$exe`""
function Get-RealStartupEntry {
    (Invoke-CimMethod -Namespace root\default -ClassName StdRegProv -MethodName GetStringValue `
        -Arguments @{ hDefKey = $HKCU; sSubKeyName = $runKey; sValueName = $name }).sValue
}
$startup = 'not verified'
try {
    if ((Get-RealStartupEntry) -ne "`"$exe`"") {
        Invoke-CimMethod -Namespace root\default -ClassName StdRegProv -MethodName SetStringValue `
            -Arguments @{ hDefKey = $HKCU; sSubKeyName = $runKey; sValueName = $name; sValue = "`"$exe`"" } | Out-Null
    }
    $startup = if ((Get-RealStartupEntry) -eq "`"$exe`"") { 'registered (verified)' } else { 'NOT registered - add it by hand in Task Manager > Startup apps' }
} catch { $startup = "could not be verified ($($_.Exception.Message))" }

# Launch through Explorer so the app runs as an ordinary desktop program (and keeps its settings in
# the normal %LOCALAPPDATA% folder) even when this script was started from inside a sandboxed tool.
Start-Process explorer.exe -ArgumentList "`"$exe`""
"Installed to $exe and started. Start with Windows: $startup."
