using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CampusNetGuard
{
    internal enum PortalState { Unknown, Unreachable, Online, Offline }

    internal static class CampusNetwork
    {
        // 只接受本校状态接口的回调和字段。普通 JSON、门户重定向及错误页面都不能授权登录。
        public static PortalState Classify(int httpCode, string body, out Dictionary<string, object> fields)
        {
            fields = null;
            if (httpCode == 0 || httpCode >= 500 || httpCode == 408 || httpCode == 429)
                return PortalState.Unreachable;
            if (httpCode != 200 || string.IsNullOrEmpty(body) || body.Length > 65536)
                return PortalState.Unknown;
            Match m = Regex.Match(body.TrimStart('\uFEFF'), @"^\s*dr1002\s*\(\s*(\{.*\})\s*\)\s*;?\s*$", RegexOptions.Singleline);
            if (!m.Success) return PortalState.Unknown;
            try
            {
                var data = new JavaScriptSerializer { RecursionLimit = 12 }
                    .Deserialize<Dictionary<string, object>>(m.Groups[1].Value);
                object value;
                if (data == null || !data.TryGetValue("result", out value) || !(value is int || value is string))
                    return PortalState.Unknown;
                string result = value.ToString();
                if (result != "1" && result != "0") return PortalState.Unknown;
                fields = data;
                return result == "1" ? PortalState.Online : PortalState.Offline;
            }
            catch (ArgumentException) { return PortalState.Unknown; }
            catch (InvalidOperationException) { return PortalState.Unknown; }
        }

        public static string OnlineLogMessage(PortalState previousState, bool silent)
        {
            if (!silent) return "检测结果：校园网在线。";
            if (previousState == PortalState.Unreachable) return "已恢复连接认证网关，校园网在线。";
            return null;
        }
    }

    internal sealed class RetryPolicy
    {
        private static readonly int[] Steps = { 5, 15, 30, 60, 300 };
        private int failures;
        public DateTime DueUtc { get; private set; }
        public bool Pending { get { return DueUtc != DateTime.MinValue; } }

        public int Fail(DateTime nowUtc)
        {
            int seconds = Steps[Math.Min(failures, Steps.Length - 1)];
            failures = Math.Min(failures + 1, Steps.Length);
            DueUtc = nowUtc.AddSeconds(seconds);
            return seconds;
        }

        public void Reset()
        {
            failures = 0;
            DueUtc = DateTime.MinValue;
        }

        public bool IsDue(DateTime nowUtc, DateTime lastCheckUtc, int interval)
        {
            return Pending ? nowUtc >= DueUtc : (nowUtc - lastCheckUtc).TotalSeconds >= interval;
        }
    }
}
