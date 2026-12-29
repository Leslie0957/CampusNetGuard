# Embedded in the executable. Arguments are passed separately through the child environment.
$ErrorActionPreference = 'Stop'
function Show-UpdateError([string]$message) {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($message, '软件更新')
}
function Write-UpdateStep([string]$message) {
    try {
        if (!$env:CNG_LOG) { return }
        $line = [DateTime]::Now.ToString('yyyy-MM-dd HH:mm:ss.fff') + ' [' + $id.Substring(0,8) + '] ' + $message
        [IO.File]::AppendAllText($env:CNG_LOG, $line + [Environment]::NewLine)
    } catch { }
}
function Test-UpdateHash([string]$path, [string]$expected) {
    $stream = [IO.File]::OpenRead($path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') -eq $expected }
    finally { $stream.Dispose(); $sha.Dispose() }
}
function Test-PreparedFile([string]$path, [string]$expected) {
    # Retry only sharing/lock violations. A hash mismatch is final.
    for ($attempt = 0; ; $attempt++) {
        try { return Test-UpdateHash $path $expected }
        catch [IO.IOException] {
            $code = $_.Exception.GetBaseException().HResult -band 0xffff
            if ($code -notin 32, 33) { throw }
            if ($attempt -ge 10) { exit 44 }
            [Threading.Thread]::Sleep(200)
        }
    }
}
function Start-UpdateCopy([string]$arguments) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $dst
    $start.WorkingDirectory = [IO.Path]::GetDirectoryName($dst)
    $start.UseShellExecute = $false
    $start.Arguments = $arguments
    foreach ($name in 'CNG_TARGET','CNG_STAGE','CNG_HASH','CNG_ORIGINAL','CNG_ID','CNG_LOG','CNG_PARENT') {
        $start.EnvironmentVariables.Remove($name)
    }
    return [Diagnostics.Process]::Start($start)
}

$dst = $env:CNG_TARGET
$stage = $env:CNG_STAGE
$hash = $env:CNG_HASH
$original = $env:CNG_ORIGINAL
$id = $env:CNG_ID
$backup = $dst + '.' + $id + '.bak'
# Keep the process handle open across the handshake, even if the parent exits immediately.
try {
    Write-UpdateStep '检查旧版进程'
    $parent = [Diagnostics.Process]::GetProcessById([int]$env:CNG_PARENT)
    $null = $parent.Handle
    if ($parent.MainModule.FileName -ne $dst) { exit 41 }
    Write-UpdateStep '复核更新包'
    if (!(Test-PreparedFile $stage $hash)) { exit 42 }
    Write-UpdateStep '复核旧版文件'
    if (!(Test-PreparedFile $dst $original)) { exit 43 }
    Write-UpdateStep '创建确认事件'
    $ready = [Threading.EventWaitHandle]::OpenExisting('Local\CNG-ready-' + $id)
    $ack = New-Object Threading.EventWaitHandle($false, [Threading.EventResetMode]::ManualReset, ('Local\CNG-started-' + $id))
    $commit = New-Object Threading.EventWaitHandle($false, [Threading.EventResetMode]::ManualReset, ('Local\CNG-commit-' + $id))
    Write-UpdateStep '替换程序就绪'
    [void]$ready.Set()
} catch [UnauthorizedAccessException] { exit 45 }
  catch [IO.FileNotFoundException] { exit 46 }
  catch [IO.IOException] { exit 47 }
  catch { exit 48 }
try {
    if (!$commit.WaitOne(15000)) { Write-UpdateStep '未收到替换确认，已取消'; return }
    Write-UpdateStep '已收到替换确认，等待旧版退出'
    if (!$parent.WaitForExit(20000)) {
        Write-UpdateStep '旧版退出超时，未替换'
        Show-UpdateError '原程序仍在运行，已取消替换。'
        return
    }
    Write-UpdateStep '旧版已退出'
    $replaced = $false
    $child = $null
    $phase = '替换前复核'
    try {
        for ($n = 0; $n -lt 12; $n++) {
            try {
                $phase = '替换前复核旧版'
                if (!(Test-UpdateHash $dst $original)) { throw 'changed' }
                $phase = '替换前复核更新包'
                if (!(Test-UpdateHash $stage $hash)) { throw 'changed' }
                $phase = '原位替换'
                [IO.File]::Replace($stage, $dst, $backup)
                $replaced = $true
                break
            } catch [IO.IOException] {
                $code = $_.Exception.GetBaseException().HResult -band 0xffff
                if ($n -eq 0) { Write-UpdateStep ($phase + ' code=' + $code) }
                if ($n -eq 11 -or [IO.File]::Exists($backup)) { throw }
                Start-Sleep -Milliseconds 250
            }
        }
        $phase = '替换后复核新版'
        if (!$replaced -or !(Test-UpdateHash $dst $hash)) { throw 'replace' }
        Write-UpdateStep ('替换后 SHA-256 通过，重试次数=' + $n)
        $phase = '启动新版'
        Write-UpdateStep $phase
        $child = Start-UpdateCopy ('--update-started ' + $id)
        $phase = '等待启动确认超时'
        for ($n = 0; $n -lt 120; $n++) {
            if ($child.HasExited) { $phase = '新版提前退出 exit=' + $child.ExitCode; break }
            if ($ack.WaitOne(250)) {
                if ($child.WaitForExit(1000)) { $phase = '新版确认后退出 exit=' + $child.ExitCode; break }
                Write-UpdateStep '已收到启动确认，更新成功'
                try { [IO.File]::Delete($backup) } catch { Write-UpdateStep '备份清理失败' }
                return
            }
        }
        throw 'startup'
    } catch {
        Write-UpdateStep ($phase + '，准备恢复旧版 code=' + $_.Exception.GetBaseException().HResult)
        try {
            # Only the exact process launched above may be stopped. Roll back once.
            if ($child -and !$child.HasExited) {
                $child.Kill()
                if (!$child.WaitForExit(5000)) { throw 'busy' }
            }
            if ([IO.File]::Exists($backup) -and (Test-UpdateHash $backup $original)) {
                if (![IO.File]::Exists($dst)) { [IO.File]::Move($backup, $dst) }
                elseif (Test-UpdateHash $dst $hash) { [IO.File]::Replace($backup, $dst, $stage) }
            }
            if (!(Test-UpdateHash $dst $original)) { throw 'restore' }
            [void](Start-UpdateCopy '')
            Write-UpdateStep '旧版校验通过，已重新启动旧版'
        } catch {
            Write-UpdateStep ('恢复旧版失败 code=' + $_.Exception.GetBaseException().HResult)
            Show-UpdateError '无法自动恢复运行。请检查程序目录中的原文件和 .bak 备份，或从正式发布页手动安装。'
            return
        }
        if ($replaced) { Show-UpdateError ($phase + '，已恢复原版本。详情见 %APPDATA%\CampusNetGuard\update.log。') }
        else { Show-UpdateError ($phase + '失败，已保留原版本。详情见 %APPDATA%\CampusNetGuard\update.log。') }
    }
} catch {
    Write-UpdateStep ('替换流程异常 code=' + $_.Exception.GetBaseException().HResult)
    Show-UpdateError '替换流程异常，请查看 %APPDATA%\CampusNetGuard\update.log。'
} finally {
    try { [IO.File]::Delete($stage) } catch { Write-UpdateStep '临时文件清理失败' }
    $commit.Dispose()
    $ack.Dispose()
    $ready.Dispose()
    $parent.Dispose()
}
