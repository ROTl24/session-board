using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>订阅里的一档额度，比如“5 小时”“本周”。</summary>
    sealed class QuotaLine
    {
        /// <summary>剩到百分之几算快用完：油表的红区从这里开始，数字也写成红的。</summary>
        public const int LowPercent = 15;

        public string Name;
        /// <summary>剩下几分之几，0 到 1，是读到那一刻的。</summary>
        public double Left;
        /// <summary>什么时候恢复；0 是没有给。</summary>
        public long ResetsAt;

        /// <summary>过了恢复的时间就是满的，不用等下一次读到。</summary>
        public double LeftAt(long now)
        {
            return ResetsAt > 0 && ResetsAt <= now ? 1 : Left;
        }

        public int Percent(long now)
        {
            return (int)Math.Round(LeftAt(now) * 100);
        }

        public bool IsLow(long now)
        {
            return Percent(now) <= LowPercent;
        }

        /// <summary>
        /// 恢复的时间：半天以内写“16:40”，一周以内写“周一 09:00”，再远写“1 月 3 日”；没有给时间的是空的。
        /// brief 是写在油表下面的短的写法：“16:40”“周一”“1/3”。
        /// </summary>
        public string Resets(long now, bool brief)
        {
            if (ResetsAt <= now) return "";
            DateTime at = Clock.Local(ResetsAt);
            TimeSpan wait = at - Clock.Local(now);
            string time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (wait.TotalHours < 12) return time;
            if (wait.TotalDays < 7) return TimeText.Weekday(at) + (brief ? "" : " " + time);
            return brief ? at.Month + "/" + at.Day : TimeText.Date(at);
        }
    }

    /// <summary>一个工具的订阅还剩多少。</summary>
    sealed class ToolQuota
    {
        public readonly Tool Tool;
        /// <summary>什么时候读到的。</summary>
        public readonly long At;
        /// <summary>读到的每一档。名字一样的是同一份额度的几档，界面上只写其中一档，见 Shown。</summary>
        public readonly List<QuotaLine> Lines = new List<QuotaLine>();

        public ToolQuota(Tool tool, long at)
        {
            Tool = tool;
            At = at;
        }

        public void Add(string name, double left, long resetsAt)
        {
            Lines.Add(new QuotaLine { Name = name, Left = Math.Max(0, Math.Min(1, left)), ResetsAt = resetsAt });
        }

        /// <summary>
        /// 界面上写出来的几行。一份额度分几档的（Gemini 的 5 小时和一周）写现在剩得最少的那一档：
        /// 它到时间恢复了，就换成别的档，不会一直写着 100%。
        /// </summary>
        public List<QuotaLine> Shown(long now)
        {
            return Lines.GroupBy(line => line.Name).Select(same => same.OrderBy(line => line.LeftAt(now)).First()).ToList();
        }

        /// <summary>剩得最少的一档：先用完的是它。</summary>
        public QuotaLine Tightest(long now)
        {
            return Lines.OrderBy(line => line.LeftAt(now)).First();
        }

        /// <summary>界面上会写出来的内容，变了才重排。</summary>
        public static string Describe(IEnumerable<ToolQuota> quotas, long now)
        {
            return string.Join("|", quotas.SelectMany(quota => quota.Shown(now).Select(line =>
                Tools.Name(quota.Tool) + " " + line.Name + "剩 " + line.Percent(now) + "% " + line.Resets(now, false))));
        }

        /// <summary>多长一档，怎么叫。</summary>
        public static string Span(long minutes)
        {
            if (minutes == 7 * 24 * 60) return "本周";
            return minutes < 24 * 60 ? minutes / 60 + " 小时" : minutes / 60 / 24 + " 天";
        }

        /// <summary>
        /// 插件写的 quota.json：{"version":1,"at":毫秒,"windows":[{"label":"5-hour limit","percentUsed":16,"resetsAt":"…Z"}]}，
        /// 每一档的名字是应用给的英文。
        /// </summary>
        public static ToolQuota Claude(IDictionary<string, object> root)
        {
            ToolQuota quota = new ToolQuota(Tool.Claude, Json.Long(root, "at"));
            foreach (IDictionary<string, object> window in Items(root, "windows"))
            {
                string label = Json.Str(window, "label") ?? "";
                string name = label.StartsWith("Weekly · ", StringComparison.Ordinal) ? "本周 " + label.Substring(9) : label;
                if (label == "5-hour limit") name = "5 小时";
                if (label == "Weekly · all models") name = "本周";
                quota.Add(name, 1 - Json.Num(window, "percentUsed", 0) / 100, Clock.Parse(Json.Str(window, "resetsAt")));
            }
            return quota;
        }

        /// <summary>
        /// agy usage --json 的输出。Gemini 的模型和别家的模型各有一份额度，每份又分 5 小时和一周两档，两档用同一个名字；
        /// 界面上写的是哪一档，看恢复的时间就知道。
        /// </summary>
        public static ToolQuota Antigravity(IDictionary<string, object> root, long at)
        {
            ToolQuota quota = new ToolQuota(Tool.Antigravity, at);
            foreach (IDictionary<string, object> group in Items(Child(Child(root, "command"), "data"), "groups"))
            {
                string name = Json.Str(group, "name") ?? "";
                name = name.StartsWith("Gemini", StringComparison.Ordinal) ? "Gemini" : name.StartsWith("Claude and GPT", StringComparison.Ordinal) ? "Claude/GPT" : name;
                foreach (IDictionary<string, object> bucket in Items(group, "buckets"))
                {
                    // 有时候问不到剩多少，agy 就不写 remaining_fraction。这一档不列，不当成还剩 100%。
                    double left = Json.Num(bucket, "remaining_fraction", -1);
                    if (left >= 0) quota.Add(name, left, Clock.Parse(Json.Str(bucket, "reset_time")));
                }
            }
            return quota;
        }

        static IDictionary<string, object> Child(IDictionary<string, object> d, string key)
        {
            object value;
            d.TryGetValue(key, out value);
            return value as IDictionary<string, object> ?? new Dictionary<string, object>();
        }

        static IEnumerable<IDictionary<string, object>> Items(IDictionary<string, object> d, string key)
        {
            object value;
            d.TryGetValue(key, out value);
            return (value as List<object> ?? new List<object>()).OfType<IDictionary<string, object>>();
        }
    }

    /// <summary>
    /// 各订阅的剩余额度，三家来路不同：Claude 的由插件写进 quota.json；Codex 每次请求都把剩余额度记在会话记录里，见 CodexUsage；
    /// Antigravity 的要运行它的 agy usage，一次好几秒、近 100 MB 内存，所以用过它以后才去读，而且和 Claude 的一样至少隔两分钟。见 RunAgy。
    /// </summary>
    sealed class Quotas
    {
        const long AskEveryMs = 2L * 60 * 1000;
        const int AskTimeoutMs = 60000;

        readonly string claudePath;
        /// <summary>agy usage 上一次的输出，重开窗口不用再读一遍。</summary>
        readonly string antigravityPath;
        readonly string agy;
        /// <summary>运行 agy usage 时给它当用户目录，见 RunAgy。</summary>
        readonly string agyHome;
        readonly CodexUsage codex;
        readonly Func<long> usedAt;
        readonly Dispatcher dispatcher;
        readonly Action<string> note;
        readonly Dictionary<Tool, ToolQuota> read = new Dictionary<Tool, ToolQuota>();
        string claudeStamp;
        /// <summary>上次去读 Antigravity 的是什么时候，不管读没读成。</summary>
        long askedAt;
        /// <summary>隔这么久才再读。没读成的一次比一次隔得久，断网、没登录的时候不用一直开着 agy；又用过它就回到两分钟。</summary>
        long askEvery = AskEveryMs;

        public event Action Changed;

        /// <param name="usedAt">最近一次用 Antigravity 是什么时候；不用读它的额度时是 0。</param>
        public Quotas(string dir, string home, CodexUsage codex, Func<long> usedAt, Dispatcher dispatcher, Action<string> note)
        {
            this.usedAt = usedAt;
            claudePath = Path.Combine(dir, "quota.json");
            antigravityPath = Path.Combine(dir, "quota-antigravity.json");
            agy = Path.Combine(home, @"AppData\Local\agy\bin\agy.exe");
            agyHome = Path.Combine(dir, "agy-home");
            this.codex = codex;
            this.dispatcher = dispatcher;
            this.note = note;
            IDictionary<string, object> last = Json.ReadObject(antigravityPath);
            if (last == null) return;
            askedAt = Clock.At(File.GetLastWriteTimeUtc(antigravityPath));
            read[Tool.Antigravity] = ToolQuota.Antigravity(last, askedAt);
        }

        /// <summary>读到了额度的工具，按 Tool 的顺序。</summary>
        public IEnumerable<ToolQuota> Current
        {
            get { return Tools.All.Where(tool => read.ContainsKey(tool) && read[tool].Lines.Count > 0).Select(tool => read[tool]); }
        }

        /// <summary>看看 Claude 和 Codex 的有没有变，返回变了没有。</summary>
        public bool Look()
        {
            bool changed = false;
            FileInfo file = new FileInfo(claudePath);
            string stamp = file.Exists ? file.LastWriteTimeUtc.Ticks + ":" + file.Length : null;
            if (stamp != null && stamp != claudeStamp)
            {
                IDictionary<string, object> root = Json.ReadObject(claudePath);
                if (root != null)
                {
                    claudeStamp = stamp;
                    read[Tool.Claude] = ToolQuota.Claude(root);
                    changed = true;
                }
            }
            ToolQuota latest = codex == null ? null : codex.Quota;
            ToolQuota known;
            read.TryGetValue(Tool.Codex, out known);
            if (latest == null || latest == known) return changed;
            read[Tool.Codex] = latest;
            return true;
        }

        /// <summary>上次读成以后又用了 Antigravity，就再读一次，读到了由 Changed 通知。</summary>
        public void Ask(long now)
        {
            ToolQuota last;
            read.TryGetValue(Tool.Antigravity, out last);
            long used = usedAt();
            if (used > askedAt) askEvery = AskEveryMs;
            if (used <= (last == null ? 0 : last.At) || now - askedAt < askEvery || !File.Exists(agy)) return;
            askedAt = now;
            Task.Run(() =>
            {
                string text = RunAgy();
                IDictionary<string, object> root = Json.ParseObject(text);
                if (root == null || Json.Str(root, "status") != "SUCCESS") throw new IOException("agy usage 没有给出额度");
                ToolQuota quota = ToolQuota.Antigravity(root, now);
                // 一档都没说剩多少，也算没读成：留着上次的，过一会儿再读。
                if (quota.Lines.Count == 0) throw new IOException("agy usage 没有说还剩多少");
                Json.WriteAtomic(antigravityPath, text);
                return quota;
            }).ContinueWith(done => dispatcher.BeginInvoke(new Action(() =>
            {
                if (done.IsFaulted)
                {
                    askEvery *= 2;
                    note("读 Antigravity 的额度时出错：" + done.Exception.InnerException.Message);
                    return;
                }
                read[Tool.Antigravity] = done.Result;
                if (Changed != null) Changed();
            })));
        }

        /// <summary>
        /// agy 启动时会把用户配置的 MCP 服务全都开起来，哪怕只是问一次额度：十几个进程，一个多 GB 内存。
        /// 所以给它一个空的用户目录，那里没有配置，它就只运行自己。登录信息在系统的凭据管理器里，换了目录也还是登录着的。
        /// 它每次都会在里面留下日志，所以每次重新建。
        /// </summary>
        string RunAgy()
        {
            if (Directory.Exists(agyHome)) Directory.Delete(agyHome, true);
            Directory.CreateDirectory(agyHome);
            ProcessStartInfo info = new ProcessStartInfo(agy, "usage --json");
            info.EnvironmentVariables["USERPROFILE"] = agyHome;
            info.EnvironmentVariables["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardInput = true;
            info.RedirectStandardOutput = true;
            info.StandardOutputEncoding = Encoding.UTF8;
            info.WorkingDirectory = Path.GetDirectoryName(agy);
            using (ProcessGroup group = new ProcessGroup())
            using (Process process = Process.Start(info))
            {
                group.Add(process);
                process.StandardInput.Close();
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                bool answered = process.WaitForExit(AskTimeoutMs);
                // 到时间还没退出的，和它开了没关的，都在这里结束；没有进程占着输出了，才读得完。
                group.Dispose();
                if (!answered) throw new IOException("agy usage 一分钟还没有回答");
                return output.Result;
            }
        }
    }
}
