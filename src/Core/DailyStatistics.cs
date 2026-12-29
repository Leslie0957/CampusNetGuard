using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CampusNetGuard
{
    // This is also the on-disk format used by v2.0.x and v2.1.x.
    internal class StatisticsDay
    {
        public string Day { get; set; }
        public long OnlineTicks { get; set; }
        public int Attempts { get; set; }
        public int Successes { get; set; }
        public int Drops { get; set; }
        public string LastReconnect { get; set; }

        internal bool TryDate(out DateTime date)
        {
            return DateTime.TryParseExact(Day, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date) && OnlineTicks >= 0 && OnlineTicks <= TimeSpan.TicksPerDay &&
                Attempts >= 0 && Successes >= 0 && Drops >= 0;
        }

        internal void CopyFrom(StatisticsDay source)
        {
            Day = source.Day;
            OnlineTicks = source.OnlineTicks;
            Attempts = source.Attempts;
            Successes = source.Successes;
            Drops = source.Drops;
            LastReconnect = source.LastReconnect;
        }
    }

    internal enum StatisticsPeriod { Total, Today, Week, Month }

    internal sealed class StatisticsReport
    {
        public DateTime Start, End;
        public int RecordedDays;
        public long OnlineTicks, Attempts, Successes, Drops;
        public DateTime? LastReconnect;

        public static DateTime StartOf(StatisticsPeriod period, DateTime date)
        {
            if (period == StatisticsPeriod.Week)
                return date.Date.AddDays(-((int)date.DayOfWeek + 6) % 7);
            if (period == StatisticsPeriod.Month) return new DateTime(date.Year, date.Month, 1);
            return date.Date;
        }

        internal void Add(DateTime date, StatisticsDay day)
        {
            if (day == null) return;
            RecordedDays++;
            OnlineTicks += day.OnlineTicks;
            Attempts += day.Attempts;
            Successes += day.Successes;
            Drops += day.Drops;
            TimeSpan time;
            if (TimeSpan.TryParseExact(day.LastReconnect, @"hh\:mm\:ss", CultureInfo.InvariantCulture, out time))
            {
                DateTime at = date.Add(time);
                if (!LastReconnect.HasValue || at > LastReconnect.Value) LastReconnect = at;
            }
        }

        internal StatisticsReport Copy() { return (StatisticsReport)MemberwiseClone(); }
    }

    internal sealed class DailyStatistics : StatisticsDay
    {
        // Only completed days go into the archive. The once-a-minute save stays constant in size.
        private readonly SortedDictionary<DateTime, StatisticsDay> history = new SortedDictionary<DateTime, StatisticsDay>();
        private StatisticsReport prior;
        private DateTime currentDate, lastSample, lastSave;
        private bool online, dirty, historyDirty;
        private string directory;
        private const string Archive = "statistics-history.json";
        private const string Current = "statistics.json";

        public static DailyStatistics Load()
        {
            try { return Load(ConfigStore.DataDir); }
            catch (IOException) { return new DailyStatistics(); }
            catch (UnauthorizedAccessException) { return new DailyStatistics(); }
        }

        private static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        }

        private static T Read<T>(string path) where T : class
        {
            try
            {
                if (File.Exists(path)) return Serializer().Deserialize<T>(File.ReadAllText(path));
            }
            catch (Exception) { }
            return null;
        }

        internal static DailyStatistics Load(string folder)
        {
            var stats = new DailyStatistics { directory = folder };
            string archive = Path.Combine(folder, Archive);
            var days = Read<StatisticsDay[]>(archive) ?? Read<StatisticsDay[]>(archive + ".bak");
            DateTime date;
            if (days != null)
                foreach (var day in days)
                    if (day != null && day.TryDate(out date)) stats.history[date] = day;

            var saved = Read<StatisticsDay>(Path.Combine(folder, Current));
            if (saved != null && saved.TryDate(out date))
            {
                // A crash between archive and current writes can leave the same date in both.
                StatisticsDay archived;
                stats.CopyFrom(stats.history.TryGetValue(date, out archived) ? archived : saved);
                stats.currentDate = date;
                stats.history.Remove(date);
            }
            return stats;
        }

        internal StatisticsDay GetDay(DateTime date)
        {
            if (date.Date == currentDate) return this;
            StatisticsDay day;
            return history.TryGetValue(date.Date, out day) ? day : null;
        }

        internal StatisticsReport Report(StatisticsPeriod period, DateTime focus)
        {
            if (period == StatisticsPeriod.Total)
            {
                if (prior == null)
                {
                    prior = new StatisticsReport { Start = currentDate, End = currentDate };
                    foreach (var pair in history)
                    {
                        if (pair.Key >= currentDate) break;
                        if (prior.RecordedDays == 0) prior.Start = pair.Key;
                        prior.Add(pair.Key, pair.Value);
                    }
                }
                var total = prior.Copy();
                total.Add(currentDate, this);
                return total;
            }
            DateTime start = StatisticsReport.StartOf(period, period == StatisticsPeriod.Today ? currentDate : focus);
            int count = period == StatisticsPeriod.Week ? 7 :
                period == StatisticsPeriod.Month ? DateTime.DaysInMonth(start.Year, start.Month) : 1;
            var result = new StatisticsReport { Start = start, End = start.AddDays(count - 1) };
            for (int i = 0; i < count; i++)
            {
                DateTime day = start.AddDays(i);
                if (day > currentDate) break;
                result.Add(day, GetDay(day));
            }
            return result;
        }

        private void SwitchDay(DateTime date)
        {
            if (Day != null)
            {
                var finished = new StatisticsDay();
                finished.CopyFrom(this);
                history[currentDate] = finished;
                historyDirty = true;
            }
            StatisticsDay existing;
            if (history.TryGetValue(date, out existing))
            {
                CopyFrom(existing);
                history.Remove(date);
                historyDirty = true;
            }
            else CopyFrom(new StatisticsDay { Day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
            currentDate = date;
            prior = null;
            lastSave = DateTime.MinValue;
            dirty = true;
        }

        // Only count short, observed online intervals. Split at local midnight before closing the previous day.
        public void Sample(DateTime now)
        {
            bool count = online && now > lastSample && (now - lastSample).TotalSeconds <= 30;
            if (currentDate != now.Date)
            {
                if (count) AddTime(now.Date - lastSample);
                SwitchDay(now.Date);
            }
            if (count) AddTime(now - (lastSample < now.Date ? now.Date : lastSample));
            lastSample = now;
        }

        private void AddTime(TimeSpan elapsed)
        {
            OnlineTicks = Math.Min(TimeSpan.TicksPerDay, OnlineTicks + elapsed.Ticks);
            dirty = true;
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
            LastReconnect = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            dirty = true;
        }

        private static void Write(string path, object data, bool backup)
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, Serializer().Serialize(data), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, backup ? path + ".bak" : null);
            else File.Move(temp, path);
        }

        public void Save(bool force)
        {
            DateTime now = DateTime.UtcNow;
            if (!dirty || (!force && (now - lastSave).TotalSeconds < 60)) return;
            lastSave = now;
            try
            {
                string folder = directory ?? ConfigStore.DataDir;
                if (historyDirty)
                {
                    Write(Path.Combine(folder, Archive), history.Values, true);
                    historyDirty = false;
                }
                Write(Path.Combine(folder, Current), this, false);
                dirty = false;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
