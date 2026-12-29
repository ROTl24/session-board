using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SessionBoard
{
    interface IBoardHost
    {
        BoardStore Store { get; }
        Settings Settings { get; }
        /// <summary>今天的 token 用量，勾了的工具加在一起；还没数完第一遍时是 null。</summary>
        Usage? Usage { get; }
        /// <summary>某一天各工具用掉的 token，按 Tool 的顺序放；去掉了的工具是 0。</summary>
        long[] UsageOn(DateTime day);
        /// <summary>显示着的工具里，有订阅额度的那几个。</summary>
        IList<ToolQuota> Quotas { get; }
        /// <summary>攒着的卡和抽到的贴纸。</summary>
        Cards Cards { get; }
        /// <summary>这台电脑上找到的工具，和显示不显示。</summary>
        IDictionary<Tool, bool> Found { get; }
        void Choose(Tool tool, bool shown);
        bool Quitting { get; }
        void SaveSettings();
        void OpenSession(Row row);
        void ToggleStar(Row row);
        /// <summary>请那个会话停下正在跑的这一轮（由它自己的插件执行）。</summary>
        void StopSession(Row row);
        void ShowFull();
        void ShowIsland();
        /// <summary>换玻璃的通透程度：存下来，两个窗口都按新的配方重建。</summary>
        void SetGlass(Clarity clarity);
        /// <summary>重点色换成 tool 的，存下来。</summary>
        void SetBrand(Tool tool);
        void Quit();

        /// <summary>记一行日志（window.log），给排查问题用。</summary>
        void Note(string text);
    }

    sealed class Options
    {
        public bool Launch;
        /// <summary>数过去每天的 token，数完就退出，不开窗口。</summary>
        public bool CountDays;
        public string Data;
        /// <summary>数据放在单独安装的窗口自己的目录里，不是 Claude 插件的。</summary>
        public bool Standalone;
        /// <summary>Claude Code 的会话记录目录，数 token 用量用。</summary>
        public string Projects;
        /// <summary>用户目录，别的工具的数据都在它下面。</summary>
        public string Home;
        public string Render;
        public string Mode = "full";
        public bool? Dark;
        public string Island = "open";
        public string View = "all";
        public bool IdleOpen;
        /// <summary>贴纸册里点开哪一张。</summary>
        public string Pick;
        public Clarity Glass = Clarity.Regular;
        /// <summary>重点色用哪个工具的。</summary>
        public Tool? Brand;
        /// <summary>完整窗口的列表往下滚多少（DIP），看标题栏的玻璃。</summary>
        public double Scroll;
        public double Scale = 2;
        /// <summary>完整窗口画多宽，浮窗的场景画多高（DIP）。</summary>
        public double Width = 380;
        public double Height = 440;

        public static Options Parse(string[] args)
        {
            Options o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (a)
                {
                    case "--launch": o.Launch = true; break;
                    case "--count-days": o.CountDays = true; break;
                    case "--idle-open": o.IdleOpen = true; break;
                    case "--data": o.Data = next; i++; break;
                    case "--projects": o.Projects = next; i++; break;
                    case "--home": o.Home = next; i++; break;
                    case "--render": o.Render = next; i++; break;
                    case "--mode": o.Mode = next; i++; break;
                    case "--theme": o.Dark = next == "dark"; i++; break;
                    case "--island": o.Island = next; i++; break;
                    case "--view": o.View = next; i++; break;
                    case "--pick": o.Pick = next; i++; break;
                    case "--glass": o.Glass = next == "clear" ? Clarity.Clear : next == "frosted" ? Clarity.Frosted : Clarity.Regular; i++; break;
                    case "--brand": o.Brand = Tools.All.Single(tool => Tools.Key(tool) == next); i++; break;
                    case "--scale": o.Scale = double.Parse(next, System.Globalization.CultureInfo.InvariantCulture); i++; break;
                    case "--width": o.Width = double.Parse(next, System.Globalization.CultureInfo.InvariantCulture); i++; break;
                    case "--height": o.Height = double.Parse(next, System.Globalization.CultureInfo.InvariantCulture); i++; break;
                    case "--scroll": o.Scroll = double.Parse(next, System.Globalization.CultureInfo.InvariantCulture); i++; break;
                }
            }
            string profile = System.IO.Path.GetFullPath(o.Home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            // 没装 Claude 也能单独装这个窗口，数据放在 own。两种装法都有时只用一个目录，免得开出两个窗口、各攒各的卡：
            // 有 own 就用它，插件那边也是这样（register.tsx 的 pluginData）；没有 own、插件用过，就用插件的。
            string own = System.IO.Path.Combine(profile, ".session-board");
            // Claude 的配置目录能用环境变量换地方。指明了用户目录的是测试和演示，不能去读真的那份。
            string claude = (o.Home == null ? Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") : null) ?? System.IO.Path.Combine(profile, ".claude");
            string plugin = System.IO.Path.Combine(claude, "plugins", "data", "session-board-session-board");
            if (string.IsNullOrEmpty(o.Data)) o.Data = Directory.Exists(own) || !Directory.Exists(plugin) ? own : plugin;
            o.Data = System.IO.Path.GetFullPath(o.Data);
            o.Standalone = string.Equals(o.Data, own, StringComparison.OrdinalIgnoreCase);
            // 离屏渲染是拿演示数据截图用的，没有指明时不碰用户自己的数据。
            o.Home = System.IO.Path.GetFullPath(o.Home ?? (o.Render == null ? profile : System.IO.Path.Combine(o.Data, "home")));
            // 插件的数据目录是 <Claude 配置目录>/plugins/data/<插件>，会话记录在 <Claude 配置目录>/projects。
            string config = o.Standalone ? claude : System.IO.Path.Combine(o.Data, @"..\..\..");
            o.Projects = System.IO.Path.GetFullPath(o.Projects ?? System.IO.Path.Combine(config, "projects"));
            return o;
        }
    }

    static class Program
    {
        /// <summary>
        /// 新对象攒到多少就回收一次（十六进制的字节数），.NET 只在进程启动时从环境变量里读。
        /// 默认看处理器缓存有多大，实测攒到 6 MB。定成 1 MB，窗口少占五六 MB，画一帧的时间没有变；再小就不见少了。
        /// </summary>
        const string NewObjectsLimit = "COMPlus_GCgen0size";

        [STAThread]
        static int Main(string[] args)
        {
            // 清单里声明了按每块显示器的缩放比例画；没有目标框架信息的程序，WPF 默认不跟着换比例，要在用到 WPF 之前打开。
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
            // 同样的原因，超过 260 个字符的路径默认打不开，要在用到文件之前放开（见 LogUsage.LongPath）。
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            Options o;
            try
            {
                o = Options.Parse(args);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("参数有误：" + e.Message);
                return 2;
            }

            if (o.Launch) return Relaunch(o);
            if (o.CountDays) return DayCounter.Run(o);
            if (o.Render != null) return Render.Run(o);
            return RunApp(o);
        }

        /// <summary>
        /// 插件调用时会等进程退出、等输出管道关闭，所以这里另起一个不继承句柄的副本，
        /// 自己马上返回 0。开始菜单里的快捷方式也走这里：NewObjectsLimit 要在进程启动之前设好。
        /// </summary>
        static int Relaunch(Options o)
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--data \"" + o.Data + "\"");
                info.UseShellExecute = true;
                info.WorkingDirectory = o.Data;
                Environment.SetEnvironmentVariable(NewObjectsLimit, "100000");
                Native.AllowAnyForeground();
                Process.Start(info);
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("启动看板窗口失败：" + e.Message);
                return 1;
            }
        }

        /// <summary>另开一个进程数过去每天的 token，见 DayCounter。</summary>
        public static Process CountDays(Options o)
        {
            ProcessStartInfo info = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,
                "--count-days --data \"" + o.Data + "\" --projects \"" + o.Projects + "\" --home \"" + o.Home + "\"");
            info.UseShellExecute = false;
            return Process.Start(info);
        }

        static int RunApp(Options o)
        {
            // 已经读过了；从窗口打开的别的程序不该带着它。
            Environment.SetEnvironmentVariable(NewObjectsLimit, null);
            // 界面在处理器上画，不用显卡：用显卡的话，驱动要在窗口进程里多占十来 MB 内存，显存最多占到 100 MB 上下，
            // 显卡被别的程序占满时每一帧还要等它。浮窗展开收起时，缩放 100% 的屏幕上画一帧平均 2 毫秒、最慢 8 毫秒，
            // 200% 的平均 5 毫秒、最慢 15 毫秒；60 Hz 的屏幕一帧有 16 毫秒。
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            Instance instance = Instance.Take(o.Data, File.GetLastWriteTimeUtc(Process.GetCurrentProcess().MainModule.FileName).Ticks);
            if (instance == null) return 0;

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += (s, e) =>
            {
                Log.Write(o.Data, e.Exception.ToString());
                e.Handled = true;
            };
            Theme.Init(o.Dark);
            Controller controller = new Controller(o, app.Dispatcher);

            Thread listener = new Thread(delegate ()
            {
                WaitHandle[] handles = { instance.Show, instance.Quit };
                while (true)
                {
                    int which = WaitHandle.WaitAny(handles);
                    if (which == 0) app.Dispatcher.BeginInvoke(new Action(controller.Reveal));
                    else
                    {
                        app.Dispatcher.BeginInvoke(new Action(controller.Quit));
                        return;
                    }
                }
            });
            listener.IsBackground = true;
            listener.Start();

            app.Dispatcher.BeginInvoke(new Action(controller.Start));
            app.Run();
            instance.Release();
            return 0;
        }
    }

    /// <summary>
    /// 同一个数据目录只开一个窗口。几个进程用有名字的系统对象商量：held 由开着窗口的那个拿着，它是什么时候编译的写在 built 里，
    /// Show 叫它到前台，Quit 让它退出。
    /// </summary>
    sealed class Instance
    {
        public readonly EventWaitHandle Show, Quit;
        readonly Mutex held;
        readonly MemoryMappedFile built;

        Instance(string key)
        {
            Show = new EventWaitHandle(false, EventResetMode.AutoReset, key + ".show");
            Quit = new EventWaitHandle(false, EventResetMode.AutoReset, key + ".quit");
            held = new Mutex(false, key + ".lock");
            built = MemoryMappedFile.CreateOrOpen(key + ".built", sizeof(long));
        }

        /// <summary>
        /// 该由自己开窗口时返回它。插件更新、重新安装以后编译出的是新的 exe，正在跑的比自己旧就让它退出，由自己接手；
        /// 不比自己旧就只把它叫到前台，返回 null。
        /// </summary>
        /// <param name="at">自己是什么时候编译的。</param>
        public static Instance Take(string data, long at)
        {
            uint hash = 2166136261;
            foreach (char c in data.ToLowerInvariant()) hash = (hash ^ c) * 16777619;
            string key = @"Local\SessionBoard." + hash.ToString("x8");
            Instance instance = new Instance(key);
            // 一下子打开好几个时排队，前一个接手完，下一个再看。不然后一个会在前一个还没写好编译时间时把它当成旧的，
            // 或者多叫一次退出，把刚接手的也关掉。
            using (Mutex turn = new Mutex(false, key + ".turn"))
            {
                Own(turn, Timeout.Infinite);
                bool mine = instance.Claim(at);
                turn.ReleaseMutex();
                return mine ? instance : null;
            }
        }

        bool Claim(long at)
        {
            using (MemoryMappedViewAccessor view = built.CreateViewAccessor())
            {
                if (!Own(held, 0))
                {
                    // 以前的版本不写编译时间，读到的是 0，算旧的。
                    if (view.ReadInt64(0) >= at)
                    {
                        Show.Set();
                        return false;
                    }
                    Quit.Set();
                    if (!Own(held, 5000)) return false;
                }
                view.Write(0, at);
                return true;
            }
        }

        /// <summary>等到了返回 true。拿着它的进程没放手就没了时，系统会报一个异常，这时其实已经拿到了。</summary>
        static bool Own(Mutex mutex, int wait)
        {
            try { return mutex.WaitOne(wait); }
            catch (AbandonedMutexException) { return true; }
        }

        /// <summary>退出时放手，只能在 Take 的那个线程上。</summary>
        public void Release()
        {
            held.ReleaseMutex();
        }
    }

    static class Log
    {
        /// <summary>一次最多写这么多条。</summary>
        const int Max = 500;
        /// <summary>写过的。刷新界面、读文件时出的错，下一次刷新又会出，只写第一次，不然日志会一直变大。</summary>
        static readonly HashSet<string> written = new HashSet<string>();

        public static void Write(string data, string text)
        {
            lock (written)
            {
                if (written.Count == Max || !written.Add(text)) return;
                try
                {
                    string dir = System.IO.Path.Combine(data, "window");
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(System.IO.Path.Combine(dir, "window.log"), DateTime.Now.ToString("s") + " " + text + Environment.NewLine);
                }
                catch (Exception) { }
            }
        }
    }

    /// <summary>界面上的数据都从这里来：会话、今天和每天的 token、剩余额度。去掉了的工具，这几样都不给。</summary>
    sealed class BoardData : IDisposable
    {
        /// <summary>打开窗口时，最多等别的工具的会话这么久。</summary>
        const int FirstReadMs = 500;

        public readonly Settings Settings;
        public readonly BoardStore Store;
        public readonly Cards Cards;
        readonly ToolSessions sessions;
        readonly UsageMeter meter;
        readonly UsageHistory history;
        readonly Quotas quotas;
        readonly Dispatcher dispatcher;
        readonly DispatcherTimer timer;
        readonly Action<string> note;
        readonly string projects;
        /// <summary>Claude Code 最近一次新开会话是什么时候，没用过是 0。只在读第一遍时看一次。</summary>
        long claudeAt;
        /// <summary>第一遍都读完了：别的工具的会话，和 Claude Code 最近用没用过。</summary>
        volatile bool looked;

        /// <summary>token 或者额度变了。会话变了由 Store 通知。</summary>
        public event Action Changed;

        public BoardData(Options o, Settings settings, Dispatcher dispatcher, Action<string> note)
        {
            Settings = settings;
            this.dispatcher = dispatcher;
            this.note = note;
            projects = o.Projects;
            Store = new BoardStore(o.Data, dispatcher);
            Store.ShowsClaude = () => Shows(Tool.Claude);
            Cards = new Cards(o.Data, new Random(), note);
            sessions = new ToolSessions(o.Home, dispatcher, note);
            Follow();
            List<UsageSource> sources = UsageSource.Find(o.Projects, o.Home);
            meter = new UsageMeter(sources, dispatcher, note);
            history = new UsageHistory(o.Data, sources.Select(source => source.Tool), () => Program.CountDays(o));
            Func<long> usedAt = () => Shows(Tool.Antigravity) ? sessions.States.Single(state => state.Tool == Tool.Antigravity).UsedAt : 0;
            quotas = new Quotas(o.Data, o.Home, sources.OfType<CodexUsage>().FirstOrDefault(), usedAt, dispatcher, note);
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += delegate
            {
                bool changed = quotas.Look() | history.Look();
                Collect();
                if (changed) Changed();
                quotas.Ask(Clock.Now());
                history.Fill(DateTime.Now);
            };
        }

        /// <summary>在调用的线程上把别的工具的会话读一遍，再看 Claude Code 最近用没用过。</summary>
        public void ReadSessions()
        {
            sessions.Read();
            try
            {
                // 新开会话会在它那个项目的目录里建文件，目录的修改时间跟着变。
                if (Directory.Exists(projects)) claudeAt = new DirectoryInfo(projects).EnumerateDirectories().Select(project => Clock.At(project.LastWriteTimeUtc)).DefaultIfEmpty(0).Max();
            }
            catch (Exception e)
            {
                // 这个目录可能没有权限看，也可能指到了别的盘上、盘又没接。这里不接住，窗口就打不开。
                note("看 Claude Code 最近用没用过时出错：" + e);
            }
            looked = true;
        }

        /// <summary>在调用的线程上都读一遍，不再跟着变。离屏渲染用。</summary>
        public void ReadOnce()
        {
            ReadSessions();
            Combine();
            meter.Read();
            quotas.Look();
        }

        /// <summary>
        /// 开始跟着变。reading 是在别的线程上读的第一遍会话：平时几十毫秒就读完，窗口一出来就有别的工具的会话；
        /// 哪个库正被占着，或者磁盘很慢，就让窗口先出来，读完再补上。
        /// </summary>
        public void Start(Task reading)
        {
            reading.Wait(FirstReadMs);
            Combine();
            quotas.Look();
            sessions.Changed += Combine;
            reading.ContinueWith(done => dispatcher.BeginInvoke(new Action(() =>
            {
                Combine();
                sessions.Start();
            })));
            Store.Changed += delegate { Follow(); };
            meter.Changed += delegate
            {
                // Codex 的额度是和用量一起读到的。
                quotas.Look();
                Collect();
                Changed();
            };
            quotas.Changed += () => Changed();
            Store.Start();
            meter.Start();
            timer.Start();
        }

        public void Dispose()
        {
            Store.Dispose();
            sessions.Dispose();
            meter.Dispose();
            history.Dispose();
            timer.Stop();
        }

        /// <summary>抽卡按所有工具用掉的 token 攒，去掉了的工具也算：去掉只是不显示。</summary>
        void Collect()
        {
            if (meter.Current == null) return;
            long now = Clock.Now();
            Cards.Collect(meter.Day, meter.Current.Sum(usage => usage.Total), history.Days, new Moment
            {
                Now = now,
                Rows = Store.Snapshot.Rows,
                Stale = Store.IsStale(now),
                PerMinute = Usage.Value.PerMinute,
                Quotas = Quotas,
            });
        }

        void Follow()
        {
            sessions.Follow(Store.Stars, Tools.All.Where(Settings.Hides));
        }

        void Combine()
        {
            Store.Combine(ToolState.Merge(sessions.States, Settings, Clock.Now()));
        }

        /// <summary>最近一次用它是什么时候，0 是没用过。Claude 的看插件写来的列表和它自己的会话记录，哪个新算哪个。</summary>
        long UsedAt(Tool tool)
        {
            return tool == Tool.Claude ? Math.Max(Store.Snapshot.WrittenAt, claudeAt) : sessions.States.Single(state => state.Tool == tool).UsedAt;
        }

        bool Shows(Tool tool)
        {
            return Settings.Shows(tool, UsedAt(tool), Clock.Now());
        }

        public IDictionary<Tool, bool> Found
        {
            get { return Tools.All.Where(tool => UsedAt(tool) > 0).ToDictionary(tool => tool, Shows); }
        }

        /// <summary>显示着的工具里最近用过的那个；一个都没有，或者第一遍还没读完时是 null。</summary>
        public Tool? Latest
        {
            get { return looked ? Tools.All.Where(Shows).OrderByDescending(UsedAt).Select(tool => (Tool?)tool).FirstOrDefault() : null; }
        }

        public void Choose(Tool tool, bool shown)
        {
            Settings.Chosen[tool] = shown;
            Settings.Save();
            Follow();
            Combine();
        }

        public Usage? Usage
        {
            get
            {
                if (meter.Current == null) return null;
                return Tools.All.Where(Settings.Counts).Aggregate(new Usage(), (sum, tool) => sum + meter.Current[(int)tool]);
            }
        }

        public long[] UsageOn(DateTime day)
        {
            long[] each;
            if (day == DateTime.Today) each = meter.Current == null ? null : meter.Current.Select(usage => usage.Total).ToArray();
            else each = history.Days.On(day);
            return Tools.All.Select(tool => each != null && Settings.Counts(tool) ? each[(int)tool] : 0).ToArray();
        }

        public IList<ToolQuota> Quotas
        {
            get { return quotas.Current.Where(quota => Shows(quota.Tool)).ToList(); }
        }
    }

    /// <summary>管两个窗口、数据和偏好；窗口只通过 IBoardHost 和它说话。</summary>
    sealed class Controller : IBoardHost
    {
        readonly string dir;
        readonly bool standalone;
        readonly Dispatcher dispatcher;
        readonly BoardData data;
        readonly Settings settings;
        /// <summary>第一遍读别的工具的会话，在别的线程上和窗口同时准备。</summary>
        readonly Task reading;
        MainWindow full;
        IslandWindow island;
        DispatcherTimer tick;
        /// <summary>
        /// 界面在动时每三秒回收一次内存，停下来以后再收最后一次，然后就停着。展开浮窗、滚动、改窗口大小会留下十来 MB 用完的对象，
        /// .NET 要等攒得更多才会自己做完整回收，这之前一直占着。在动的时候让 .NET 在后台回收，不耽误画；
        /// 停下来以后完整回收，大块的也挪到一起，要停几毫秒，这时没有东西在动，看不出来。
        /// </summary>
        readonly DispatcherTimer tidy;
        /// <summary>tidy 上次到点以后，界面又动过：有东西挪了位置，或者改了窗口大小。</summary>
        bool moved;
        bool quitting;

        public Controller(Options o, Dispatcher dispatcher)
        {
            dir = o.Data;
            standalone = o.Standalone;
            this.dispatcher = dispatcher;
            settings = Settings.Load(dir);
            data = new BoardData(o, settings, dispatcher, Note);
            reading = Task.Run(new Action(data.ReadSessions));
            tidy = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            tidy.Tick += delegate
            {
                if (moved || Frames.Running)
                {
                    moved = false;
                    GC.Collect(2, GCCollectionMode.Forced, false);
                    return;
                }
                tidy.Stop();
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect();
            };
        }

        public BoardStore Store { get { return data.Store; } }
        public Settings Settings { get { return settings; } }
        public Usage? Usage { get { return data.Usage; } }
        public long[] UsageOn(DateTime day) { return data.UsageOn(day); }
        public IList<ToolQuota> Quotas { get { return data.Quotas; } }
        public Cards Cards { get { return data.Cards; } }
        public IDictionary<Tool, bool> Found { get { return data.Found; } }
        public bool Quitting { get { return quitting; } }

        public void Start()
        {
            data.Store.Changed += delegate
            {
                if (settings.Brand == null) PickBrand();
                RefreshVisible();
            };
            data.Changed += delegate
            {
                if (Seen(full)) full.ShowUsage();
                if (Seen(island)) island.ShowUsage();
            };
            data.Start(reading);
            PickBrand();
            // 第一遍没赶上的，读完再定。列出来的会话可能和已经显示的一样，那时 Store 不会通知。
            reading.ContinueWith(done => dispatcher.BeginInvoke(new Action(PickBrand)));
            // 相对时间（“3 分钟前”）和“数据停在…”需要随时间更新。
            tick = new DispatcherTimer(TimeSpan.FromSeconds(15), DispatcherPriority.Background, delegate { RefreshVisible(); }, dispatcher);
            Theme.Changed += delegate
            {
                if (full != null) full.ApplyTheme();
                if (island != null) island.ApplyTheme();
            };
            if (settings.Mode == "island") ShowIsland(); else ShowFull();
            tidy.Start();
            Frames.Changed += Moved;
        }

        /// <summary>
        /// 重点色没选过时定一个，存下来，以后不自己变：用过插件的是 Claude 的，和以前一样；只单独安装的用最近用过的那个工具的。
        /// 只单独安装、还说不准最近用过哪个时先不定，等列出会话再说。
        /// </summary>
        void PickBrand()
        {
            Tool? brand = settings.Brand ?? (standalone ? data.Latest : Tool.Claude);
            if (brand != null) SetBrand(brand.Value);
        }

        void Moved()
        {
            moved = true;
            tidy.Start();
        }

        void RefreshVisible()
        {
            if (Seen(full)) full.Refresh();
            if (Seen(island)) island.Refresh();
        }

        /// <summary>窗口看得见，数据变了要跟着画。藏着和最小化的不画，再露出来时换上最新的。</summary>
        static bool Seen(Window window)
        {
            return window != null && window.IsVisible && window.WindowState != WindowState.Minimized;
        }

        /// <summary>另一个实例请求显示：把当前形态的窗口叫出来。</summary>
        public void Reveal()
        {
            if (settings.Mode == "island") ShowIsland();
            else ShowFull();
        }

        public void ShowFull()
        {
            if (island != null && island.IsVisible) island.Hide();
            if (full == null)
            {
                full = new MainWindow(this);
                full.StateChanged += delegate { RefreshVisible(); };
                full.SizeChanged += delegate { Moved(); };
            }
            if (!full.IsVisible) full.Show();
            if (full.WindowState == WindowState.Minimized) full.WindowState = WindowState.Normal;
            full.Refresh();
            full.Activate();
            Native.BringToFront(full);
            settings.Mode = "full";
            SaveSettings();
        }

        public void ShowIsland()
        {
            if (full != null && full.IsVisible)
            {
                full.RememberBounds();
                full.Hide();
            }
            if (island == null) island = new IslandWindow(this);
            else island.ResetAlerts();
            if (!island.IsVisible) island.Show();
            island.Refresh();
            settings.Mode = "island";
            SaveSettings();
        }

        public void SaveSettings()
        {
            settings.Save();
        }

        public void SetGlass(Clarity clarity)
        {
            if (settings.Glass == clarity) return;
            settings.Glass = clarity;
            SaveSettings();
            if (full != null) full.ApplyTheme();
            if (island != null) island.ApplyTheme();
        }

        public void SetBrand(Tool tool)
        {
            if (settings.Brand != tool)
            {
                settings.Brand = tool;
                SaveSettings();
            }
            Theme.Brand = tool;
        }

        public void Note(string text)
        {
            Log.Write(dir, text);
        }

        public void Choose(Tool tool, bool shown)
        {
            data.Choose(tool, shown);
            RefreshVisible();
        }

        public void OpenSession(Row row)
        {
            try
            {
                ProcessStartInfo opener = Tools.Opener(row);
                if (opener != null) Process.Start(opener);
            }
            catch (Exception e)
            {
                Note("打开会话失败：" + e.Message);
            }
        }

        public void ToggleStar(Row row)
        {
            try
            {
                data.Store.ToggleStar(row.Id);
            }
            catch (Exception e)
            {
                Note("写 stars.json 失败：" + e.Message);
            }
        }

        public void StopSession(Row row)
        {
            try
            {
                data.Store.RequestStop(row);
            }
            catch (Exception e)
            {
                Note("写停止请求失败：" + e.Message);
            }
        }

        public void Quit()
        {
            if (quitting) return;
            quitting = true;
            if (full != null && full.IsVisible) full.RememberBounds();
            SaveSettings();
            data.Dispose();
            if (tick != null) tick.Stop();
            Application.Current.Shutdown();
        }
    }

    /// <summary>
    /// 离屏渲染：把界面画在模拟的桌面上存成 PNG，用来自查布局。完整窗口放在纯色桌面上；
    /// 浮窗放在有条纹、色块、代码编辑器和文档的桌面上，每块玻璃底下垫一块模糊过的桌面，模拟系统的模糊层。
    /// </summary>
    static class Render
    {
        sealed class Host : IBoardHost
        {
            readonly BoardData data;

            public Host(BoardData data)
            {
                this.data = data;
            }

            public BoardStore Store { get { return data.Store; } }
            public Settings Settings { get { return data.Settings; } }
            public Usage? Usage { get { return data.Usage; } }
            public long[] UsageOn(DateTime day) { return data.UsageOn(day); }
            public IList<ToolQuota> Quotas { get { return data.Quotas; } }
            public Cards Cards { get { return data.Cards; } }
            public IDictionary<Tool, bool> Found { get { return data.Found; } }
            public void Choose(Tool tool, bool shown) { }
            public bool Quitting { get { return false; } }
            public void SaveSettings() { }
            public void OpenSession(Row row) { }
            public void ToggleStar(Row row) { }
            public void StopSession(Row row) { }
            public void ShowFull() { }
            public void ShowIsland() { }
            public void SetGlass(Clarity clarity) { }
            public void SetBrand(Tool tool) { }
            public void Quit() { }
            public void Note(string text) { Console.Error.WriteLine(text); }
        }

        public static int Run(Options o)
        {
            try
            {
                Spring.Instant = true;
                Theme.Init(o.Dark ?? false);
                Theme.Brand = o.Brand ?? Tool.Claude;
                Palette p = Theme.Current;
                Settings settings = new Settings();
                settings.View = o.View;
                settings.IdleOpen = o.IdleOpen;
                settings.IslandStarred = o.View == "starred";
                settings.Glass = o.Glass;
                BoardData data = new BoardData(o, settings, Dispatcher.CurrentDispatcher, Console.Error.WriteLine);
                data.ReadOnce();
                Host host = new Host(data);

                Rect frame = new Rect(40, 50, o.Width, 700);
                double width = o.Mode == "island" ? 460 : frame.Width + 80;
                double height = o.Mode == "island" ? o.Height : 800;
                Canvas scene = new Canvas();
                // 和真窗口在这个缩放比例的屏幕上一样排版、对齐像素。
                VisualTreeHelper.SetRootDpi(scene, new DpiScale(o.Scale, o.Scale));
                scene.Width = width;
                scene.Height = height;
                scene.Background = Theme.Solid(Theme.Hex(p.Dark ? "#0B0B0C" : "#EDEDEF"));

                IslandView island = null;
                FullView full = null;
                if (o.Mode == "island")
                {
                    scene.Children.Add(Desk(p.Dark, width, height));
                    island = new IslandView(host, null, p, true, null);
                    island.Refresh();
                    island.Preview(o.Island);
                    // 场景的边就是屏幕的边：吸边时浮窗窗口有一截在屏幕外面，和真实窗口吸边时的位置一样。
                    double left = (width - IslandView.ViewWidth) / 2;
                    double top = 2;
                    switch (island.Dock)
                    {
                        case DockEdge.Top:
                            top = -IslandView.DockOffset;
                            break;
                        case DockEdge.Left:
                            left = -(IslandView.SideMargin + IslandView.DockHide);
                            top = 40;
                            break;
                        case DockEdge.Right:
                            left = width + IslandView.DockHide - IslandView.SideMargin - IslandView.CardWidth;
                            top = 40;
                            break;
                    }
                    Canvas.SetLeft(island, left);
                    Canvas.SetTop(island, top);
                    scene.Children.Add(island);
                }
                else
                {
                    // 窗口的圆角、细边框和投影在真窗口上由系统画，这里照着画一个近似的。
                    Border shadow = new Border();
                    shadow.Width = frame.Width - 24;
                    shadow.Height = frame.Height - 24;
                    shadow.CornerRadius = new CornerRadius(8);
                    shadow.Background = Brushes.Black;
                    shadow.Effect = Ui.Shadow(Colors.Black, p.Dark ? 0.6 : 0.2, 50, 16);
                    Canvas.SetLeft(shadow, frame.X + 12);
                    Canvas.SetTop(shadow, frame.Y + 12);
                    scene.Children.Add(shadow);

                    Grid window = new Grid();
                    window.Width = frame.Width;
                    window.Height = frame.Height;
                    window.Background = p.Window;
                    window.Clip = new RectangleGeometry(new Rect(0, 0, frame.Width, frame.Height), 8, 8);
                    full = new FullView(host, null, p);
                    window.Children.Add(full);
                    Border rim = new Border();
                    rim.CornerRadius = new CornerRadius(8);
                    rim.BorderThickness = new Thickness(1);
                    rim.BorderBrush = Theme.Solid(p.Dark ? Theme.Rgba(255, 255, 255, 0.09) : Theme.Rgba(0, 0, 0, 0.08));
                    rim.IsHitTestVisible = false;
                    window.Children.Add(rim);
                    Canvas.SetLeft(window, frame.X);
                    Canvas.SetTop(window, frame.Y);
                    scene.Children.Add(window);
                    full.Refresh();
                }

                Size size = new Size(width, height);
                Layout(scene, size);
                if (full != null && (o.Scroll > 0 || o.Pick != null))
                {
                    full.ScrollTo(o.Scroll);
                    if (o.Pick != null) full.PickSticker(o.Pick);
                    Layout(scene, size);
                }
                if (island != null)
                {
                    // 系统模糊层的强度是固定的，几档通透度只差在玻璃底色的浓淡，这里也一样。
                    int at = scene.Children.IndexOf(island);
                    foreach (GlassShape shape in island.GlassShapes(scene))
                    {
                        Canvas blurred = Desk(p.Dark, width, height);
                        blurred.Effect = new BlurEffect { Radius = 60, RenderingBias = RenderingBias.Quality };
                        blurred.Clip = new RectangleGeometry(shape.Bounds, shape.Radius, shape.Radius);
                        blurred.Opacity = shape.Opacity;
                        scene.Children.Insert(at++, blurred);
                    }
                    Layout(scene, size);
                }

                RenderTargetBitmap bitmap = new RenderTargetBitmap((int)(width * o.Scale), (int)(height * o.Scale), 96 * o.Scale, 96 * o.Scale, PixelFormats.Pbgra32);
                bitmap.Render(scene);
                PngBitmapEncoder encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(o.Render)));
                using (FileStream fs = File.Create(o.Render)) encoder.Save(fs);
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.ToString());
                return 1;
            }
        }

        static void Layout(Canvas scene, Size size)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                // 先量排版队列里变了的元素：量出的大小变了会通知父元素重新量。直接从根 Arrange 的话，
                // 祖先都没变的元素要到 Arrange 时才量，父元素收不到通知，还按旧大小给它留位置。真窗口的排版也是先量队列。
                scene.UpdateLayout();
                scene.Measure(size);
                scene.Arrange(new Rect(size));
                scene.UpdateLayout();
                Flush();
            }
        }

        /// <summary>
        /// 浮窗截图的桌面：渐变壁纸上一排黑白条纹、两个色块、一个代码编辑器和一篇文档。
        /// 色块不用 Claude 的陶土色，免得和点亮的会话分不清。
        /// </summary>
        static Canvas Desk(bool dark, double width, double height)
        {
            Canvas c = new Canvas();
            c.Width = width;
            c.Height = height;
            c.ClipToBounds = true;
            LinearGradientBrush wall = new LinearGradientBrush();
            wall.StartPoint = new Point(0.33, 0);
            wall.EndPoint = new Point(0.67, 1);
            wall.GradientStops.Add(new GradientStop(Theme.Hex(dark ? "#2B2140" : "#F4D9CB"), 0));
            wall.GradientStops.Add(new GradientStop(Theme.Hex(dark ? "#1A2238" : "#E7E1F3"), dark ? 0.55 : 0.5));
            wall.GradientStops.Add(new GradientStop(Theme.Hex(dark ? "#0F2A33" : "#CFE2F1"), 1));
            c.Background = wall;

            for (int i = 0; i < 9; i++) Place(c, Block(i % 2 == 0 ? "#131315" : "#F6F5F2", 24, 262, 0), 128 + i * 24, 0);
            Place(c, Block("#7C5CDB", 124, 124, 62), 318, 46);
            Place(c, Block("#2F6FEB", 74, 74, 18), 22, 70);

            Border code = Block("#1C1C20", 262, 330, 10);
            code.Effect = Ui.Shadow(Colors.Black, 0.25, 30, 12);
            Grid editor = new Grid();
            StackPanel dots = new StackPanel();
            dots.Orientation = Orientation.Horizontal;
            dots.HorizontalAlignment = HorizontalAlignment.Left;
            dots.VerticalAlignment = VerticalAlignment.Top;
            dots.Margin = new Thickness(12, 11, 0, 0);
            foreach (string dot in new[] { "#FF5F57", "#FEBC2E", "#28C840" })
            {
                Border b = Block(dot, 9, 9, 4.5);
                b.Margin = new Thickness(0, 0, 6, 0);
                dots.Children.Add(b);
            }
            editor.Children.Add(dots);
            StackPanel lines = new StackPanel();
            lines.Margin = new Thickness(16, 34, 0, 0);
            string[][] source =
            {
                new[] { "#C586C0", "export", "#569CD6", " async function ", "#DCDCAA", "verify", "#D4D4D8", "(req) {" },
                new[] { "#569CD6", "  const", "#D4D4D8", " key = req.", "#9CDCFE", "headers", "#D4D4D8", "[", "#CE9178", "'idem-key'", "#D4D4D8", "]" },
                new[] { "#C586C0", "  if", "#D4D4D8", " (!key) ", "#C586C0", "throw ", "#4EC9B0", "Error", "#D4D4D8", "(", "#CE9178", "'missing'", "#D4D4D8", ")" },
                new[] { "#569CD6", "  const", "#D4D4D8", " hit = ", "#C586C0", "await", "#D4D4D8", " cache.", "#DCDCAA", "get", "#D4D4D8", "(key)" },
                new[] { "#C586C0", "  if", "#D4D4D8", " (hit) ", "#C586C0", "return", "#D4D4D8", " hit.", "#9CDCFE", "result" },
                new[] { "#6A9955", "  // 第一次处理这笔回调" },
                new[] { "#569CD6", "  const", "#D4D4D8", " out = ", "#C586C0", "await ", "#DCDCAA", "apply", "#D4D4D8", "(req)" },
                new[] { "#C586C0", "  await", "#D4D4D8", " cache.", "#DCDCAA", "set", "#D4D4D8", "(key, out, ", "#B5CEA8", "86400", "#D4D4D8", ")" },
                new[] { "#C586C0", "  return", "#D4D4D8", " out" },
                new[] { "#D4D4D8", "}" },
            };
            foreach (string[] parts in source)
            {
                TextBlock line = new TextBlock();
                line.FontFamily = new FontFamily("Consolas, Cascadia Mono, Microsoft YaHei UI");
                line.FontSize = 12;
                line.LineHeight = 22;
                line.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                for (int i = 0; i < parts.Length; i += 2) line.Inlines.Add(new System.Windows.Documents.Run(parts[i + 1]) { Foreground = Theme.Solid(Theme.Hex(parts[i])) });
                lines.Children.Add(line);
            }
            foreach (string[] bars in new[] { new[] { "#569CD6", "60", "#4EC9B0", "96", "#CE9178", "40" }, new[] { "#C586C0", "90", "#9CDCFE", "54" } })
            {
                StackPanel row = new StackPanel();
                row.Orientation = Orientation.Horizontal;
                row.Height = 22;
                for (int i = 0; i < bars.Length; i += 2)
                {
                    Border bar = Block(bars[i], double.Parse(bars[i + 1]), 7, 3.5);
                    bar.Margin = new Thickness(0, 0, 6, 0);
                    row.Children.Add(bar);
                }
                lines.Children.Add(row);
            }
            editor.Children.Add(lines);
            code.Child = editor;
            Place(c, code, 16, 214);

            Border doc = Block(dark ? "#26262A" : "#FFFFFF", 232, 246, 10);
            doc.Effect = Ui.Shadow(Colors.Black, 0.18, 30, 12);
            doc.Padding = new Thickness(18, 18, 18, 0);
            StackPanel text = new StackPanel();
            System.Windows.Documents.TextElement.SetFontFamily(text, Ui.Font);
            text.Children.Add(Ui.Text("v2.4 发版计划", 20, Theme.Solid(Theme.Hex(dark ? "#EDEDEF" : "#1C1C1F")), FontWeights.Bold));
            TextBlock body = Ui.Text("支付回调改为幂等处理，重复通知直接返回首次结果。订单表补齐 created_at 索引，慢查询从 1.8 秒降到 40 毫秒。",
                12.5, Theme.Solid(Theme.Hex(dark ? "#A1A1AA" : "#5B5B63")), FontWeights.Normal);
            body.TextWrapping = TextWrapping.Wrap;
            body.TextTrimming = TextTrimming.None;
            body.LineHeight = 20;
            body.Margin = new Thickness(0, 8, 0, 0);
            text.Children.Add(body);
            StackPanel tags = new StackPanel();
            tags.Orientation = Orientation.Horizontal;
            tags.Margin = new Thickness(0, 10, 0, 0);
            tags.Children.Add(Tag("已合并", "#12A08A", "#FFFFFF"));
            tags.Children.Add(Tag("待验证", "#F0A020", "#1C1C1F"));
            text.Children.Add(tags);
            doc.Child = text;
            Place(c, doc, 214, 300);
            return c;
        }

        static Border Block(string color, double width, double height, double radius)
        {
            Border b = new Border();
            b.Width = width;
            b.Height = height;
            b.CornerRadius = new CornerRadius(radius);
            b.Background = Theme.Solid(Theme.Hex(color));
            return b;
        }

        static Border Tag(string text, string background, string foreground)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(6);
            b.Padding = new Thickness(8, 2, 8, 2);
            b.Margin = new Thickness(0, 0, 6, 0);
            b.Background = Theme.Solid(Theme.Hex(background));
            b.Child = Ui.Text(text, 11.5, Theme.Solid(Theme.Hex(foreground)), FontWeights.Normal);
            return b;
        }

        static void Place(Canvas c, UIElement e, double x, double y)
        {
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            c.Children.Add(e);
        }

        static void Flush()
        {
            DispatcherFrame frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
        }
    }
}
