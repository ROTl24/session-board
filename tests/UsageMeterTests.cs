using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>直接运行实际 UsageMeter；会话记录都是现写的，只使用调用方的测试目录。</summary>
    static class UsageMeterTests
    {
        static int assertions;
        static readonly DateTime today = DateTime.Today;
        static readonly DateTime noon = today.AddHours(12);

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
                StartsOverAtMidnight(Path.Combine(root, "midnight"));
                WeighsRecentRequests(Path.Combine(root, "rate"));
                FollowsFiles(Path.Combine(root, "live"));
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
            Equal(TokenText.Rate(1180000), "118 万/分", "速度的写法");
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
            Usage usage = Meter(root).Count(noon);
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
            Equal(Meter(root).Count(noon).Total, 5, "别的行、写坏的行、别的文件都不算，后面的照常算");
        }

        /// <summary>子代理的记录在会话目录下面，路径常常超过 260 个字符。</summary>
        static void ReadsSubagents(string root)
        {
            string deep = Path.Combine("D--" + new string('p', 120), new string('s', 36), "subagents", "workflows", new string('w', 60), "agent-" + new string('a', 40) + ".jsonl");
            Check(Path.Combine(root, deep).Length > 260, "测试用的路径应该超过 260 个字符");
            Write(root, deep, Reply("deep", noon, 0, 0, 30, 0));
            Write(root, "D--p\\s.jsonl", Reply("top", noon, 0, 0, 4, 0));
            Equal(Meter(root).Count(noon).Total, 34, "子代理的用量也算，路径再长也读得到");
        }

        static void ReadsOnlyWhatWasAdded(string root)
        {
            string path = Write(root, "s.jsonl", Reply("a", noon, 1, 0, 0, 0) + Reply("b", noon, 2, 0, 0, 0));
            UsageMeter meter = Meter(root);
            Equal(meter.Count(noon).Total, 3, "第一遍");
            Equal(Again(meter, noon).Total, 3, "没有新记录时不变");

            // 把前面已经数过的一行换成同样长的另一次请求：再数时不应该看见它。
            string text = File.ReadAllText(path);
            File.WriteAllText(path, text.Replace("\"id\":\"a\"", "\"id\":\"z\""));
            string half = Reply("c", noon, 10, 0, 0, 0);
            File.AppendAllText(path, half.Substring(0, 150));
            Equal(Again(meter, noon).Total, 3, "最后一行没写完时先不算，前面数过的不再读");
            File.AppendAllText(path, half.Substring(150));
            Equal(Again(meter, noon).Total, 13, "写完以后算上");
            File.AppendAllText(path, Reply("a", noon, 1, 0, 0, 0) + Reply("d", noon, 100, 0, 0, 0));
            Equal(Again(meter, noon).Total, 113, "追加的旧请求不重复算");

            File.WriteAllText(path, Reply("d", noon, 100, 0, 0, 0) + Reply("e", noon, 1000, 0, 0, 0));
            Equal(Again(meter, noon).Total, 1113, "文件重写变短以后从头读，算过的不重复算");
            File.Delete(path);
            Equal(Again(meter, noon).Total, 1113, "文件删掉以后用掉的还在");
        }

        /// <summary>几天前开的会话今天接着用，今天的只是末尾一截；一行可能有几 MB。</summary>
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
                Equal(Meter(dir).Count(noon).Total, now, "前面有几 MB 旧记录时，今天的 " + now + " 次请求一次不漏");
            }

            string image = new string('A', 3 << 20);
            string huge = Path.Combine(root, "huge");
            Write(huge, "s.jsonl", Reply("a", noon, 1, 0, 0, 0) + "{\"type\":\"user\",\"image\":\"" + image + "\"}\n" + Reply("b", noon, 20, 0, 0, 0, image) + Reply("c", noon, 300, 0, 0, 0));
            Equal(Meter(huge).Count(noon).Total, 321, "一行有几 MB 时，它和前后的都照常算");
        }

        static void StartsOverAtMidnight(string root)
        {
            string path = Write(root, "s.jsonl", Reply("late", today.AddMinutes(-1), 0, 0, 3000, 0));
            UsageMeter meter = Meter(root);
            Usage before = meter.Count(today.AddSeconds(-30));
            Equal(before.Total, 3000, "零点前算在昨天");
            Usage after = Again(meter, today.AddSeconds(30));
            Equal(after.Total, 0, "过了零点从 0 开始");
            Equal(after.PerMinute, 750, "速度不受零点影响");
            File.AppendAllText(path, Reply("late", today.AddMinutes(-1), 0, 0, 3000, 0) + Reply("early", today.AddSeconds(40), 0, 0, 50, 0));
            Equal(Again(meter, today.AddMinutes(1)).Total, 50, "过了零点再抄来的昨天的请求不算");
        }

        static void WeighsRecentRequests(string root)
        {
            Write(root, "s.jsonl", Reply("a", noon.AddSeconds(-121), 0, 0, 900000, 0) + Reply("b", noon.AddSeconds(-60), 0, 0, 30000, 0) + Reply("c", noon, 0, 0, 60000, 0));
            UsageMeter meter = Meter(root);
            Equal(meter.Count(noon).PerMinute, 75000, "刚做完的请求算得最重，一分钟前的只算一半，两分钟前的不算");
            Equal(meter.Count(noon.AddSeconds(30)).PerMinute, 52500, "没有新请求时速度匀着往下落");
            Equal(meter.Count(noon.AddMinutes(2)).PerMinute, 0, "2 分钟没有请求，速度归零");
        }

        /// <summary>从 Start 到界面线程上的通知走一遍：系统通知、新目录、文件被占用时的重试、停下。</summary>
        static void FollowsFiles(string root)
        {
            UsageMeter.Every = UsageMeter.RetryAfter = TimeSpan.FromMilliseconds(30);
            List<string> notes = new List<string>();
            using (UsageMeter none = new UsageMeter(Path.Combine(root, "没有"), Dispatcher.CurrentDispatcher, notes.Add))
            {
                none.Start();
                Check(!none.Current.HasValue, "没有会话记录的目录时什么都不做");
            }

            DateTime now = DateTime.Now;
            string path = Write(root, "s.jsonl", Reply("a", now, 1, 0, 0, 0));
            string deep = "D--" + new string('p', 150) + "\\" + new string('s', 36) + "\\subagents\\agent-" + new string('a', 60) + ".jsonl";
            int threads = 0;
            UsageMeter meter = new UsageMeter(root, Dispatcher.CurrentDispatcher, notes.Add);
            meter.Changed += delegate { if (!Dispatcher.CurrentDispatcher.CheckAccess() || Dispatcher.FromThread(System.Threading.Thread.CurrentThread) == null) threads++; };
            meter.Start();
            Until(() => meter.Current.HasValue && meter.Current.Value.Total == 1, "启动后数出已有的");
            File.AppendAllText(path, Reply("b", now, 20, 0, 0, 0));
            Until(() => meter.Current.Value.Total == 21, "追加的记录不用重启就算上");
            Write(root, deep, Reply("c", now, 300, 0, 0, 0));
            Until(() => meter.Current.Value.Total == 321, "新建的子代理目录也看得到");
            Equal(threads, 0, "通知在界面线程上");
            Equal(notes.Count, 0, "正常时不写日志");

            using (FileStream locked = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None))
            {
                byte[] line = Encoding.UTF8.GetBytes(Reply("d", now, 4000, 0, 0, 0));
                locked.Write(line, 0, line.Length);
                locked.Flush();
                LookAgain(meter);
                Until(() => notes.Count > 0, "文件被别的程序占着时记进日志");
                Pump(150);
            }
            Until(() => meter.Current.Value.Total == 4321, "放开以后接着数");
            Equal(notes.Count, 1, "同一个错误只记一次");

            meter.Dispose();
            Pump(100);
            File.AppendAllText(path, Reply("e", now, 50000, 0, 0, 0));
            Pump(200);
            Equal(meter.Current.Value.Total, 4321, "关掉以后不再数");

            // 没有请求的时候不再定时去数，等文件有变动。
            string quiet = Path.Combine(root, "quiet");
            DateTime earlier = DateTime.Now.AddMinutes(-5) > today ? DateTime.Now.AddMinutes(-5) : today;
            string resumed = Write(quiet, "s.jsonl", Reply("a", earlier, 1, 0, 0, 0));
            using (UsageMeter waiting = Meter(quiet))
            {
                waiting.Start();
                Until(() => waiting.Current.HasValue, "没有请求时也数出今天已有的");
                Pump(150);
                File.AppendAllText(resumed, Reply("b", DateTime.Now, 20, 0, 0, 0));
                Until(() => waiting.Current.Value.Total == 21, "又有请求时马上接着数");
                Check(waiting.Current.Value.PerMinute > 0, "又有请求时速度也跟上");
            }
        }

        static UsageMeter Meter(string root)
        {
            return new UsageMeter(root, Dispatcher.CurrentDispatcher, text => { throw new Exception(text); });
        }

        /// <summary>再数一轮。</summary>
        static Usage Again(UsageMeter meter, DateTime now)
        {
            LookAgain(meter);
            return meter.Count(now);
        }

        /// <summary>平时靠系统通知知道哪些文件变了，这里直接让它下一轮把今天改过的都看一遍。</summary>
        static void LookAgain(UsageMeter meter)
        {
            typeof(UsageMeter).GetField("rescan", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(meter, true);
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
