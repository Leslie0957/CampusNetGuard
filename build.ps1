param(
    [ValidateSet('', 'patch', 'minor', 'major')]
    [string]$Bump = '',
    [string]$SetVersion = ''
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    throw "未找到 .NET Framework 4 编译器: $csc"
}

$versionFile = Join-Path $root 'VERSION'
if (-not (Test-Path $versionFile)) {
    [System.IO.File]::WriteAllText($versionFile, "1.2.0`n", (New-Object System.Text.UTF8Encoding($false)))
}

$ver = ([System.IO.File]::ReadAllText($versionFile, [System.Text.Encoding]::UTF8)).Trim()
if ($ver -notmatch '^(\d+)\.(\d+)\.(\d+)$') {
    throw "VERSION 文件格式无效，应为 MAJOR.MINOR.PATCH，当前值: $ver"
}

if (-not [string]::IsNullOrWhiteSpace($SetVersion)) {
    $SetVersion = $SetVersion.Trim()
    if ($SetVersion -notmatch '^\d+\.\d+\.\d+$') {
        throw "SetVersion 格式无效，应为 MAJOR.MINOR.PATCH，例如 1.3.0"
    }
    $ver = $SetVersion
    [System.IO.File]::WriteAllText($versionFile, ($ver + "`n"), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "已更新版本号 -> v$ver" -ForegroundColor Yellow
} elseif (-not [string]::IsNullOrWhiteSpace($Bump)) {
    $parts = $ver.Split('.')
    $maj = [int]$parts[0]
    $min = [int]$parts[1]
    $pat = [int]$parts[2]
    switch ($Bump) {
        'major' { $maj++; $min = 0; $pat = 0 }
        'minor' { $min++; $pat = 0 }
        'patch' { $pat++ }
    }
    $ver = "$maj.$min.$pat"
    [System.IO.File]::WriteAllText($versionFile, ($ver + "`n"), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "版本号递增 ($Bump) -> v$ver" -ForegroundColor Yellow
}

$objDir = Join-Path $root 'obj'
if (-not (Test-Path $objDir)) {
    New-Item -ItemType Directory -Force -Path $objDir | Out-Null
}
$verCs = Join-Path $objDir 'VersionInfo.g.cs'
$verCsContent = @"
using System.Reflection;

[assembly: AssemblyVersion("$ver.0")]
[assembly: AssemblyFileVersion("$ver.0")]
[assembly: AssemblyInformationalVersion("$ver")]
"@
[System.IO.File]::WriteAllText($verCs, $verCsContent, (New-Object System.Text.UTF8Encoding($false)))

$srcDir = Join-Path $root 'src'
$srcFiles = @(Get-ChildItem -Path $srcDir -Filter '*.cs' -Recurse | Sort-Object FullName | ForEach-Object { $_.FullName })
if ($srcFiles.Count -eq 0) {
    throw "未在 src 目录下找到 C# 源码文件: $srcDir"
}
$ico = Join-Path $root 'assets\cqcai_icon.ico'
$png = Join-Path $root 'assets\cqcai_icon_256.png'
$out = Join-Path $root '校园网登录工具.exe'

$argsList = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/platform:anycpu',
    '/utf8output',
    '/codepage:65001',
    "/resource:$srcDir\Updater\Replace.ps1,Replace.ps1",
    "/win32icon:$ico",
    "/resource:$png,cqcai_logo.png",
    "/out:$out",
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Security.dll',
    '/reference:System.Web.Extensions.dll'
) + $srcFiles + @($verCs)

Write-Host "正在编译 校园网登录工具.exe (v$ver) ..." -ForegroundColor Cyan
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码: $LASTEXITCODE"
}

$fi = Get-Item $out
Write-Host ("编译成功: {0} (v{1}, {2:N1} KB)" -f $fi.FullName, $ver, ($fi.Length / 1024.0)) -ForegroundColor Green
