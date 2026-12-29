using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>直接运行实际 BoardStore；所有文件和子进程都只使用调用方的测试目录。</summary>
    static class BoardStoreTests
    {
        static int assertions;

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length > 0 && args[0] == "--star") return StarWriter(args);
                if (args.Length != 2) throw new ArgumentException("需要 data-root 和 ipc-contract.ts 路径");
                string root = Path.GetFullPath(args[0]);
                Directory.CreateDirectory(root);
                LegacyAndReadLock(Path.Combine(root, "legacy"));
                LatestSnapshot(Path.Combine(root, "snapshots"));
                RunningOrder(Path.Combine(root, "order"));
                HalfWritten(Path.Combine(root, "half"));
                StopContract(Path.Combine(root, "stop"), args[1]);
                ParallelStars(Path.Combine(root, "parallel"));
                HiddenSessionsSurviveRestart(Path.Combine(root, "hidden"));
                ChosenTools(Path.Combine(root, "tools"));
                OtherToolsJoin(Path.Combine(root, "join"));
                AliveMarker(Path.Combine(root, "alive"));
                OneWindow(Path.Combine(root, "one"));
                Console.WriteLine("BoardStore: " + assertions + " assertions passed");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        /// <summary>
        /// 同一个数据目录只开一个窗口：新编译的接手，不比开着的新就只把它叫到前台，好几个一起打开也一样。
        /// 一个线程当一个进程，锁认的是线程。
        /// </summary>
        static void OneWindow(string data)
        {
            object gate = new object();
            List<long> opened = new List<long>();
            int running = 0, most = 0;
            EventWaitHandle show = null, quit = null;
            Func<long, Thread> open = at =>
            {
                Thread thread = new Thread(delegate ()
                {
                    Instance instance = Instance.Take(data, at);
                    if (instance == null) return;
                    lock (gate)
                    {
                        opened.Add(at);
                        most = Math.Max(most, ++running);
                        show = instance.Show;
                        quit = instance.Quit;
                    }
                    // 真的窗口要过一会儿才开始听。
                    Thread.Sleep(20);
                    instance.Quit.WaitOne();
                    lock (gate) running--;
                    instance.Release();
                });
                thread.IsBackground = true;
                thread.Start();
                return thread;
            };
            Func<string> state = delegate { lock (gate) return string.Join(" ", opened) + " / " + running; };

            open(10);
            Wait(() => state() == "10 / 1", "没有开着的就自己开");
            Check(open(10).Join(2000) && show.WaitOne(0) && open(5).Join(2000) && show.WaitOne(0) && state() == "10 / 1", "一样新的、更旧的都只把开着的叫到前台");
            open(20);
            Wait(() => state() == "10 20 / 1", "更新的让开着的退出，自己接手");

            Thread[] twice = Enumerable.Range(0, 8).Select(i => open(30)).ToArray();
            Wait(() => twice.Count(thread => thread.Join(0)) == 7, "一起打开的八个，七个退出");
            Thread.Sleep(100);
            Check(state() == "10 20 30 / 1", "只接手一次，接手的不会又被关掉：" + state());

            foreach (long at in new long[] { 33, 31, 38, 36, 32, 37, 35, 34 }) open(at);
            Wait(() => state().EndsWith(" 38 / 1"), "新旧不同的一起打开，最后留下最新的");
            Check(most == 1 && opened.SequenceEqual(opened.OrderBy(at => at)), "从头到尾都只有一个，而且只会换成更新的：" + state());
            quit.Set();
            Wait(() => state().EndsWith("/ 0"), "叫它退出就退出");
        }

        static void Wait(Func<bool> done, string label)
        {
            Stopwatch waited = Stopwatch.StartNew();
            while (!done() && waited.ElapsedMilliseconds < 8000) Thread.Sleep(5);
            Check(done(), label);
        }

        static void HiddenSessionsSurviveRestart(string root)
        {
            Settings settings = Settings.Load(root);
            Check(settings.IslandHidden.Count == 0, "没有 window.json 时不应有移除的会话");
            settings.IslandHidden.Add("local_a");
            settings.IslandHidden.Add("local_b");
            settings.Save();
            Check(Settings.Load(root).IslandHidden.SetEquals(new[] { "local_a", "local_b" }), "移除的会话必须保留到下次启动");
            Write(root, "window.json", "{\"mode\":\"island\",\"pinned\":true}");
            settings = Settings.Load(root);
            Check(settings.Mode == "island" && settings.Pinned && settings.IslandHidden.Count == 0, "旧 window.json 没有移除记录时其他偏好照常读取");
        }

        /// <summary>显示哪些工具：没动过的按有没有在用，勾过或去掉过的照用户选的，下次启动还在。</summary>
        static void ChosenTools(string root)
        {
            const long day = 24L * 60 * 60 * 1000;
            long now = Clock.Now();
            Settings settings = Settings.Load(root);
            Check(settings.Shows(Tool.Codex, now - 29 * day, now) && !settings.Shows(Tool.Codex, now - 31 * day, now), "一个月内用过的默认显示");
            Check(!settings.Shows(Tool.T3, now, now), "T3 Code 默认不显示");
            Check(settings.Counts(Tool.Codex), "以前用过的也算进用量");
            settings.Chosen[Tool.T3] = true;
            settings.Chosen[Tool.Codex] = false;
            settings.View = "usage";
            Check(!settings.Muted, "抽卡默认有声音");
            settings.Muted = true;
            settings.Save();
            settings = Settings.Load(root);
            Check(settings.Muted, "静音了下次启动还是静音");
            Check(settings.Shows(Tool.T3, now, now) && !settings.Shows(Tool.Codex, now, now) && !settings.Counts(Tool.Codex), "勾过、去掉过的保留到下次启动");
            Check(settings.Chosen.Count == 2 && settings.View == "usage", "没动过的不写进去；停在哪一页也记着");
            Check(settings.Brand == null, "没定过用谁的颜色");
            settings.Brand = Tool.T3;
            settings.Save();
            Check(Settings.Load(root).Brand == Tool.T3, "选过的颜色保留到下次启动");
            Write(root, "window.json", "{\"view\":\"别的\",\"brand\":\"cursor\",\"tools\":{\"codex\":1,\"cursor\":true}}");
            settings = Settings.Load(root);
            Check(settings.View == "all" && settings.Chosen.Count == 0 && settings.Brand == null, "不认识的写法当作没有");
        }

        /// <summary>别的工具的会话和 Claude 的合在一起，关注、停更互不影响。</summary>
        static void OtherToolsJoin(string root)
        {
            long now = Clock.Now();
            Write(root, "board.json", Board(now, now, "Claude 的"));
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                int changes = 0;
                store.Changed += delegate { changes++; };
                List<Row> others = new List<Row> { new Row { Tool = Tool.Codex, Id = "codex:c", Title = "C", Group = Group.Waiting } };
                store.Combine(others);
                Check(changes == 1 && store.Snapshot.Rows.Count == 3, "别的工具的会话排进同一个列表");
                store.Combine(others);
                Check(changes == 1, "内容没变就不重画");
                BoardView view = BoardView.Build(store.Snapshot, false, now);
                Check(view.Waiting.Single().Id == "codex:c" && view.Any(Tool.Codex) && view.Any(Tool.Claude) && !view.Any(Tool.T3), "按状态分组，不按工具分");
                store.ToggleStar("codex:c");
                Check(Starred(store, "codex:c") && store.Stars.Contains("codex:c") && File.Exists(Path.Combine(root, "stars", BoardStore.IdentityKey("codex:c") + ".json")), "别的工具的会话也能关注");
                Reload(store);
                Check(store.Snapshot.Rows.Count == 3 && Starred(store, "codex:c"), "Claude 的列表重读以后还在");

                Write(root, "board.json", Board(now - 600000, now - 600000, "Claude 的"));
                Reload(store);
                Check(store.IsStale(now) && !store.NoData(now), "Claude 停更时，别的工具的会话还是新的");
                Check(!others[0].WasRunning(true), "停更只说 Claude 的会话");
                store.Combine(new List<Row>());
                Check(store.NoData(now), "没有别的工具的会话时，停更就是没有新数据");
                // 最近几分钟没用过就算没在用，和真的“一个月没用过”是一个道理。
                store.ShowsClaude = () => now - store.Snapshot.WrittenAt < 300000;
                store.Combine(others);
                Check(store.Snapshot.Rows.Count == 1 && !store.IsStale(now) && !store.NoData(now), "不显示 Claude 时，它停不停更都不提");
                changes = 0;
                Write(root, "board.json", Board(now, now, "Claude 的"));
                Reload(store);
                Check(changes == 1 && store.Snapshot.Rows.Count == 3, "很久没用的 Claude 又用起来，它的会话马上列出来");
            }
            using (BoardStore empty = new BoardStore(Path.Combine(root, "empty"), Dispatcher.CurrentDispatcher))
            {
                Check(!empty.NoData(now) && !empty.IsStale(now), "没有 Claude 的数据，不算停更");
                empty.Combine(new List<Row> { new Row { Tool = Tool.Codex, Id = "codex:c", Title = "C" } });
                Check(!empty.NoData(now) && empty.Snapshot.Rows.Count == 1, "没有 Claude 的数据时，别的工具的会话也显示");
            }
        }

        /// <summary>插件看 window.alive 的修改时间决定读会话列表的频率：开着就有，关掉就删。</summary>
        static void AliveMarker(string root)
        {
            Directory.CreateDirectory(root);
            string alive = Path.Combine(root, "window.alive");
            using (new BoardStore(root, Dispatcher.CurrentDispatcher)) { }
            Check(!File.Exists(alive), "没启动的 BoardStore（离屏渲染）不应写 window.alive");
            File.WriteAllText(alive, "0");
            File.SetLastWriteTimeUtc(alive, DateTime.UtcNow.AddMinutes(-5));
            using (new BoardStore(root, Dispatcher.CurrentDispatcher)) { }
            Check(File.Exists(alive), "没启动的 BoardStore 不应删掉正开着的窗口的 window.alive");
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                store.Start();
                Check(DateTime.UtcNow - File.GetLastWriteTimeUtc(alive) < TimeSpan.FromSeconds(30), "启动后必须马上改 window.alive 的修改时间");
                Check(File.ReadAllText(alive) == "0", "window.alive 已经在时只改时间，不重写内容");
            }
            Check(!File.Exists(alive), "窗口关闭时必须删掉 window.alive");
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                store.Start();
                Check(File.Exists(alive), "没有 window.alive 时，启动后必须建一个");
            }
        }

        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            assertions++;
        }

        static void Write(string root, string path, string text)
        {
            Json.WriteAtomic(Path.Combine(root, path), text);
        }

        static string Board(long requested, long written, string title, long checkedAt = 0, string error = null)
        {
            Dictionary<string, object> value = new Dictionary<string, object>();
            value["version"] = 2;
            value["requestedAt"] = requested;
            value["writtenAt"] = written;
            value["checkedAt"] = checkedAt == 0 ? written : checkedAt;
            value["error"] = error;
            value["rows"] = new[] {
                new Dictionary<string, object> { { "id", "a" }, { "title", title }, { "mark", "working" }, { "starred", false } },
                new Dictionary<string, object> { { "id", "b" }, { "title", "B" }, { "mark", "idle" }, { "starred", false } }
            };
            return Json.Write(value);
        }

        static void Reload(BoardStore store)
        {
            typeof(BoardStore).GetMethod("CheckForChanges", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(store, null);
        }

        static bool Starred(BoardStore store, string id)
        {
            return store.Snapshot.Rows.Single(row => row.Id == id).Starred;
        }

        static void LegacyAndReadLock(string root)
        {
            Write(root, "board.json", "{\"version\":1,\"writtenAt\":100,\"rows\":[{\"id\":\"a\",\"title\":\"legacy\"},{\"id\":\"b\"}]}");
            Write(root, "stars.json", "[\"a\"]");
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                Check(store.Snapshot.Rows.Count == 2 && store.Snapshot.WrittenAt == 100, "旧 board 必须继续可读");
                Check(Starred(store, "a") && !Starred(store, "b"), "旧 stars 必须继续可读");
                Write(root, "stars.json", "[\"b\",\"unknown\"]");
                using (FileStream locked = new FileStream(Path.Combine(root, "stars.json"), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Reload(store);
                    Check(Starred(store, "a") && !Starred(store, "b"), "读取锁定文件时必须保留最后成功的关注");
                }
                // 不改文件时间或内容，解锁本身必须足以恢复。
                Reload(store);
                Check(!Starred(store, "a") && Starred(store, "b"), "读失败不能推进 stamp，解锁后应再次读取");
                Write(root, "stars/id-b.json", "{\"version\":1,\"id\":\"b\",\"starred\":false}");
                Reload(store);
                Check(!Starred(store, "b"), "单 ID 取消状态必须覆盖旧基线");
                string before = File.ReadAllText(Path.Combine(root, "stars.json"));
                store.ToggleStar("a");
                Check(File.ReadAllText(Path.Combine(root, "stars.json")) == before, "新星标操作不能改旧 stars.json");
                Check(File.Exists(Path.Combine(root, "stars", "id-a.json")), "新星标必须使用独立 ID 文件");
            }
        }

        static void LatestSnapshot(string root)
        {
            Write(root, "board.json", Board(100, 100, "legacy"));
            Write(root, "snapshots/id-old.json", Board(200, 2000, "迟到旧请求"));
            Write(root, "snapshots/id-new.json", Board(300, 350, "新请求"));
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                Check(store.Snapshot.Rows[0].Title == "新请求", "完成得晚的旧请求不能覆盖开始较新的请求");
                Check(store.Snapshot.WrittenAt == 350, "writtenAt 必须保留成功完成时间");
                Write(root, "snapshots/id-old.json", Board(200, 2000, "迟到旧请求", 50000, "旧写者失败"));
                Reload(store);
                Check(store.Snapshot.Rows[0].Title == "新请求" && store.Snapshot.WrittenAt == 350, "失败不得覆盖别人的最新成功列表");
                Check(store.Snapshot.Error == "旧写者失败" && store.Snapshot.CheckedAt == 50000, "失败诊断应独立合并");
                Write(root, "snapshots/id-new.json", Board(60000, 60020, "恢复"));
                Reload(store);
                Check(store.Snapshot.Error == null && store.Snapshot.Rows[0].Title == "恢复", "新成功必须清除较旧失败的展示");
                Write(root, "snapshots/id-z.json", Board(70000, 70010, "Z"));
                Write(root, "snapshots/id-a.json", Board(70000, 70020, "A"));
                Reload(store);
                Check(store.Snapshot.Rows[0].Title == "A", "相同请求时间必须按写者 key 稳定选择");
            }
            using (BoardStore restarted = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                Check(restarted.Snapshot.Rows[0].Title == "A", "结束并重新读取不能丢最后成功快照");
            }
        }

        /// <summary>运行中的会话按开始运行的先后排：最后活动时间一直在变，不能跟着换位置。</summary>
        static void RunningOrder(string root)
        {
            WriteOrder(root, 1, "working", 200, "working", 100);
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                Check(Running(store) == "a,b", "第一次读到时，运行中的按最后活动时间从新到旧排");
                WriteOrder(root, 2, "working", 200, "working", 300);
                Reload(store);
                Check(Running(store) == "a,b", "运行中的会话有新动静时不能换位置");
                WriteOrder(root, 3, "working", 200, "needs_input", 400);
                Reload(store);
                WriteOrder(root, 4, "working", 500, "working", 450);
                Reload(store);
                Check(Running(store) == "b,a", "停下来等过人、又跑起来的会话排到最前面");
            }
        }

        static void WriteOrder(string root, long written, string markA, long activityA, string markB, long activityB)
        {
            Write(root, "board.json", "{\"version\":1,\"writtenAt\":" + written + ",\"rows\":["
                + "{\"id\":\"a\",\"mark\":\"" + markA + "\",\"lastActivityAt\":" + activityA + "},"
                + "{\"id\":\"b\",\"mark\":\"" + markB + "\",\"lastActivityAt\":" + activityB + "}]}");
        }

        static string Running(BoardStore store)
        {
            return string.Join(",", BoardView.Build(store.Snapshot, false, 1000).Running.Select(row => row.Id));
        }

        /// <summary>插件直接覆盖写快照和 peers 文件，窗口可能正好读到空的或写了一半的：先用上次读到的，写完再换。</summary>
        static void HalfWritten(string root)
        {
            string board = "snapshots/id-a.json", peer = "peers/a.json";
            Write(root, board, HalfBoard(1, "旧标题"));
            Write(root, peer, HalfPeer("第一步"));
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                foreach (string half in new[] { "", "{\"version\":2,\"id\":\"a\"," })
                {
                    Write(root, board, half);
                    Write(root, peer, half);
                    Reload(store);
                    Row row = store.Snapshot.Rows.Single();
                    Check(row.Title == "旧标题", "快照写到一半时保留上次的列表");
                    Check(row.CanStop && row.Activity == "第一步", "peers 文件写到一半时保留上次的动态和停止按钮");
                }
                Write(root, board, HalfBoard(2, "新标题"));
                Write(root, peer, HalfPeer("第二步"));
                Reload(store);
                Check(store.Snapshot.Rows.Single().Title == "新标题" && store.Snapshot.Rows.Single().Activity == "第二步", "写完以后要换成新的");
                File.Delete(Path.Combine(root, peer));
                Reload(store);
                Check(!store.Snapshot.Rows.Single().TurnRunning, "删掉 peers 文件后不再当它在跑");
            }
        }

        static string HalfBoard(long requested, string title)
        {
            return "{\"version\":2,\"requestedAt\":" + requested + ",\"writtenAt\":" + Clock.Now() + ",\"rows\":[{\"id\":\"a\",\"title\":\"" + title + "\",\"mark\":\"working\"}]}";
        }

        static string HalfPeer(string activity)
        {
            return "{\"version\":2,\"id\":\"a\",\"at\":" + Clock.Now() + ",\"running\":true,\"turnId\":\"t1\",\"activity\":\"" + activity + "\"}";
        }

        static void StopContract(string root, string fixturePath)
        {
            string source = File.ReadAllText(fixturePath);
            // 夹具是 TS 导出的一个 JSON 对象，插件测试导入同一个文件。
            IDictionary<string, object> fixture = Json.ParseObject(source.Substring(source.IndexOf('{')));
            string id = Json.Str(fixture, "sessionId"), turn = Json.Str(fixture, "turnId");
            Check(BoardStore.IdentityKey(id) == Json.Str(fixture, "sessionKey"), "跨语言会话编码不一致");
            Check(BoardStore.IdentityKey(turn) == Json.Str(fixture, "turnKey"), "跨语言轮次编码不一致");
            Check(BoardStore.IdentityKey("A") != BoardStore.IdentityKey("a"), "Windows 大小写不能导致文件键碰撞");
            Write(root, "board.json", "{\"version\":1,\"writtenAt\":" + Clock.Now() + ",\"rows\":[{\"id\":" + Json.Write(id) + ",\"mark\":\"working\"}]}");
            Dictionary<string, object> peer = new Dictionary<string, object> {
                { "version", 1 }, { "id", id }, { "at", Clock.Now() }, { "running", true }, { "activity", "正在工作" }
            };
            string peerPath = Path.Combine("peers", BoardStore.FileKey(id) + ".json");
            Write(root, peerPath, Json.Write(peer));
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                Row row = store.Snapshot.Rows.Single();
                Check(row.TurnRunning && row.Activity == "正在工作" && !row.CanStop, "旧 peer 保留动态，但不能停止");
                Check(!store.RequestStop(row), "不能为旧 peer 写停止请求");
                peer["version"] = 2;
                peer["turnId"] = turn;
                Write(root, peerPath, Json.Write(peer));
                Reload(store);
                row = store.Snapshot.Rows.Single();
                Check(row.CanStop && store.RequestStop(row), "新 peer 应能按轮次请求停止");
                string path = Path.Combine(root, Json.Str(fixture, "requestPath").Replace('/', Path.DirectorySeparatorChar));
                Check(File.Exists(path), "C# 请求路径必须与 TS 共用夹具一致");
                IDictionary<string, object> request = Json.ParseObject(File.ReadAllText(path));
                Check(Json.Long(request, "version") == 2 && Json.Str(request, "turnId") == turn, "请求必须带正确版本和轮次身份");
                Check(Clock.Now() - Json.Long(request, "at") < 10000, "请求时间必须是当前写入时间");
                peer["turnId"] = "next-turn";
                Write(root, peerPath, Json.Write(peer));
                Reload(store);
                Check(store.Snapshot.Rows.Single().CanStop, "上一轮 pending 不能禁用下一轮停止按钮");
            }
        }

        static void ParallelStars(string root)
        {
            Write(root, "board.json", Board(100, 100, "parallel"));
            Write(root, "stars.json", "[]");
            Process[] writers = new[] { StartWriter(root, "a"), StartWriter(root, "b") };
            Stopwatch wait = Stopwatch.StartNew();
            while ((!File.Exists(Path.Combine(root, "a.ready")) || !File.Exists(Path.Combine(root, "b.ready"))) && wait.ElapsedMilliseconds < 10000) Thread.Sleep(10);
            Check(File.Exists(Path.Combine(root, "a.ready")) && File.Exists(Path.Combine(root, "b.ready")), "两个实际写者应完成初始化");
            using (FileStream locked = new FileStream(Path.Combine(root, "stars.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                File.WriteAllText(Path.Combine(root, "go"), "go");
                foreach (Process writer in writers)
                {
                    bool done = writer.WaitForExit(10000);
                    if (!done) writer.Kill();
                    Check(done && writer.ExitCode == 0, "独立进程星标写入失败");
                    writer.Dispose();
                }
            }
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                Check(Starred(store, "a") && Starred(store, "b"), "两个独立进程的不同 ID 关注都必须保留");
                Check(File.ReadAllText(Path.Combine(root, "stars.json")) == "[]", "并发写者不能再改共享数组");
            }
        }

        static Process StartWriter(string root, string id)
        {
            return Process.Start(new ProcessStartInfo {
                FileName = Assembly.GetExecutingAssembly().Location,
                Arguments = "--star \"" + root + "\" " + id,
                UseShellExecute = false, CreateNoWindow = true
            });
        }

        static int StarWriter(string[] args)
        {
            string root = Path.GetFullPath(args[1]), id = args[2];
            using (BoardStore store = new BoardStore(root, Dispatcher.CurrentDispatcher))
            {
                File.WriteAllText(Path.Combine(root, id + ".ready"), "ready");
                Stopwatch wait = Stopwatch.StartNew();
                while (!File.Exists(Path.Combine(root, "go")) && wait.ElapsedMilliseconds < 10000) Thread.Sleep(10);
                if (!File.Exists(Path.Combine(root, "go"))) return 2;
                store.ToggleStar(id);
                return 0;
            }
        }
    }
}
