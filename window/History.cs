using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SessionBoard
{
    /// <summary>
    /// usage-days.json：过去每一天各工具用掉的 token。过完的一天数出来以后不再变：工具会清理旧记录，这里的不跟着少。
    /// {"version":1,"claude":{"through":"2026-12-23","days":{"2026-12-23":1234}}}。through 是数完到哪一天（含），
    /// 比它晚的日子是正在数、还没数完的。
    /// </summary>
    sealed class UsageDays
    {
        const string Format = "yyyy-MM-dd";

        readonly Dictionary<DateTime, long[]> days = new Dictionary<DateTime, long[]>();
        readonly Dictionary<Tool, DateTime> through = new Dictionary<Tool, DateTime>();

        public static string In(string dir)
        {
            return Path.Combine(dir, "usage-days.json");
        }

        /// <summary>这一天各工具的合计，按 Tool 的顺序放；没有用量时是 null。</summary>
        public long[] On(DateTime day)
        {
            long[] each;
            days.TryGetValue(day, out each);
            return each;
        }

        /// <summary>这个工具从哪一天起还没数，最早从 earliest 开始。</summary>
        public DateTime Missing(Tool tool, DateTime earliest)
        {
            DateTime last;
            return through.TryGetValue(tool, out last) && last >= earliest ? last.AddDays(1) : earliest;
        }

        public void Add(DateTime day, Tool tool, long tokens)
        {
            if (!days.ContainsKey(day)) days[day] = new long[Tools.All.Length];
            days[day][(int)tool] += tokens;
        }

        /// <summary>从 day 起的重新数。</summary>
        public void Restart(DateTime day, Tool tool)
        {
            foreach (KeyValuePair<DateTime, long[]> pair in days) if (pair.Key >= day) pair.Value[(int)tool] = 0;
        }

        public void Finish(DateTime day, Tool tool)
        {
            through[tool] = day;
        }

        public static UsageDays Load(string path)
        {
            UsageDays all = new UsageDays();
            // 文件坏了就当没有，重新数一遍。
            IDictionary<string, object> root = Json.ReadObject(path);
            if (root == null || Json.Long(root, "version") != 1) return all;
            foreach (Tool tool in Tools.All)
            {
                object value;
                if (!root.TryGetValue(Tools.Key(tool), out value)) continue;
                IDictionary<string, object> one = (IDictionary<string, object>)value;
                if (one.ContainsKey("through")) all.through[tool] = Day(Json.Str(one, "through"));
                foreach (KeyValuePair<string, object> pair in (IDictionary<string, object>)one["days"]) all.Add(Day(pair.Key), tool, Convert.ToInt64(pair.Value));
            }
            return all;
        }

        public void Save(string path)
        {
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["version"] = 1;
            foreach (Tool tool in Tools.All)
            {
                int i = (int)tool;
                Dictionary<string, object> each = days.Where(pair => pair.Value[i] > 0).OrderBy(pair => pair.Key)
                    .ToDictionary(pair => pair.Key.ToString(Format, CultureInfo.InvariantCulture), pair => (object)pair.Value[i]);
                if (each.Count == 0 && !through.ContainsKey(tool)) continue;
                Dictionary<string, object> one = new Dictionary<string, object>();
                if (through.ContainsKey(tool)) one["through"] = through[tool].ToString(Format, CultureInfo.InvariantCulture);
                one["days"] = each;
                root[Tools.Key(tool)] = one;
            }
            Json.WriteAtomic(path, Json.Write(root));
        }

        static DateTime Day(string text)
        {
            return DateTime.ParseExact(text, Format, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 把过完的日子数出来，存进 usage-days.json。第一次要把过去一年的记录都读一遍，几十 GB、好几分钟，
    /// 放在窗口自己的进程里，回收内存时界面会停顿；所以窗口用 --count-days 另开一个只用空闲处理器的进程来数，数完就退出。
    /// </summary>
    static class DayCounter
    {
        /// <summary>每日用量图最多显示这么多周。</summary>
        public const int Weeks = 53;
        /// <summary>隔这么久把数到一半的存一次，图上能看到它慢慢填满。测试里调短。</summary>
        public static int SaveMs = 2000;

        public static int Run(Options o)
        {
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Idle;
            Native.WorkInBackground();
            int failed = 0;
            foreach (UsageSource source in UsageSource.Find(o.Projects, o.Home))
            {
                try { Fill(UsageDays.In(o.Data), source, DateTime.Today, text => Log.Write(o.Data, text)); }
                catch (Exception e)
                {
                    // 一个工具的记录读不了，别的照样数。
                    Log.Write(o.Data, "数 " + Tools.Name(source.Tool) + " 每天的 token 时出错：" + e);
                    failed = 1;
                }
            }
            return failed;
        }

        /// <summary>从没数过的那一天数到昨天。</summary>
        public static void Fill(string path, UsageSource source, DateTime today, Action<string> note)
        {
            UsageDays days = UsageDays.Load(path);
            DateTime from = days.Missing(source.Tool, today.AddDays(-7 * Weeks));
            if (from >= today) return;
            days.Restart(from, source.Tool);
            UsageTally tally = new UsageTally();
            Stopwatch saved = Stopwatch.StartNew();
            source.ReadDays(from, today, record =>
            {
                Usage? more = tally.Add(record);
                if (!more.HasValue) return;
                days.Add(record.At.Date, source.Tool, more.Value.Total);
                if (saved.ElapsedMilliseconds < SaveMs) return;
                // 文件正被别的程序占着时，过一会儿再存就行，数到一半的不值得为它作废。
                try { days.Save(path); }
                catch (Win32Exception) { }
                saved.Restart();
            }, note);
            days.Finish(today.AddDays(-1), source.Tool);
            days.Save(path);
        }
    }

    /// <summary>窗口这边看到的每日用量：文件变了就重读，昨天的还没数就开一个进程去数。</summary>
    sealed class UsageHistory : IDisposable
    {
        static readonly TimeSpan FirstRetry = TimeSpan.FromHours(1);

        readonly string path;
        readonly Tool[] tools;
        readonly Func<Process> count;
        readonly ProcessGroup group = new ProcessGroup();
        Process counting;
        DateTime countAfter;
        /// <summary>数的进程没数完就退出了，隔这么久再开一次。没数完的要从头读，可能有几十 GB，所以一次比一次隔得久。</summary>
        TimeSpan retryAfter = FirstRetry;
        string stamp;

        public UsageDays Days { get; private set; }

        /// <param name="count">启动数的进程。</param>
        public UsageHistory(string dir, IEnumerable<Tool> tools, Func<Process> count)
        {
            path = UsageDays.In(dir);
            this.tools = tools.ToArray();
            this.count = count;
            Days = new UsageDays();
            Look();
        }

        /// <summary>文件变了就重读，返回变了没有。</summary>
        public bool Look()
        {
            FileInfo file = new FileInfo(path);
            string next = file.Exists ? file.LastWriteTimeUtc.Ticks + ":" + file.Length : null;
            if (next == null || next == stamp) return false;
            stamp = next;
            Days = UsageDays.Load(path);
            return true;
        }

        /// <summary>有过完的日子还没数，就让它去数。</summary>
        public void Fill(DateTime now)
        {
            if (tools.All(tool => Days.Missing(tool, now.Date.AddDays(-1)) >= now.Date))
            {
                retryAfter = FirstRetry;
                countAfter = now;
                return;
            }
            if (counting != null && !counting.HasExited || now < countAfter) return;
            countAfter = now + retryAfter;
            retryAfter += retryAfter;
            counting = count();
            group.Add(counting);
        }

        public void Dispose()
        {
            group.Dispose();
        }
    }
}
