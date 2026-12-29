using System;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("校园网登录工具")]
[assembly: AssemblyDescription("重庆人工智能学院校园网登录工具")]
[assembly: AssemblyProduct("校园网登录工具")]

namespace CampusNetGuard
{
    internal static class AppMeta
    {
        public const string GitHubRepo = "Leslie0957/CampusNetGuard";
        public const string GitHubRepoId = "1514762442";

        public const string RawManifest = "https://raw.githubusercontent.com/" + GitHubRepo + "/release-meta/latest.json";

        public static string TagApi(Version version)
        {
            return "https://api.github.com/repos/" + GitHubRepo + "/releases/tags/v" + version;
        }

        public static string ReleasesApiUrl
        {
            get { return "https://api.github.com/repos/" + GitHubRepo + "/releases/latest"; }
        }

        public static string ReleasesPageUrl
        {
            get { return "https://github.com/" + GitHubRepo + "/releases"; }
        }

        public static readonly string[] ManifestFallbackUrls = new string[]
        {
            "https://gh-proxy.com/https://raw.githubusercontent.com/" + GitHubRepo + "/release-meta/latest.json",
            "https://hk.gh-proxy.com/https://raw.githubusercontent.com/" + GitHubRepo + "/release-meta/latest.json",
            "https://gh-proxy.org/https://raw.githubusercontent.com/" + GitHubRepo + "/release-meta/latest.json",
            "https://gcore.jsdelivr.net/gh/" + GitHubRepo + "@release-meta/latest.json",
            "https://fastly.jsdelivr.net/gh/" + GitHubRepo + "@release-meta/latest.json",
            "https://jsd.onmicrosoft.cn/gh/" + GitHubRepo + "@release-meta/latest.json"
        };

        public static readonly string[] DownloadMirrorPrefixes = new string[]
        {
            "https://gh-proxy.com/",
            "https://hk.gh-proxy.com/",
            "https://gh-proxy.org/"
        };

        public static string CurrentVersion
        {
            get
            {
                object[] attrs = typeof(AppMeta).Assembly.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                if (attrs != null && attrs.Length > 0)
                {
                    string v = ((AssemblyInformationalVersionAttribute)attrs[0]).InformationalVersion;
                    if (!string.IsNullOrEmpty(v)) return v.Trim();
                }
                Version ver = typeof(AppMeta).Assembly.GetName().Version;
                return string.Format("{0}.{1}.{2}", ver.Major, ver.Minor, ver.Build);
            }
        }
    }

    internal static class Program
    {
        private const string MutexName = "Local\\CQCAI_CampusNetGuard_SingleInstance_v1";
        private const string ShowEventName = "Local\\CQCAI_CampusNetGuard_ShowWindow_v1";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            bool startMinimized = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[i], "-m", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                    }
                }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            ev.Set();
                        }
                    }
                    catch { }
                    return;
                }

                ServicePointManager.Expect100Continue = false;
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var main = new MainForm(startMinimized, ShowEventName);
                main.BeginInvoke(new Action(delegate { SelfUpdate.ConfirmStartup(args); }));
                Application.Run(main);
            }
        }
    }
}
