function Test-ManifestAdvance($Previous, [string]$Version, [string]$Hash) {
    if ($Previous.version -notmatch '^\d+\.\d+\.\d+$' -or $Previous.tag -cne ('v' + $Previous.version)) {
        throw 'Invalid previous release manifest'
    }
    if ([version]$Previous.version -eq [version]$Version -and $Previous.sha256 -ne $Hash) {
        throw 'Refusing to change the hash of an existing version'
    }
    return [version]$Previous.version -lt [version]$Version
}

function Assert-ReleaseFiles($Release, $Manifest, [string]$Directory, [string]$Notes) {
    if ($Release.draft -ne $false -or $Release.prerelease -ne $false -or
        $Release.tag_name -cne $Manifest.tag -or $Release.html_url -cne $Manifest.release_url -or
        $Release.body.Replace("`r", '').Trim() -cne $Notes.Replace("`r", '').Trim()) {
        throw 'Release state, tag, URL or notes mismatch'
    }
    foreach ($name in @($Manifest.asset_name, 'SHA256SUMS.txt')) {
        $found = @($Release.assets | Where-Object { $_.name -ceq $name })
        $expectedUrl = if ($name -eq $Manifest.asset_name) { $Manifest.download_url } else { $Manifest.checksum_url }
        if ($found.Count -ne 1 -or $found[0].state -ne 'uploaded' -or $found[0].browser_download_url -cne $expectedUrl) {
            throw "Missing or incomplete release asset $name"
        }
        $file = Join-Path $Directory $name
        $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($found[0].digest -and $found[0].digest -ne "sha256:$hash") { throw "Digest mismatch for $name" }
        if ($name -eq $Manifest.asset_name) {
            if ($hash -ne $Manifest.sha256 -or (Get-Item -LiteralPath $file).VersionInfo.ProductVersion -ne $Manifest.version) {
                throw 'Published executable differs from build'
            }
        } elseif ([IO.File]::ReadAllText($file).TrimEnd() -cne ($Manifest.sha256 + '  ' + $Manifest.asset_name)) {
            throw 'Published checksum file differs from build'
        }
    }
}
