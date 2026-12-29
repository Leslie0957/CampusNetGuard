# Embedded in the executable. Arguments are passed separately through the child environment.
$ErrorActionPreference = 'Stop'
function Show-UpdateError([string]$message) {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($message, '软件更新')
}
function Test-UpdateHash([string]$path, [string]$expected) {
    $stream = [IO.File]::OpenRead($path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') -eq $expected }
    finally { $stream.Dispose(); $sha.Dispose() }
}
function Start-UpdateCopy([string]$arguments) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $dst
    $start.WorkingDirectory = [IO.Path]::GetDirectoryName($dst)
    $start.UseShellExecute = $false
    $start.Arguments = $arguments
    return [Diagnostics.Process]::Start($start)
}

$dst = $env:CNG_TARGET
$stage = $env:CNG_STAGE
$hash = $env:CNG_HASH
$original = $env:CNG_ORIGINAL
$id = $env:CNG_ID
$backup = $dst + '.' + $id + '.bak'
$parent = [Diagnostics.Process]::GetProcessById([int]$env:CNG_PARENT)
$ready = [Threading.EventWaitHandle]::OpenExisting('Local\CNG-ready-' + $id)
$ack = New-Object Threading.EventWaitHandle($false, [Threading.EventResetMode]::ManualReset, ('Local\CNG-started-' + $id))
if ($parent.MainModule.FileName -ne $dst -or !(Test-UpdateHash $stage $hash) -or !(Test-UpdateHash $dst $original)) { return }
$commit = New-Object Threading.EventWaitHandle($false, [Threading.EventResetMode]::ManualReset, ('Local\CNG-commit-' + $id))
[void]$ready.Set()
try {
    if (!$commit.WaitOne(15000)) { return }
    if (!$parent.WaitForExit(20000)) {
        Show-UpdateError '原程序仍在运行，已取消替换。'
        return
    }
    $replaced = $false
    $child = $null
    try {
        for ($n = 0; $n -lt 12; $n++) {
            if (!(Test-UpdateHash $dst $original) -or !(Test-UpdateHash $stage $hash)) { throw 'changed' }
            try {
                [IO.File]::Replace($stage, $dst, $backup)
                $replaced = $true
                break
            } catch [IO.IOException] {
                if ([IO.File]::Exists($backup)) { throw }
                Start-Sleep -Milliseconds 250
            }
        }
        if (!$replaced -or !(Test-UpdateHash $dst $hash)) { throw 'replace' }
        $child = Start-UpdateCopy ('--update-started ' + $id)
        for ($n = 0; $n -lt 120; $n++) {
            if ($child.HasExited) { break }
            if ($ack.WaitOne(250) -and !$child.WaitForExit(1000)) {
                try { [IO.File]::Delete($backup) } catch { }
                return
            }
        }
        throw 'startup'
    } catch {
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
        } catch {
            Show-UpdateError '无法自动恢复运行。请检查程序目录中的原文件和 .bak 备份，或从正式发布页手动安装。'
            return
        }
        if ($replaced) { Show-UpdateError '新版未能正常启动，已恢复原版本。' }
        else { Show-UpdateError '无法替换程序，已保留原版本。请检查文件占用或目录权限。' }
    }
} finally {
    try { [IO.File]::Delete($stage) } catch { }
    $commit.Dispose()
    $ack.Dispose()
    $ready.Dispose()
    $parent.Dispose()
}
