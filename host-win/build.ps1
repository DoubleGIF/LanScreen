# 编译 Windows 主机端（需要 Go 1.21+）
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (-not (Get-Command go -ErrorAction SilentlyContinue)) {
    $go = 'C:\Program Files\Go\bin\go.exe'
    if (Test-Path $go) { $env:PATH = "C:\Program Files\Go\bin;$env:PATH" }
    else { throw "未找到 go，请先安装 Go: https://go.dev/dl/" }
}

go build -trimpath -ldflags "-s -w" -o LanScreenHost.exe .
if ($LASTEXITCODE -ne 0) { throw "编译失败" }

Write-Host "已生成: $PSScriptRoot\LanScreenHost.exe" -ForegroundColor Green
Write-Host "首次运行请先执行: powershell -ExecutionPolicy Bypass -File firewall.ps1" -ForegroundColor Yellow
