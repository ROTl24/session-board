using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>直接运行实际 UsageMeter 和 DayCounter；会话记录都是现写的，只使用调用方的测试目录。</summary>
    static class UsageMeterTests
    {
        static int assertions;
        static readonly DateTime today = DateTime.Today;
        static readonly DateTime noon = today.AddHours(12);
        /// <summary>两行 CodexRequest 用 zstd 压缩成的文件：2026-01-10T12:00:00Z 用了 400，一分钟后用了 56。</summary>
        const string Packed = "KLUv/WCPAI0EAJLIGxxwaXWwj9CE1GSGXJRCzR6u6jRjyC2E5as+VxABxyAhQNM0rTjuBhW7jA9LrZ9MgT5uKy9pP0eL61lbjol7keEZPVMusaj3cwbdYrhs" +
            "UFHZhBGur+e39M8LmRnI1ExNiJDIQGkcKdP1D1EdGWl9JgsAqDQoApsZJLE0N5HqGED52kkAPbIWWOBnrBFeKgo=";

        [STAThread]
        public static int Main(string[] args)
        {
            // 和窗口程序一样，用到文件之前就要打开长路径。
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            try
            {
                string root = Path.GetFullPath(args[0]);
                Texts();
                CountsEachRequestOnce(Path.Combine(root, "once"));
                SkipsOtherLines(Path.Combine(root, "skip"));
                ReadsSubagents(Path.Combine(root, "subagents"));
                ReadsOnlyWhatWasAdded(Path.Combine(root, "added"));
                ReadsLongFiles(Path.Combine(root, "long"));
                SkipsLongLines(Path.Combine(root, "longline"));
                StartsOverAtMidnight(Path.Combine(root, "midnight"));
                WeighsRecentRequests(Path.Combine(root, "rate"));
                FollowsFiles(Path.Combine(root, "live"));
                OneSourceFails(Path.Combine(root, "fails"));
                CodexRequests(Path.Combine(root, "codex"));
                CodexQuota(Path.Combine(root, "codex-quota"));
                CountsPastDays(Path.Combine(root, "days"));
                PicksUpNewDays(Path.Combine(root, "history"));
                Console.WriteLine("UsageMeter: " + assertions + " assertions passed");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        static void Texts()
        {
            Dictionary<long, string> expected = new Dictionary<long, string>
            {
                { 0, "0" }, { 9999, "9999" }, { 10000, "1.0 万" }, { 85999, "8.5 万" }, { 99999, "9.9 万" }, { 100000, "10 万" },
                { 1379999, "137 万" }, { 99999999, "9999 万" }, { 100000000, "1.00 亿" }, { 404999999, "4.04 亿" },
                { 999999999, "9.99 亿" }, { 1000000000, "10.0 亿" }, { 40499999999, "404.9 亿" }
            };
            foreach (KeyValuePair<long, string> pair in expected) Equal(TokenText.Short(pair.Key), pair.Value, "数字的写法 " + pair.Key);
        }

        /// <summary>一次请求写成几行，会话分叉后又原样抄进别的文件。</summary>
        static void CountsEachRequestOnce(string root)
        {
            string first = Reply("a", noon, 3, 200, 5000, 40);
            Write(root, "main.jsonl", first + first + Reply("b", noon, 1, 0, 0, 0) + Reply("old", today.AddSeconds(-1), 0, 0, 7000000, 0) + Reply("zero", today, 0, 0, 100, 0));
            Write(root, "fork.jsonl", first + Reply("b", noon, 1, 0, 0, 0) + Reply("c", noon, 0, 0, 10, 0));
            // 回复还没写完时就被抄走的行，输出数偏小；两个方向各来一次，先读到哪个文件都一样。
            Write(root, "x-partial.jsonl", Reply("p", noon, 2, 10, 300, 8) + Reply("q", noon, 2, 10, 300, 600));
            Write(root, "y-whole.jsonl", Reply("p", noon, 2, 10, 300, 600) + Reply("q", noon, 2, 10, 300, 8));
            Usage usage = new Claude(root).Count(noon);
            Equal(usage.Input, 3 + 1 + 2 + 2, "输入每次请求只算一次");
            Equal(usage.CacheWrite, 200 + 10 + 10, "缓存写入每次请求只算一次");
            Equal(usage.CacheRead, 5000 + 100 + 10 + 300 + 300, "缓存读取每次请求只算一次，只算今天零点以后的");
            Equal(usage.Output, 40 + 600 + 600, "同一次请求的输出取写完以后的数");
            Equal(usage.Total, usage.Input + usage.CacheWrite + usage.CacheRead + usage.Output, "合计是四项之和");
        }

        static void SkipsOtherLines(string root)
        {
            string time = Stamp(noon);
            Write(root, "s.jsonl",
                "{\"type\":\"user\",\"timestamp\":\"" + time + "\",\"toolUseResult\":{\"usage\":{\"input_tokens\":999}},\"message\":{\"id\":\"u\",\"usage\":{\"input_tokens\":999}}}\n" +
                "{\"type\":\"assistant\",\"timestamp\":\"" + time + "\",\"message\":{\"id\":\"broken\",\"usage\":{\"input_tokens\":\n" +
                "{\"type\":\"assistant\",\"timestamp\":\"" + time + "\",\"message\":{\"usage\":{\"input_tokens\":999}}}\n" +
                "{\"type\":\"assistant\",\"timestamp\":\"不是时间\",\"message\":{\"id\":\"t\",\"usage\":{\"input_tokens\":999}}}\n" +
                "{\"type\":\"assistant\",\"timestamp\":\"" + time + "\",\"message\":{\"id\":\"n\",\"usage\":null}}\n" +
                "\n" + Reply("good", noon, 5, 0, 0, 0));
            Write(root, "empty.jsonl", "");
            Write(root, "notes.txt", Reply("text", noon, 999, 0, 0, 0));
            Equal(new Claude(root).Count(noon).Total, 5, "别的行、写坏的行、别的文件都不算，后面的照常算");
        }

        /// <summary>子代理的记录在会话目录下面，路径常常超过 260 个字符。</summary>
        static void ReadsSubagents(string root)
        {
            string deep = Path.Combine("D--" + new string('p', 120), new string('s', 36), "subagents", "workflows", new string('w', 60), "agent-" + new string('a', 40) + ".jsonl");
            Check(Path.Combine(root, deep).Length > 260, "测试用的路径应该超过 260 个字符");
            Write(root, deep, Reply("deep", noon, 0, 0, 30, 0));
            Write(root, "D--p\\s.jsonl", Reply("top", noon, 0, 0, 4, 0));
            Equal(new Claude(root).Count(noon).Total, 34, "子代理的用量也算，路径再长也读得到");
        }

        static void ReadsOnlyWhatWasAdded(string root)
        {
            string path = Write(root, "s.jsonl", Reply("a", noon, 1, 0, 0, 0) + Reply("b", noon, 2, 0, 0, 0));
            Claude claude = new Claude(root);
            Equal(claude.Count(noon).Total, 3, "第一遍");
            Equal(claude.Again(noon).Total, 3, "没有新记录时不变");

            // 把前面已经数过的一行换成同样长的另一次请求：再数时不应该看见它。
            string text = File.ReadAllText(path);
            File.WriteAllText(path, text.Replace("\"id\":\"a\"", "\"id\":\"z\""));
            string half = Reply("c", noon, 10, 0, 0, 0);
            File.AppendAllText(path, half.Substring(0, 150));
            Equal(claude.Again(noon).Total, 3, "最后一行没写完时先不算，前面数过的不再读");
            File.AppendAllText(path, half.Substring(150));
            Equal(claude.Again(noon).Total, 13, "写完以后算上");
            File.AppendAllText(path, Reply("a", noon, 1, 0, 0, 0) + Reply("d", noon, 100, 0, 0, 0));
            Equal(claude.Again(noon).Total, 113, "追加的旧请求不重复算");

            File.WriteAllText(path, Reply("d", noon, 100, 0, 0, 0) + Reply("e", noon, 1000, 0, 0, 0));
            Equal(claude.Again(noon).Total, 1113, "文件重写变短以后从头读，算过的不重复算");
            File.Delete(path);
            Equal(claude.Again(noon).Total, 1113, "文件删掉以后用掉的还在");
        }

        /// <summary>几天前开的会话今天接着用，今天的只是末尾一截。</summary>
        static void ReadsLongFiles(string root)
        {
            string filler = new string('字', 300);
            foreach (int now in new[] { 10, 1500, 4000 })
            {
                StringBuilder text = new StringBuilder();
                for (int i = 0; i < 4000; i++) text.Append(Reply("old-" + i, today.AddMinutes(-4001 + i), 0, 0, 1000000, 0, filler));
                for (int i = 0; i < now; i++) text.Append(Reply("new-" + i, today.AddSeconds(i), 0, 0, 1, 0, filler));
                string dir = Path.Combine(root, now.ToString());
                Write(dir, "s.jsonl", text.ToString());
                Equal(new Claude(dir).Count(noon).Total, now, "前面有几 MB 旧记录时，今天的 " + now + " 次请求一次不漏");
            }
        }

        /// <summary>贴了图片的一行有几 MB、几十 MB，比读文件的缓冲（1 MB）还长：跳过它，也不为它多占内存。</summary>
        static void SkipsLongLines(string root)
        {
            const int Block = 1 << 20;
            string image = "{\"type\":\"user\",\"image\":\"" + new string('A', 16 * Block) + "\"}\n";
            string path = Write(root, "s.jsonl", Reply("a", noon, 1, 0, 0, 0) + image + Reply("b", noon, 20, 0, 0, 0) + image.Substring(0, 5 * Block));
            Claude claude = new Claude(root);
            AppDomain.MonitoringIsEnabled = true;
            long before = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
            Equal(claude.Count(noon).Total, 21, "几十 MB 的一行跳过去，它前后的照常算");
            long used = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - before;
            Check(used < Block, "读长行时不撑大缓冲，实际又分配了 " + used + " 字节");
            File.AppendAllText(path, image.Substring(5 * Block) + Reply("c", noon, 300, 0, 0, 0));
            Equal(claude.Again(noon).Total, 321, "长行分两次写完，后面的照常算");

            // 换行正好落在缓冲的边上：连换行一起不超过 1 MB 的一行读得到，多一个字节就跳过。
            int rest = Reply("b", noon, 20, 0, 0, 0, "").Length;
            foreach (int over in new[] { -1, 0, 1, 2, Block, Block + 1 })
            {
                string dir = Path.Combine(root, "edge" + over);
                Write(dir, "s.jsonl", Reply("a", noon, 1, 0, 0, 0) + Reply("b", noon, 20, 0, 0, 0, new string('A', Block + over - rest)) + Reply("c", noon, 300, 0, 0, 0));
                Equal(new Claude(dir).Count(noon).Total, over > 0 ? 301 : 321, "一行比缓冲长 " + over + " 个字节");
            }
        }

        static void StartsOverAtMidnight(string root)
        {
            string path = Write(root, "s.jsonl", Reply("late", today.AddMinutes(-1), 0, 0, 3000, 0));
            Claude claude = new Claude(root);
            Usage before = claude.Count(today.AddSeconds(-30));
            Equal(before.Total, 3000, "零点前算在昨天");
            Usage after = claude.Again(today.AddSeconds(30));
            Equal(after.Total, 0, "过了零点从 0 开始");
            Equal(after.PerMinute, 750, "速度不受零点影响");
            File.AppendAllText(path, Reply("late", today.AddMinutes(-1), 0, 0, 3000, 0) + Reply("early", today.AddSeconds(40), 0, 0, 50, 0));
            Equal(claude.Again(today.AddMinutes(1)).Total, 50, "过了零点再抄来的昨天的请求不算");
        }

        static void WeighsRecentRequests(string root)
        {
            Write(root, "s.jsonl", Reply("a", noon.AddSeconds(-121), 0, 0, 900000, 0) + Reply("b", noon.AddSeconds(-60), 0, 0, 30000, 0) + Reply("c", noon, 0, 0, 60000, 0));
            Claude claude = new Claude(root);
            Equal(claude.Count(noon).PerMinute, 75000, "刚做完的请求算得最重，一分钟前的只算一半，两分钟前的不算");
            Equal(claude.Count(noon.AddSeconds(30)).PerMinute, 52500, "没有新请求时速度匀着往下落");
            Equal(claude.Count(noon.AddMinutes(2)).PerMinute, 0, "2 分钟没有请求，速度归零");
        }

        /// <summary>从 Start 到界面线程上的通知走一遍：系统通知、新目录、文件被占用时的重试、停下。</summary>
        static void FollowsFiles(string root)
        {
            UsageMeter.Every = UsageMeter.RetryAfter = TimeSpan.FromMilliseconds(30);
            // 每一轮都会再试，同一句写进日志时只写一次，见 Log。
            HashSet<string> notes = new HashSet<string>();
            Action<string> note = text => notes.Add(text);
            string missing = Path.Combine(root, "没有");
            using (UsageMeter none = new UsageMeter(UsageSource.Find(missing, missing), Dispatcher.CurrentDispatcher, note))
            {
                none.Start();
                Check(none.Current == null, "没有会话记录的目录时什么都不做");
            }

            DateTime now = DateTime.Now;
            string path = Write(root, "s.jsonl", Reply("a", now, 1, 0, 0, 0));
            string deep = "D--" + new string('p', 150) + "\\" + new string('s', 36) + "\\subagents\\agent-" + new string('a', 60) + ".jsonl";
            int threads = 0;
            UsageSource source = new ClaudeUsage(root);
            UsageMeter meter = new UsageMeter(new[] { source }, Dispatcher.CurrentDispatcher, note);
            meter.Changed += delegate { if (!Dispatcher.CurrentDispatcher.CheckAccess() || Dispatcher.FromThread(System.Threading.Thread.CurrentThread) == null) threads++; };
            meter.Start();
            Until(() => meter.Current != null && meter.Current[0].Total == 1, "启动后数出已有的");
            File.AppendAllText(path, Reply("b", now, 20, 0, 0, 0));
            Until(() => meter.Current[0].Total == 21, "追加的记录不用重启就算上");
            Write(root, deep, Reply("c", now, 300, 0, 0, 0));
            Until(() => meter.Current[0].Total == 321, "新建的子代理目录也看得到");
            Equal(threads, 0, "通知在界面线程上");
            Equal(notes.Count, 0, "正常时不写日志");

            using (FileStream locked = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None))
            {
                byte[] line = Encoding.UTF8.GetBytes(Reply("d", now, 4000, 0, 0, 0));
                locked.Write(line, 0, line.Length);
                locked.Flush();
                source.Rescan();
                Until(() => notes.Count > 0, "文件被别的程序占着时记进日志");
                Write(root, "other.jsonl", Reply("x", now, 60000, 0, 0, 0));
                Until(() => meter.Current[0].Total == 60321, "别的文件照样数");
            }
            Until(() => meter.Current[0].Total == 64321, "放开以后接着数");
            Equal(notes.Count, 1, "记的是哪个文件、为什么");

            meter.Dispose();
            Pump(100);
            File.AppendAllText(path, Reply("e", now, 50000, 0, 0, 0));
            Pump(200);
            Equal(meter.Current[0].Total, 64321, "关掉以后不再数");

            // 没有请求的时候不再定时去数，等文件有变动。
            string quiet = Path.Combine(root, "quiet");
            DateTime earlier = DateTime.Now.AddMinutes(-5) > today ? DateTime.Now.AddMinutes(-5) : today;
            string resumed = Write(quiet, "s.jsonl", Reply("a", earlier, 1, 0, 0, 0));
            using (UsageMeter waiting = new UsageMeter(new[] { new ClaudeUsage(quiet) }, Dispatcher.CurrentDispatcher, note))
            {
                waiting.Start();
                Until(() => waiting.Current != null, "没有请求时也数出今天已有的");
                Pump(150);
                File.AppendAllText(resumed, Reply("b", DateTime.Now, 20, 0, 0, 0));
                Until(() => waiting.Current[0].Total == 21, "又有请求时马上接着数");
                Check(waiting.Current[0].PerMinute > 0, "又有请求时速度也跟上");
            }
        }

        /// <summary>一个工具整个读不了时，别的照样数，它自己过一会儿再试。</summary>
        static void OneSourceFails(string root)
        {
            UsageMeter.RetryAfter = TimeSpan.FromMinutes(1);
            Write(root, "s.jsonl", Reply("a", noon, 5, 0, 0, 0));
            Broken broken = new Broken { Gives = 300 };
            List<string> notes = new List<string>();
            UsageMeter meter = new UsageMeter(new UsageSource[] { broken, new ClaudeUsage(root) }, Dispatcher.CurrentDispatcher, notes.Add);
            Func<DateTime, string> count = at => { Usage[] all = meter.Count(at); return all[(int)Tool.Codex].Total + " " + all[(int)Tool.Claude].Total; };
            Equal(count(noon), "300 5", "都读得了");
            broken.Error = new InvalidOperationException("库的结构变了");
            Equal(count(noon.AddSeconds(5)), "300 5", "读不了的留着上次的数，别的照样数");
            Equal(count(noon.AddSeconds(30)) + " " + broken.Reads, "300 5 2", "一分钟以内不再去试");
            broken.Error = null;
            broken.Gives = 4000;
            Equal(count(noon.AddSeconds(66)) + " " + broken.Reads + broken.Rescanned, "4300 5 3True", "过一分钟再试，把今天的都重新看一遍");
            broken.Error = new IOException("又读不了");
            Equal(count(noon.AddDays(1)), "0 0", "正好过零点时读不了，昨天的也不会算进今天");
            Check(notes.Count == 2 && notes[0].Contains("库的结构变了") && notes[0].Contains("Codex"), "记下是哪个工具、为什么");
        }

        /// <summary>给多少算多少、想让它出错就出错的来源。</summary>
        sealed class Broken : UsageSource
        {
            public Exception Error;
            public long Gives;
            public int Reads;
            public bool Rescanned;

            public Broken() : base(Tool.Codex) { }

            public override void Rescan() { Rescanned = true; }

            public override void Read(DateTime day, Action<UsageRecord> take, Action<string> note)
            {
                Reads++;
                if (Error != null) throw Error;
                take(new UsageRecord { Id = "r" + Gives, At = day.AddHours(1), Used = new Usage { Input = Gives } });
            }

            public override void ReadDays(DateTime from, DateTime to, Action<UsageRecord> take, Action<string> note) { }
        }

        /// <summary>Codex 的用量有新旧两种写法；会话分叉时，旧的行都抄进新文件的开头。</summary>
        static void CodexRequests(string home)
        {
            string fresh = CodexRequest("r1", noon, 1000, 600, 50, 30) + CodexCount(noon, 1030, 1000, 600, 30)
                + CodexRequest("r2", noon.AddMinutes(1), 2000, 1500, 0, 70) + CodexCount(noon.AddMinutes(1), 3100, 2000, 1500, 70);
            Rollout(home, "sessions", noon, "new", fresh);
            Rollout(home, "sessions", noon.AddMinutes(5), "new-fork", fresh + CodexRequest("r3", noon.AddMinutes(6), 10, 0, 0, 1));
            string old = CodexCount(noon, 500, 480, 0, 20) + CodexCount(noon.AddSeconds(1), 500, 480, 0, 20) + CodexCount(noon.AddMinutes(1), 900, 390, 100, 10);
            Rollout(home, "archived_sessions", noon.AddMinutes(-10), "old", old);
            // 分叉时抄来的行，时间都写成新文件建好的那一刻。
            Rollout(home, "sessions", noon.AddMinutes(20), "old-fork",
                CodexCount(noon.AddMinutes(20), 500, 480, 0, 20) + CodexCount(noon.AddMinutes(20).AddSeconds(1), 900, 390, 100, 10) + CodexCount(noon.AddMinutes(21), 907, 5, 0, 2));

            Usage usage = Codex(home).Count(noon.AddHours(1))[(int)Tool.Codex];
            Equal(usage.CacheRead, 600 + 1500 + 100, "缓存读取每次请求只算一次");
            Equal(usage.CacheWrite, 50, "缓存写入单独算");
            Equal(usage.Input, 350 + 500 + 10 + 480 + 290 + 5, "输入里去掉缓存的，两种写法都有时只按新的算");
            Equal(usage.Output, 30 + 70 + 1 + 20 + 10 + 2, "输出每次请求只算一次，分叉时抄来的不算");
        }

        /// <summary>剩余额度记在 Codex 的每次请求里，取最新的一次；今天没用过就从最近的文件里找。</summary>
        static void CodexQuota(string home)
        {
            DateTime before = today.AddDays(-3).AddHours(12);
            string path = Rollout(home, "sessions", before, "a", CodexCount(before, 1, 1, 0, 0, Limits(20, 300)) + CodexCount(before.AddMinutes(2), 2, 1, 0, 0, Limits(38, 300)));
            File.SetLastWriteTime(path, before.AddHours(1));
            Rollout(home, "sessions", before.AddMinutes(1), "b", CodexCount(before.AddMinutes(1), 1, 1, 0, 0, Limits(25, 300)));
            CodexUsage codex = new CodexUsage(home);
            UsageMeter meter = new UsageMeter(new[] { codex }, Dispatcher.CurrentDispatcher, text => { throw new Exception(text); });
            Equal(meter.Count(noon)[(int)Tool.Codex].Total, 0, "三天前的不算今天的用量");
            Equal(codex.Quota.At, Clock.At(before.AddMinutes(2).ToUniversalTime()), "几个文件里取最新的一次");
            Equal(string.Join("，", codex.Quota.Lines.Select(line => line.Name + " " + line.Percent(0) + " " + line.ResetsAt)), "5 小时 62 5000，本周 71 9000", "写成还剩多少，恢复时间是毫秒");

            File.AppendAllText(path, CodexCount(noon, 3, 1, 0, 0, Limits(44, 300)));
            codex.Rescan();
            meter.Count(noon.AddMinutes(1));
            Equal(codex.Quota.Lines[0].Percent(0), 56, "又有请求以后换成新的");

            string unused = Path.Combine(home, "unused");
            Rollout(unused, "sessions", before, "a", CodexCount(before, 1, 1, 0, 0));
            codex = new CodexUsage(unused);
            codex.Read(today, record => { }, text => { throw new Exception(text); });
            Equal(codex.Quota.Lines.Count, 0, "记录里没有额度时是空的");
        }

        /// <summary>过完的一天数一次就存下来，以后工具清理掉旧记录也不会变少。</summary>
        static void CountsPastDays(string root)
        {
            DateTime first = new DateTime(2026, 3, 2);
            string logs = Path.Combine(root, "projects"), saved = UsageDays.In(root);
            string early = Write(logs, "early.jsonl", Reply("ancient", first.AddDays(-400), 0, 0, 9000000, 0) + Reply("a", first.AddHours(9), 0, 0, 100, 0) + Reply("a", first.AddHours(9), 0, 0, 100, 0)
                + Reply("b", first.AddDays(1).AddSeconds(-1), 0, 0, 20, 0) + Reply("c", first.AddDays(1), 0, 0, 3000, 0));
            Write(logs, @"p\subagents\fork.jsonl", Reply("b", first.AddDays(1).AddSeconds(-1), 0, 0, 20, 0) + Reply("d", first.AddDays(1).AddHours(5), 0, 0, 400, 0) + Reply("today", first.AddDays(2), 0, 0, 50000, 0));
            List<string> notes = new List<string>();
            Action<int> fill = day => DayCounter.Fill(saved, new ClaudeUsage(logs), first.AddDays(day), notes.Add);
            Func<int, long> on = day => (UsageDays.Load(saved).On(first.AddDays(day)) ?? new long[Tools.All.Length])[(int)Tool.Claude];

            fill(2);
            Equal(on(0), 120, "第一天，抄来的只算一次");
            Equal(on(1), 3400, "零点整的算在新的一天");
            Equal(on(2), 0, "今天还没过完，不存");
            Equal(on(-400), 0, "一年多以前的不数");
            Equal(UsageDays.Load(saved).Missing(Tool.Claude, first), first.AddDays(2), "数完到昨天");
            Equal(UsageDays.Load(saved).Missing(Tool.Codex, first), first, "别的工具还没数");

            File.Delete(early);
            fill(2);
            fill(3);
            Equal(on(0) + on(1), 3520, "旧记录清理掉以后，数过的不变少");
            Equal(on(2), 50000, "又过了一天，只补新的一天");

            // 数到一半就关掉了：数完的那几天之后还有数，下次从那里重新数，不会加两遍。
            UsageDays half = UsageDays.Load(saved);
            half.Add(first.AddDays(3), Tool.Claude, 777);
            half.Save(saved);
            Write(logs, "late.jsonl", Reply("e", first.AddDays(3).AddHours(1), 0, 0, 6, 0));
            string denied = Write(logs, "denied.jsonl", Reply("g", first.AddDays(3), 0, 0, 1000, 0));
            FileSystemAccessRule deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.ReadData, AccessControlType.Deny);
            FileSecurity access = File.GetAccessControl(denied);
            access.AddAccessRule(deny);
            File.SetAccessControl(denied, access);
            using (new FileStream(Write(logs, "busy.jsonl", Reply("f", first.AddDays(3), 0, 0, 1000, 0)), FileMode.Open, FileAccess.Read, FileShare.None)) fill(4);
            Equal(on(3), 6, "没数完的那几天重新数");
            Check(notes.Count == 2 && notes.Any(n => n.Contains("busy.jsonl")) && notes.Any(n => n.Contains("denied.jsonl")), "正被占着的、没有权限读的跳过去，记进日志");
            Equal(new Claude(logs).Count(first.AddDays(3).AddHours(12), notes.Add).Total, 6 + 1000, "数今天的时候也一样");
            access.RemoveAccessRule(deny);
            File.SetAccessControl(denied, access);
            Equal(UsageDays.Load(saved).Missing(Tool.Claude, first), first.AddDays(4), "照样算数完了");

            // 存的文件被别的程序占着一会儿：中途存不成不要紧，最后存成了就行。
            DayCounter.SaveMs = 0;
            FileStream held = new FileStream(saved, FileMode.Open, FileAccess.Read, FileShare.Read);
            System.Threading.Tasks.Task.Delay(700).ContinueWith(done => held.Dispose());
            Write(logs, "more.jsonl", Reply("h", first.AddDays(4), 0, 0, 1, 0) + Reply("i", first.AddDays(4), 0, 0, 2, 0) + Reply("j", first.AddDays(4), 0, 0, 4, 0));
            fill(5);
            DayCounter.SaveMs = 2000;
            Equal(on(4), 7, "中途存盘失败不作废");

            File.WriteAllText(saved, "{写坏了");
            fill(4);
            Equal(on(1) + on(2), 400 + 50000, "存的文件坏了就从现有的记录重新数");
            foreach (string bad in new[] { "", "[]", "\0\0\0", "{}", "{\"version\":2,\"claude\":[]}" })
            {
                File.WriteAllText(saved, bad);
                Equal(UsageDays.Load(saved).Missing(Tool.Claude, first), first, "读不懂的内容当作没有");
            }
            fill(4);

            // 旧的 Codex 会话压缩成了 .zst：两次请求，2026-01-10，一共 456。
            string home = Path.Combine(root, "home"), packed = Path.Combine(home, @".codex\sessions\2026\01\10");
            Directory.CreateDirectory(packed);
            File.WriteAllBytes(Path.Combine(packed, "rollout-2026-01-10T00-00-00-z.jsonl.zst"), Convert.FromBase64String(Packed));
            Rollout(home, "archived_sessions", new DateTime(2026, 1, 9, 12, 0, 0), "n", CodexRequest("z0", new DateTime(2026, 1, 9, 13, 0, 0), 7, 0, 0, 0));
            DayCounter.Fill(saved, new CodexUsage(home), first.AddDays(4), notes.Add);
            UsageDays all = UsageDays.Load(saved);
            long codex = Enumerable.Range(0, 60).Select(day => all.On(new DateTime(2026, 1, 1).AddDays(day))).Where(each => each != null).Sum(each => each[(int)Tool.Codex]);
            Equal(codex, ZstdStream.Supported ? 463 : 7, "归档的和压缩的 Codex 会话也数");
            Equal(on(2), 50000, "数一个工具不影响别的工具");
        }

        /// <summary>窗口这边：文件变了才重读；昨天的还没数就开一个进程去数，没数完也不会不停地开。</summary>
        static void PicksUpNewDays(string root)
        {
            Directory.CreateDirectory(root);
            int started = 0;
            string command = "/c exit";
            Process last = null;
            Func<Process> count = () =>
            {
                started++;
                return last = Process.Start(new ProcessStartInfo("cmd.exe", command) { UseShellExecute = false, CreateNoWindow = true });
            };
            using (UsageHistory history = new UsageHistory(root, new[] { Tool.Claude, Tool.Codex }, count))
            {
                Check(!history.Look() && history.Days.On(today.AddDays(-1)) == null, "还没有文件时是空的");
                history.Fill(noon);
                Equal(started, 1, "从来没数过，去数");
                Pump(300);
                history.Fill(noon.AddMinutes(30));
                Equal(started, 1, "没数完就退出了，一小时内不再开");
                history.Fill(noon.AddMinutes(61));
                Equal(started, 2, "过一小时再试");

                UsageDays days = new UsageDays();
                days.Add(today.AddDays(-1), Tool.Codex, 42);
                days.Finish(today.AddDays(-1), Tool.Claude);
                days.Save(UsageDays.In(root));
                Check(history.Look() && history.Days.On(today.AddDays(-1))[(int)Tool.Codex] == 42, "文件变了就换上新的");
                Check(!history.Look(), "没变就不重读");
                Pump(300);
                history.Fill(noon.AddHours(3));
                Equal(started, 2, "又没数完，要隔两小时");
                history.Fill(noon.AddHours(3).AddMinutes(2));
                Equal(started, 3, "还有一个工具没数完，接着数");
                days.Finish(today.AddDays(-1), Tool.Codex);
                days.Save(UsageDays.In(root));
                history.Look();
                Pump(300);
                history.Fill(noon.AddHours(6));
                Equal(started, 3, "都数完了就不再开");
                days.Finish(today.AddDays(30), Tool.Claude);
                days.Finish(today.AddDays(30), Tool.Codex);
                days.Save(UsageDays.In(root));
                history.Look();
                history.Fill(noon.AddDays(1));
                Equal(started, 3, "系统时间错过一阵，数到了以后的日子，也不会不停地开");
                days.Finish(today.AddDays(-1), Tool.Claude);
                days.Save(UsageDays.In(root));
                history.Look();
                command = "/c ping -n 60 127.0.0.1 > nul";
                history.Fill(noon.AddDays(1));
                Equal(started, 4, "过了零点又多了一天");
                history.Fill(noon.AddDays(3));
                Equal(started, 4, "还在数就不再开一个");
            }
            Check(last.WaitForExit(5000), "窗口关了，数的进程也跟着结束");
        }

        static UsageMeter Codex(string home)
        {
            return new UsageMeter(new[] { new CodexUsage(home) }, Dispatcher.CurrentDispatcher, text => { throw new Exception(text); });
        }

        /// <summary>一个 Codex 会话的记录，文件名里写着建好的时间。</summary>
        static string Rollout(string home, string folder, DateTime created, string id, string text)
        {
            string path = Write(Path.Combine(home, ".codex", folder), "rollout-" + created.ToString("yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture) + "-" + id + ".jsonl", text);
            File.SetLastWriteTime(path, created.AddMinutes(30));
            return path;
        }

        /// <summary>新写法：一次请求一行，带请求的 id。输入里含缓存读取和写入的。</summary>
        static string CodexRequest(string id, DateTime at, long input, long cacheRead, long cacheWrite, long output)
        {
            return "{\"timestamp\":\"" + Stamp(at) + "\",\"type\":\"token_usage_record\",\"payload\":{\"response_id\":\"" + id + "\",\"usage\":{\"input_tokens\":" + input +
                ",\"cached_input_tokens\":" + cacheRead + ",\"cache_write_input_tokens\":" + cacheWrite + ",\"output_tokens\":" + output + "}}}\n";
        }

        /// <summary>旧写法：这次请求的用量，加上会话到现在的累计；剩余额度也在这一行里。</summary>
        static string CodexCount(DateTime at, long total, long input, long cacheRead, long output, string limits = "null")
        {
            return "{\"timestamp\":\"" + Stamp(at) + "\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"info\":{\"total_token_usage\":{\"total_tokens\":" + total +
                "},\"last_token_usage\":{\"input_tokens\":" + input + ",\"cached_input_tokens\":" + cacheRead + ",\"output_tokens\":" + output + "}},\"rate_limits\":" + limits + "}}\n";
        }

        static string Limits(int used, int minutes)
        {
            return "{\"primary\":{\"used_percent\":" + used + ".0,\"window_minutes\":" + minutes + ",\"resets_at\":5},\"secondary\":{\"used_percent\":29.0,\"window_minutes\":10080,\"resets_at\":9}}";
        }

        /// <summary>数一个目录里 Claude 会话记录的用量。</summary>
        sealed class Claude
        {
            readonly UsageSource source;
            readonly UsageMeter meter;
            Action<string> failed = text => { throw new Exception(text); };

            public Claude(string root)
            {
                source = new ClaudeUsage(root);
                meter = new UsageMeter(new[] { source }, Dispatcher.CurrentDispatcher, text => failed(text));
            }

            public Usage Count(DateTime now, Action<string> note = null)
            {
                if (note != null) failed = note;
                return meter.Count(now)[(int)Tool.Claude];
            }

            /// <summary>再数一轮。平时靠系统通知知道哪些文件变了，这里直接让它把今天改过的都看一遍。</summary>
            public Usage Again(DateTime now)
            {
                source.Rescan();
                return Count(now);
            }
        }

        static string Write(string root, string name, string text)
        {
            string path = Path.Combine(root, name);
            string open = path.Length < 240 ? path : @"\\?\" + path;
            Directory.CreateDirectory(Path.GetDirectoryName(open));
            File.WriteAllText(open, text);
            return path;
        }

        static string Stamp(DateTime at)
        {
            return at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }

        /// <summary>会话记录里一次请求的一行。</summary>
        static string Reply(string id, DateTime at, long input, long cacheWrite, long cacheRead, long output, string text = "好的")
        {
            return "{\"parentUuid\":null,\"type\":\"assistant\",\"timestamp\":\"" + Stamp(at) + "\",\"message\":{\"id\":\"" + id + "\",\"role\":\"assistant\"," +
                "\"content\":[{\"type\":\"text\",\"text\":\"" + text + "\"}],\"usage\":{\"input_tokens\":" + input + ",\"cache_creation_input_tokens\":" + cacheWrite +
                ",\"cache_read_input_tokens\":" + cacheRead + ",\"cache_creation\":{\"ephemeral_1h_input_tokens\":" + cacheWrite + "},\"output_tokens\":" + output + "}}}\n";
        }

        static void Until(Func<bool> done, string label)
        {
            Stopwatch wait = Stopwatch.StartNew();
            while (!done() && wait.ElapsedMilliseconds < 10000) Pump(10);
            Check(done(), label);
        }

        static void Pump(int ms)
        {
            DispatcherFrame frame = new DispatcherFrame();
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        static void Equal<T>(T actual, T expected, string label)
        {
            Check(EqualityComparer<T>.Default.Equals(actual, expected), label + "：应为 " + expected + "，实际 " + actual);
        }

        static void Check(bool valid, string label)
        {
            if (!valid) throw new Exception(label);
            assertions++;
        }
    }
}
