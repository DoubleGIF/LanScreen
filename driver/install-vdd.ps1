# LanScreen 虚拟显示器安装脚本
# 需要管理员权限（LanScreen.exe 会以 elevated 方式调用本脚本）
# 安装内容：Virtual Display Driver (SignPath 签名版) + 一份适合手机副屏的配置
# 日志：%TEMP%\lanscreen-vdd.log

$ErrorActionPreference = 'Continue'
$root = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'vdd'
$inf  = Join-Path $root 'MttVDD.inf'
$cat  = Join-Path $root 'mttvdd.cat'
$nef  = Join-Path $root 'nefconc.exe'
$cfg  = Join-Path $root 'vdd_settings.xml'
$log  = Join-Path $env:TEMP 'lanscreen-vdd.log'
$classGuid = '{4d36e968-e325-11ce-bfc1-08002be10318}'   # Display

function Log($msg) {
    Write-Host $msg
    Add-Content -Path $log -Value $msg -Encoding UTF8
}

"===== $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') =====" | Out-File $log -Encoding UTF8

if (-not (Test-Path $inf)) { Log "FAIL: 找不到 MttVDD.inf"; exit 2 }
if (-not (Test-Path $nef)) { Log "FAIL: 找不到 nefconc.exe"; exit 2 }

# 1) 把驱动签名证书导入「受信任的发布者」，避免安装时弹出未知发布者
try {
    $certs = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2Collection
    $certs.Import([System.IO.File]::ReadAllBytes($cat))
    foreach ($c in $certs) {
        $tmp = Join-Path $env:TEMP ("lanscreen_" + $c.Thumbprint + ".cer")
        [System.IO.File]::WriteAllBytes($tmp, $c.Export('Cert'))
        Import-Certificate -FilePath $tmp -CertStoreLocation 'Cert:\LocalMachine\TrustedPublisher' | Out-Null
        Remove-Item $tmp -Force -ErrorAction SilentlyContinue
    }
    Log "OK: 签名证书已导入"
} catch {
    Log ("WARN: 证书导入失败 - " + $_.Exception.Message)
}

# 2) 写入虚拟屏配置（分辨率列表 / 刷新率 / 显示器数量）
try {
    $cfgDir = 'C:\VirtualDisplayDriver'
    New-Item -ItemType Directory -Force -Path $cfgDir | Out-Null
    Copy-Item $cfg (Join-Path $cfgDir 'vdd_settings.xml') -Force
    Log "OK: 配置已写入 $cfgDir"
} catch {
    Log ("WARN: 配置写入失败 - " + $_.Exception.Message)
}

# 3) 安装驱动包
Log "==> 安装驱动包"
& $nef --install-driver --inf-path $inf 2>&1 | ForEach-Object { Log $_ }
if ($LASTEXITCODE -ne 0) { Log "FAIL: 驱动包安装失败 (nefconc=$LASTEXITCODE)"; exit 3 }

# 4) 创建设备节点（已存在则跳过）
$found = (& $nef --find-hwid --hardware-id "Root\MttVDD") 2>&1 | Out-String
if ($found -match 'MttVDD') {
    Log "OK: 设备节点已存在"
} else {
    Log "==> 创建虚拟显示器设备"
    & $nef --create-device-node --hardware-id "Root\MttVDD" --class-name Display --class-guid $classGuid 2>&1 |
        ForEach-Object { Log $_ }
    if ($LASTEXITCODE -ne 0) { Log "FAIL: 设备创建失败 (nefconc=$LASTEXITCODE)"; exit 4 }
}

# 5) 把驱动包绑定到刚创建（或已有）的设备，并触发一次硬件扫描
Log "==> 绑定驱动到设备"
& pnputil /add-driver $inf /install 2>&1 | ForEach-Object { Log $_ }
& pnputil /scan-devices 2>&1 | ForEach-Object { Log $_ }

# 6) 确认设备状态
Start-Sleep -Seconds 2
$dev = Get-PnpDevice -Class Display -ErrorAction SilentlyContinue |
       Where-Object { $_.InstanceId -like 'ROOT\MttVDD*' -or $_.FriendlyName -eq 'Virtual Display Driver' }
if ($dev -and $dev.Status -eq 'OK') {
    Log "OK: 虚拟显示器已就绪 (Virtual Display Driver)"
} else {
    Log "FAIL: 设备未就绪，请重启后重试"
    exit 5
}
exit 0
