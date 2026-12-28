using System;

namespace CampusNetGuard
{
    internal sealed class DeviceProfile
    {
        public const string PcId = "PC";
        public const string MobileId = "Mobile";

        public const string PcUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36 Edg/141.0.0.0";

        public const string MobileUserAgent =
            "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Mobile Safari/537.36 EdgA/141.0.0.0";

        public string Id { get; private set; }
        public string ShortName { get; private set; }
        public string AccountPrefixCode { get; private set; }
        public string TerminalType { get; private set; }
        public string CallbackName { get; private set; }
        public string UserAgent { get; private set; }

        public static readonly DeviceProfile Pc = new DeviceProfile
        {
            Id = PcId,
            ShortName = "PC 端",
            AccountPrefixCode = "0",
            TerminalType = "1",
            CallbackName = "dr1020",
            UserAgent = PcUserAgent
        };

        public static readonly DeviceProfile Mobile = new DeviceProfile
        {
            Id = MobileId,
            ShortName = "移动端",
            AccountPrefixCode = "1",
            TerminalType = "2",
            CallbackName = "dr1012",
            UserAgent = MobileUserAgent
        };

        public static string NormalizeId(string raw)
        {
            if (string.Equals(raw, MobileId, StringComparison.OrdinalIgnoreCase))
            {
                return MobileId;
            }
            return PcId;
        }

        public static DeviceProfile FromId(string raw)
        {
            return string.Equals(NormalizeId(raw), MobileId, StringComparison.OrdinalIgnoreCase)
                ? Mobile
                : Pc;
        }
    }
}
