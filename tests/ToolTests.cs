using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>读别的工具的会话、用量和额度。它们的库和记录都是照着真的结构现建的，只使用调用方的测试目录，不碰这台电脑上真的。</summary>
    static class ToolTests
    {
        const long Minute = 60000, Hour = 60 * Minute, Day = 24 * Hour;
        /// <summary>整秒：有的库里时间只记到秒。</summary>
        static readonly long now = Clock.Now() / 1000 * 1000;
        static int assertions;

        [STAThread]
        public static int Main(string[] args)
        {
            // 和窗口的 Main 一样放开长路径。
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            // 测试里把自己复制成 agy.exe，读额度时窗口运行的就是它。
            if (args.Length == 2 && args[0] == "usage" && args[1] == "--json") return FakeAgy();
            // 窗口每隔几秒看要不要另开一个进程数每天的 token，开的也是它自己（Program.CountDays）。
            if (args[0] == "--count-days") return DayCounter.Run(Options.Parse(args));
            try
            {
                string root = Path.GetFullPath(args[0]);
                CodexSessions(Path.Combine(root, "codex"));
                OpenCodeSessions(Path.Combine(root, "opencode"));
                OpenCodeTokens(Path.Combine(root, "opencode-usage"));
                AntigravitySessions(Path.Combine(root, "antigravity"));
                T3Sessions(Path.Combine(root, "t3"));
                OneToolFails(Path.Combine(root, "fails"));
                LogStaysSmall(Path.Combine(root, "log"));
                OpenPrograms();
                Openers(root);
                QuotaTexts();
                ReadsQuotas(Path.Combine(root, "quota"));
                AsksAfterUse(Path.Combine(root, "asks"));
                WithoutClaude(Path.Combine(root, "alone"));
                Console.WriteLine("Tools: " + assertions + " assertions passed");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        static void CodexSessions(string home)
        {
            string dir = Path.Combine(home, ".codex");
            // 升级后换了文件名，旧的还留着：10 比 9 新。
            using (Database old = new Database(Path.Combine(dir, "state_9.sqlite"))) old.Run("CREATE TABLE threads (id TEXT)");
            using (Database threads = new Database(Path.Combine(dir, "state_10.sqlite")))
            using (Database history = new Database(Path.Combine(dir, "thread_history_1.sqlite")))
            using (Database settings = new Database(Path.Combine(dir, ".codex-global-state.sqlite")))
            {
                threads.Run("PRAGMA journal_mode = WAL; CREATE TABLE threads (id TEXT, name TEXT, title TEXT, preview TEXT, cwd TEXT, updated_at_ms INTEGER, archived INTEGER, attached_thread_parent_id TEXT, source TEXT)");
                history.Run("CREATE TABLE thread_turns (thread_id TEXT, rollout_ordinal INTEGER, status TEXT, error_json TEXT, started_at INTEGER, completed_at INTEGER);" +
                    "CREATE TABLE thread_items (thread_id TEXT, rollout_ordinal INTEGER, item_type TEXT, item_json TEXT, created_at_ms INTEGER)");
                settings.Run("CREATE TABLE settings (scope TEXT, key TEXT, value TEXT)");
                settings.Insert("settings", "scope", "global", "key", "electron-thread-read-state-v1", "value", "{\"unreadByIdentity\":{\"某个账号\":{\"local\":[\"done\"]}}}");

                Action<string, long, string> thread = (id, ago, more) =>
                    threads.Run("INSERT INTO threads VALUES ('" + id + "', NULL, '标题 " + id + "', '第一句话', 'D:\\code\\" + id + "', " + (now - ago) + ", 0, NULL, 'vscode'); " + more);
                Action<string, string, long, long> turn = (id, status, startedAgo, completedAgo) =>
                    history.Insert("thread_turns", "thread_id", id, "rollout_ordinal", 1L, "status", status, "started_at", (now - startedAgo) / 1000, "completed_at", completedAgo < 0 ? null : (object)((now - completedAgo) / 1000),
                        "error_json", status == "failed" ? "{\"message\":\"流量用完了\"}" : null);
                int ordinal = 0;
                Action<string, string, long, string> item = (id, type, ago, json) =>
                    history.Insert("thread_items", "thread_id", id, "rollout_ordinal", (long)++ordinal, "item_type", type, "item_json", json, "created_at_ms", now - ago);

                thread("running", Minute, "");
                turn("running", "inProgress", 10 * Minute, -1);
                item("running", "agentMessage", 2 * Minute, "{\"text\":\"我先看看\"}");
                item("running", "commandExecution", Minute, "{\"status\":\"inProgress\",\"command\":\"pwsh -c x\",\"commandActions\":[{\"type\":\"unknown\",\"command\":\"npm test\"}]}");
                thread("asked", 5 * Minute, "UPDATE threads SET name = '改过的名字' WHERE id = 'asked'");
                turn("asked", "completed", 9 * Minute, 5 * Minute);
                item("asked", "agentMessage", 6 * Minute, "{\"text\":\"两种办法\",\"questions\":[{\"title\":\"用哪种办法？\"}]}");
                thread("answered", 4 * Minute, "");
                turn("answered", "completed", 9 * Minute, 4 * Minute);
                item("answered", "agentMessage", 6 * Minute, "{\"text\":\"两种办法\",\"questions\":[{\"title\":\"用哪种办法？\"}]}");
                item("answered", "userMessage", 5 * Minute, "{}");
                item("answered", "agentMessage", 4 * Minute, "{\"text\":\"**改好了**，`a.cs` 里\\n第二行\"}");
                thread("done", 7 * Minute, "");
                turn("done", "completed", 9 * Minute, 7 * Minute);
                thread("failed", 8 * Minute, "");
                turn("failed", "failed", 9 * Minute, 8 * Minute);
                thread("quiet", 2 * Hour, "");
                turn("quiet", "inProgress", 3 * Hour, -1);
                thread("old", 30 * Hour, "");
                turn("old", "failed", 31 * Hour, 30 * Hour);
                thread("archived", Minute, "UPDATE threads SET archived = 1 WHERE id = 'archived'");
                thread("child", Minute, "UPDATE threads SET attached_thread_parent_id = 'done' WHERE id = 'child'");
                thread("script", Minute, "UPDATE threads SET source = 'exec' WHERE id = 'script'");
                thread("empty", Minute, "UPDATE threads SET preview = '' WHERE id = 'empty'");

                CodexReader reader = new CodexReader(home);
                Open open = new Open { { "codex", now - Day } };
                Check(reader.Refresh(now, new string[0], true, open), "第一次读");
                Equal(Groups(reader), "answered:Stopped asked:Waiting done:Done failed:Failed quiet:Stopped running:Running", "24 小时内的，子代理的、归档的、脚本开的和没说过话的不列");
                Row row = Find(reader, "codex:running");
                Equal(row.Title + "|" + row.Project + "|" + row.Activity, "标题 running|running|正在运行命令：npm test", "运行中的写出正在做什么");
                Check(row.RunningSince == now - 10 * Minute && !row.CanStop && !row.WasRunning(true), "用这一轮开始的时间排，不能从窗口停，也不受 Claude 停更影响");
                row = Find(reader, "codex:asked");
                Equal(row.Title + "|" + row.Answer + "|" + row.LastActivityAt, "改过的名字|用哪种办法？|" + (now - 6 * Minute), "问了问题还没回答，就是在等你");
                Equal(Find(reader, "codex:answered").Answer, "改好了，a.cs 里", "回复的第一行，去掉 Markdown 记号");
                Equal(Find(reader, "codex:failed").Answer, "流量用完了", "出错时写原因");
                Equal(reader.State.UsedAt, now - Minute, "最近一次用它的时间");

                Check(!reader.Refresh(now + 1000, new string[0], true, open), "库没变就不重读");
                // 程序开着时，新写的都在 -wal 里。
                threads.Run("UPDATE threads SET title = '新标题' WHERE id = 'running'");
                Check(reader.Refresh(now + 2000, new string[0], true, open) && Find(reader, "codex:running").Title == "新标题", "写进 -wal 的也看得到");
                Check(reader.Refresh(now + 2000, new[] { "codex:old", "a" }, true, open) && Find(reader, "codex:old").Group == Group.Stopped, "关注了的再久也列，太久以前的失败不再提醒");
                Check(reader.Refresh(now + 40000, new[] { "codex:old", "a" }, true, new Open()) && Find(reader, "codex:running").Group == Group.Stopped, "库没变也半分钟重看一次：程序关了就不再当它在运行");
                reader.Refresh(now + 80000, new string[0], true, new Open { { "codex", now - Minute } });
                Equal(Find(reader, "codex:running").Group, Group.Stopped, "程序是这一轮开始以后才开的，说明中途断过");
            }
        }

        static void OpenCodeSessions(string home)
        {
            using (Database db = OpenCode(home))
            {
                Action<string, string, long?, long?, string> session = (id, parent, busyAgo, idleAgo, outcome) =>
                    db.Insert("session_v2", "id", id, "parent_id", parent, "directory", "D:/code/app/.claude/worktrees/x", "title", "标题 " + id, "time_updated", now - Minute,
                        "time_busy", busyAgo.HasValue ? now - busyAgo.Value : (object)null, "time_idle", idleAgo.HasValue ? now - idleAgo.Value : (object)null, "idle_outcome", outcome);
                long seq = 0;
                Action<string, string, string, string> part = (id, type, message, data) =>
                {
                    db.Insert("session_message", "id", "m" + ++seq, "session_id", id, "type", "assistant", "seq", seq, "time_created", now, "data", message);
                    db.Insert("session_part", "message_id", "m" + seq, "type", type, "ordinal", 1L, "data", data, "time_updated", now - 2 * Minute);
                };
                session("running", null, 5 * Minute, 9 * Minute, "succeeded");
                part("running", "text", "{}", "{\"text\":\"先读一下\"}");
                part("running", "tool", "{}", "{\"name\":\"read\",\"state\":{\"status\":\"completed\",\"input\":{\"path\":\"D:\\\\code\\\\app\\\\README.md\"}}}");
                session("asked", null, 5 * Minute, null, null);
                part("asked", "tool", "{}", "{\"name\":\"question\",\"state\":{\"status\":\"running\",\"input\":{\"questions\":[{\"question\":\"删掉旧的吗？\"}]}}}");
                session("done", null, 9 * Minute, 3 * Minute, "succeeded");
                part("done", "text", "{}", "{\"text\":\"都改完了\"}");
                session("viewed", null, 9 * Minute, 3 * Minute, "succeeded");
                db.Run("UPDATE session_v2 SET time_viewed = " + now + " WHERE id = 'viewed'");
                session("failed", null, 9 * Minute, 3 * Minute, "failed");
                part("failed", "text", "{\"error\":{\"message\":\"连不上服务器\"}}", "{\"text\":\"开始\"}");
                session("child", "done", 5 * Minute, null, null);

                OpenCodeReader reader = new OpenCodeReader(home);
                reader.Refresh(now, new string[0], true, new Open { { "opencode", now - Hour } });
                Equal(Groups(reader), "asked:Waiting done:Done failed:Failed running:Running viewed:Stopped", "停下以后没打开看过的是完成");
                Row row = Find(reader, "opencode:running");
                Equal(row.Activity + "|" + row.Project, "已读 README.md|app", "运行中的写出刚做了什么；工作树写原来的项目名");
                Equal(Find(reader, "opencode:asked").Answer, "删掉旧的吗？", "在等你时写它问的问题");
                Equal(Find(reader, "opencode:done").Answer, "都改完了", "做完的写最后的回复");
                Equal(Find(reader, "opencode:failed").Answer, "连不上服务器", "出错时写原因");
                reader.Refresh(now + Minute, new string[0], true, new Open());
                Equal(Find(reader, "opencode:asked").Group, Group.Stopped, "程序关了，问的问题也没法回答了");
            }
        }

        static void OpenCodeTokens(string home)
        {
            DateTime today = DateTime.Today;
            using (Database db = OpenCode(home))
            {
                Action<string, DateTime, DateTime?, string> request = (id, created, completed, tokens) =>
                    db.Insert("session_message", "id", id, "session_id", "s", "type", id == "compact" ? "compaction" : id == "user" ? "user" : "assistant", "seq", 1L, "time_created", Clock.At(created.ToUniversalTime()),
                        "data", "{\"time\":{" + (completed.HasValue ? "\"completed\":" + Clock.At(completed.Value.ToUniversalTime()) : "") + "}" + (tokens == null ? "" : ",\"tokens\":" + tokens) + "}");
                Func<long, string> used = read => "{\"input\":1,\"output\":2,\"reasoning\":3,\"cache\":{\"read\":" + read + ",\"write\":4}}";
                request("yesterday", today.AddHours(-3), today.AddHours(-3).AddMinutes(1), used(5000000));
                request("late", today.AddMinutes(-2), today.AddMinutes(1), used(100));
                request("compact", today.AddHours(1), today.AddHours(1).AddMinutes(1), used(20));
                request("user", today.AddHours(1), today.AddHours(1), used(7000));
                request("unfinished", today.AddHours(2), null, null);
                request("next", today.AddHours(3), today.AddHours(3).AddMinutes(1), used(3));

                UsageMeter meter = new UsageMeter(new[] { new OpenCodeUsage(home) }, Dispatcher.CurrentDispatcher, text => { throw new Exception(text); });
                Func<Usage> count = () => meter.Count(today.AddHours(4))[(int)Tool.OpenCode];
                Usage usage = count();
                Equal(usage.CacheRead, 100 + 20 + 3, "按做完的时间算是哪一天，压缩会话的那次也算");
                Equal(usage.Input + "," + usage.CacheWrite + "," + usage.Output, "3,12,15", "输出里含思考的");
                Equal(count().Total, usage.Total, "库没变时不重复算");
                db.Run("UPDATE session_message SET data = '{\"time\":{\"completed\":" + Clock.At(today.AddHours(3).AddMinutes(30).ToUniversalTime()) + "},\"tokens\":" + used(4000) + "}' WHERE id = 'unfinished'");
                Equal(count().CacheRead, 4123, "先发出的后做完，也不会漏");

                request("interrupted", today.AddHours(3).AddMinutes(1), null, null);
                for (int i = 0; i < 20; i++) request("r" + i, today.AddHours(3).AddMinutes(2 + i), today.AddHours(3).AddMinutes(2 + i), used(1));
                int given = 0;
                UsageSource source = new OpenCodeUsage(home);
                Action again = () => source.Read(today, record => given++, text => { throw new Exception(text); });
                again();
                Equal(given, 4 + 20, "头一次从零点读起");
                request("last", today.AddHours(3).AddMinutes(40), today.AddHours(3).AddMinutes(40), used(1));
                given = 0;
                again();
                Equal(given, 2, "中断了的请求一直没有结果，后面的也不用每次都重读");
                DayCounter.Fill(UsageDays.In(home), new OpenCodeUsage(home), today, text => { throw new Exception(text); });
                Equal(UsageDays.Load(UsageDays.In(home)).On(today.AddDays(-1))[(int)Tool.OpenCode], 5000010, "昨天的只算昨天做完的");
            }
        }

        const string Summaries = "CREATE TABLE conversation_summaries (conversation_id TEXT, title TEXT, preview TEXT, status TEXT, source TEXT, workspace_uris TEXT, last_modified_time TEXT, last_user_input_time TEXT, has_waiting_steps INTEGER, parent_conversation_id TEXT)";

        static void AntigravitySessions(string home)
        {
            string desktop = Path.Combine(home, @".gemini\antigravity"), terminal = Path.Combine(home, @".gemini\antigravity-cli");
            using (Database app = new Database(Path.Combine(desktop, "conversation_summaries.db")))
            using (Database cli = new Database(Path.Combine(terminal, "conversation_summaries.db")))
            {
                app.Run(Summaries);
                cli.Run(Summaries);
                Action<Database, string, string, long, long, string> add = (db, id, status, ago, inputAgo, more) =>
                    db.Run("INSERT INTO conversation_summaries VALUES ('" + id + "', '标题 " + id + "', '', 'CASCADE_RUN_STATUS_" + status + "', '', '[\"file:///d%3A/code/my%20app\"]', '" + Iso(now - ago) + "', '" + Iso(now - inputAgo) + "', 0, ''); " + more);
                add(app, "running", "RUNNING", Minute, 5 * Minute, "");
                add(app, "waiting", "RUNNING", Minute, 5 * Minute, "UPDATE conversation_summaries SET has_waiting_steps = 1 WHERE conversation_id = 'waiting'");
                add(app, "unseen", "IDLE", 3 * Minute, 5 * Minute, "");
                add(app, "seen", "IDLE", 3 * Minute, 5 * Minute, "");
                add(app, "mirrored", "IDLE", Minute, Minute, "UPDATE conversation_summaries SET source = 'CORTEX_TRAJECTORY_SOURCE_CLI' WHERE conversation_id = 'mirrored'");
                add(app, "child", "IDLE", Minute, Minute, "UPDATE conversation_summaries SET parent_conversation_id = 'seen' WHERE conversation_id = 'child'");
                add(app, "broken", "IDLE", Minute, Minute, "UPDATE conversation_summaries SET last_modified_time = '0001-01-01T00:00:00Z' WHERE conversation_id = 'broken'");
                Directory.CreateDirectory(Path.Combine(desktop, "annotations"));
                Annotate(desktop, "unseen", now - 4 * Minute);
                Annotate(desktop, "seen", now - Minute);
                // 命令行里手打的，和脚本用 agy -p 开的。
                add(cli, "typed", "IDLE", 2 * Minute, 5 * Minute, "");
                add(cli, "script", "IDLE", Minute / 2, 20 * Minute, "");
                File.WriteAllText(Path.Combine(terminal, "history.jsonl"), "{\"timestamp\":" + (now - 5 * Minute + 900) + ",\"display\":\"x\"}\n");

                AntigravityReader reader = new AntigravityReader(home);
                reader.Refresh(now, new string[0], true, new Open { { "antigravity", now - Hour } });
                Equal(Groups(reader), "running:Running seen:Stopped typed:Stopped unseen:Done waiting:Waiting", "子代理的、脚本开的和时间坏掉的不列，两个库里都有的只列一次");
                Row row = Find(reader, "antigravity:running");
                Equal(row.Folder + "|" + row.Project + "|" + row.InTerminal, "d:\\code\\my app|my app|False", "目录从链接里解出来");
                Check(Find(reader, "antigravity:typed").InTerminal, "命令行里开的，要回命令行里打开");
                Equal(reader.State.UsedAt, now - Minute / 2, "脚本开的不列，但也用掉了额度，算用过它");
                using (Database borrowed = new Database(Path.Combine(home, @".t3\userdata\providers\antigravity\5f1c\antigravity-acp\conversation_summaries.db")))
                {
                    borrowed.Run(Summaries);
                    add(borrowed, "borrowed", "IDLE", 5000, 5000, "");
                }
                string listed = Groups(reader);
                reader.Refresh(now, new string[0], true, new Open { { "antigravity", now - Hour } });
                Equal(Groups(reader) + "|" + (now - reader.State.UsedAt), listed + "|5000", "T3 Code 开的由 T3 Code 那边列，这里只算用过");
            }
        }

        static void T3Sessions(string home)
        {
            using (Database db = new Database(Path.Combine(home, @".t3\userdata\statev2.sqlite")))
            {
                db.Run("CREATE TABLE orchestration_v2_projection_threads (thread_id TEXT, project_id TEXT, title TEXT, updated_at TEXT, payload_json TEXT, archived_at TEXT, deleted_at TEXT);" +
                    "CREATE TABLE projection_projects (project_id TEXT, workspace_root TEXT);" +
                    "CREATE TABLE orchestration_v2_projection_runs (thread_id TEXT, ordinal INTEGER, status TEXT, requested_at TEXT, completed_at TEXT);" +
                    "CREATE TABLE orchestration_v2_projection_turn_items (thread_id TEXT, ordinal INTEGER, type TEXT, status TEXT, updated_at TEXT, payload_json TEXT);" +
                    "CREATE TABLE orchestration_v2_projection_runtime_requests (thread_id TEXT, created_at TEXT, resolved_at TEXT);" +
                    "CREATE TABLE orchestration_v2_projection_messages (thread_id TEXT, role TEXT, created_at TEXT, payload_json TEXT);" +
                    "CREATE TABLE orchestration_v2_projection_provider_threads (thread_id TEXT, payload_json TEXT);" +
                    "INSERT INTO projection_projects VALUES ('p', 'D:\\code\\shop')");
                Action<string, string, long, string> thread = (id, status, completedAgo, payload) =>
                {
                    db.Insert("orchestration_v2_projection_threads", "thread_id", id, "project_id", "p", "title", "标题 " + id, "updated_at", Iso(now - Minute), "payload_json", payload);
                    if (status == null) return;
                    db.Insert("orchestration_v2_projection_runs", "thread_id", id, "ordinal", 1L, "status", status, "requested_at", Iso(now - 9 * Minute), "completed_at", completedAgo < 0 ? null : Iso(now - completedAgo));
                };
                thread("running", "running", -1, "{}");
                db.Insert("orchestration_v2_projection_turn_items", "thread_id", "running", "ordinal", 1L, "type", "command_execution", "status", "completed", "updated_at", Iso(now - Minute), "payload_json", "{\"input\":\"npm run build\"}");
                db.Insert("orchestration_v2_projection_provider_threads", "thread_id", "running", "payload_json", "{\"nativeThreadRef\":{\"nativeId\":\"driven\"}}");
                thread("asked", "running", -1, "{}");
                db.Insert("orchestration_v2_projection_turn_items", "thread_id", "asked", "ordinal", 1L, "type", "user_input_request", "status", "running", "updated_at", Iso(now - Minute), "payload_json", "{\"questions\":[{\"question\":\"发布吗？\"}]}");
                db.Insert("orchestration_v2_projection_runtime_requests", "thread_id", "asked", "created_at", Iso(now - 2 * Minute));
                thread("done", "completed", 3 * Minute, "{\"lastVisitedAt\":\"" + Iso(now - 5 * Minute) + "\"}");
                db.Insert("orchestration_v2_projection_messages", "thread_id", "done", "role", "assistant", "created_at", Iso(now), "payload_json", "{\"text\":\"改完了\"}");
                thread("viewed", "completed", 3 * Minute, "{\"lastVisitedAt\":\"" + Iso(now - Minute) + "\"}");
                thread("child", "completed", 3 * Minute, "{\"lineage\":{\"relationshipToParent\":\"subagent\"}}");
                thread("imported", null, 0, "{}");
                thread("old", "completed", 3 * Day, "{\"lastVisitedAt\":\"" + Iso(now) + "\"}");
                thread("older", "completed", 3 * Day, "{\"lastVisitedAt\":\"" + Iso(now) + "\"}");
                db.Run("UPDATE orchestration_v2_projection_threads SET updated_at = '" + Iso(now - 3 * Day) + "' WHERE thread_id LIKE 'old%'");

                T3Reader reader = new T3Reader(home);
                reader.Refresh(now, new[] { "t3:older", "t3:done", "codex:old" }, true, new Open { { "T3 Code", now - Hour } });
                Equal(Groups(reader), "asked:Waiting done:Done older:Stopped running:Running viewed:Stopped", "关注了的，过了 24 小时也列出来，列一次");
                reader.Refresh(now, new string[0], true, new Open { { "T3 Code", now - Hour } });
                Equal(Groups(reader), "asked:Waiting done:Done running:Running viewed:Stopped", "子代理的和从别处导入、没跑过的不列");
                Equal(Find(reader, "t3:running").Activity + "|" + Find(reader, "t3:running").Project, "已运行命令：npm run build|shop", "运行中的写出刚做了什么");
                Equal(Find(reader, "t3:asked").Answer + "|" + Find(reader, "t3:done").Answer, "发布吗？|改完了", "在等你的写问题，做完的写回复");

                ToolState codex = new ToolState { Tool = Tool.Codex, UsedAt = now, Rows = { new Row { Tool = Tool.Codex, Id = "codex:driven" }, new Row { Tool = Tool.Codex, Id = "codex:mine" } } };
                Settings settings = new Settings();
                Func<string> shown = () => string.Join(" ", ToolState.Merge(new[] { codex, reader.State }, settings, now).Select(row => row.Id));
                Equal(shown(), "codex:driven codex:mine", "T3 Code 默认不显示，它在 Codex 里开的那个照常显示");
                settings.Chosen[Tool.T3] = true;
                Check(!shown().Contains("codex:driven") && shown().Contains("codex:mine") && shown().Contains("t3:running"), "勾上 T3 Code 后，同一个会话只留它那边的一行");
                settings.Chosen[Tool.Codex] = false;
                Check(!shown().Contains("codex:"), "去掉勾的不显示");
                codex.UsedAt = now - 31 * Day;
                settings.Chosen.Clear();
                Equal(shown(), "", "一个月没用过的默认不显示");
            }
        }

        /// <summary>一个工具的库坏了或者改了结构，别的照样读，原因只记一次。</summary>
        static void OneToolFails(string home)
        {
            using (Database db = OpenCode(home))
            {
                db.Insert("session_v2", "id", "ok", "directory", "D:/code/app", "title", "照常", "time_updated", now, "time_busy", now - Minute, "time_idle", now);
            }
            string path = Path.Combine(home, @".t3\userdata\statev2.sqlite");
            using (Database db = new Database(path)) db.Run("CREATE TABLE something_else (id TEXT)");
            List<string> notes = new List<string>();
            using (ToolSessions sessions = new ToolSessions(home, Dispatcher.CurrentDispatcher, notes.Add))
            {
                Equal(sessions.States.Sum(state => state.Rows.Count), 0, "读之前是空的");
                sessions.Read();
                sessions.Read();
                Equal(sessions.States.Single(state => state.Tool == Tool.OpenCode).Rows.Single().Id, "opencode:ok", "别的工具照样读");
                Check(notes.Count == 1 && notes[0].Contains("T3 Code"), "原因只记一次：" + string.Join("；", notes));

                ToolSessions.Every = TimeSpan.FromMilliseconds(30);
                int changes = 0;
                sessions.Changed += delegate { changes++; };
                sessions.Start();
                using (Database db = new Database(OpenCodeReader.Database(home))) db.Run("UPDATE session_v2 SET title = '改了'");
                Until(() => changes > 0, "库变了会通知");
                Equal(sessions.States.Single(state => state.Tool == Tool.OpenCode).Rows.Single().Title, "改了", "换上新读到的");
            }

            Sometimes busy = new Sometimes(path);
            Func<long, bool, string> after = (seconds, shown) => busy.Try(now + seconds * 1000, shown) + busy.Reads;
            Equal(after(0, true) + after(2, true), "读了1没读1", "没变就不重读");
            busy.Fails = true;
            Equal(after(30, true) + after(32, true) + after(34, true) + after(60, true) + after(62, true), "没成2没成3没读3没读3没成4", "头一次没读成马上再试，连着不成就半分钟试一次");
            File.AppendAllText(path, " ");
            Equal(after(64, true) + after(66, true), "没成5没读5", "库变了也再试一次");
            busy.Fails = false;
            Equal(after(94, true) + after(96, true), "读了6没读6", "读成以后照旧");
            File.AppendAllText(path, " ");
            Equal(after(98, false) + after(600, false) + after(602, true), "没读6没读6读了7", "没有勾上的，变了也不读；勾上马上读");
            Equal(after(1201, false) + after(1202, false), "没读7读了8", "没有勾上的十分钟读一次");

            ToolReader reader = new OpenCodeReader(home);
            reader.Refresh(now, new string[0], true, new Open());
            Check(!reader.Fail(now + 30000) && reader.State.Rows.Count == 1, "偶尔读不成时先留着上次的");
            Check(reader.Fail(now + 90000) && reader.State.Rows.Count == 0 && reader.State.UsedAt == now, "一直读不成就不再显示，但还记得用过它");
            Equal(new ToolSessions(Path.Combine(home, "没有"), Dispatcher.CurrentDispatcher, notes.Add).States.Sum(state => state.UsedAt), 0, "没装的工具当作没用过");
        }

        /// <summary>每次刷新都出的错，日志里只写一次。</summary>
        static void LogStaysSmall(string dir)
        {
            for (int i = 0; i < 600; i++)
            {
                Log.Write(dir, "刷新界面时出错");
                Log.Write(dir, "读不了第 " + i + " 个文件");
            }
            string[] lines = File.ReadAllLines(Path.Combine(dir, @"window\window.log"));
            Check(lines.Length == 500 && lines.Count(line => line.EndsWith("刷新界面时出错")) == 1, "同一句只写一次，一共不超过 500 条");
        }

        /// <summary>只数读了几次、想让它读不成就读不成的工具。</summary>
        sealed class Sometimes : ToolReader
        {
            readonly string path;
            public bool Fails;
            public int Reads;

            public Sometimes(string path) : base(Tool.T3)
            {
                this.path = path;
            }

            protected override IEnumerable<string> Files() { return new[] { path }; }

            protected override void Read(ToolState state, long now, HashSet<string> starred, Programs programs)
            {
                Reads++;
                if (Fails) throw new IOException("库正忙");
            }

            public string Try(long at, bool shown)
            {
                try { return Refresh(at, new string[0], shown, new Open()) ? "读了" : "没读"; }
                catch (IOException)
                {
                    Fail(at);
                    return "没成";
                }
            }
        }

        static void OpenPrograms()
        {
            using (Programs programs = new Programs())
            using (Process self = Process.GetCurrentProcess())
            {
                Check(programs.Since(self.ProcessName, Clock.Now()), "看得到开着的程序");
                Check(!programs.Since(self.ProcessName, Clock.Now() - Day * 365), "它那时候还没启动");
                Check(!programs.Since("没有这样的程序", Clock.Now()), "没开的看不到");
            }
        }

        static void Openers(string folder)
        {
            Equal(Tools.Opener(new Row { Id = "x", Link = "claude://session/x" }).FileName, "claude://session/x", "Claude 用应用给的链接");
            Check(Tools.Opener(new Row { Id = "x", Link = "file:///c:/windows/system32/calc.exe" }) == null && Tools.Opener(new Row { Id = "x" }) == null, "别的链接不打开");
            Check(Tools.Opener(new Row { Tool = Tool.Codex, Id = "codex:a & calc" }) == null, "id 里有别的字符时不拼进命令");
            string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            ProcessStartInfo codex = Tools.Opener(new Row { Tool = Tool.Codex, Id = "codex:0199-a", Folder = folder }), openCode = Tools.Opener(new Row { Tool = Tool.OpenCode, Id = "opencode:ses_1", Folder = folder });
            Check(codex.FileName == "codex://threads/0199-a" || codex.FileName == cmd && codex.Arguments == "/k codex resume 0199-a", "Codex 直达会话，没装桌面版时用命令行");
            Check(openCode.FileName == "opencode://session/ses_1" || openCode.FileName == cmd && openCode.Arguments == "/k opencode --session ses_1", "OpenCode 也是");
            Row typed = new Row { Tool = Tool.Antigravity, Id = "antigravity:c1", InTerminal = true, Folder = folder };
            Equal(Tools.Opener(typed).Arguments + "|" + Tools.Opener(typed).WorkingDirectory, "/k agy --conversation c1|" + folder, "命令行里开的，在它的目录里接着用");
            Equal(Tools.Opener(typed).FileName, cmd, "写全路径，不会启动那个目录里同名的程序");
            typed.Folder = Path.Combine(folder, "已经删掉的目录");
            Equal(Tools.Opener(typed).WorkingDirectory, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "目录没了就用用户目录");
            Check(Tools.Direct(typed) && !Tools.Direct(new Row { Tool = Tool.Antigravity }) && !Tools.Direct(new Row { Tool = Tool.T3 }), "Antigravity 桌面版和 T3 Code 只能打开程序");
            Equal(Tools.OpenText(new Row { Tool = Tool.T3 }) + "|" + Tools.OpenText(typed), "打开 T3 Code|打开会话", "按钮上写明打开的是什么");
        }

        static void QuotaTexts()
        {
            long at = Clock.At(new DateTime(2026, 12, 24, 14, 0, 0, DateTimeKind.Local).ToUniversalTime());
            Func<double, long, QuotaLine> line = (left, wait) => new QuotaLine { Name = "本周", Left = left, ResetsAt = at + wait };
            Func<long, string> resets = wait => line(1, wait).Resets(at, false) + "|" + line(1, wait).Resets(at, true);
            Equal(resets(2 * Hour + 40 * Minute), "16:40|16:40", "半天以内写几点");
            Equal(resets(3 * Day + 19 * Hour), "周一 09:00|周一", "一周以内写周几");
            Equal(resets(10 * Day), "1 月 3 日|1/3", "再远写日期");
            Equal(resets(0), "|", "已经恢复了就不写");
            Equal(new QuotaLine { ResetsAt = 0 }.Resets(at, false), "", "没有给时间就不写");
            Check(line(0.15, Hour).IsLow(at) && !line(0.16, Hour).IsLow(at) && !line(0, -1).IsLow(at) && line(0, -1).Percent(at) == 100, "剩 15% 以内算快用完，过了恢复的时间就是满的");
            Equal(ToolQuota.Span(300) + "|" + ToolQuota.Span(7 * 24 * 60) + "|" + ToolQuota.Span(30 * 24 * 60), "5 小时|本周|30 天", "多长一档怎么叫");
        }

        static void ReadsQuotas(string root)
        {
            string home = Path.Combine(root, "home"), asked = InstallAgy(home);
            List<string> notes = new List<string>();
            long usedAt = 0;
            Func<Quotas> start = () => new Quotas(root, home, null, () => usedAt, Dispatcher.CurrentDispatcher, notes.Add);
            Func<Quotas, string> all = q => ToolQuota.Describe(q.Current.ToList(), now);
            Quotas quotas = start();
            Check(!quotas.Look() && !quotas.Current.Any(), "什么都没有时是空的");
            foreach (string bad in new[] { "", "[]", "\0\0\0", "{\"version\":1", "{\"a\":\"\\uZZZZ\"}" })
            {
                File.WriteAllText(Path.Combine(root, "quota.json"), bad);
                File.WriteAllText(Path.Combine(root, "quota-antigravity.json"), bad);
                quotas = start();
                Check(!quotas.Look() && !quotas.Current.Any(), "存的文件坏了，当作没有");
            }
            File.Delete(Path.Combine(root, "quota-antigravity.json"));
            quotas = start();
            Json.WriteAtomic(Path.Combine(root, "quota.json"), "{\"version\":1,\"at\":5,\"windows\":[{\"label\":\"5-hour limit\",\"percentUsed\":16,\"resetsAt\":null},"
                + "{\"label\":\"Weekly · all models\",\"percentUsed\":65.4,\"resetsAt\":null},{\"label\":\"Weekly · Fable\",\"percentUsed\":120,\"resetsAt\":null},{\"label\":\"Something new\",\"percentUsed\":1,\"resetsAt\":null}]}");
            Check(quotas.Look() && !quotas.Look(), "插件写了新的才换");
            Equal(all(quotas), "Claude 5 小时剩 84% |Claude 本周剩 35% |Claude 本周 Fable剩 0% |Claude Something new剩 99% ", "英文名字换成中文，不认识的照写");
            Equal(quotas.Current.Single().Tightest(now).Name, "本周 Fable", "剩得最少的一档");

            long at = Clock.Now();
            quotas.Ask(at);
            Pump(100);
            Check(!File.Exists(asked), "没用过 Antigravity 就不去问");
            usedAt = at;
            int changes = 0;
            quotas.Changed += () => changes++;
            quotas.Ask(at);
            Until(() => changes == 1, "用过以后去问，问到了通知");
            Func<long, string> shown = when => string.Join("|", quotas.Current.Last().Shown(when).Select(l => l.Name + " " + l.Percent(when) + (l.ResetsAt > now + Day ? " 本周" : "")));
            Equal(shown(now), "Gemini 40|Claude/GPT 65 本周", "每组写剩得少的一档");
            Equal(shown(now + 4 * Hour), "Gemini 91 本周|Claude/GPT 65 本周", "5 小时的恢复了就换成本周的，不写着 100%");
            Equal(shown(now + 7 * Day), "Gemini 100 本周|Claude/GPT 100 本周", "都恢复了才是满的");
            Check(ToolQuota.Describe(quotas.Current.ToList(), now) != ToolQuota.Describe(quotas.Current.ToList(), now + 4 * Hour), "换了一档要重排");
            Equal(File.ReadAllText(asked + "-home"), Path.Combine(root, "agy-home") + " 0", "给它一个空的用户目录，它就不会把用户配置的 MCP 服务都开起来");
            quotas.Ask(at + Hour);
            Pump(300);
            Equal(File.ReadAllText(asked), "1", "问过以后没再用，就不再问");
            usedAt = at + Minute;
            quotas.Ask(at + 2 * Minute - 1);
            Pump(300);
            Equal(File.ReadAllText(asked), "1", "又用过，两分钟内也不再问");
            quotas.Ask(at + 2 * Minute);
            Until(() => changes == 2, "过了两分钟再问一次");
            Equal(File.ReadAllText(asked + "-home"), Path.Combine(root, "agy-home") + " 0", "上次留在用户目录里的日志清掉了");

            // 从文件的修改时间算起。
            at = Clock.Now();
            usedAt = at + Hour;
            quotas = start();
            quotas.Changed += () => changes++;
            quotas.Ask(at + Minute);
            Equal(shown(now), "Gemini 40|Claude/GPT 65 本周", "重开窗口先用上次问到的");
            Pump(300);
            Equal(File.ReadAllText(asked) + notes.Count, "20", "重开窗口也不马上再问，没有出过错");
            File.WriteAllText(asked + "-child", "");
            quotas.Ask(at + 2 * Minute);
            Until(() => changes == 3, "它开了别的进程没有关，也不用等");
            int child = int.Parse(File.ReadAllText(asked + "-child"));
            Until(() => Process.GetProcesses().All(process => process.Id != child), "它开的进程跟着结束");
            File.Delete(asked + "-child");

            File.WriteAllText(asked + "-fail", "");
            at = usedAt + Minute;
            quotas.Ask(at);
            Until(() => notes.Count == 1 && changes == 3, "没问成，记下来");
            quotas.Ask(at + 4 * Minute - 1);
            Pump(300);
            Equal(File.ReadAllText(asked), "4", "没问成的，隔得久一点再问");
            quotas.Ask(at + 4 * Minute);
            Until(() => notes.Count == 2, "没再用过，也还要问");
            quotas.Ask(at + 11 * Minute);
            Pump(300);
            Equal(File.ReadAllText(asked), "5", "又没问成，隔得更久");
            File.Delete(asked + "-fail");
            usedAt = at + 10 * Minute;
            quotas.Ask(at + 11 * Minute);
            Until(() => changes == 4, "又用过它，就不用等那么久");
            quotas.Ask(at + Day);
            Pump(300);
            Equal(File.ReadAllText(asked) + notes.Count, "62", "问成了就不再问");

            File.WriteAllText(asked + "-blank", "");
            string saved = File.ReadAllText(Path.Combine(root, "quota-antigravity.json"));
            at = usedAt = at + Day;
            quotas.Ask(at);
            Until(() => notes.Count == 3, "问到了，可是一档都没说剩多少，算没问成");
            Equal(shown(now) + changes, "Gemini 40|Claude/GPT 65 本周4", "上次问到的还留着");
            Equal(File.ReadAllText(Path.Combine(root, "quota-antigravity.json")), saved, "存的也不换");
            File.Delete(asked + "-blank");
            quotas.Ask(at + 4 * Minute);
            Until(() => changes == 5, "没再用过，过一会儿也再问");

            Func<string, string> partly = buckets => ToolQuota.Describe(new[] { ToolQuota.Antigravity(
                Json.ParseObject("{\"command\":{\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[" + buckets + "]}]}}}"), now) }, now);
            Equal(partly("{\"remaining_fraction\":0.7},{\"id\":\"gemini-5h\"}") + "|" + partly("{\"id\":\"gemini-weekly\"},{\"remaining_fraction\":null}"), "Antigravity Gemini剩 70% |", "没说剩多少的那一档不列，不当成 100%");
        }

        /// <summary>窗口的数据接得对不对：会话库里有新动静就去读额度，没勾上它就不读。</summary>
        static void AsksAfterUse(string root)
        {
            Func<bool, BoardData> open = chosen =>
            {
                string home = Path.Combine(root, chosen.ToString());
                InstallAgy(home);
                using (Database cli = new Database(Path.Combine(home, @".gemini\antigravity-cli\conversation_summaries.db")))
                {
                    cli.Run(Summaries);
                    cli.Insert("conversation_summaries", "conversation_id", "script", "last_modified_time", Iso(now - Minute), "last_user_input_time", Iso(now - Minute));
                }
                Settings settings = new Settings();
                settings.Chosen[Tool.Antigravity] = chosen;
                BoardData board = new BoardData(new Options { Data = home, Home = home, Projects = Path.Combine(home, "projects") }, settings, Dispatcher.CurrentDispatcher, error => { throw new Exception(error); });
                board.Changed += delegate { };
                board.ReadSessions();
                board.Start(System.Threading.Tasks.Task.FromResult(0));
                return board;
            };
            using (BoardData without = open(false))
            using (BoardData with = open(true))
            {
                Until(() => with.Quotas.Any(), "脚本用过 Antigravity，窗口就去读它的额度");
                Check(!File.Exists(Path.Combine(root, @"False\AppData\Local\agy\bin\asked")), "没勾上它就不读");
            }
        }

        /// <summary>没装 Claude：数据放在自己的目录里，菜单和颜色只看真的在用的工具；后来装了 Claude，它的会话照样列出来。</summary>
        static void WithoutClaude(string home)
        {
            Directory.CreateDirectory(home);
            string own = Path.Combine(home, ".session-board"), claude = Path.Combine(home, ".claude"), plugin = Path.Combine(claude, @"plugins\data\session-board-session-board");
            Func<string[], Options> parse = more => Options.Parse(new[] { "--home", home }.Concat(more).ToArray());
            Options o = parse(new string[0]);
            Check(o.Data == own && o.Standalone && o.Projects == Path.Combine(claude, "projects"), "没装过插件，数据放在用户目录下自己的目录里");
            Directory.CreateDirectory(plugin);
            o = parse(new string[0]);
            Check(o.Data == plugin && !o.Standalone && o.Projects == Path.Combine(claude, "projects"), "插件用过，从开始菜单打开也用插件的，不另攒一份");
            Directory.CreateDirectory(own);
            Check(parse(new string[0]).Data == own, "先单独装过的一直用自己的");
            o = parse(new[] { "--data", own.ToUpperInvariant() });
            Check(o.Standalone && o.Projects == Path.Combine(claude, "projects"), "插件带着这个目录来打开，也认得出来");
            Directory.Delete(claude, true);
            string moved = Path.Combine(home, "别处"), movedPlugin = Path.Combine(moved, @"plugins\data\session-board-session-board");
            string real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".session-board");
            Directory.CreateDirectory(movedPlugin);
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", moved);
            o = Options.Parse(new string[0]);
            Check(o.Data == (Directory.Exists(real) ? real : movedPlugin) && o.Projects == Path.Combine(moved, "projects"), "Claude 的配置目录换了地方，插件的数据和会话记录都去那里找");
            Check(parse(new string[0]).Projects == Path.Combine(claude, "projects"), "指明了用户目录就不看真的那份");
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", null);

            Func<BoardData> open = delegate
            {
                BoardData board = new BoardData(parse(new string[0]), Settings.Load(own), Dispatcher.CurrentDispatcher, error => { throw new Exception(error); });
                board.ReadOnce();
                return board;
            };
            using (BoardData board = open())
            {
                Check(board.Found.Count == 0 && board.Latest == null && !board.Store.NoData(now), "什么工具都没用过：菜单里没有，颜色先不定，也不说数据停了");
            }
            using (Database db = OpenCode(home)) db.Insert("session_v2", "id", "ok", "directory", "D:/code/app", "title", "照常", "time_updated", now - Hour, "time_busy", now - 2 * Hour, "time_idle", now - Hour);
            using (BoardData board = open())
            {
                Check(board.Found.Keys.Single() == Tool.OpenCode && board.Latest == Tool.OpenCode, "只用过 OpenCode：菜单里没有 Claude，颜色用 OpenCode 的");
                Check(board.Store.Snapshot.Rows.Single().Id == "opencode:ok", "没有 Claude 也列出别的工具的会话");
            }

            List<string> notes = new List<string>();
            Directory.CreateDirectory(claude);
            string projects = Path.Combine(claude, "projects");
            Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + projects + "\" \"" + Path.Combine(home, "没接的盘") + "\"") { UseShellExecute = false, CreateNoWindow = true }).WaitForExit();
            using (BoardData board = new BoardData(parse(new string[0]), Settings.Load(own), Dispatcher.CurrentDispatcher, notes.Add))
            {
                board.ReadOnce();
                Check(Directory.Exists(projects) && notes.Any(note => note.StartsWith("看 Claude Code")), "Claude 的会话目录打不开，记一行日志");
                Check(board.Found.Keys.Single() == Tool.OpenCode && board.Store.Snapshot.Rows.Count == 1, "别的工具照样列出来");
            }
            Directory.Delete(projects);

            string project = Path.Combine(claude, @"projects\D--code-app");
            Directory.CreateDirectory(project);
            Directory.SetLastWriteTimeUtc(project, DateTime.UtcNow.AddDays(-2));
            using (BoardData board = open())
            {
                Check(board.Found[Tool.Claude] && board.Latest == Tool.OpenCode, "两天前用过 Claude Code：菜单里有它，颜色还是用最近用过的");
            }
            using (BoardData board = new BoardData(parse(new string[0]), Settings.Load(own), Dispatcher.CurrentDispatcher, error => { throw new Exception(error); }))
            {
                board.Changed += delegate { };
                ManualResetEvent free = new ManualResetEvent(false);
                board.Start(System.Threading.Tasks.Task.Run(delegate
                {
                    free.WaitOne();
                    board.ReadSessions();
                }));
                Check(board.Latest == null, "磁盘慢，窗口先出来了：别的工具还没读到，颜色不能先定成 Claude 的");
                free.Set();
                Until(() => board.Latest == Tool.OpenCode, "读完再定");
            }
            Directory.SetLastWriteTimeUtc(project, DateTime.UtcNow);
            using (BoardData board = new BoardData(parse(new string[0]), Settings.Load(own), Dispatcher.CurrentDispatcher, error => { throw new Exception(error); }))
            {
                board.Changed += delegate { };
                ToolSessions others = (ToolSessions)typeof(BoardData).GetField("sessions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(board);
                ManualResetEvent free = new ManualResetEvent(false);
                board.Start(System.Threading.Tasks.Task.Run(delegate
                {
                    others.Read();
                    free.WaitOne();
                    board.ReadSessions();
                }));
                Check(board.Store.Snapshot.Rows.Count == 1 && board.Latest == null, "别的工具读到了，Claude 用没用过还没看完：颜色也不能先定");
                free.Set();
                Until(() => board.Latest == Tool.Claude, "看完了，Claude 用得更晚，用它的");
            }
            Directory.SetLastWriteTimeUtc(project, DateTime.UtcNow.AddDays(-40));
            using (BoardData board = open())
            {
                Check(!board.Found[Tool.Claude], "一个多月没用过 Claude，默认不显示它");
                string snapshot = Path.Combine(own, @"snapshots\s.json");
                Directory.CreateDirectory(Path.GetDirectoryName(snapshot));
                File.WriteAllText(snapshot, "{\"version\":2,\"requestedAt\":" + Clock.Now() + ",\"writtenAt\":" + Clock.Now() + ",\"rows\":[{\"id\":\"local_a\",\"title\":\"新的\",\"mark\":\"unread\",\"lastActivityAt\":" + Clock.Now() + "}]}");
                board.Changed += delegate { };
                board.Start(System.Threading.Tasks.Task.FromResult(0));
                Until(() => board.Store.Snapshot.Rows.Count == 2, "装上插件、开了会话，Claude 的会话就列出来");
                Check(board.Found[Tool.Claude], "菜单里也勾上了");
            }
        }

        /// <summary>把自己复制成 home 里的 agy.exe，返回它记事的文件，见 FakeAgy。</summary>
        static string InstallAgy(string home)
        {
            string agy = Path.Combine(home, @"AppData\Local\agy\bin\agy.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(agy));
            File.Copy(Assembly.GetExecutingAssembly().Location, agy, true);
            return Path.Combine(Path.GetDirectoryName(agy), "asked");
        }

        /// <summary>agy usage --json 的输出，顺便在旁边记下被运行了几次、用户目录在哪里、里面有几样东西。它自己也往用户目录里写。</summary>
        static int FakeAgy()
        {
            string asked = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "asked");
            File.WriteAllText(asked, ((File.Exists(asked) ? int.Parse(File.ReadAllText(asked)) : 0) + 1).ToString());
            string home = Environment.GetEnvironmentVariable("USERPROFILE");
            File.WriteAllText(asked + "-home", home + " " + Directory.GetFileSystemEntries(home).Length);
            File.WriteAllText(Path.Combine(home, "cli.log"), "");
            if (File.Exists(asked + "-fail"))
            {
                Console.Write("{\"status\":\"ERROR\"}");
                return 1;
            }
            if (File.Exists(asked + "-blank"))
            {
                Console.Write("{\"status\":\"SUCCESS\",\"command\":{\"data\":{\"groups\":[{\"name\":\"Gemini Models\",\"buckets\":[{\"id\":\"gemini-5h\"},{\"id\":\"gemini-weekly\"}]}]}}}");
                return 0;
            }
            if (File.Exists(asked + "-child"))
            {
                Process child = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 60 127.0.0.1 > nul") { UseShellExecute = false });
                File.WriteAllText(asked + "-child", child.Id.ToString());
            }
            Console.Write("{\"status\":\"SUCCESS\",\"command\":{\"data\":{\"groups\":[" +
                "{\"name\":\"Gemini Models\",\"buckets\":[{\"remaining_fraction\":0.91,\"reset_time\":\"" + Iso(now + 2 * Day) + "\"},{\"remaining_fraction\":0.4,\"reset_time\":\"" + Iso(now + 3 * Hour) + "\"}]}," +
                "{\"name\":\"Claude and GPT models\",\"buckets\":[{\"remaining_fraction\":0.65,\"reset_time\":\"" + Iso(now + 5 * Day) + "\"},{\"remaining_fraction\":1}]}]}}}");
            return 0;
        }

        static Database OpenCode(string home)
        {
            Database db = new Database(OpenCodeReader.Database(home));
            db.Run("CREATE TABLE session_v2 (id TEXT, parent_id TEXT, directory TEXT, title TEXT, time_updated INTEGER, time_archived INTEGER, time_busy INTEGER, time_idle INTEGER, time_viewed INTEGER, idle_outcome TEXT);" +
                "CREATE TABLE session_message (id TEXT, session_id TEXT, type TEXT, seq INTEGER, time_created INTEGER, data TEXT);" +
                "CREATE TABLE session_part (message_id TEXT, type TEXT, ordinal INTEGER, data TEXT, time_updated INTEGER)");
            return db;
        }

        static void Annotate(string desktop, string id, long viewedAt)
        {
            File.WriteAllText(Path.Combine(desktop, "annotations", id + ".pbtxt"), "last_user_view_time:{seconds:" + viewedAt / 1000 + " nanos:5}");
        }

        static string Iso(long at)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(at).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>读到的会话和各在哪一组，按 id 排。</summary>
        static string Groups(ToolReader reader)
        {
            return string.Join(" ", reader.State.Rows.OrderBy(row => row.Id, StringComparer.Ordinal).Select(row => row.Id.Substring(row.Id.IndexOf(':') + 1) + ":" + row.Group));
        }

        static Row Find(ToolReader reader, string id)
        {
            return reader.State.Rows.Single(row => row.Id == id);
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

        /// <summary>假装开着的程序：名字和什么时候启动的。</summary>
        sealed class Open : Programs, System.Collections.IEnumerable
        {
            readonly Dictionary<string, long> started = new Dictionary<string, long>();

            public void Add(string name, long at)
            {
                started[name] = at;
            }

            public override bool Since(string name, long at)
            {
                return started.ContainsKey(name) && started[name] <= at;
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
            {
                return started.GetEnumerator();
            }
        }

        /// <summary>给测试建库、改库。窗口自己的 Sqlite 只读。</summary>
        sealed class Database : IDisposable
        {
            const string Dll = "winsqlite3.dll";
            const int ReadWriteCreate = 0x6;

            [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
            static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
            [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
            static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, IntPtr error);
            [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
            static extern IntPtr sqlite3_errmsg(IntPtr db);
            [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
            static extern int sqlite3_close_v2(IntPtr db);

            readonly IntPtr db;

            public Database(string path)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db, ReadWriteCreate, IntPtr.Zero) != 0) throw new Exception("建不了 " + path);
            }

            public void Run(string sql)
            {
                if (sqlite3_exec(db, Encoding.UTF8.GetBytes(sql + "\0"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0) throw new Exception(Marshal.PtrToStringAnsi(sqlite3_errmsg(db)) + "：" + sql);
            }

            /// <param name="pairs">列名、值、列名、值……值是 string、long 或 null。</param>
            public void Insert(string table, params object[] pairs)
            {
                object[] columns = pairs.Where((x, i) => i % 2 == 0).ToArray(), values = pairs.Where((x, i) => i % 2 == 1).ToArray();
                Run("INSERT INTO " + table + " (" + string.Join(", ", columns) + ") VALUES (" + string.Join(", ", values.Select(v => v == null ? "NULL" : v is string ? "'" + ((string)v).Replace("'", "''") + "'" : v.ToString())) + ")");
            }

            public void Dispose()
            {
                sqlite3_close_v2(db);
            }
        }
    }
}
