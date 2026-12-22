using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>今天（本地时间零点起）用掉的 token，和现在用得多快。</summary>
    struct Usage
    {
        public long Input, CacheWrite, CacheRead, Output;
        /// <summary>现在每分钟用掉多少，按最近 UsageMeter.RateMinutes 分钟算。</summary>
        public long PerMinute;

        public long Total
        {
            get { return Input + CacheWrite + CacheRead + Output; }
        }
    }

    static class TokenText
    {
        /// <summary>“3260”“8.5 万”“137 万”“4.04 亿”。多出来的位数舍去，不进位。</summary>
        public static string Short(long n)
        {
            string digits, scale;
            Split(n, out digits, out scale);
            return scale.Length > 0 ? digits + " " + scale : digits;
        }

        /// <summary>数字和后面的“万”“亿”分开给，两样要写成不同大小时用；不到一万时没有后面的字。</summary>
        public static void Split(long n, out string digits, out string scale)
        {
            scale = n < 10000 ? "" : n < 100000000 ? "万" : "亿";
            if (n < 10000) digits = n.ToString(CultureInfo.InvariantCulture);
            else if (n < 100000) digits = (n / 1000 / 10m).ToString("0.0", CultureInfo.InvariantCulture);
            else if (n < 100000000) digits = (n / 10000).ToString(CultureInfo.InvariantCulture);
            else if (n < 1000000000) digits = (n / 1000000 / 100m).ToString("0.00", CultureInfo.InvariantCulture);
            else digits = (n / 10000000 / 10m).ToString("0.0", CultureInfo.InvariantCulture);
        }

        public static string Rate(long perMinute)
        {
            return Short(perMinute) + "/分";
        }
    }

    /// <summary>
    /// 从 Claude Code 的会话记录里数今天用掉的 token。记录在 ~/.claude/projects 下面，一个会话一个 .jsonl，子代理的在会话目录里。
    /// 每次请求的用量写在 assistant 行的 message.usage 里。一次请求有几块内容就写几行，每行的用量相同；
    /// 分叉、续接会话时旧的行会原样抄进新文件。所以按 message.id 去重，一次请求只算一次。
    /// 分叉出去的子代理抄走的可能是回复还没写完时的行，输出数偏小，所以同一次请求取最大的输出数，和先读到哪个文件无关。
    /// 记录只往后追加，时间只增不减：每个文件记着数到哪里，之后只读新增的部分。
    /// 读文件都在自己的后台线程里，数完在界面线程上换掉 Current。
    /// </summary>
    sealed class UsageMeter : IDisposable
    {
        /// <summary>
        /// 速度按最近这么多分钟算，越近的请求算得越重，到头时正好减到零：一次请求做完，转速表的指针马上往上跳，
        /// 之后慢慢落回来，不会无缘无故突然往下掉。取短了，一个会话干活时指针会反复落到零；取长了指针反应慢，全停下以后很久还不归零。
        /// </summary>
        public const int RateMinutes = 2;
        /// <summary>有请求的时候隔这么久数一次；出错以后隔 RetryAfter 再试。测试里调短。</summary>
        public static TimeSpan Every = TimeSpan.FromSeconds(1);
        public static TimeSpan RetryAfter = TimeSpan.FromMinutes(1);
        const int Block = 1 << 20;

        /// <summary>带用量的行里一定有这一段；先在字节里找到它，再解析那一行。</summary>
        static readonly byte[] Mark = Encoding.ASCII.GetBytes("\"usage\":{");
        /// <summary>找 Mark 时，窗口末尾是某个字节的话可以往后跳多远。</summary>
        static readonly int[] Skip = SkipTable();

        /// <summary>一次请求的用量。</summary>
        sealed class Record
        {
            public string Id;
            public DateTime At;
            public Usage Used;
        }

        readonly string root;
        readonly Dispatcher dispatcher;
        readonly Action<string> note;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        /// <summary>有文件变动。</summary>
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        FileSystemWatcher watcher;

        /// <summary>系统通知改过、还没读的文件。监视线程往里加，计数线程取走。</summary>
        readonly HashSet<string> changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>把今天改过的文件都看一遍：刚启动，或者可能漏了通知。</summary>
        volatile bool rescan = true;

        /// <summary>每个文件数到了哪里，总是一行的开头。</summary>
        readonly Dictionary<string, long> counted = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        /// <summary>今天数过的请求，和算进去的输出数。</summary>
        readonly Dictionary<string, long> seen = new Dictionary<string, long>(StringComparer.Ordinal);
        /// <summary>最近几分钟的请求：时间和用量。</summary>
        readonly List<KeyValuePair<DateTime, long>> recent = new List<KeyValuePair<DateTime, long>>();
        DateTime day;
        Usage today;
        byte[] buffer = new byte[Block];

        /// <summary>最新的用量；第一遍还没数完时是 null。</summary>
        public Usage? Current { get; private set; }
        public event EventHandler Changed;

        /// <param name="projects">会话记录的目录，绝对路径。</param>
        public UsageMeter(string projects, Dispatcher dispatcher, Action<string> note)
        {
            root = projects;
            this.dispatcher = dispatcher;
            this.note = note;
        }

        public void Start()
        {
            if (!Directory.Exists(root)) return;
            // 先开始监视再看第一遍，中间写的记录不会漏。
            watcher = new FileSystemWatcher(root, "*.jsonl");
            watcher.IncludeSubdirectories = true;
            watcher.InternalBufferSize = 65536;
            watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
            FileSystemEventHandler handler = (sender, e) =>
            {
                lock (changed) changed.Add(LongPath(e.FullPath));
                wake.Set();
            };
            watcher.Changed += handler;
            watcher.Created += handler;
            // 一下子改的文件太多，通知放不下了。
            watcher.Error += delegate
            {
                rescan = true;
                wake.Set();
            };
            watcher.EnableRaisingEvents = true;

            Thread thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal;
            thread.Start();
        }

        public void Dispose()
        {
            stop.Set();
            if (watcher != null) watcher.Dispose();
        }

        void Run()
        {
            WaitHandle[] either = { stop, wake };
            Usage? last = null;
            string failure = null;
            while (true)
            {
                TimeSpan pause = Every;
                bool idle = false;
                try
                {
                    Usage now = Count(DateTime.Now);
                    idle = now.PerMinute == 0;
                    if (!last.HasValue || !now.Equals(last.Value))
                    {
                        last = now;
                        dispatcher.BeginInvoke(new Action(() => Publish(now)));
                    }
                }
                catch (Exception e)
                {
                    // 后台线程里没接住的异常会让整个窗口退出。记下原因，过一会儿把今天的文件重新看一遍，数过的不会重复算。
                    rescan = true;
                    pause = RetryAfter;
                    if (e.Message != failure) note("数 token 用量时出错：" + e);
                    failure = e.Message;
                }
                if (stop.WaitOne(pause)) return;
                // 没有请求的时候等有文件变动再数；每分钟也数一次，过了零点今天的用量要归零。
                if (idle && WaitHandle.WaitAny(either, TimeSpan.FromMinutes(1)) == 0) return;
            }
        }

        void Publish(Usage usage)
        {
            Current = usage;
            EventHandler handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        /// <summary>接着上次数到的地方往下数，返回到 now 为止的用量。</summary>
        public Usage Count(DateTime now)
        {
            if (now.Date != day)
            {
                day = now.Date;
                today = new Usage();
                seen.Clear();
            }
            List<string> files;
            lock (changed)
            {
                files = changed.ToList();
                changed.Clear();
            }
            if (rescan)
            {
                rescan = false;
                files = new DirectoryInfo(LongPath(root)).EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                    .Where(f => f.LastWriteTime >= day).Select(f => f.FullName).ToList();
            }
            foreach (string file in files) Read(file);
            // 有的一行有几十 MB（贴了图片），为它撑大的缓冲用完就还回去。
            if (buffer.Length > Block) buffer = new byte[Block];

            DateTime from = now.AddMinutes(-RateMinutes);
            recent.RemoveAll(r => r.Key <= from);
            // 刚做完的请求按平均的两倍算，匀速减到零，前后加起来正好是它用掉的那么多。
            today.PerMinute = (long)recent.Sum(r => r.Value * 2 * (r.Key - from).TotalMinutes / RateMinutes / RateMinutes);
            return today;
        }

        void Read(string path)
        {
            // 通知是几秒前的，文件可能已经删掉了。
            if (!File.Exists(path)) return;
            using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long from;
                // 比上次数到的地方还短，说明文件重写过。
                if (!counted.TryGetValue(path, out from) || from > file.Length) from = FirstToday(file);
                counted[path] = Scan(file, from, record =>
                {
                    if (record.At >= day) Add(record);
                    return true;
                });
            }
        }

        void Add(Record record)
        {
            Usage used = record.Used;
            long output;
            if (seen.TryGetValue(record.Id, out output))
            {
                if (used.Output <= output) return;
                used = new Usage { Output = used.Output - output };
            }
            seen[record.Id] = record.Used.Output;
            today.Input += used.Input;
            today.CacheWrite += used.CacheWrite;
            today.CacheRead += used.CacheRead;
            today.Output += used.Output;
            recent.Add(new KeyValuePair<DateTime, long>(record.At, used.Total));
        }

        /// <summary>
        /// 今天的记录从哪里开始。几天前开的会话今天接着用，文件会有上百 MB，今天的只是末尾一截：
        /// 从末尾往回跳，每次跳的距离翻倍，跳到昨天的记录上就停，再往前的都更早。
        /// </summary>
        long FirstToday(FileStream file)
        {
            for (long back = Block; back < file.Length; back *= 2)
            {
                long at = file.Length - back;
                bool older = false;
                Scan(file, at, record =>
                {
                    older = record.At < day;
                    return false;
                });
                if (older) return at;
            }
            return 0;
        }

        /// <summary>
        /// 从 from 往后读，每条用量记录交给 take，它返回 false 就停。from 落在一行中间时从下一行开始；最后一行没写完就先不读。
        /// 返回读到了哪里。
        /// </summary>
        long Scan(FileStream file, long from, Func<Record, bool> take)
        {
            // 从前一个字节读起，跳过第一个换行：from 正好是一行的开头时，跳过的就只是上一行的换行。
            bool partial = from > 0;
            long at = partial ? from - 1 : 0;
            file.Position = at;
            int have = 0;
            while (true)
            {
                if (have == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                int n = file.Read(buffer, have, buffer.Length - have);
                if (n == 0) return at;
                have += n;
                int end = Array.LastIndexOf(buffer, (byte)'\n', have - 1, n) + 1;
                if (end == 0) continue;
                int line = partial ? Array.IndexOf(buffer, (byte)'\n', 0, end) + 1 : 0;
                partial = false;
                for (int mark = Find(line, end); mark >= 0; mark = Find(line, end))
                {
                    int start = Math.Max(line, Array.LastIndexOf(buffer, (byte)'\n', mark, mark - line + 1) + 1);
                    line = Array.IndexOf(buffer, (byte)'\n', mark, end - mark) + 1;
                    Record record = Parse(Encoding.UTF8.GetString(buffer, start, line - start));
                    if (record != null && !take(record)) return at + line;
                }
                at += end;
                have -= end;
                Buffer.BlockCopy(buffer, end, buffer, 0, have);
            }
        }

        /// <summary>buffer 的 from 到 to 里下一个 Mark 在哪里，没有是 -1。从后往前比，对不上就整段跳过，比逐个字节找快几倍。</summary>
        int Find(int from, int to)
        {
            int last = Mark.Length - 1;
            for (int i = from + last; i < to; i += Skip[buffer[i]])
            {
                int k = 0;
                while (k <= last && buffer[i - k] == Mark[last - k]) k++;
                if (k > last) return i - last;
            }
            return -1;
        }

        static int[] SkipTable()
        {
            int[] skip = Enumerable.Repeat(Mark.Length, 256).ToArray();
            for (int i = 0; i < Mark.Length - 1; i++) skip[Mark[i]] = Mark.Length - 1 - i;
            return skip;
        }

        /// <summary>一行记录里的用量；不是一次请求的回复（或这一行写坏了）时是 null。</summary>
        static Record Parse(string text)
        {
            IDictionary<string, object> line;
            try { line = Json.ParseObject(text); }
            catch (FormatException) { return null; }
            if (line == null || Json.Str(line, "type") != "assistant") return null;
            IDictionary<string, object> message = Child(line, "message");
            IDictionary<string, object> usage = message == null ? null : Child(message, "usage");
            if (usage == null) return null;
            Record record = new Record();
            record.Id = Json.Str(message, "id");
            // 记录里的时间是带 Z 的世界时间，读出来就是本地时间。
            if (record.Id == null || !DateTime.TryParse(Json.Str(line, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.None, out record.At)) return null;
            record.Used.Input = Json.Long(usage, "input_tokens");
            record.Used.CacheWrite = Json.Long(usage, "cache_creation_input_tokens");
            record.Used.CacheRead = Json.Long(usage, "cache_read_input_tokens");
            record.Used.Output = Json.Long(usage, "output_tokens");
            return record;
        }

        static IDictionary<string, object> Child(IDictionary<string, object> d, string key)
        {
            object value;
            d.TryGetValue(key, out value);
            return value as IDictionary<string, object>;
        }

        /// <summary>子代理的记录在会话目录下面两层，路径常常超过 260 个字符，前面加上 \\?\ 才打得开。</summary>
        static string LongPath(string path)
        {
            return path.StartsWith(@"\\") ? path : @"\\?\" + path;
        }
    }
}
