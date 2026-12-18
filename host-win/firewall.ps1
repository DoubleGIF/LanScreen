# 以管理员身份运行，放行 LanScreen 需要的端口
# 用法: 右键「使用 PowerShell 运行」，或 powershell -ExecutionPolicy Bypass -File firewall.ps1

$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "需要管理员权限，正在尝试以管理员身份重新运行…" -ForegroundColor Yellow
    Start-Process powershell -Verb RunAs -ArgumentList "-ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}

netsh advfirewall firewall delete rule name="LanScreen Discovery" | Out-Null
netsh advfirewall firewall delete rule name="LanScreen Video" | Out-Null

netsh advfirewall firewall add rule name="LanScreen Discovery" dir=in action=allow protocol=UDP localport=47810 | Out-Null
netsh advfirewall firewall add rule name="LanScreen Video" dir=in action=allow protocol=TCP localport=47811 | Out-Null

Write-Host "已放行: UDP 47810 (设备发现), TCP 47811 (视频传输)" -ForegroundColor Green
Write-Host "如需删除: netsh advfirewall firewall delete rule name=\"LanScreen Discovery\"" -ForegroundColor Gray
