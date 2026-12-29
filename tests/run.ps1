param([switch]$Upgrade)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $root 'obj'
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$exe = Join-Path $dir 'GuardTests.exe'
$source = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' -Recurse | ForEach-Object { $_.FullName })
$source += @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object { $_.FullName })
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:exe /main:CampusNetGuard.GuardTests "/out:$exe" /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.Web.Extensions.dll "/resource:$root\src\Updater\Replace.ps1,Replace.ps1" @source
if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
& $exe
if ($LASTEXITCODE -ne 0) { throw 'Guard tests failed.' }
& (Join-Path $PSScriptRoot 'ReleaseTests.ps1') -TestExe $exe
if ($Upgrade) {
    & python -X utf8 (Join-Path $PSScriptRoot 'upgrade\upgrade.py')
    if ($LASTEXITCODE -ne 0) { throw 'Upgrade tests failed.' }
}
