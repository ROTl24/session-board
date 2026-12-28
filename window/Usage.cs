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

        public static Usage operator +(Usage a, Usage b)
        {
            a.Input += b.Input;
            a.CacheWrite += b.CacheWrite;
            a.CacheRead += b.CacheRead;
            a.Output += b.Output;
            a.PerMinute += b.PerMinute;
            return a;
        }
    }

    /// <summary>一次请求的用量。</summary>
    sealed class UsageRecord
    {
        public string Id;
        public DateTime At;
        public Usage Used;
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
    }

    /// <summary>一个工具的 token 记录。同一次请求可能给出不止一条，Id 相同，用的一方按 UsageTally 的规则只算一次。</summary>
    abstract class UsageSource : IDisposable
    {
        public readonly Tool Tool;

        protected UsageSource(Tool tool)
        {
            Tool = tool;
        }

        /// <summary>这台电脑上有记录的工具，各一个。</summary>
        public static List<UsageSource> Find(string projects, string home)
        {
            List<UsageSource> sources = new List<UsageSource>();
            if (Directory.Exists(projects)) sources.Add(new ClaudeUsage(projects));
            if (Directory.Exists(CodexUsage.Sessions(home))) sources.Add(new CodexUsage(home));
            if (File.Exists(OpenCodeReader.Database(home))) sources.Add(new OpenCodeUsage(home));
            return sources;
        }

        /// <summary>从下一次 Read 开始留意新的记录，有了就叫 wake。</summary>
        public virtual void Watch(Action wake) { }

        /// <summary>刚出过错，或者可能漏了通知：下次 Read 把今天的都看一遍。</summary>
        public virtual void Rescan() { }

        /// <summary>把上次以后新出现的记录交给 take；第一次是 day 零点以后的全部。可能有更早的混在里面。</summary>
        public abstract void Read(DateTime day, Action<UsageRecord> take, Action<string> note);

        /// <summary>把从 from 零点到 to 零点的记录交给 take，和 Read 数到了哪里无关。</summary>
        public abstract void ReadDays(DateTime from, DateTime to, Action<UsageRecord> take, Action<string> note);

        public virtual void Dispose() { }

        protected static IDictionary<string, object> Child(IDictionary<string, object> d, string key)
        {
            object value;
            d.TryGetValue(key, out value);
            return value as IDictionary<string, object>;
        }
    }

    /// <summary>
    /// 同一次请求只算一次。分叉、续接会话时旧的行会原样抄进新文件，一次请求也可能写成几行；
    /// 抄走的可能是回复还没写完时的行，输出数偏小，所以同一次请求取最大的输出数，和先读到哪一条无关。
    /// </summary>
    sealed class UsageTally
    {
        /// <summary>数过的请求和算进去的输出数。一年有上百万次请求，只记 id 的 64 位哈希。</summary>
        readonly Dictionary<ulong, long> seen = new Dictionary<ulong, long>();

        /// <summary>这一条要加上多少；已经算过、没有更多时是 null。</summary>
        public Usage? Add(UsageRecord record)
        {
            ulong key = 14695981039346656037;
            foreach (char c in record.Id) key = (key ^ c) * 1099511628211;
            long output;
            Usage used = record.Used;
            if (seen.TryGetValue(key, out output))
            {
                if (used.Output <= output) return null;
                used = new Usage { Output = used.Output - output };
            }
            seen[key] = record.Used.Output;
            return used;
        }

        public void Clear()
        {
            seen.Clear();
        }
    }

    /// <summary>
    /// 记在 .jsonl 文件里的用量，一次请求一行或几行。文件只往后追加，时间只增不减：每个文件记着数到哪里，之后只读新增的部分。
    /// </summary>
    abstract class LogUsage : UsageSource
    {
        const int Block = 1 << 20;
        /// <summary>带用量的行里一定有这一段；先在字节里找到它，再解析那一行。</summary>
        static readonly byte[] Mark = Encoding.ASCII.GetBytes("usage\":{");
        /// <summary>找 Mark 时，窗口末尾是某个字节的话可以往后跳多远。</summary>
        static readonly int[] Skip = SkipTable();

        /// <summary>一个文件数到了哪里。</summary>
        protected sealed class LogFile
        {
            public string Path;
            /// <summary>总是一行的开头。</summary>
            public long At;
            /// <summary>见 CodexUsage。</summary>
            public bool Exact;
        }

        protected readonly string[] Roots;
        /// <summary>每个目录一个，还没开始监视的是 null。</summary>
        readonly FileSystemWatcher[] watchers;
        Action wake;
        /// <summary>系统通知改过、还没读的文件。监视线程往里加，计数线程取走。</summary>
        readonly HashSet<string> changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>把今天改过的文件都看一遍：刚启动，或者可能漏了通知。</summary>
        volatile bool rescan = true;
        readonly Dictionary<string, LogFile> files = new Dictionary<string, LogFile>(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// 读文件用的缓冲，一个线程一块：几个工具的记录是在同一个线程里轮着读的，不用各占一块。
        /// 只有这么大，不为长行撑大：贴了图片的一行有几十 MB，撑大的缓冲要等 .NET 下一次完整回收才还给系统，
        /// 常常是十来分钟以后，这段时间窗口多占上百 MB。
        /// 比它还长的行直接跳过，带用量的行没有这么长的：真实记录里最长的 304 KB。
        /// </summary>
        [ThreadStatic]
        static byte[] shared;

        /// <param name="roots">记录所在的目录，绝对路径。</param>
        protected LogUsage(Tool tool, params string[] roots) : base(tool)
        {
            Roots = roots.Where(Directory.Exists).Select(LongPath).ToArray();
            watchers = new FileSystemWatcher[Roots.Length];
        }

        /// <summary>一行里的用量；不是一次请求（或这一行写坏了）时是 null。</summary>
        protected abstract UsageRecord Parse(IDictionary<string, object> line, LogFile file);

        /// <summary>过去的记录都在哪些文件里，默认是所有的 .jsonl。</summary>
        protected virtual IEnumerable<FileInfo> Archive(DirectoryInfo root)
        {
            return root.EnumerateFiles("*.jsonl", SearchOption.AllDirectories);
        }

        public override void Watch(Action wake)
        {
            this.wake = wake;
        }

        FileSystemWatcher Watch(string root)
        {
            // 监视的目录不加 \\?\，加了以后通知里的路径会不对。
            FileSystemWatcher watcher = new FileSystemWatcher(root.StartsWith(@"\\?\") ? root.Substring(4) : root, "*.jsonl");
            watcher.IncludeSubdirectories = true;
            watcher.InternalBufferSize = 65536;
            watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
            FileSystemEventHandler handler = (sender, e) =>
            {
                lock (changed) changed.Add(LongPath(e.FullPath));
                wake();
            };
            watcher.Changed += handler;
            watcher.Created += handler;
            // 一下子改的文件太多，通知放不下了；或者目录没了。
            watcher.Error += delegate
            {
                rescan = true;
                wake();
            };
            watcher.EnableRaisingEvents = true;
            return watcher;
        }

        public override void Rescan()
        {
            rescan = true;
        }

        public override void Dispose()
        {
            foreach (FileSystemWatcher watcher in watchers) if (watcher != null) watcher.Dispose();
        }

        public override void Read(DateTime day, Action<UsageRecord> take, Action<string> note)
        {
            List<string> paths;
            lock (changed)
            {
                paths = changed.ToList();
                changed.Clear();
            }
            if (rescan)
            {
                rescan = false;
                // 先重新开始监视再看，中间写的记录不会漏。
                Dispose();
                for (int i = 0; wake != null && i < Roots.Length; i++) watchers[i] = Watch(Roots[i]);
                paths = Roots.SelectMany(root => new DirectoryInfo(root).EnumerateFiles("*.jsonl", SearchOption.AllDirectories))
                    .Where(f => f.LastWriteTime >= day).Select(f => f.FullName).ToList();
            }
            foreach (string path in paths)
            {
                bool done = Try(path, note, stream =>
                {
                    LogFile file;
                    // 比上次数到的地方还短，说明文件重写过。
                    if (!files.TryGetValue(path, out file) || file.At > stream.Length)
                    {
                        files[path] = file = new LogFile { Path = path };
                        file.At = FirstSince(stream, path, day);
                    }
                    file.At = Scan(stream, file, file.At, record =>
                    {
                        take(record);
                        return true;
                    });
                });
                // 下次再试。
                if (!done) lock (changed) changed.Add(path);
            }
        }

        /// <summary>
        /// 打开一个文件来读。它正被别的程序占着、没有权限读或者坏了时，记下来，返回 false：不能让它拖得其余的都数不成。
        /// </summary>
        bool Try(string path, Action<string> note, Action<Stream> read)
        {
            // 工具自己可能刚清理掉它，或者把它压缩了。
            if (!File.Exists(path)) return true;
            string failure;
            try
            {
                using (Stream stream = Open(path)) read(stream);
                return true;
            }
            catch (IOException e) { failure = e.Message; }
            catch (UnauthorizedAccessException e) { failure = e.Message; }
            note("读不了 " + Path.GetFileName(path) + "：" + failure);
            return false;
        }

        public override void ReadDays(DateTime from, DateTime to, Action<UsageRecord> take, Action<string> note)
        {
            // 新的在前：用量图从最近几天开始填上。
            foreach (FileInfo info in Roots.SelectMany(root => Archive(new DirectoryInfo(root))).Where(f => f.LastWriteTime >= from).OrderByDescending(f => f.LastWriteTime).ToList())
            {
                // 读完一个文件再交出去：take 会存盘，存不成是另一回事，不能当成这个文件读不了。
                List<UsageRecord> records = new List<UsageRecord>();
                Try(info.FullName, note, stream =>
                {
                    long start = stream.CanSeek ? FirstSince(stream, info.FullName, from) : 0;
                    Scan(stream, new LogFile { Path = info.FullName }, start, record =>
                    {
                        if (record.At >= from && record.At < to) records.Add(record);
                        return record.At < to;
                    });
                });
                records.ForEach(take);
            }
        }

        /// <summary>只把文件末尾的几行过一遍 Parse。</summary>
        protected void Tail(string path)
        {
            using (Stream stream = Open(path))
            {
                Scan(stream, new LogFile { Path = path }, Math.Max(0, stream.Length - Block), record => true);
            }
        }

        static Stream Open(string path)
        {
            if (path.EndsWith(".zst", StringComparison.OrdinalIgnoreCase)) return new ZstdStream(path);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        /// <summary>
        /// day 零点以后的记录从哪里开始。几天前开的会话今天接着用，文件会有上百 MB，今天的只是末尾一截：
        /// 从末尾往回跳，每次跳的距离翻倍，跳到更早的记录上就停，再往前的都更早。
        /// </summary>
        long FirstSince(Stream stream, string path, DateTime day)
        {
            // 开头就不早于 day 的，整个文件都要，不用跳着找。
            if (stream.Length <= Block || !IsOlder(stream, path, 0, day)) return 0;
            for (long back = Block; back < stream.Length; back *= 2)
            {
                if (IsOlder(stream, path, stream.Length - back, day)) return stream.Length - back;
            }
            return 0;
        }

        /// <summary>从 at 往后的第一条记录是不是 day 以前的。</summary>
        bool IsOlder(Stream stream, string path, long at, DateTime day)
        {
            bool older = false;
            Scan(stream, new LogFile { Path = path }, at, record =>
            {
                older = record.At < day;
                return false;
            });
            return older;
        }

        /// <summary>
        /// 从 from 往后读，每条用量记录交给 take，它返回 false 就停。from 落在一行中间时从下一行开始；最后一行没写完就先不读。
        /// 返回读到了哪里。
        /// </summary>
        long Scan(Stream stream, LogFile file, long from, Func<UsageRecord, bool> take)
        {
            byte[] buffer = shared ?? (shared = new byte[Block]);
            // 从前一个字节读起，跳过第一个换行：from 正好是一行的开头时，跳过的就只是上一行的换行。
            bool partial = from > 0;
            // at 是 buffer 的开头在文件里的位置，done 是整行读完的地方。
            long at = partial ? from - 1 : 0, done = at;
            if (stream.CanSeek) stream.Position = at;
            int have = 0;
            while (true)
            {
                if (have == buffer.Length)
                {
                    // 整个 buffer 里没有换行：这一行太长，从下一行接着看。
                    at += have;
                    have = 0;
                    partial = true;
                }
                int n = stream.Read(buffer, have, buffer.Length - have);
                if (n == 0) return done;
                have += n;
                int end = Array.LastIndexOf(buffer, (byte)'\n', have - 1, n) + 1;
                if (end == 0) continue;
                int line = partial ? Array.IndexOf(buffer, (byte)'\n', 0, end) + 1 : 0;
                partial = false;
                for (int mark = Find(buffer, line, end); mark >= 0; mark = Find(buffer, line, end))
                {
                    int start = Math.Max(line, Array.LastIndexOf(buffer, (byte)'\n', mark, mark - line + 1) + 1);
                    line = Array.IndexOf(buffer, (byte)'\n', mark, end - mark) + 1;
                    IDictionary<string, object> parsed;
                    try { parsed = Json.ParseObject(Encoding.UTF8.GetString(buffer, start, line - start)); }
                    catch (FormatException) { continue; }
                    UsageRecord record = parsed == null ? null : Parse(parsed, file);
                    if (record != null && !take(record)) return at + line;
                }
                done = at += end;
                have -= end;
                Buffer.BlockCopy(buffer, end, buffer, 0, have);
            }
        }

        /// <summary>buffer 的 from 到 to 里下一个 Mark 在哪里，没有是 -1。从后往前比，对不上就整段跳过，比逐个字节找快几倍。</summary>
        static int Find(byte[] buffer, int from, int to)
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

        /// <summary>记录里的时间是带 Z 的世界时间，读出来是本地时间。</summary>
        protected static bool Time(IDictionary<string, object> line, out DateTime at)
        {
            return DateTime.TryParse(Json.Str(line, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.None, out at);
        }

        /// <summary>子代理的记录在会话目录下面两层，路径常常超过 260 个字符，前面加上 \\?\ 才打得开。</summary>
        static string LongPath(string path)
        {
            return path.StartsWith(@"\\") ? path : @"\\?\" + path;
        }
    }

    /// <summary>
    /// Claude Code 的会话记录：在 ~/.claude/projects 下面，一个会话一个 .jsonl，子代理的在会话目录里。
    /// 每次请求的用量写在 assistant 行的 message.usage 里；一次请求有几块内容就写几行，每行的用量相同。
    /// </summary>
    sealed class ClaudeUsage : LogUsage
    {
        public ClaudeUsage(string projects) : base(Tool.Claude, projects) { }

        protected override UsageRecord Parse(IDictionary<string, object> line, LogFile file)
        {
            if (Json.Str(line, "type") != "assistant") return null;
            IDictionary<string, object> message = Child(line, "message");
            IDictionary<string, object> usage = message == null ? null : Child(message, "usage");
            if (usage == null) return null;
            UsageRecord record = new UsageRecord();
            record.Id = Json.Str(message, "id");
            if (record.Id == null || !Time(line, out record.At)) return null;
            record.Used.Input = Json.Long(usage, "input_tokens");
            record.Used.CacheWrite = Json.Long(usage, "cache_creation_input_tokens");
            record.Used.CacheRead = Json.Long(usage, "cache_read_input_tokens");
            record.Used.Output = Json.Long(usage, "output_tokens");
            return record;
        }
    }

    /// <summary>
    /// Codex 的会话记录：在 ~/.codex/sessions 下面按日期分目录，归档的在 archived_sessions，旧的会压缩成 .zst。
    /// 用量有两种写法。新的 token_usage_record 每次请求一行，带请求的 id；旧的 token_count 是一次请求的用量加上会话的累计。
    /// 新版本两种都写，所以文件里出现过新的以后就不再看旧的。旧的那种没有 id：累计没变就是同一次；
    /// 分叉会话时抄来的都挤在文件刚建好的两秒内，不算。
    /// 剩余额度也记在 token_count 里，顺便读出来。
    /// </summary>
    sealed class CodexUsage : LogUsage
    {
        /// <summary>今天没有请求时，剩余额度从最近的几个文件里找。</summary>
        const int QuotaFiles = 5;
        volatile ToolQuota quota;

        public CodexUsage(string home) : base(Tool.Codex, Sessions(home), Path.Combine(home, @".codex\archived_sessions")) { }

        public static string Sessions(string home)
        {
            return Path.Combine(home, @".codex\sessions");
        }

        /// <summary>最近一次请求时的剩余额度；还没有读到时是 null。</summary>
        public ToolQuota Quota { get { return quota; } }

        public override void Read(DateTime day, Action<UsageRecord> take, Action<string> note)
        {
            base.Read(day, take, note);
            if (quota != null) return;
            IEnumerable<FileInfo> recent = Roots.SelectMany(root => new DirectoryInfo(root).EnumerateFiles("*.jsonl", SearchOption.AllDirectories))
                .OrderByDescending(f => f.LastWriteTime).Take(QuotaFiles);
            foreach (FileInfo file in recent)
            {
                Tail(file.FullName);
                if (quota != null) return;
            }
            quota = new ToolQuota(Tool.Codex, 0);
        }

        protected override IEnumerable<FileInfo> Archive(DirectoryInfo root)
        {
            return root.EnumerateFiles("rollout-*.jsonl*", SearchOption.AllDirectories).Where(f => ZstdStream.Supported || f.Extension != ".zst");
        }

        protected override UsageRecord Parse(IDictionary<string, object> line, LogFile file)
        {
            IDictionary<string, object> payload = Child(line, "payload"), usage;
            UsageRecord record = new UsageRecord();
            if (payload == null || !Time(line, out record.At)) return null;
            if (Json.Str(line, "type") == "token_usage_record")
            {
                file.Exact = true;
                usage = Child(payload, "usage");
                record.Id = Json.Str(payload, "response_id");
            }
            else
            {
                if (Json.Str(payload, "type") != "token_count") return null;
                ReadQuota(Child(payload, "rate_limits"), Clock.At(record.At.ToUniversalTime()));
                IDictionary<string, object> info = Child(payload, "info");
                IDictionary<string, object> total = info == null ? null : Child(info, "total_token_usage");
                if (file.Exact || total == null || record.At < Created(file.Path).AddSeconds(2)) return null;
                usage = Child(info, "last_token_usage");
                string name = Path.GetFileName(file.Path);
                record.Id = name.Substring(0, name.IndexOf(".jsonl", StringComparison.OrdinalIgnoreCase)) + ":" + Json.Long(total, "total_tokens");
            }
            if (usage == null || record.Id == null) return null;
            // 输入里含缓存读取和写入的。
            record.Used.CacheRead = Json.Long(usage, "cached_input_tokens");
            record.Used.CacheWrite = Json.Long(usage, "cache_write_input_tokens");
            record.Used.Input = Math.Max(0, Json.Long(usage, "input_tokens") - record.Used.CacheRead - record.Used.CacheWrite);
            record.Used.Output = Json.Long(usage, "output_tokens");
            return record;
        }

        /// <summary>文件名是 rollout-2026-12-24T10-11-12-会话id.jsonl，写着建好的时间（本地时间）。</summary>
        static DateTime Created(string path)
        {
            DateTime at;
            string name = Path.GetFileName(path);
            DateTime.TryParseExact(name.Length > 27 ? name.Substring(8, 19) : "", "yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out at);
            return at;
        }

        void ReadQuota(IDictionary<string, object> limits, long at)
        {
            // 几个会话的文件轮着读，后读到的可能更旧。
            if (limits == null || quota != null && at <= quota.At) return;
            ToolQuota next = new ToolQuota(Tool.Codex, at);
            foreach (string key in new[] { "primary", "secondary" })
            {
                IDictionary<string, object> window = Child(limits, key);
                if (window != null) next.Add(ToolQuota.Span(Json.Long(window, "window_minutes")), 1 - Json.Num(window, "used_percent", 0) / 100, Json.Long(window, "resets_at") * 1000);
            }
            quota = next;
        }
    }

    /// <summary>OpenCode 的用量：每次请求在 session_message 里占一行，做完时写上用量。压缩会话的那次也算。</summary>
    sealed class OpenCodeUsage : UsageSource
    {
        const long HourMs = 60L * 60 * 1000;
        const string Between = "time_created >= ? AND time_created < ? ORDER BY time_created";
        readonly string path;
        string stamp;
        DateTime day;
        /// <summary>从什么时候发出的请求开始还没看过。</summary>
        long from;
        /// <summary>
        /// 看过了、但还没做完的请求，每次按 id 再看一眼。中断了的不会再写上结果，会一直留到零点，所以不能停在它那里等，
        /// 不然它后面的每次都要重数一遍。
        /// </summary>
        readonly HashSet<string> running = new HashSet<string>();

        public OpenCodeUsage(string home) : base(Tool.OpenCode)
        {
            path = OpenCodeReader.Database(home);
        }

        public override void Rescan()
        {
            stamp = null;
        }

        public override void Read(DateTime day, Action<UsageRecord> take, Action<string> note)
        {
            // 它一直开着库在写，系统不会及时通知，所以每次看一眼文件有没有变。
            string next = ToolReader.Stamp(path);
            if (day == this.day && next == stamp) return;
            if (day != this.day || stamp == null)
            {
                from = Start(day);
                running.Clear();
            }
            this.day = day;
            string[] unfinished = running.ToArray();
            running.Clear();
            using (Sqlite db = new Sqlite(path))
            {
                foreach (Request request in unfinished.SelectMany(id => Requests(db, "id = ?", id)).Concat(Requests(db, Between, from, long.MaxValue)))
                {
                    if (request.IsRunning) running.Add(request.Id);
                    from = Math.Max(from, request.CreatedAt);
                    if (request.Used != null) take(request.Used);
                }
            }
            stamp = next;
        }

        public override void ReadDays(DateTime from, DateTime to, Action<UsageRecord> take, Action<string> note)
        {
            using (Sqlite db = new Sqlite(path))
            {
                foreach (Request request in Requests(db, Between, Start(from), Clock.At(to.ToUniversalTime())))
                {
                    if (request.Used != null && request.Used.At >= from && request.Used.At < to) take(request.Used);
                }
            }
        }

        /// <summary>按请求做完的时间算是哪一天的；零点前发出的可能零点后才做完，所以往前多看一小时。</summary>
        static long Start(DateTime day)
        {
            return Clock.At(day.ToUniversalTime()) - HourMs;
        }

        sealed class Request
        {
            public string Id;
            public long CreatedAt;
            /// <summary>还没做完，也没出错。</summary>
            public bool IsRunning;
            /// <summary>还没写上用量时是 null。</summary>
            public UsageRecord Used;
        }

        static IEnumerable<Request> Requests(Sqlite db, string where, params object[] args)
        {
            foreach (IDictionary<string, object> row in db.Query("SELECT id, time_created, data FROM session_message WHERE type IN ('assistant', 'compaction') AND " + where, args))
            {
                IDictionary<string, object> data = Json.ParseObject(Json.Str(row, "data"));
                IDictionary<string, object> time = Child(data, "time"), tokens = Child(data, "tokens");
                long completedAt = time == null ? 0 : Json.Long(time, "completed");
                Request request = new Request { Id = Json.Str(row, "id"), CreatedAt = Json.Long(row, "time_created"), IsRunning = completedAt == 0 && !data.ContainsKey("error") };
                if (tokens != null)
                {
                    IDictionary<string, object> cache = Child(tokens, "cache") ?? new Dictionary<string, object>();
                    UsageRecord used = request.Used = new UsageRecord { Id = request.Id, At = Clock.Local(completedAt > 0 ? completedAt : request.CreatedAt) };
                    used.Used.Input = Json.Long(tokens, "input");
                    used.Used.CacheWrite = Json.Long(cache, "write");
                    used.Used.CacheRead = Json.Long(cache, "read");
                    used.Used.Output = Json.Long(tokens, "output") + Json.Long(tokens, "reasoning");
                }
                yield return request;
            }
        }
    }

    /// <summary>
    /// 数今天用掉的 token 和现在用得多快，各个工具分开。读文件都在自己的后台线程里，数完在界面线程上换掉 Current。
    /// </summary>
    sealed class UsageMeter : IDisposable
    {
        /// <summary>
        /// 速度按最近这么多分钟算，越近的请求算得越重，到头时正好减到零：一次请求做完，转速表的指针马上往上跳，
        /// 之后慢慢落回来，不会无缘无故突然往下掉。取短了，一个会话干活时指针会反复落到零；取长了指针反应慢，全停下以后很久还不归零。
        /// </summary>
        public const int RateMinutes = 2;
        /// <summary>有请求的时候隔这么久数一次，没有请求时隔 IdleEvery；出错以后隔 RetryAfter 再试。测试里调短。</summary>
        public static TimeSpan Every = TimeSpan.FromSeconds(1);
        public static TimeSpan IdleEvery = TimeSpan.FromSeconds(5);
        public static TimeSpan RetryAfter = TimeSpan.FromMinutes(1);

        sealed class Counter
        {
            public UsageSource Source;
            public readonly UsageTally Tally = new UsageTally();
            public Usage Today;
            /// <summary>最近几分钟的请求：时间和用量。</summary>
            public readonly List<KeyValuePair<DateTime, long>> Recent = new List<KeyValuePair<DateTime, long>>();
            /// <summary>上次整个没读成，到这时候再试。</summary>
            public DateTime RetryAt;
        }

        readonly Counter[] counters;
        readonly Dispatcher dispatcher;
        readonly Action<string> note;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        /// <summary>有新的记录。</summary>
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        DateTime day;

        /// <summary>各工具最新的用量，按 Tool 的顺序放，没有的是 0；第一遍还没数完时是 null。</summary>
        public Usage[] Current { get; private set; }
        /// <summary>Current 是哪一天的：过了零点，到数完新的一天之前还是昨天。</summary>
        public DateTime Day { get; private set; }
        public event EventHandler Changed;

        public UsageMeter(IEnumerable<UsageSource> sources, Dispatcher dispatcher, Action<string> note)
        {
            counters = sources.Select(source => new Counter { Source = source }).ToArray();
            this.dispatcher = dispatcher;
            this.note = note;
        }

        /// <summary>在调用的线程上数一遍。只给离屏渲染用。</summary>
        public void Read()
        {
            if (counters.Length == 0) return;
            Current = Count(DateTime.Now);
            Day = day;
        }

        public void Start()
        {
            if (counters.Length == 0) return;
            foreach (Counter counter in counters) counter.Source.Watch(() => wake.Set());
            Thread thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal;
            thread.Start();
        }

        public void Dispose()
        {
            stop.Set();
            foreach (Counter counter in counters) counter.Source.Dispose();
        }

        void Run()
        {
            WaitHandle[] either = { stop, wake };
            Usage[] last = null;
            while (true)
            {
                Usage[] now = Count(DateTime.Now);
                if (last == null || !now.SequenceEqual(last))
                {
                    last = now;
                    DateTime of = day;
                    dispatcher.BeginInvoke(new Action(() => Publish(of, now)));
                }
                if (stop.WaitOne(Every)) return;
                if (now.All(usage => usage.PerMinute == 0) && WaitHandle.WaitAny(either, IdleEvery) == 0) return;
            }
        }

        void Publish(DateTime of, Usage[] usage)
        {
            Day = of;
            Current = usage;
            EventHandler handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        /// <summary>接着上次数到的地方往下数，返回各工具到 now 为止的用量。</summary>
        public Usage[] Count(DateTime now)
        {
            bool turned = now.Date != day;
            day = now.Date;
            DateTime from = now.AddMinutes(-RateMinutes);
            Usage[] result = new Usage[Tools.All.Length];
            foreach (Counter counter in counters)
            {
                if (turned)
                {
                    counter.Today = new Usage();
                    counter.Tally.Clear();
                }
                if (now >= counter.RetryAt) Read(counter, now);
                counter.Recent.RemoveAll(r => r.Key <= from);
                // 刚做完的请求按平均的两倍算，匀速减到零，前后加起来正好是它用掉的那么多。
                counter.Today.PerMinute = (long)counter.Recent.Sum(r => r.Value * 2 * (r.Key - from).TotalMinutes / RateMinutes / RateMinutes);
                result[(int)counter.Source.Tool] = counter.Today;
            }
            return result;
        }

        /// <summary>
        /// 一个工具的记录读不了（库正被锁着、升级时改了结构），别的照样数，它先留着上次的数。
        /// 过一会儿把它今天的重新看一遍，数过的不会重复算。没接住的异常会让整个窗口退出。
        /// </summary>
        void Read(Counter counter, DateTime now)
        {
            try
            {
                counter.Source.Read(day, record =>
                {
                    Usage? more = record.At >= day ? counter.Tally.Add(record) : null;
                    if (!more.HasValue) return;
                    counter.Today += more.Value;
                    counter.Recent.Add(new KeyValuePair<DateTime, long>(record.At, more.Value.Total));
                }, note);
            }
            catch (Exception e)
            {
                counter.Source.Rescan();
                counter.RetryAt = now + RetryAfter;
                note("数 " + Tools.Name(counter.Source.Tool) + " 今天的 token 时出错：" + e);
            }
        }
    }
}
