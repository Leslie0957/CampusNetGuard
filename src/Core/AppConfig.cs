using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CampusNetGuard
{
    internal sealed class AppConfig
    {
        public string Username { get; set; }
        public string PasswordEncrypted { get; set; }
        public string DeviceType { get; set; } // "PC" or "Mobile"
        public bool GuardEnabled { get; set; }
        public bool AutoRecoverOnDrop { get; set; }
        public int CheckIntervalSeconds { get; set; }
        public bool ScheduledRefreshEnabled { get; set; }
        public int[] ScheduleDays { get; set; } // 0=Sunday .. 6=Saturday
        public int ScheduleHour { get; set; }
        public int ScheduleMinute { get; set; }
        public string PortalHost { get; set; }
        public int PortalPort { get; set; }
        public bool StartWithWindows { get; set; }
        public bool? ShowReconnectPopup { get; set; }
        public bool? ShowSessionBanner { get; set; }
        public bool? HasStartedGuardOnce { get; set; }
        public long LastLoginUtcTicks { get; set; }

        [ScriptIgnore]
        public bool IsFreshConfig { get; set; }

        public static AppConfig CreateDefault()
        {
            AppConfig c = new AppConfig();
            c.Username = "";
            c.PasswordEncrypted = "";
            c.DeviceType = DeviceProfile.PcId;
            c.GuardEnabled = false;
            c.AutoRecoverOnDrop = true;
            c.CheckIntervalSeconds = 60;
            c.ScheduledRefreshEnabled = false;
            c.ScheduleDays = new int[] { 0 }; // 默认周日
            c.ScheduleHour = 4;
            c.ScheduleMinute = 0;
            c.PortalHost = SchoolPreset.Cqcai.PortalHost;
            c.PortalPort = SchoolPreset.Cqcai.PortalPort;
            c.StartWithWindows = true;
            c.ShowReconnectPopup = true;
            c.ShowSessionBanner = true;
            c.HasStartedGuardOnce = false;
            c.LastLoginUtcTicks = 0;
            return c;
        }
    }

    internal static class ConfigStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CQCAI-CampusNetGuard-DPAPI-v1");
        private const string AutoStartRegPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string AutoStartValueName = "CQCAI_CampusNetGuard";

        public static string DataDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "CampusNetGuard");
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                return dir;
            }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(DataDir, "config.json"); }
        }

        public static string LogPath
        {
            get { return Path.Combine(DataDir, "guard.log"); }
        }

        public static string EncryptPassword(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            byte[] raw = Encoding.UTF8.GetBytes(plain);
            byte[] enc = ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(enc);
        }

        public static string DecryptPassword(string cipherB64)
        {
            if (string.IsNullOrEmpty(cipherB64)) return "";
            try
            {
                byte[] enc = Convert.FromBase64String(cipherB64);
                byte[] raw = ProtectedData.Unprotect(enc, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(raw);
            }
            catch
            {
                return "";
            }
        }

        public static bool ShouldMaskPasswordInitially(string plainPassword)
        {
            return !string.IsNullOrEmpty(plainPassword);
        }

        public static AppConfig Load()
        {
            AppConfig cfg = AppConfig.CreateDefault();
            bool existed = false;
            try
            {
                if (File.Exists(ConfigPath))
                {
                    existed = true;
                    string json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    AppConfig loaded = ser.Deserialize<AppConfig>(json);
                    if (loaded != null)
                    {
                        cfg = loaded;
                    }
                }
            }
            catch
            {
                cfg = AppConfig.CreateDefault();
            }

            if (string.IsNullOrEmpty(cfg.PortalHost)) cfg.PortalHost = "172.22.184.89";
            if (cfg.PortalPort <= 0) cfg.PortalPort = 801;
            cfg.DeviceType = DeviceProfile.NormalizeId(cfg.DeviceType);
            if (cfg.CheckIntervalSeconds < 15 || cfg.CheckIntervalSeconds > 3600) cfg.CheckIntervalSeconds = 60;
            if (cfg.ScheduleDays == null) cfg.ScheduleDays = new int[] { 0 };
            if (cfg.ScheduleHour < 0 || cfg.ScheduleHour > 23) cfg.ScheduleHour = 4;
            if (cfg.ScheduleMinute < 0 || cfg.ScheduleMinute > 59) cfg.ScheduleMinute = 0;
            if (!cfg.ShowReconnectPopup.HasValue) cfg.ShowReconnectPopup = true;
            if (!cfg.ShowSessionBanner.HasValue) cfg.ShowSessionBanner = true;
            if (!cfg.HasStartedGuardOnce.HasValue) cfg.HasStartedGuardOnce = cfg.GuardEnabled;

            cfg.IsFreshConfig = !existed;
            cfg.StartWithWindows = existed ? IsAutoStartEnabled() : true;
            return cfg;
        }

        public static void Save(AppConfig cfg)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            string json = ser.Serialize(cfg);
            File.WriteAllText(ConfigPath, json, new UTF8Encoding(false));
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AutoStartValueName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SyncAutoStartPathIfEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, true))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AutoStartValueName);
                    if (val == null) return false;
                    string current = val.ToString().Trim();
                    if (string.IsNullOrEmpty(current)) return false;

                    string expected = string.Format("\"{0}\" --minimized", Application.ExecutablePath);
                    if (!string.Equals(current, expected, StringComparison.OrdinalIgnoreCase))
                    {
                        key.SetValue(AutoStartValueName, expected);
                        return true;
                    }
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetAutoStart(bool enable)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, true))
            {
                if (key == null) return;
                if (enable)
                {
                    string exePath = Application.ExecutablePath;
                    key.SetValue(AutoStartValueName, string.Format("\"{0}\" --minimized", exePath));
                }
                else
                {
                    if (key.GetValue(AutoStartValueName) != null)
                    {
                        key.DeleteValue(AutoStartValueName, false);
                    }
                }
            }
        }

        public static void AppendLog(string line)
        {
            try
            {
                string path = LogPath;
                if (File.Exists(path))
                {
                    FileInfo fi = new FileInfo(path);
                    if (fi.Length > 512 * 1024)
                    {
                        string bak = path + ".old";
                        if (File.Exists(bak)) File.Delete(bak);
                        File.Move(path, bak);
                    }
                }
                File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
