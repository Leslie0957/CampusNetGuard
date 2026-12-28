using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CampusNetGuard
{
    internal sealed class DailyStatistics
    {
        public string Day { get; set; }
        public long OnlineTicks { get; set; }
        public int Attempts { get; set; }
        public int Successes { get; set; }
        public int Drops { get; set; }
        public string LastReconnect { get; set; }

        private DateTime lastSample;
        private DateTime lastSave;
        private bool online;
        private bool dirty;

        public static DailyStatistics Load()
        {
            try
            {
                string path = Path.Combine(ConfigStore.DataDir, "statistics.json");
                if (File.Exists(path))
                {
                    var saved = new JavaScriptSerializer().Deserialize<DailyStatistics>(File.ReadAllText(path));
                    if (saved != null && saved.OnlineTicks >= 0 && saved.OnlineTicks <= TimeSpan.TicksPerDay)
                        return saved;
                }
            }
            catch (Exception) { }
            return new DailyStatistics();
        }

        // 只累计本程序观察到的在线时间，不把关机、睡眠或未确认状态算入。
        public void Sample(DateTime now)
        {
            string day = now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (Day != day)
            {
                Day = day;
                OnlineTicks = 0;
                Attempts = Successes = Drops = 0;
                LastReconnect = null;
                dirty = true;
            }
            if (online && now > lastSample && (now - lastSample).TotalSeconds <= 30)
            {
                DateTime start = lastSample < now.Date ? now.Date : lastSample;
                OnlineTicks += (now - start).Ticks;
                dirty = true;
            }
            lastSample = now;
        }

        public void Observe(DateTime now, PortalState state, bool unexpected)
        {
            Sample(now);
            if (online && state == PortalState.Offline && unexpected)
            {
                Drops++;
                dirty = true;
            }
            online = state == PortalState.Online;
        }

        public void BeginReconnect(DateTime now)
        {
            Sample(now);
            Attempts++;
            dirty = true;
        }

        public void Reconnected(DateTime now)
        {
            Sample(now);
            Successes++;
            LastReconnect = now.ToString("HH:mm:ss");
            dirty = true;
        }

        public void Save(bool force)
        {
            DateTime now = DateTime.UtcNow;
            if (!dirty || (!force && (now - lastSave).TotalSeconds < 60)) return;
            lastSave = now;
            try
            {
                string path = Path.Combine(ConfigStore.DataDir, "statistics.json");
                string temp = path + ".tmp";
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                dirty = false;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
