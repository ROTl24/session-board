using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SessionBoard
{
    /// <summary>看板认识的几种工具，界面上总按这个顺序排。Claude 的会话由插件写进数据目录，其余的由窗口读它们自己存在本机的库。</summary>
    enum Tool { Claude, Codex, Antigravity, OpenCode, T3 }

    static class Tools
    {
        public static readonly Tool[] All = { Tool.Claude, Tool.Codex, Tool.Antigravity, Tool.OpenCode, Tool.T3 };
        /// <summary>能放进链接和命令行的会话 id。</summary>
        static readonly Regex PlainId = new Regex("^[A-Za-z0-9_-]+$");

        public static string Name(Tool tool)
        {
            return tool == Tool.T3 ? "T3 Code" : tool.ToString();
        }

        /// <summary>存进文件时的写法，也是会话 id 的前缀。</summary>
        public static string Key(Tool tool)
        {
            return tool.ToString().ToLowerInvariant();
        }

        /// <summary>点一行能直达那个会话；不能的只打开程序。</summary>
        public static bool Direct(Row row)
        {
            return row.Tool != Tool.T3 && (row.Tool != Tool.Antigravity || row.InTerminal);
        }

        public static string OpenText(Row row)
        {
            return Direct(row) ? "打开会话" : "打开 " + Name(row.Tool);
        }

        /// <summary>
        /// 点一行时启动什么。Claude、Codex、OpenCode 的链接直达那个会话；后两个没装桌面版时，在会话的目录里开一个终端接着用，
        /// Antigravity 命令行的会话也是这样。Antigravity 桌面版和 T3 Code 没有直达会话的办法，只打开程序。打不开时是 null。
        /// </summary>
        public static ProcessStartInfo Opener(Row row)
        {
            if (row.Tool == Tool.Claude)
            {
                bool ours = row.Link != null && row.Link.StartsWith("claude://", StringComparison.OrdinalIgnoreCase);
                return ours ? new ProcessStartInfo(row.Link) : null;
            }
            string id = row.Id.Substring(row.Id.IndexOf(':') + 1);
            if (!PlainId.IsMatch(id)) return null;
            switch (row.Tool)
            {
                case Tool.Codex:
                    return Installed("codex") ? new ProcessStartInfo("codex://threads/" + id) : Terminal("codex resume " + id, row.Folder);
                case Tool.OpenCode:
                    return Installed("opencode") ? new ProcessStartInfo("opencode://session/" + id) : Terminal("opencode --session " + id, row.Folder);
                case Tool.Antigravity:
                    return row.InTerminal ? Terminal("agy --conversation " + id, row.Folder) : Program("antigravity");
                default:
                    return Program("t3code");
            }
        }

        static bool Installed(string scheme)
        {
            using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(scheme)) return key != null;
        }

        /// <summary>登记了 scheme 这种链接的程序。不带链接直接启动：Antigravity 收到空链接会把正看着的页面换成主页。</summary>
        static ProcessStartInfo Program(string scheme)
        {
            using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(scheme + @"\shell\open\command"))
            {
                string command = key == null ? null : key.GetValue(null) as string;
                Match exe = Regex.Match(command ?? "", "^\"([^\"]+)\"");
                return exe.Success ? new ProcessStartInfo(exe.Groups[1].Value) : null;
            }
        }

        static ProcessStartInfo Terminal(string command, string folder)
        {
            // 写全路径：只写 cmd.exe 的话，会话目录里要是有个同名的程序，启动的就是它。
            ProcessStartInfo info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/k " + command);
            info.WorkingDirectory = Directory.Exists(folder) ? folder : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return info;
        }
    }

    /// <summary>读会话的这一轮里开着的程序，用到时才列，一轮只列一次。</summary>
    class Programs : IDisposable
    {
        Process[] all = new Process[0];
        bool listed;

        /// <summary>有没有名字以 name 开头、在 at 之前就启动了的程序。</summary>
        public virtual bool Since(string name, long at)
        {
            if (!listed)
            {
                listed = true;
                all = Process.GetProcesses();
            }
            // 会话号是 0 的是系统服务，不算：Codex 装的沙盒服务名字也以 codex 开头，一直开着。
            return all.Any(p => p.ProcessName.StartsWith(name, StringComparison.OrdinalIgnoreCase) && p.SessionId > 0 && StartedAt(p) <= at);
        }

        static long StartedAt(Process p)
        {
            try { return Clock.At(p.StartTime.ToUniversalTime()); }
            // 用管理员身份运行的看不到启动时间，当它一直开着。
            catch (Win32Exception) { return 0; }
            // 刚退出。
            catch (InvalidOperationException) { return long.MaxValue; }
        }

        public void Dispose()
        {
            foreach (Process p in all) p.Dispose();
        }
    }

    /// <summary>一个工具最近一次读到的样子，交给界面线程以后不再改。</summary>
    sealed class ToolState
    {
        public Tool Tool;
        /// <summary>最近一次用它是什么时候；0 表示这台电脑上没有它的会话。</summary>
        public long UsedAt;
        public List<Row> Rows = new List<Row>();
        /// <summary>它替用户开的、属于别的工具的会话 id（不带前缀）：两边都显示时，只留它这边的一行。</summary>
        public HashSet<string> Drives = new HashSet<string>();

        /// <summary>勾了的工具的会话合在一起。</summary>
        public static List<Row> Merge(IEnumerable<ToolState> states, Settings settings, long now)
        {
            List<ToolState> shown = states.Where(state => settings.Shows(state.Tool, state.UsedAt, now)).ToList();
            HashSet<string> driven = new HashSet<string>(shown.SelectMany(state => state.Drives));
            return shown.SelectMany(state => state.Rows).Where(row => !driven.Contains(row.Id.Substring(row.Id.IndexOf(':') + 1))).ToList();
        }
    }

    /// <summary>
    /// 读一个工具存在本机的会话库：只读，不改、不联网。它的库文件变了才重读；另外每半分钟重读一次，
    /// 因为“还在不在运行”要看它的程序是不是还开着，“24 小时内”也随时间变。
    /// 没有勾上的工具只要知道最近什么时候用过它，隔很久才读一次。
    /// </summary>
    abstract class ToolReader
    {
        /// <summary>只列这么久以内有动静的会话，关注了的不限。</summary>
        protected const long RecentMs = 24L * 60 * 60 * 1000;
        /// <summary>程序被强行关掉时，库里的状态会一直停在“正在运行”。这么久没动静就不信它。</summary>
        const long QuietMs = 60L * 60 * 1000;
        const long RereadMs = 30000;
        /// <summary>没有勾上的隔这么久读一次。</summary>
        const long HiddenMs = 10L * 60 * 1000;
        /// <summary>读不出来时，上次读到的最多再留这么久。</summary>
        const long KeepMs = 60000;
        protected const int MaxRows = 100;

        readonly Tool tool;
        string stamp;
        /// <summary>上次去读、上次读成是什么时候。</summary>
        long triedAt, readAt;
        /// <summary>连着几次没读成。</summary>
        int failures;
        public ToolState State { get; private set; }

        protected ToolReader(Tool tool)
        {
            this.tool = tool;
            State = new ToolState { Tool = tool };
        }

        /// <summary>要看的库，变了就重读；没有的不用列。</summary>
        protected abstract IEnumerable<string> Files();
        protected abstract void Read(ToolState state, long now, HashSet<string> starred, Programs programs);

        /// <summary>有变化就重读，返回有没有重读。starred 是所有关注的会话 id，shown 是界面上勾没勾它。</summary>
        public bool Refresh(long now, IEnumerable<string> starred, bool shown, Programs programs)
        {
            if (!shown && triedAt > 0 && now - triedAt < HiddenMs) return false;
            string prefix = Tools.Key(tool) + ":";
            HashSet<string> mine = new HashSet<string>(starred.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).Select(id => id.Substring(prefix.Length)));
            List<string> files = Files().Where(File.Exists).ToList();
            string next = string.Join("|", files.Select(Stamp).Concat(mine));
            // 头一次没读成多半是库正忙，马上再试；连着不成（比如工具升级改了库的结构），就等库变了或者过半分钟再试。
            if (next == stamp && now - triedAt < RereadMs && failures != 1) return false;
            stamp = next;
            triedAt = now;
            ToolState state = new ToolState { Tool = tool };
            if (files.Count > 0) Read(state, now, mine, programs);
            State = state;
            readAt = now;
            failures = 0;
            return true;
        }

        /// <summary>这一次没读成。读到的太旧就不再显示，免得一直转圈。返回显示的有没有变。</summary>
        public bool Fail(long now)
        {
            failures++;
            if (State.Rows.Count == 0 || now - readAt < KeepMs) return false;
            State = new ToolState { Tool = tool, UsedAt = State.UsedAt };
            return true;
        }

        /// <summary>一个库有没有变，看它和它的 -wal 的修改时间和大小。</summary>
        public static string Stamp(string database)
        {
            return string.Concat(new[] { database, database + "-wal" }.Select(path => new FileInfo(path)).Select(file => file.Exists ? file.LastWriteTimeUtc.Ticks + ":" + file.Length + " " : "- "));
        }

        protected Row NewRow(string id, string title, string folder, long at)
        {
            Row row = new Row();
            row.Tool = tool;
            row.Id = Tools.Key(tool) + ":" + id;
            row.Title = OneLine(title);
            if (row.Title.Length == 0) row.Title = "未命名会话";
            row.Folder = folder;
            row.Project = ProjectOf(folder);
            row.LastActivityAt = at;
            row.Group = Group.Stopped;
            return row;
        }

        /// <summary>
        /// 库里说这个会话在运行。最近有动静、它的程序在这一轮开始之前就开着，才当真；不然就是中途断了，算停下。
        /// </summary>
        protected static void Run(Row row, long startedAt, long activeAt, string activity, string program, long now, Programs programs)
        {
            row.LastActivityAt = Math.Max(startedAt, activeAt);
            if (now - row.LastActivityAt > QuietMs || !programs.Since(program, startedAt)) return;
            row.Group = Group.Running;
            row.Activity = activity;
            // 运行中的会话不显示时间。一直有新动静，用开始的时间排才不会来回换位置。
            row.LastActivityAt = row.RunningSince = startedAt;
        }

        protected static void Wait(Row row, string question, long at)
        {
            row.Group = Group.Waiting;
            row.Answer = OneLine(question);
            row.LastActivityAt = at;
        }

        /// <summary>和插件的 projectOf 一样；Codex 给没选目录的会话建的 codex\日期\名字 也算没有文件夹。</summary>
        public static string ProjectOf(string folder)
        {
            string[] parts = (folder ?? "").Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            int n = parts.Length;
            bool made = n > 2 && parts[n - 3].Equals("codex", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(parts[n - 2], @"^\d{4}-\d\d-\d\d$");
            if (n == 0 || made) return "无文件夹";
            int worktree = Array.IndexOf(parts, ".claude");
            return worktree > 0 && worktree < n - 1 && parts[worktree + 1] == "worktrees" ? parts[worktree - 1] : parts[n - 1];
        }

        /// <summary>和插件的 oneLine 一样：第一行有字的，去掉 Markdown 记号，太长就截断。</summary>
        public static string OneLine(string text, int max = 80)
        {
            string line = "";
            using (StringReader reader = new StringReader(text ?? ""))
            {
                while (line.Length == 0)
                {
                    string next = reader.ReadLine();
                    if (next == null) return "";
                    line = next.Trim();
                }
            }
            line = Regex.Replace(line, @"^(#+|>|[-*+]|\d+\.)\s+", "").Replace("**", "").Replace("`", "");
            line = Regex.Replace(line, @"\s+", " ").Trim();
            return line.Length > max ? line.Substring(0, max - 1) + "…" : line;
        }

        /// <summary>
        /// 运行中的会话的一句动态，措辞和插件的 describeTool 一样：没做完是“正在…”，做完是“已…”，失败是“失败 · …”。
        /// what 是做什么，{0} 是对象；没有对象时去掉它前面的标点。
        /// </summary>
        protected static string Doing(string status, string what, string target)
        {
            target = OneLine(target, 60);
            string text = target.Length > 0 ? string.Format(what, target) : what.Substring(0, what.IndexOfAny(new[] { ' ', '：', '“' }));
            return (status == "completed" ? "已" : status == "failed" || status == "error" ? "失败 · " : "正在") + text;
        }

        protected static string FileName(string path)
        {
            return (path ?? "").Split('\\', '/').Last();
        }

        protected static IDictionary<string, object> Child(IDictionary<string, object> d, string key)
        {
            object value;
            d.TryGetValue(key, out value);
            return value as IDictionary<string, object> ?? new Dictionary<string, object>();
        }

        /// <summary>列表里的第一项；没有时是空的。</summary>
        protected static IDictionary<string, object> First(IDictionary<string, object> d, string key)
        {
            object value;
            d.TryGetValue(key, out value);
            List<object> list = value as List<object>;
            return (list == null ? null : list.FirstOrDefault() as IDictionary<string, object>) ?? new Dictionary<string, object>();
        }
    }

    /// <summary>Codex 的会话：桌面版、编辑器插件和命令行共用 ~/.codex 下的几个库。</summary>
    sealed class CodexReader : ToolReader
    {
        const string Threads = "SELECT id, name, title, preview, cwd, updated_at_ms FROM threads WHERE archived = 0 AND preview <> '' " +
            "AND attached_thread_parent_id IS NULL AND source IN ('cli', 'vscode', '{\"custom\":\"atlas\"}', '{\"custom\":\"chatgpt\"}') ";
        readonly string dir;
        /// <summary>桌面版记着的没看过的会话。</summary>
        HashSet<string> unread = new HashSet<string>();

        public CodexReader(string home) : base(Tool.Codex)
        {
            dir = Path.Combine(home, ".codex");
        }

        string ReadState { get { return Path.Combine(dir, ".codex-global-state.sqlite"); } }

        /// <summary>库的文件名带版本号（state_5.sqlite），升级后会换一个新的：取号最大的。别人留下的副本名字不是这样，不算。</summary>
        string Newest(string name)
        {
            return Directory.GetFiles(dir, name + "_*.sqlite").Select(file => new { file, version = Regex.Match(Path.GetFileName(file), "^" + name + @"_(\d{1,9})\.sqlite$") })
                .Where(found => found.version.Success).OrderByDescending(found => int.Parse(found.version.Groups[1].Value)).Select(found => found.file).FirstOrDefault();
        }

        protected override IEnumerable<string> Files()
        {
            return Directory.Exists(dir) ? new[] { Newest("state"), Newest("thread_history"), ReadState }.Where(file => file != null) : new string[0];
        }

        protected override void Read(ToolState state, long now, HashSet<string> starred, Programs programs)
        {
            // 记这个的库可能正好写到一半，读坏了就先用上次的，会话照样读。
            try { unread = Unread(); }
            catch (IOException) { }
            catch (FormatException) { }
            using (Sqlite threads = new Sqlite(Newest("state")))
            using (Sqlite history = new Sqlite(Newest("thread_history")))
            {
                foreach (IDictionary<string, object> thread in threads.Query(Threads + "ORDER BY updated_at_ms DESC LIMIT " + MaxRows))
                {
                    long at = Json.Long(thread, "updated_at_ms");
                    state.UsedAt = Math.Max(state.UsedAt, at);
                    if (now - at > RecentMs) break;
                    starred.Remove(Json.Str(thread, "id"));
                    state.Rows.Add(Thread(thread, history, now, programs));
                }
                foreach (string id in starred)
                {
                    foreach (IDictionary<string, object> thread in threads.Query(Threads + "AND id = ?", id)) state.Rows.Add(Thread(thread, history, now, programs));
                }
            }
        }

        HashSet<string> Unread()
        {
            HashSet<string> ids = new HashSet<string>();
            if (!File.Exists(ReadState)) return ids;
            using (Sqlite settings = new Sqlite(ReadState))
            {
                foreach (IDictionary<string, object> row in settings.Query("SELECT value FROM settings WHERE scope = 'global' AND key = 'electron-thread-read-state-v1'"))
                {
                    // 按账号分，每个账号下面再按会话在哪里跑分。
                    foreach (object account in Child(Json.ParseObject(Json.Str(row, "value")), "unreadByIdentity").Values)
                    {
                        foreach (object list in ((IDictionary<string, object>)account).Values) ids.UnionWith(((List<object>)list).OfType<string>());
                    }
                }
            }
            return ids;
        }

        Row Thread(IDictionary<string, object> thread, Sqlite history, long now, Programs programs)
        {
            string id = Json.Str(thread, "id");
            string name = Json.Str(thread, "name");
            if (string.IsNullOrEmpty(name)) name = Json.Str(thread, "title");
            Row row = NewRow(id, string.IsNullOrEmpty(name) ? Json.Str(thread, "preview") : name, Json.Str(thread, "cwd"), Json.Long(thread, "updated_at_ms"));
            IDictionary<string, object> turn = history.Query(
                "SELECT status, error_json, started_at, completed_at FROM thread_turns WHERE thread_id = ? ORDER BY rollout_ordinal DESC LIMIT 1", id).FirstOrDefault();
            if (turn == null) return row;

            // 从新往旧看最后几句话：它问了问题、用户还没接着说，就是在等用户。
            string question = null;
            long askedAt = 0;
            bool replied = false;
            foreach (IDictionary<string, object> message in history.Query(
                "SELECT item_type, item_json, created_at_ms FROM thread_items WHERE thread_id = ? AND item_type IN ('userMessage', 'agentMessage') ORDER BY rollout_ordinal DESC LIMIT 6", id))
            {
                if (Json.Str(message, "item_type") == "userMessage")
                {
                    replied = true;
                    continue;
                }
                IDictionary<string, object> said = Json.ParseObject(Json.Str(message, "item_json"));
                if (row.Answer.Length == 0) row.Answer = OneLine(Json.Str(said, "text"));
                if (!replied && question == null)
                {
                    question = Json.Str(First(said, "questions"), "title");
                    askedAt = Json.Long(message, "created_at_ms");
                }
                if (replied || question != null) break;
            }

            string status = Json.Str(turn, "status");
            long startedAt = Json.Long(turn, "started_at") * 1000;
            if (question != null && now - askedAt < RecentMs) Wait(row, question, askedAt);
            else if (status == "inProgress")
            {
                IDictionary<string, object> last = history.Query(
                    "SELECT item_type, item_json, created_at_ms FROM thread_items WHERE thread_id = ? ORDER BY rollout_ordinal DESC LIMIT 1", id).FirstOrDefault();
                string activity = last == null ? "正在思考" : Activity(Json.Str(last, "item_type"), Json.ParseObject(Json.Str(last, "item_json")));
                Run(row, startedAt, last == null ? 0 : Json.Long(last, "created_at_ms"), activity, "codex", now, programs);
            }
            else
            {
                row.LastActivityAt = Json.Long(turn, "completed_at") * 1000;
                if (status == "failed" && now - row.LastActivityAt < RecentMs)
                {
                    row.Group = Group.Failed;
                    string error = Json.Str(turn, "error_json");
                    if (error != null) row.Answer = OneLine(Json.Str(Json.ParseObject(error), "message"));
                }
                else if (unread.Contains(id)) row.Group = Group.Done;
            }
            return row;
        }

        static string Activity(string type, IDictionary<string, object> item)
        {
            string status = Json.Str(item, "status");
            switch (type)
            {
                case "agentMessage": return OneLine(Json.Str(item, "text"));
                case "commandExecution":
                    // command 外面包着一层 PowerShell，commandActions 里是拆开以后的。
                    IDictionary<string, object> action = First(item, "commandActions");
                    if (Json.Str(action, "type") == "read") return Doing(status, "读 {0}", Json.Str(action, "name"));
                    return Doing(status, "运行命令：{0}", Json.Str(action, "command") ?? Json.Str(item, "command"));
                case "fileChange": return Doing(status, "修改 {0}", FileName(Json.Str(First(item, "changes"), "path")));
                case "mcpToolCall": return Doing(status, "调用 {0}", Json.Str(item, "tool"));
                case "webSearch": return Doing("completed", "搜索“{0}”", Json.Str(item, "query"));
                case "imageView": return Doing("completed", "读 {0}", FileName(Json.Str(item, "path")));
                case "imageGeneration": return Doing(status, "画图：{0}", "");
                case "subAgentActivity": return "正在交给子代理";
                default: return "正在思考";
            }
        }
    }

    /// <summary>OpenCode 的会话，在 ~/.local/share/opencode/opencode.db。</summary>
    sealed class OpenCodeReader : ToolReader
    {
        const string Sessions = "SELECT id, directory, title, time_updated, time_busy, time_idle, time_viewed, idle_outcome FROM session_v2 " +
            "WHERE parent_id IS NULL AND time_archived IS NULL AND title <> '' ";
        const string Parts = "SELECT p.type, p.data, p.time_updated FROM session_message m JOIN session_part p ON p.message_id = m.id WHERE m.session_id = ? ";
        readonly string path;

        public OpenCodeReader(string home) : base(Tool.OpenCode)
        {
            path = Database(home);
        }

        public static string Database(string home)
        {
            return Path.Combine(home, @".local\share\opencode\opencode.db");
        }

        protected override IEnumerable<string> Files()
        {
            return new[] { path };
        }

        protected override void Read(ToolState state, long now, HashSet<string> starred, Programs programs)
        {
            using (Sqlite db = new Sqlite(path))
            {
                foreach (IDictionary<string, object> session in db.Query(Sessions + "ORDER BY time_updated DESC LIMIT " + MaxRows))
                {
                    long at = Json.Long(session, "time_updated");
                    state.UsedAt = Math.Max(state.UsedAt, at);
                    if (now - at > RecentMs) break;
                    starred.Remove(Json.Str(session, "id"));
                    state.Rows.Add(Session(session, db, now, programs));
                }
                foreach (string id in starred)
                {
                    foreach (IDictionary<string, object> session in db.Query(Sessions + "AND id = ?", id)) state.Rows.Add(Session(session, db, now, programs));
                }
            }
        }

        Row Session(IDictionary<string, object> session, Sqlite db, long now, Programs programs)
        {
            string id = Json.Str(session, "id");
            Row row = NewRow(id, Json.Str(session, "title"), Json.Str(session, "directory"), Json.Long(session, "time_updated"));
            long busy = Json.Long(session, "time_busy"), idle = Json.Long(session, "time_idle");
            if (busy > idle)
            {
                string activity = "正在思考";
                long activeAt = 0;
                string question = null;
                foreach (IDictionary<string, object> part in db.Query(Parts + "ORDER BY m.seq DESC, p.ordinal DESC LIMIT 8", id))
                {
                    IDictionary<string, object> data = Json.ParseObject(Json.Str(part, "data"));
                    long at = Json.Long(part, "time_updated");
                    string type = Json.Str(part, "type");
                    IDictionary<string, object> tool = Child(data, "state");
                    string status = Json.Str(tool, "status");
                    if (type == "tool" && Json.Str(data, "name") == "question" && status != "completed" && status != "error")
                    {
                        question = Json.Str(First(Child(tool, "input"), "questions"), "question") ?? "";
                        activeAt = at;
                        break;
                    }
                    if (activeAt > 0) continue;
                    activeAt = at;
                    if (type == "text") activity = OneLine(Json.Str(data, "text"));
                    else if (type == "tool") activity = Activity(Json.Str(data, "name"), status, Child(tool, "input"));
                }
                // 程序已经关了的话，问的问题也没法回答了。
                if (question != null && programs.Since("opencode", busy)) Wait(row, question, activeAt);
                else Run(row, busy, activeAt, activity, "opencode", now, programs);
                return row;
            }
            if (idle > 0) row.LastActivityAt = idle;
            IDictionary<string, object> said = db.Query(Parts + "AND m.type = 'assistant' AND p.type = 'text' ORDER BY m.seq DESC, p.ordinal DESC LIMIT 1", id).FirstOrDefault();
            if (said != null) row.Answer = OneLine(Json.Str(Json.ParseObject(Json.Str(said, "data")), "text"));
            // 和它自己的未读一样：停下以后没有打开看过。
            if (Json.Long(session, "time_viewed") >= idle || now - idle > RecentMs) return row;
            string outcome = Json.Str(session, "idle_outcome");
            if (outcome == "succeeded") row.Group = Group.Done;
            else if (outcome == "failed")
            {
                row.Group = Group.Failed;
                IDictionary<string, object> last = db.Query("SELECT data FROM session_message WHERE session_id = ? AND type = 'assistant' ORDER BY seq DESC LIMIT 1", id).FirstOrDefault();
                string error = last == null ? null : Json.Str(Child(Json.ParseObject(Json.Str(last, "data")), "error"), "message");
                if (error != null) row.Answer = OneLine(error);
            }
            return row;
        }

        static string Activity(string name, string status, IDictionary<string, object> input)
        {
            switch (name)
            {
                case "shell": return Doing(status, "运行命令：{0}", Json.Str(input, "command"));
                case "read": return Doing(status, "读 {0}", FileName(Json.Str(input, "path")));
                case "write": return Doing(status, "写 {0}", FileName(Json.Str(input, "path")));
                case "edit": return Doing(status, "修改 {0}", FileName(Json.Str(input, "path")));
                case "grep": return Doing(status, "搜索代码“{0}”", Json.Str(input, "pattern"));
                case "glob": return Doing(status, "找文件 {0}", Json.Str(input, "pattern"));
                case "websearch": return Doing(status, "搜索“{0}”", Json.Str(input, "query"));
                case "webfetch":
                    Uri url;
                    return Doing(status, "读网页 {0}", Uri.TryCreate(Json.Str(input, "url"), UriKind.Absolute, out url) ? url.Host : "");
                case "subagent": return Doing(status, "交给子代理：{0}", Json.Str(input, "description"));
                case "skill": return Doing(status, "使用技能 {0}", Json.Str(input, "id"));
                default: return Doing(status, "使用 {0}", name);
            }
        }
    }

    /// <summary>
    /// Antigravity 的会话：桌面版和命令行各有一个库，表是一样的。库里没有回复内容，只有标题和状态。
    /// 命令行的 agy -p 是给脚本用的，每次都会留下一个会话，那些不列；T3 Code 用它开的会话记在 T3 Code 的目录里，由 T3Reader 列。
    /// 不列的也算用过它：用的是同一份额度，用过以后剩余额度要重新读。
    /// </summary>
    sealed class AntigravityReader : ToolReader
    {
        /// <summary>在命令行里按下回车的时间，和会话库里记的最多差这么多。</summary>
        const long TypedMs = 3000;
        readonly string desktop, terminal, t3;

        public AntigravityReader(string home) : base(Tool.Antigravity)
        {
            desktop = Path.Combine(home, @".gemini\antigravity");
            terminal = Path.Combine(home, @".gemini\antigravity-cli");
            t3 = Path.Combine(home, @".t3\userdata\providers\antigravity");
        }

        static string Database(string dir)
        {
            return Path.Combine(dir, "conversation_summaries.db");
        }

        protected override IEnumerable<string> Files()
        {
            IEnumerable<string> borrowed = Directory.Exists(t3) ? Directory.EnumerateDirectories(t3).Select(dir => Path.Combine(dir, "antigravity-acp")) : new string[0];
            return new[] { desktop, terminal }.Concat(borrowed).Select(Database);
        }

        protected override void Read(ToolState state, long now, HashSet<string> starred, Programs programs)
        {
            foreach (string path in Files().Where(File.Exists))
            {
                bool typed = path == Database(terminal), app = path == Database(desktop);
                List<long> inputs = typed ? Typed() : null;
                using (Sqlite db = new Sqlite(path))
                {
                    foreach (IDictionary<string, object> c in db.Query("SELECT * FROM conversation_summaries"))
                    {
                        long at = Clock.Parse(Json.Str(c, "last_modified_time"));
                        long inputAt = Clock.Parse(Json.Str(c, "last_user_input_time"));
                        state.UsedAt = Math.Max(state.UsedAt, at);
                        // 桌面版的库里也有命令行的会话。
                        bool mine = typed ? inputs.Any(input => Math.Abs(input - inputAt) < TypedMs) : app && Json.Str(c, "source") != "CORTEX_TRAJECTORY_SOURCE_CLI";
                        if (!mine || !string.IsNullOrEmpty(Json.Str(c, "parent_conversation_id"))) continue;
                        string id = Json.Str(c, "conversation_id");
                        if (now - at > RecentMs && !starred.Contains(id)) continue;

                        string title = Json.Str(c, "title");
                        Row row = NewRow(id, string.IsNullOrEmpty(title) ? Json.Str(c, "preview") : title, Folder(Json.Str(c, "workspace_uris")), at);
                        row.InTerminal = typed;
                        if (Json.Str(c, "status") == "CASCADE_RUN_STATUS_RUNNING")
                        {
                            string program = typed ? "agy" : "antigravity";
                            if (Json.Long(c, "has_waiting_steps") != 0 && programs.Since(program, inputAt)) Wait(row, "", at);
                            else Run(row, inputAt, at, "", program, now, programs);
                        }
                        else if (now - at < RecentMs && ViewedAt(id) < at) row.Group = Group.Done;
                        state.Rows.Add(row);
                    }
                }
            }
        }

        /// <summary>在命令行里亲手输入的时间。</summary>
        List<long> Typed()
        {
            string text = Json.ReadShared(Path.Combine(terminal, "history.jsonl")) ?? "";
            return text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(line => Json.Long(Json.ParseObject(line), "timestamp")).ToList();
        }

        /// <summary>在桌面版里最后一次打开看它的时间；没有记录的当作看过。</summary>
        long ViewedAt(string id)
        {
            string text = Json.ReadShared(Path.Combine(desktop, "annotations", id + ".pbtxt")) ?? "";
            Match seconds = Regex.Match(text, @"last_user_view_time:\s*\{\s*seconds:\s*(\d+)");
            return seconds.Success ? (long.Parse(seconds.Groups[1].Value) + 1) * 1000 : long.MaxValue;
        }

        static string Folder(string uris)
        {
            string first = string.IsNullOrEmpty(uris) ? null : ((List<object>)Json.Parse(uris)).OfType<string>().FirstOrDefault();
            return first == null ? "" : Uri.UnescapeDataString(first).Replace("file:///", "").Replace('/', '\\');
        }
    }

    /// <summary>
    /// T3 Code 的会话，在 ~/.t3/userdata/statev2.sqlite。它自己不跑模型，而是替用户开着 Codex、OpenCode 这些工具，
    /// 所以同一个会话在底层工具那边也有一份。
    /// </summary>
    sealed class T3Reader : ToolReader
    {
        const string Threads = "SELECT t.thread_id, t.title, t.updated_at, t.payload_json, p.workspace_root FROM orchestration_v2_projection_threads t " +
            "LEFT JOIN projection_projects p ON p.project_id = t.project_id WHERE t.archived_at IS NULL AND t.deleted_at IS NULL ";
        readonly string path;

        public T3Reader(string home) : base(Tool.T3)
        {
            path = Path.Combine(home, @".t3\userdata\statev2.sqlite");
        }

        protected override IEnumerable<string> Files()
        {
            return new[] { path };
        }

        protected override void Read(ToolState state, long now, HashSet<string> starred, Programs programs)
        {
            using (Sqlite db = new Sqlite(path))
            {
                foreach (IDictionary<string, object> thread in db.Query(Threads + "ORDER BY t.updated_at DESC"))
                {
                    long at = Clock.Parse(Json.Str(thread, "updated_at"));
                    bool recent = now - at <= RecentMs;
                    // 从新到旧排的，后面的都更早。
                    if (state.UsedAt > 0 && !recent) break;
                    Add(state, thread, at, recent, db, now, programs);
                    if (recent) starred.Remove(Json.Str(thread, "thread_id"));
                }
                foreach (string id in starred)
                {
                    foreach (IDictionary<string, object> thread in db.Query(Threads + "AND t.thread_id = ?", id)) Add(state, thread, Clock.Parse(Json.Str(thread, "updated_at")), true, db, now, programs);
                }
            }
        }

        /// <summary>算进最近用它的时间，listed 时也列出来。</summary>
        void Add(ToolState state, IDictionary<string, object> thread, long at, bool listed, Sqlite db, long now, Programs programs)
        {
            string id = Json.Str(thread, "thread_id");
            IDictionary<string, object> payload = Json.ParseObject(Json.Str(thread, "payload_json"));
            if (Json.Str(Child(payload, "lineage"), "relationshipToParent") == "subagent") return;
            IDictionary<string, object> run = db.Query(
                "SELECT status, requested_at, completed_at FROM orchestration_v2_projection_runs WHERE thread_id = ? ORDER BY ordinal DESC LIMIT 1", id).FirstOrDefault();
            // 没有跑过的是从别的工具导入的。
            if (run == null) return;
            state.UsedAt = Math.Max(state.UsedAt, at);
            if (!listed) return;
            state.Rows.Add(Thread(id, thread, payload, run, db, now, programs));
            foreach (IDictionary<string, object> native in db.Query("SELECT payload_json FROM orchestration_v2_projection_provider_threads WHERE thread_id = ?", id))
            {
                string driven = Json.Str(Child(Json.ParseObject(Json.Str(native, "payload_json")), "nativeThreadRef"), "nativeId");
                if (driven != null) state.Drives.Add(driven);
            }
        }

        Row Thread(string id, IDictionary<string, object> thread, IDictionary<string, object> payload, IDictionary<string, object> run, Sqlite db, long now, Programs programs)
        {
            long startedAt = Clock.Parse(Json.Str(run, "requested_at")), completedAt = Clock.Parse(Json.Str(run, "completed_at"));
            Row row = NewRow(id, Json.Str(thread, "title"), Json.Str(thread, "workspace_root"), completedAt);
            if (completedAt == 0)
            {
                IDictionary<string, object> last = db.Query(
                    "SELECT type, status, updated_at, payload_json FROM orchestration_v2_projection_turn_items WHERE thread_id = ? ORDER BY ordinal DESC LIMIT 1", id).FirstOrDefault();
                long activeAt = last == null ? 0 : Clock.Parse(Json.Str(last, "updated_at"));
                string activity = last == null ? "正在思考" : Activity(Json.Str(last, "type"), Json.Str(last, "status"), Json.ParseObject(Json.Str(last, "payload_json")));
                IDictionary<string, object> request = db.Query(
                    "SELECT created_at FROM orchestration_v2_projection_runtime_requests WHERE thread_id = ? AND resolved_at IS NULL ORDER BY created_at DESC LIMIT 1", id).FirstOrDefault();
                if (request != null && programs.Since("T3 Code", startedAt)) Wait(row, Question(id, db), Clock.Parse(Json.Str(request, "created_at")));
                else Run(row, startedAt, activeAt, activity, "T3 Code", now, programs);
                return row;
            }
            IDictionary<string, object> said = db.Query(
                "SELECT payload_json FROM orchestration_v2_projection_messages WHERE thread_id = ? AND role = 'assistant' ORDER BY created_at DESC LIMIT 1", id).FirstOrDefault();
            if (said != null) row.Answer = OneLine(Json.Str(Json.ParseObject(Json.Str(said, "payload_json")), "text"));
            string viewed = Json.Str(payload, "lastVisitedAt");
            if (viewed == null || Clock.Parse(viewed) >= completedAt || now - completedAt > RecentMs) return row;
            string status = Json.Str(run, "status");
            if (status == "completed") row.Group = Group.Done;
            else if (status == "failed") row.Group = Group.Failed;
            return row;
        }

        static string Question(string id, Sqlite db)
        {
            IDictionary<string, object> asked = db.Query(
                "SELECT payload_json FROM orchestration_v2_projection_turn_items WHERE thread_id = ? AND type = 'user_input_request' ORDER BY ordinal DESC LIMIT 1", id).FirstOrDefault();
            return asked == null ? null : Json.Str(First(Json.ParseObject(Json.Str(asked, "payload_json")), "questions"), "question");
        }

        static string Activity(string type, string status, IDictionary<string, object> item)
        {
            object patterns;
            switch (type)
            {
                case "assistant_message": return OneLine(Json.Str(item, "text"));
                case "command_execution": return Doing(status, "运行命令：{0}", Json.Str(item, "input"));
                case "file_change": return Doing(status, "修改 {0}", FileName(Json.Str(item, "fileName")));
                case "file_search": return Doing(status, "搜索代码“{0}”", Json.Str(item, "pattern"));
                case "web_search":
                    item.TryGetValue("patterns", out patterns);
                    return Doing(status, "搜索“{0}”", patterns is List<object> ? ((List<object>)patterns).FirstOrDefault() as string : null);
                case "dynamic_tool": return Doing(status, "调用 {0}", Json.Str(item, "toolName"));
                case "subagent": return Doing(status, "交给子代理：{0}", Json.Str(item, "title"));
                default: return "正在思考";
            }
        }
    }

    /// <summary>
    /// 在自己的后台线程里看着别的工具的会话库，变了就重读，在界面线程上换掉 States 并通知。
    /// </summary>
    sealed class ToolSessions : IDisposable
    {
        /// <summary>多久看一次有没有变。只看文件的修改时间和大小，没变就不读。测试里调短。</summary>
        public static TimeSpan Every = TimeSpan.FromSeconds(2);

        readonly ToolReader[] readers;
        readonly Dispatcher dispatcher;
        readonly Action<string> note;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly HashSet<string> noted = new HashSet<string>();
        volatile string[] starred = new string[0];
        volatile Tool[] hidden = new Tool[0];

        /// <summary>每个工具最近一次读到的会话。</summary>
        public ToolState[] States { get; private set; }
        public event Action Changed;

        public ToolSessions(string home, Dispatcher dispatcher, Action<string> note)
        {
            readers = new ToolReader[] { new CodexReader(home), new AntigravityReader(home), new OpenCodeReader(home), new T3Reader(home) };
            this.dispatcher = dispatcher;
            this.note = note;
            States = readers.Select(reader => reader.State).ToArray();
        }

        /// <summary>关注了的会话，很久没动静也要列出来；没有勾上的工具不用跟着变，隔很久才读一次。</summary>
        public void Follow(IEnumerable<string> stars, IEnumerable<Tool> hidden)
        {
            starred = stars.ToArray();
            this.hidden = hidden.ToArray();
        }

        /// <summary>在调用的线程上读一遍。只在 Start 之前用。</summary>
        public void Read()
        {
            Look();
            States = readers.Select(reader => reader.State).ToArray();
        }

        public void Start()
        {
            Thread thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal;
            thread.Start();
        }

        public void Dispose()
        {
            stop.Set();
        }

        void Run()
        {
            while (!stop.WaitOne(Every))
            {
                if (!Look()) continue;
                ToolState[] states = readers.Select(reader => reader.State).ToArray();
                dispatcher.BeginInvoke(new Action(() =>
                {
                    States = states;
                    if (Changed != null) Changed();
                }));
            }
        }

        bool Look()
        {
            bool changed = false;
            using (Programs programs = new Programs())
            {
                foreach (ToolReader reader in readers)
                {
                    long now = Clock.Now();
                    try { changed |= reader.Refresh(now, starred, !hidden.Contains(reader.State.Tool), programs); }
                    catch (Exception e)
                    {
                        // 那些工具升级时会改库的结构，也可能正锁着库。这里不接住，整个窗口都会退出。
                        changed |= reader.Fail(now);
                        if (noted.Add(e.Message)) note("读 " + Tools.Name(reader.State.Tool) + " 的会话时出错：" + e);
                    }
                }
            }
            return changed;
        }
    }
}
