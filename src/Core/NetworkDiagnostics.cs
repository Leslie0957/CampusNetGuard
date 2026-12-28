using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace CampusNetGuard
{
    internal enum CheckMark { Skipped, Passed, Attention }

    internal sealed class DiagnosticReport
    {
        public static readonly string[] Names =
            { "本机网络", "IPv4 地址", "校园网网关", "认证状态接口", "当前设备" };
        public readonly string[] Results = new string[Names.Length];
        public readonly CheckMark[] Marks = new CheckMark[Names.Length];
        public readonly DateTime CheckedAt = DateTime.Now;
        public string Summary { get; private set; }
        public string Advice { get; private set; }

        private DiagnosticReport()
        {
            for (int i = 0; i < Results.Length; i++) Results[i] = "未检测";
        }

        private void Set(int index, bool pass, string result)
        {
            Marks[index] = pass ? CheckMark.Passed : CheckMark.Attention;
            Results[index] = result;
        }

        private DiagnosticReport Finish(string summary, string advice)
        {
            Summary = summary;
            Advice = advice;
            return this;
        }

        // 只让检查结论进入报告，不接收地址、凭据、网关原文或异常消息。
        public static DiagnosticReport Create(bool? connected, bool? ipv4, int httpCode, PortalState state)
        {
            var report = new DiagnosticReport();
            if (!connected.HasValue)
                return report.Finish("无法读取网络状态", "请检查系统网络设置，稍后重新检测。");
            report.Set(0, connected.Value, connected.Value ? "已连接" : "未连接");
            if (!connected.Value)
                return report.Finish("本机未联网", "请连接校园 Wi-Fi 或插好网线，再重新检测。");
            if (!ipv4.HasValue)
                return report.Finish("无法读取网卡信息", "请在系统网络设置中检查网卡状态，再重新检测。");
            report.Set(1, ipv4.Value, ipv4.Value ? "已获取" : "未获取");
            if (!ipv4.Value)
                return report.Finish("未获取有效 IPv4 地址", "请重新连接校园网，等待系统分配地址后再检测。");

            bool received = httpCode >= 100 && httpCode < 600;
            report.Set(2, received, received ? "已响应 · HTTP " + httpCode : "无响应");
            if (!received)
                return report.Finish("校园网网关无响应", "请确认已连接校园网。若刚切换网络，请稍后重新检测。");
            bool known = httpCode == 200 && (state == PortalState.Online || state == PortalState.Offline);
            report.Set(3, known, known ? "响应正常" : "响应异常");
            if (!known)
                return report.Finish("无法确认登录状态", httpCode >= 500 || httpCode == 429
                    ? "网关暂时无法提供服务。请稍后重试，持续异常可联系校园网管理员。"
                    : "未识别到正常的认证响应。请确认所在网络，或打开学校认证页查看提示。");

            bool online = state == PortalState.Online;
            report.Set(4, online, online ? "已登录" : "未登录");
            return online
                ? report.Finish("校园网已登录", "认证状态正常。若仍无法访问网页，请检查代理或 DNS 设置。")
                : report.Finish("设备尚未登录", "网关响应正常。可在主界面开启守护，或前往学校认证页登录。");
        }

        public string ToShareText()
        {
            var text = new StringBuilder();
            text.AppendLine("校园网登录工具 v" + AppMeta.CurrentVersion + " · 网络诊断");
            text.AppendLine("检测时间 " + CheckedAt.ToString("yyyy-MM-dd HH:mm:ss"));
            for (int i = 0; i < Names.Length; i++) text.AppendLine(Names[i] + "  " + Results[i]);
            text.AppendLine("结论  " + Summary);
            return text.Append("建议  ").Append(Advice).ToString();
        }
    }

    internal static class NetworkDiagnostics
    {
        internal static bool IsUsableAddress(IPAddress address)
        {
            if (address == null || address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
                return false;
            byte[] b = address.GetAddressBytes();
            return b[0] > 0 && b[0] < 224 && !(b[0] == 169 && b[1] == 254);
        }

        private static bool HasIPv4()
        {
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                foreach (UnicastIPAddressInformation ip in adapter.GetIPProperties().UnicastAddresses)
                    if (IsUsableAddress(ip.Address)) return true;
            }
            return false;
        }

        public static DiagnosticReport Run(string host, int port, CancellationToken token)
        {
            bool? connected = null, ipv4 = null;
            int code = 0;
            PortalState state = PortalState.Unknown;
            try
            {
                token.ThrowIfCancellationRequested();
                connected = NetworkInterface.GetIsNetworkAvailable();
                if (connected.Value) ipv4 = HasIPv4();
                if (ipv4 == true)
                {
                    token.ThrowIfCancellationRequested();
                    Dictionary<string, object> ignored;
                    state = new DrComClient(host, port, token).QueryPortalState(out code, out ignored);
                }
            }
            catch (Exception)
            {
                // 只保留已完成的步骤，避免将系统或服务器消息带入剪贴板。
                token.ThrowIfCancellationRequested();
            }
            token.ThrowIfCancellationRequested();
            return DiagnosticReport.Create(connected, ipv4, code, state);
        }
    }
}
