$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw "未找到 .NET Framework 4.x csc.exe"
}

$srcFiles = Get-ChildItem (Join-Path $root "src") -Filter "*.cs" | ForEach-Object { $_.FullName }
if ($srcFiles.Count -eq 0) {
    throw "src 目录中没有 .cs 源文件"
}

$outExe = Join-Path $root "PeripheralBatteryTray.exe"
$iconPath = Join-Path $root "app.ico"
Write-Host "正在编译 PeripheralBatteryTray.exe ..."

$cscArgs = @(
    "/nologo", "/optimize+", "/target:winexe", "/platform:x64", "/codepage:65001",
    "/out:$outExe",
    "/reference:System.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Drawing.dll"
)
if (Test-Path $iconPath) {
    $cscArgs += "/win32icon:$iconPath"
}
$cscArgs += $srcFiles

& $csc @cscArgs

if ($LASTEXITCODE -ne 0) {
    throw "编译失败 (exit $LASTEXITCODE)"
}

$info = Get-Item $outExe
Write-Host ("编译成功: {0} ({1:N0} bytes)" -f $info.FullName, $info.Length)
