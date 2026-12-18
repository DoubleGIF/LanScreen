# LanScreen 虚拟显示器卸载脚本（需管理员）
$root = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'vdd'
$inf  = Join-Path $root 'MttVDD.inf'
$nef  = Join-Path $root 'nefconc.exe'
$classGuid = '{4d36e968-e325-11ce-bfc1-08002be10318}'

if (-not (Test-Path $nef)) { Write-Host "FAIL: 找不到 nefconc.exe"; exit 2 }

& $nef --remove-device-node --hardware-id "Root\MttVDD" --class-guid $classGuid
if (Test-Path $inf) { & $nef --uninstall-driver --inf-path $inf }

if (Get-PnpDevice -Class Display -ErrorAction SilentlyContinue |
    Where-Object { $_.InstanceId -like 'ROOT\MttVDD*' }) {
    Write-Host "FAIL: 设备仍存在，可能需重启"
    exit 3
}
Write-Host "OK: 虚拟显示器已移除"
exit 0
