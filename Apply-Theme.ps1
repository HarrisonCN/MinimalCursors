param(
    [string]$ThemeName = ""
)

$ErrorActionPreference = "Stop"
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path

$Themes = @(
    @{ Id = "Concept-Mint";   Title = "Concept-Mint   (薄荷流光 · 推荐)" },
    @{ Id = "Concept-Yogurt"; Title = "Concept-Yogurt (冰川青蓝)" },
    @{ Id = "Concept-Dark";   Title = "Concept-Dark   (曜石暗夜)" },
    @{ Id = "Concept-Light";  Title = "Concept-Light  (纯净云白)" }
)

if (-not $ThemeName) {
    Write-Host ""
    Write-Host "==================================================================" -ForegroundColor Cyan
    Write-Host "   Cursor Concept 3 - 极简流光鼠标指针一键安装与切换工具 (40 角色)" -ForegroundColor Cyan
    Write-Host "==================================================================" -ForegroundColor Cyan
    Write-Host ""
    for ($i = 0; $i -lt $Themes.Count; $i++) {
        Write-Host ("  [{0}] {1}" -f ($i + 1), $Themes[$i].Title) -ForegroundColor Yellow
    }
    Write-Host "  [5] 单独开启/关闭「文档/应用扩展指针覆盖（WPS/Word 右上指向等）」(Alt+E)" -ForegroundColor Green
    Write-Host "  [6] 单独开启/关闭「极简流光鼠标拖尾特效」(Alt+T)" -ForegroundColor Magenta
    Write-Host "  [0] 恢复 Windows 系统默认指针并退出助手" -ForegroundColor Gray
    Write-Host ""
    $choice = Read-Host "请输入序号选择操作 (默认 1)"
    if ([string]::IsNullOrWhiteSpace($choice)) { $choice = "1" }

    if ($choice -eq "0") {
        $ThemeName = "RESTORE_DEFAULT"
    } elseif ($choice -eq "5") {
        $TrailExe = Join-Path $ScriptDir "CursorTrail.exe"
        Start-Process -FilePath $TrailExe -ArgumentList "--toggle-guard"
        Write-Host "`n[OK] 已切换「文档/应用扩展指针覆盖」状态！(可覆盖 WPS/Word 右上指向、分栏、格式刷、拖放等，Alt+E 随时开关)" -ForegroundColor Green
        exit 0
    } elseif ($choice -eq "6") {
        $TrailExe = Join-Path $ScriptDir "CursorTrail.exe"
        Start-Process -FilePath $TrailExe -ArgumentList "--toggle"
        Write-Host "`n[OK] 已切换鼠标拖尾特效状态！(右下角托盘图标可切换样式，Alt+T 可随时开关)" -ForegroundColor Green
        exit 0
    } else {
        $idx = [int]$choice - 1
        if ($idx -ge 0 -and $idx -lt $Themes.Count) {
            $ThemeName = $Themes[$idx].Id
        } else {
            $ThemeName = "Concept-Mint"
        }
    }
}

$CSharpSig = @"
using System;
using System.IO;
using System.Runtime.InteropServices;
public class CursorRefreshV2 {
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetSystemCursor(IntPtr hcur, uint id);

    public static void Apply(string personPath) {
        SystemParametersInfo(0x0057, 0, IntPtr.Zero, 0x03);
        if (!string.IsNullOrEmpty(personPath) && File.Exists(personPath)) {
            IntPtr h = LoadImage(IntPtr.Zero, personPath, 2, 0, 0, 0x00000010 | 0x00000040);
            if (h != IntPtr.Zero) SetSystemCursor(h, 32672);
        }
    }
}
"@
Add-Type -TypeDefinition $CSharpSig -ErrorAction SilentlyContinue

$RegPath = "HKCU:\Control Panel\Cursors"
$SchemesPath = "HKCU:\Control Panel\Cursors\Schemes"

$CursorMap = @{
    "Arrow"       = "01_normal.ani"
    "Help"        = "02_help.ani"
    "AppStarting" = "03_working.ani"
    "Wait"        = "04_busy.ani"
    "Crosshair"   = "05_precision.ani"
    "IBeam"       = "06_text.ani"
    "NWPen"       = "07_handwriting.ani"
    "No"          = "08_unavailable.ani"
    "SizeNS"      = "09_vertical.ani"
    "SizeWE"      = "10_horizontal.ani"
    "SizeNWSE"    = "11_diagonal1.ani"
    "SizeNESW"    = "12_diagonal2.ani"
    "SizeAll"     = "13_move.ani"
    "UpArrow"     = "14_alternate.ani"
    "Hand"        = "15_link.ani"
    "Pin"         = "16_pin.ani"
    "Person"      = "17_person.ani"
}

$TrailExe = Join-Path $ScriptDir "CursorTrail.exe"

if ($ThemeName -eq "RESTORE_DEFAULT") {
    if (Test-Path $TrailExe) {
        Start-Process -FilePath $TrailExe -ArgumentList "--stop" -Wait
    }
    Set-ItemProperty -Path $RegPath -Name "(Default)" -Value "Windows Default"
    foreach ($k in $CursorMap.Keys) {
        Set-ItemProperty -Path $RegPath -Name $k -Value ""
    }
    [CursorRefreshV2]::Apply("")
    Write-Host "`n[OK] 已恢复为 Windows 系统默认鼠标指针并关闭指针助手！" -ForegroundColor Green
    exit 0
}

$SourceDir = Join-Path $ScriptDir $ThemeName
if (-not (Test-Path $SourceDir)) {
    Write-Host "[Error] 找不到主题目录: $SourceDir" -ForegroundColor Red
    exit 1
}

$DestDir = Join-Path $env:LOCALAPPDATA "Cursors\$ThemeName"
New-Item -ItemType Directory -Force -Path $DestDir | Out-Null
Copy-Item -Path (Join-Path $SourceDir "*.*") -Destination $DestDir -Force

if (-not (Test-Path $SchemesPath)) {
    New-Item -Path $SchemesPath -Force | Out-Null
}

$SchemeOrder = @(
    "Arrow", "Help", "AppStarting", "Wait", "Crosshair", "IBeam",
    "NWPen", "No", "SizeNS", "SizeWE", "SizeNWSE", "SizeNESW",
    "SizeAll", "UpArrow", "Hand", "Pin", "Person"
)

$SchemePaths = @()
foreach ($role in $SchemeOrder) {
    $file = $CursorMap[$role]
    $fullPath = Join-Path $DestDir $file
    $SchemePaths += $fullPath
    Set-ItemProperty -Path $RegPath -Name $role -Value $fullPath
}

Set-ItemProperty -Path $RegPath -Name "(Default)" -Value $ThemeName
Set-ItemProperty -Path $SchemesPath -Name $ThemeName -Value ($SchemePaths -join ",")

$personFullPath = Join-Path $DestDir $CursorMap["Person"]
[CursorRefreshV2]::Apply($personFullPath)

Write-Host ""
Write-Host "[OK] 已成功安装并实时启用全 17 项系统动态指针（含 Person 修复）: $ThemeName" -ForegroundColor Green
Write-Host ""
$askGuard = Read-Host "是否开启「文档/应用扩展指针覆盖」（覆盖 WPS/Word 右上指向、分栏、格式刷、拖放等）？(Y/n, 默认开启)"
$enableGuard = ([string]::IsNullOrWhiteSpace($askGuard) -or $askGuard -match "^[Yy]")

$askTrail = Read-Host "是否同时开启同色系「极简流光拖尾特效」？(y/N, 默认关闭)"
$enableTrail = ($askTrail -match "^[Yy]")

if ($enableGuard -or $enableTrail) {
    if (Test-Path $TrailExe) {
        $argList = @("--theme", $ThemeName)
        if (-not $enableTrail) { $argList += "--no-trail" }
        if (-not $enableGuard) { $argList += "--no-guard" }
        Start-Process -FilePath $TrailExe -ArgumentList ($argList -join " ")
        Write-Host "[OK] 已启动 Concept 3 指针助手！" -ForegroundColor Cyan
        Write-Host "     - [Alt + E] 一键开启/暂停「文档/应用扩展指针覆盖」（WPS/Word 右上指向等）" -ForegroundColor Gray
        Write-Host "     - [Alt + T] 一键开启/暂停「极简流光粒子拖尾」" -ForegroundColor Gray
        Write-Host "     - [Alt + Y] 切换拖尾样式（圆润珠链 / 流光丝带 / 星尘微粒）" -ForegroundColor Gray
        Write-Host "     - 右下角系统托盘图标右键可随时调整或退出" -ForegroundColor Gray
    }
} else {
    if (Test-Path $TrailExe) {
        Start-Process -FilePath $TrailExe -ArgumentList "--stop"
    }
    Write-Host "[OK] 已仅启用 17 项系统原生动态指针（随时双击「开关文档扩展指针覆盖.bat」或「开关鼠标拖尾特效.bat」可单独开启）。" -ForegroundColor Gray
}
Write-Host ""
