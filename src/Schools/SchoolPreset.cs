using System;

namespace CampusNetGuard
{
    /// <summary>
    /// 校园网高校预设（预留扩展接口，后续可在此目录下新增其他高校预设文件）。
    /// </summary>
    internal sealed class SchoolPreset
    {
        public string Id { get; private set; }
        public string DisplayName { get; private set; }
        public string PortalHost { get; private set; }
        public int PortalPort { get; private set; }
        public string FallbackAcIp { get; private set; }
        public string FallbackAcName { get; private set; }

        public static readonly SchoolPreset Cqcai = new SchoolPreset
        {
            Id = "CQCAI",
            DisplayName = "重庆人工智能学院",
            PortalHost = "172.22.184.89",
            PortalPort = 801,
            FallbackAcIp = "192.168.200.1",
            FallbackAcName = "NE40E-X16A"
        };

        public static readonly SchoolPreset[] All = new SchoolPreset[]
        {
            Cqcai
        };

        public static SchoolPreset FindById(string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < All.Length; i++)
                {
                    if (string.Equals(All[i].Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return All[i];
                    }
                }
            }
            return Cqcai;
        }
    }
}
