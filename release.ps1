param(
    [ValidateSet('', 'patch', 'minor', 'major')]
    [string]$Bump = '',
    [string]$SetVersion = '',
    [switch]$DryRun,
    [switch]$SkipPush,
    [switch]$LocalUpload
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location $root

function Get-CurrentVersion {
    $vf = Join-Path $root 'VERSION'
    if (-not (Test-Path -LiteralPath $vf)) {
        throw "未找到 VERSION 文件: $vf"
    }
    $v = ([System.IO.File]::ReadAllText($vf, [System.Text.Encoding]::UTF8)).Trim()
    if ($v -notmatch '^\d+\.\d+\.\d+$') {
        throw "VERSION 格式错误，应为 MAJOR.MINOR.PATCH，当前: $v"
    }
    return $v
}

function Compute-TargetVersion([string]$cur, [string]$bumpMode, [string]$explicitVer) {
    if (-not [string]::IsNullOrWhiteSpace($explicitVer)) {
        $v = $explicitVer.Trim().TrimStart('v', 'V')
        if ($v -notmatch '^\d+\.\d+\.\d+$') {
            throw "SetVersion 格式无效，应为 MAJOR.MINOR.PATCH，例如 1.4.0"
        }
        return $v
    }
    if (-not [string]::IsNullOrWhiteSpace($bumpMode)) {
        $p = $cur.Split('.')
        $maj = [int]$p[0]; $min = [int]$p[1]; $pat = [int]$p[2]
        switch ($bumpMode) {
            'major' { $maj++; $min = 0; $pat = 0 }
            'minor' { $min++; $pat = 0 }
            'patch' { $pat++ }
        }
        return "$maj.$min.$pat"
    }
    return $cur
}

function Extract-ChangelogSection([string]$changelogPath, [string]$ver) {
    if (-not (Test-Path -LiteralPath $changelogPath)) {
        throw "未找到 CHANGELOG.md: $changelogPath"
    }
    $lines = [System.IO.File]::ReadAllLines($changelogPath, [System.Text.Encoding]::UTF8)
    $headerRegex = "^##\s+\[?v?$([regex]::Escape($ver))\]?(\s|$|-)"
    $startIdx = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match $headerRegex) {
            $startIdx = $i + 1
            break
        }
    }
    if ($startIdx -lt 0) {
        throw "CHANGELOG.md 中未找到版本 v$ver 的更新公告章节（应包含标题 ## [v$ver] - YYYY-MM-DD）。请先补充更新日志！"
    }
    $buf = New-Object System.Collections.Generic.List[string]
    for ($i = $startIdx; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^##\s+' -or $lines[$i].Trim() -eq '---') {
            break
        }
        $buf.Add($lines[$i])
    }
    $text = ($buf -join "`n").Trim()
    if ([string]::IsNullOrWhiteSpace($text)) {
        throw "CHANGELOG.md 中版本 v$ver 的更新内容为空，请补充具体更新说明。"
    }
    return $text
}

$curVer = Get-CurrentVersion
$targetVer = Compute-TargetVersion $curVer $Bump $SetVersion
$tag = "v$targetVer"

Write-Host "=== 准备发布版本: $tag (当前: v$curVer) ===" -ForegroundColor Cyan

# 1. 校验 CHANGELOG.md 包含目标版本更新公告
$changelogPath = Join-Path $root 'CHANGELOG.md'
$notes = Extract-ChangelogSection $changelogPath $targetVer
$objDir = Join-Path $root 'obj'
if (-not (Test-Path -LiteralPath $objDir)) {
    New-Item -ItemType Directory -Force -Path $objDir | Out-Null
}
$notesFile = Join-Path $objDir 'release_notes.md'
[System.IO.File]::WriteAllText($notesFile, $notes + "`n", (New-Object System.Text.UTF8Encoding($false)))
Write-Host "已从 CHANGELOG.md 提取 $tag 更新公告 ($($notes.Length) 字符)。" -ForegroundColor Green

# 2. 安全校验：禁止误提交隐私或第三方大文件
$forbidden = & git ls-files --cached --others --exclude-standard | Where-Object {
    $_ -match 'dormnet.*\.exe$|offline_probe_report\.txt$|\.exe$'
}
if ($forbidden) {
    throw ("检测到不应纳入 Git 的文件未被忽略: " + ($forbidden -join ', '))
}

if ($DryRun) {
    Write-Host "[DryRun] 预览更新公告:" -ForegroundColor Yellow
    Write-Host $notes
    Write-Host "[DryRun] 校验全部通过，未修改版本号或推送远程。" -ForegroundColor Green
    exit 0
}

# 3. 停止项目目录内可能占用的旧进程并执行编译（不影响桌面等其他位置的独立副本）
Get-Process -Name 'CampusNetGuard','校园网登录工具' -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase) } |
    Stop-Process -Force
Start-Sleep -Milliseconds 300

$buildScript = Join-Path $root 'build.ps1'
if ($targetVer -ne $curVer) {
    & $buildScript -SetVersion $targetVer
} else {
    & $buildScript
}

$exePath = Join-Path $root '校园网登录工具.exe'
if (-not (Test-Path -LiteralPath $exePath)) {
    throw "未找到编译产物: $exePath"
}
$vi = (Get-Item -LiteralPath $exePath).VersionInfo
if ($vi.ProductVersion -ne $targetVer) {
    throw "编译产物版本号不匹配：期望 $targetVer，实际 $($vi.ProductVersion)"
}

# 4. 提交源码并打标签
& git add .
$staged = & git diff --cached --name-only
if ($staged) {
    & git commit -m "release: $tag"
    if ($LASTEXITCODE -ne 0) {
        throw "git commit 失败（请检查是否已配置 git user.name / user.email）"
    }
}

$existingTag = & git tag -l $tag
if (-not $existingTag) {
    & git tag -a $tag -m "Release $tag"
    if ($LASTEXITCODE -ne 0) { throw "创建标签 $tag 失败" }
    Write-Host "已创建 Git 标签: $tag" -ForegroundColor Green
} else {
    Write-Host "Git 标签 $tag 已存在，跳过重复创建。" -ForegroundColor Yellow
}

if ($SkipPush) {
    Write-Host "已跳过远程推送与 GitHub Release（-SkipPush）。本地构建与打标已完成：$tag" -ForegroundColor Green
    exit 0
}

# 5. 查找并检查 GitHub CLI 登录态（优先使用 Antigravity 插件包装器）
$pluginGh = Join-Path $env:USERPROFILE '.gemini\config\plugins\github\skills\github\scripts\gh.cmd'
$ghExe = if (Test-Path -LiteralPath $pluginGh) { $pluginGh } else { 'gh' }

& $ghExe auth status 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "gh CLI 尚未登录 GitHub，请先完成授权后重试发布。"
}

# 6. 若未绑定 origin，自动创建公开仓库并推送
$remoteUrl = (& git remote get-url origin 2>$null)
if (-not $remoteUrl) {
    Write-Host "未检测到 origin 远程，正在自动创建 GitHub 公开仓库 CampusNetGuard ..." -ForegroundColor Cyan
    & $ghExe repo create CampusNetGuard --public --description "重庆人工智能学院（CQCAI）校园网自动登录与守护工具（支持 PC/移动端 UA 切换、防冲突熔断、全屏防打扰重连提示与自动检查更新）"
    if ($LASTEXITCODE -ne 0) { throw "创建 GitHub 仓库失败" }
    $owner = (& $ghExe api user --jq .login).Trim()
    & git remote add origin "https://github.com/$owner/CampusNetGuard.git"
}

& git push -u origin HEAD
if ($LASTEXITCODE -ne 0) { throw "git push 分支失败" }

& git push origin $tag
if ($LASTEXITCODE -ne 0) { throw "git push 标签 $tag 失败" }

# 7. 默认交由 GitHub Actions 云端透明编译并发布 Release（带 SHA-256 与构建来源证明）；
#    如需本地直接上传，可附加 -LocalUpload 参数
if ($LocalUpload) {
    $assetPath = Join-Path $objDir "CampusNetGuard-$tag-win.exe"
    Copy-Item -LiteralPath $exePath -Destination $assetPath -Force
    $assetSpec = "${assetPath}#校园网登录工具 $tag (Windows)"

    & $ghExe release view $tag 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0) {
        Write-Host "GitHub Release $tag 已存在，正在更新说明并覆盖附件..." -ForegroundColor Yellow
        & $ghExe release edit $tag --title $tag --notes-file $notesFile
        & $ghExe release upload $tag $assetSpec --clobber
    } else {
        Write-Host "正在创建 GitHub Release $tag 并上传 CampusNetGuard-$tag-win.exe ..." -ForegroundColor Cyan
        & $ghExe release create $tag $assetSpec --title $tag --notes-file $notesFile
    }
    if ($LASTEXITCODE -ne 0) { throw "GitHub Release 发布失败" }

    Write-Host "=== 本地上传发版成功: $tag ===" -ForegroundColor Green
    & $ghExe release view $tag --json url,tagName,name,assets
} else {
    Write-Host "=== 标签 $tag 已推送，GitHub Actions 正在云端自动编译并发布 Release（附 SHA-256 与来源证明）===" -ForegroundColor Green
    Write-Host "可用以下命令查看云端构建进度: gh run list -R Leslie0957/CampusNetGuard --limit 5" -ForegroundColor Cyan
}
