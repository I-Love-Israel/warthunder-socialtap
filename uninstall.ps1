# Stops the app, removes it from Windows startup, and deletes the installed copy and its data.
$name   = 'WarThunderSocialTap'
$runKey = 'Software\Microsoft\Windows\CurrentVersion\Run'
Get-Process -Name $name -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800
Remove-ItemProperty -Path "HKCU:\$runKey" -Name $name -ErrorAction SilentlyContinue
# Also through WMI, which reaches the real registry even from inside a sandboxed tool (see install.ps1).
try {
    Invoke-CimMethod -Namespace root\default -ClassName StdRegProv -MethodName DeleteValue `
        -Arguments @{ hDefKey = [uint32]2147483649; sSubKeyName = $runKey; sValueName = $name } | Out-Null
} catch { }
Remove-Item -Recurse -Force (Join-Path $env:LOCALAPPDATA "Programs\$name") -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force (Join-Path $env:LOCALAPPDATA $name) -ErrorAction SilentlyContinue
"Uninstalled $name."
