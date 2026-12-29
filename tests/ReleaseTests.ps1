param([string]$TestExe)
$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path -Parent $PSScriptRoot) '.github\ReleaseChecks.ps1')

function Assert-Blocked([scriptblock]$Test) {
    try { & $Test } catch { return }
    throw 'Invalid release passed verification'
}

$previous = @{ version = '2.10.0'; tag = 'v2.10.0'; sha256 = 'abc' }
if (Test-ManifestAdvance $previous '2.9.0' 'def') { throw 'Late old job allowed' }
if (Test-ManifestAdvance $previous '2.10.0' 'abc') { throw 'Duplicate publish allowed' }
if (!(Test-ManifestAdvance $previous '2.11.0' 'def')) { throw 'Newer version rejected' }
Assert-Blocked { Test-ManifestAdvance $previous '2.10.0' 'def' }
Assert-Blocked { Test-ManifestAdvance @{} '2.11.0' 'def' }

$dir = Join-Path (Split-Path -Parent $TestExe) ('release-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
$asset = 'CampusNetGuard-v2.1.0-win.exe'
$copy = Join-Path $dir $asset
$sum = Join-Path $dir 'SHA256SUMS.txt'
try {
    Copy-Item -LiteralPath $TestExe -Destination $copy
    $hash = (Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest = @{ tag = 'v2.1.0'; version = (Get-Item -LiteralPath $copy).VersionInfo.ProductVersion
        asset_name = $asset; sha256 = $hash; release_url = 'page'; download_url = 'exe'; checksum_url = 'sum' }
    $exeAsset = @{ state = 'uploaded'; name = $asset; browser_download_url = 'exe'; digest = "sha256:$hash" }
    $sumAsset = @{ state = 'uploaded'; name = 'SHA256SUMS.txt'; browser_download_url = 'sum' }
    $release = @{ draft = $false; prerelease = $false; tag_name = $manifest.tag; html_url = 'page'
        assets = @($exeAsset, $sumAsset); body = 'notes' }
    [IO.File]::WriteAllText($sum, "$hash  $asset")
    Assert-ReleaseFiles $release $manifest $dir 'notes'
    Assert-Blocked { Assert-ReleaseFiles $release $manifest $dir 'different' }
    $exeAsset.state = 'starter'
    Assert-Blocked { Assert-ReleaseFiles $release $manifest $dir 'notes' }
    $exeAsset.state = 'uploaded'
    $exeAsset.digest = 'sha256:invalid'
    Assert-Blocked { Assert-ReleaseFiles $release $manifest $dir 'notes' }
    $exeAsset.digest = $null
    [IO.File]::WriteAllText($sum, "$hash  wrong.exe")
    Assert-Blocked { Assert-ReleaseFiles $release $manifest $dir 'notes' }
    [IO.File]::WriteAllText($sum, "$hash  $asset")
    [IO.File]::AppendAllText($copy, 'tampered')
    Assert-Blocked { Assert-ReleaseFiles $release $manifest $dir 'notes' }
    Write-Host 'Release checks passed: 11'
} finally {
    [IO.File]::Delete($copy)
    [IO.File]::Delete($sum)
    [IO.Directory]::Delete($dir)
}
