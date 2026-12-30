param(
    [string]$OutputPath = (Join-Path $PSScriptRoot 'offline_probe_report.txt')
)

$ErrorActionPreference = 'Continue'
$portalHost = '172.22.184.89'
$portalPort = 801
$lines = New-Object System.Collections.Generic.List[string]

function Add-Line([string]$s) {
    $lines.Add($s)
}

function Mask-Sensitive([string]$s) {
    if ([string]::IsNullOrEmpty($s)) { return $s }
    $s = [regex]::Replace($s, '"uid"\s*:\s*"[^"]*"', '"uid":"<MASKED>"')
    $s = [regex]::Replace($s, '"NID"\s*:\s*"[^"]*"', '"NID":"<MASKED>"')
    $s = [regex]::Replace($s, '"AC"\s*:\s*"[^"]*"', '"AC":"<MASKED>"')
    $s = [regex]::Replace($s, "uid\s*=\s*'[^']*'", "uid='<MASKED>'")
    $s = [regex]::Replace($s, "NID\s*=\s*'[^']*'", "NID='<MASKED>'")
    $s = [regex]::Replace($s, 'user_account=[^&\s"''<>]+', 'user_account=<MASKED>')
    $s = [regex]::Replace($s, 'user_password=[^&\s"''<>]+', 'user_password=<MASKED>')
    $s = [regex]::Replace($s, 'upass=[^&\s"''<>]+', 'upass=<MASKED>')
    return $s
}

function Raw-HttpGet([string]$url, [int]$timeoutMs = 8000) {
    $result = [ordered]@{
        Url = $url
        StatusCode = $null
        Location = ''
        ContentType = ''
        Error = ''
        Body = ''
    }
    try {
        $req = [System.Net.HttpWebRequest]::Create($url)
        $req.Method = 'GET'
        $req.Timeout = $timeoutMs
        $req.ReadWriteTimeout = $timeoutMs
        $req.AllowAutoRedirect = $false
        $req.Proxy = $null
        $req.UserAgent = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36'
        try {
            $resp = [System.Net.HttpWebResponse]$req.GetResponse()
        } catch [System.Net.WebException] {
            if ($_.Exception.Response) {
                $resp = [System.Net.HttpWebResponse]$_.Exception.Response
            } else {
                throw
            }
        }
        $result.StatusCode = [int]$resp.StatusCode
        $result.Location = [string]$resp.Headers['Location']
        $result.ContentType = [string]$resp.ContentType
        $ms = New-Object System.IO.MemoryStream
        $stream = $resp.GetResponseStream()
        if ($stream) {
            $stream.CopyTo($ms)
            $stream.Close()
        }
        $resp.Close()
        $bytes = $ms.ToArray()
        if ($result.ContentType -match 'gbk|gb2312|gb18030') {
            $body = [System.Text.Encoding]::GetEncoding('GB18030').GetString($bytes)
        } else {
            $body = [System.Text.Encoding]::UTF8.GetString($bytes)
            if ($body.IndexOf([char]0xFFFD) -ge 0) {
                $body = [System.Text.Encoding]::GetEncoding('GB18030').GetString($bytes)
            }
        }
        $result.Body = Mask-Sensitive $body
    } catch {
        $result.Error = $_.Exception.Message
    }
    return $result
}

Write-Host '================================================' -ForegroundColor Cyan
Write-Host '  校园网离线登录页只读检测工具 (不涉及任何密码)' -ForegroundColor Cyan
Write-Host '================================================' -ForegroundColor Cyan
Write-Host '正在只读采集本机网络参数与认证页信息，请稍候...'

Add-Line "=== CampusNetGuard Offline Probe Report ==="
Add-Line ("Timestamp: " + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz'))
Add-Line ("PortalHost: " + $portalHost)
Add-Line ""

# 1. Local network adapters (IPv4 + MAC)
Add-Line "=== [1] Local Active Network Interfaces ==="
try {
    $nics = [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object {
        $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback'
    }
    foreach ($nic in $nics) {
        $props = $nic.GetIPProperties()
        $v4s = @($props.UnicastAddresses | Where-Object { $_.Address.AddressFamily -eq 'InterNetwork' } | ForEach-Object { $_.Address.IPAddressToString })
        $gws = @($props.GatewayAddresses | ForEach-Object { $_.Address.IPAddressToString })
        $mac = ($nic.GetPhysicalAddress().GetAddressBytes() | ForEach-Object { $_.ToString('X2') }) -join ''
        Add-Line ("Name=$($nic.Name) | Type=$($nic.NetworkInterfaceType) | IPv4=$($v4s -join ',') | GW=$($gws -join ',') | MAC=$mac")
    }
} catch {
    Add-Line ("NIC_ERROR: " + $_.Exception.Message)
}
Add-Line ""

# 2. Check Dr.COM chkstatus (read-only)
Add-Line "=== [2] GET /drcom/chkstatus ==="
$rand = Get-Random -Minimum 500 -Maximum 9999
$rChk = Raw-HttpGet "http://${portalHost}/drcom/chkstatus?callback=dr1002&jsVersion=4.2.1&v=${rand}&lang=zh"
Add-Line ("Status=$($rChk.StatusCode) Error=$($rChk.Error) Location=$($rChk.Location)")
Add-Line $rChk.Body
Add-Line ""

# 3. Check a79.htm (read-only)
Add-Line "=== [3] GET /a79.htm ==="
$rA79 = Raw-HttpGet "http://${portalHost}/a79.htm"
Add-Line ("Status=$($rA79.StatusCode) Error=$($rA79.Error) Location=$($rA79.Location)")
Add-Line $rA79.Body
Add-Line ""

# 4. Check root / on portal host (read-only)
Add-Line "=== [4] GET / (Portal Root) ==="
$rRoot = Raw-HttpGet "http://${portalHost}/"
Add-Line ("Status=$($rRoot.StatusCode) Error=$($rRoot.Error) Location=$($rRoot.Location)")
if ($rRoot.Body.Length -gt 4000) {
    Add-Line ($rRoot.Body.Substring(0, 4000) + "`n...[TRUNCATED]")
} else {
    Add-Line $rRoot.Body
}
Add-Line ""

# 5. Probe captive portal redirect using plain HTTP endpoints (no auto-redirect, no proxy)
$probes = @(
    'http://1.1.1.1/',
    'http://223.5.5.5/',
    'http://www.msftconnecttest.com/connecttest.txt',
    'http://captive.apple.com/hotspot-detect.html'
)
$probedAcIp = ''
$probedVlan = '0'
$idx = 5
foreach ($pUrl in $probes) {
    Add-Line "=== [$idx] Probe (NoRedirect, NoProxy): $pUrl ==="
    $rp = Raw-HttpGet $pUrl 6000
    Add-Line ("Status=$($rp.StatusCode) Error=$($rp.Error) Location=$($rp.Location)")
    $blob = $rp.Location + "`n" + $rp.Body
    if (-not $probedAcIp) {
        $mAc = [regex]::Match($blob, '(?i)(?:wlanacip|acip|nasip|switchip)=([0-9]{1,3}(?:\.[0-9]{1,3}){3})')
        if ($mAc.Success) { $probedAcIp = $mAc.Groups[1].Value }
    }
    if ($probedVlan -eq '0') {
        $mVlan = [regex]::Match($blob, '(?i)(?:vlanid|vlan)=([0-9]+)')
        if ($mVlan.Success) { $probedVlan = $mVlan.Groups[1].Value }
    }
    if ($rp.Body.Length -gt 2500) {
        Add-Line ($rp.Body.Substring(0, 2500) + "`n...[TRUNCATED]")
    } else {
        Add-Line $rp.Body
    }
    Add-Line ""
    $idx++
}

# 6. Check loadConfig (read-only)
Add-Line "=== [$idx] GET :801/eportal/portal/page/loadConfig ==="
$ipMatch = [regex]::Match($rChk.Body, '"v46ip"\s*:\s*"([^"]+)"')
$curIp = if ($ipMatch.Success) { $ipMatch.Groups[1].Value } else { '' }
$ipB64 = if ($curIp) { [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes($curIp)) } else { '' }
$acB64 = if ($probedAcIp) { [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes($probedAcIp)) } else { '' }
$cfgUrl = "http://${portalHost}:${portalPort}/eportal/portal/page/loadConfig?callback=dr1001&program_index=&wlan_vlan_id=$([Uri]::EscapeDataString($probedVlan))&wlan_user_ip=$([Uri]::EscapeDataString($ipB64))&wlan_user_ipv6=&wlan_user_ssid=&wlan_user_areaid=0&wlan_ac_ip=$([Uri]::EscapeDataString($acB64))&wlan_ap_mac=000000000000&gw_id=000000000000&jsVersion=4.2.1&v=${rand}&lang=zh"
$rCfg = Raw-HttpGet $cfgUrl 6000
Add-Line ("DetectedIP=$curIp ProbedAcIp=$probedAcIp ProbedVlan=$probedVlan Status=$($rCfg.StatusCode) Error=$($rCfg.Error)")
Add-Line $rCfg.Body
Add-Line ""

[System.IO.File]::WriteAllLines($OutputPath, $lines, [System.Text.UTF8Encoding]::new($false))
Write-Host ""
Write-Host ("检测完成！报告已保存到: " + $OutputPath) -ForegroundColor Green
Write-Host "（已自动脱敏，不包含账号密码；恢复上网后让我读取此文件即可核对所有参数）" -ForegroundColor Yellow
