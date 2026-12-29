using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>实际控件的 Click 路由回归；不显示窗口，不碰这台电脑上真的数据。</summary>
    static class WindowInteractionTests
    {
        static int failures;
        static int checks;
        static readonly MethodInfo click = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);

        [STAThread]
        static int Main()
        {
            Spring.Instant = true;
            Theme.Init(false);

            FullViewActions(Group.Waiting);
            FullViewActions(Group.Stopped);
            IslandActions();
            ClosingIslandQuits();
            StackedCardActions();
            HiddenSessionStaysQuiet();
            StaleReasonRefresh();
            StaleRunning();
            FoldedRowsReady();
            DroppedListStops();
            UnchangedRowsStay();
            ShadowsArePictures();
            TokenUsage();
            ToolMarks();
            ToolMenu();
            Brands();
            NothingListed();
            QuotaGauges();
            UsageView();
            CardOnToolbar();
            SmashOnToolbar();
            StickerOnToolbar();
            WideToolbar();
            StickerAlbum();
            TaskbarIcon();

            Console.WriteLine("Window interaction tests: " + (checks - failures) + " passed, " + failures + " failed");
            return failures == 0 ? 0 : 1;
        }

        static Row Session(string id, Group group)
        {
            return new Row
            {
                Id = id,
                Title = "测试会话 " + id,
                Project = "测试项目 " + id,
                Link = "claude://session/" + id,
                Group = group,
                LastActivityAt = Clock.Now(),
                PeerAlive = group == Group.Running,
                TurnRunning = group == Group.Running,
                TurnId = group == Group.Running ? "turn-test" : null
            };
        }

        static void FullViewActions(Group group)
        {
            Row row = Session("full-" + group, group);
            FakeHost host = new FakeHost(row);
            FullView view = new FullView(host, null, Theme.Current);
            view.Refresh();
            Button star = FindButton(view, "关注");
            Button rowButton = Ancestors(star).OfType<Button>().First();

            // 直接走 ButtonBase.OnClick：鼠标松开、键盘和自动化激活共用的 Click 路由。
            click.Invoke(star, null);
            Expect(host, "完整窗口 " + group + " 关注不打开会话", "star:" + row.Id);

            click.Invoke(rowButton, null);
            Expect(host, "完整窗口 " + group + " 整行仍可激活", "open:" + row.Id);
        }

        /// <summary>系统让浮窗关闭时（任务管理器结束任务、taskkill），和完整窗口一样退出整个看板。</summary>
        static void ClosingIslandQuits()
        {
            FakeHost host = new FakeHost();
            new IslandWindow(host).Close();
            Dispatcher.CurrentDispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Background);
            Expect(host, "关闭浮窗就退出看板", "quit");
        }

        static void IslandActions()
        {
            Row row = Session("island", Group.Running);
            FakeHost host = new FakeHost(row);
            IslandView view = new IslandView(host, null, Theme.Current, false, null);
            view.Open();
            Button card = FindButton(view, row.Project);
            Button star = FindButton(card, "关注");
            Button stop = FindButton(card, "停止这一轮");
            Button reply = FindButton(card, "回到会话里回复");

            Check(stop.IsEnabled, "运行中且可接请求的停止按钮启用");
            click.Invoke(star, null);
            Expect(host, "浮窗关注不打开会话", "star:" + row.Id);
            click.Invoke(stop, null);
            Expect(host, "浮窗停止不打开会话", "stop:" + row.Id);
            click.Invoke(reply, null);
            Expect(host, "浮窗回复只打开一次会话", "open:" + row.Id);
            click.Invoke(card, null);
            Expect(host, "单卡整卡仍可激活", "open:" + row.Id);
        }

        static void StackedCardActions()
        {
            Row first = Session("stack-first", Group.Running);
            Row second = Session("stack-second", Group.Running);
            first.LastActivityAt = second.LastActivityAt + 1;
            FakeHost host = new FakeHost(first, second);
            IslandView view = new IslandView(host, null, Theme.Current, false, null);
            view.Open();
            Tray tray = Descendants(view).OfType<Tray>().Single();
            Button card = FindButton(view, first.Project);
            Check(tray.Cards.First().Id == first.Id, "子按钮回归使用叠卡中最上方的实际卡片");

            click.Invoke(FindButton(card, "关注"), null);
            Expect(host, "叠卡关注仅执行关注", "star:" + first.Id);
            Check(!tray.Spread, "叠卡关注不顺带展开卡片");

            click.Invoke(FindButton(card, "停止这一轮"), null);
            Expect(host, "叠卡停止仅执行停止", "stop:" + first.Id);
            Check(!tray.Spread, "叠卡停止不顺带展开卡片");

            click.Invoke(card, null);
            Expect(host, "首次点击叠卡不打开会话");
            Check(tray.Spread, "首次点击叠卡仍展开列表");
            click.Invoke(card, null);
            Expect(host, "展开后点击整卡打开会话", "open:" + first.Id);
        }

        static void HiddenSessionStaysQuiet()
        {
            const string tip = "从浮窗移除，不再提醒；可在完整窗口右键放回";
            Row row = Session("hidden", Group.Running);
            Row other = Session("other", Group.Running);
            FakeHost host = new FakeHost(row, other);
            List<Row> rows = host.Store.Snapshot.Rows;
            IslandView view = new IslandView(host, null, Theme.Current, false, null);

            row.Group = Group.Done;
            view.Refresh();
            SessionCard alert = AlertCard(view);
            Check(alert != null && alert.Id == row.Id, "会话做完时弹出提醒卡片");
            click.Invoke(FindButton(alert, tip), null);
            Check(AlertCard(view) == null && !InTray(view, row), "点提醒卡片的 ×，提醒和卡片区里的卡片一起移除");

            foreach (Group group in new[] { Group.Running, Group.Waiting, Group.Running, Group.Failed, Group.Stopped, Group.Done })
            {
                row.Group = group;
                view.Refresh();
                Check(AlertCard(view) == null && !InTray(view, row), "移除后状态变成 " + group + " 不再出现");
            }

            rows.Remove(row);
            view.Refresh();
            row.Group = Group.Waiting;
            rows.Add(row);
            view.Refresh();
            Check(AlertCard(view) == null && !InTray(view, row), "移除的会话掉出列表再回来，仍然不出现");

            host.Settings.IslandStarred = true;
            view.Refresh();
            host.Settings.IslandStarred = false;
            view.Refresh();
            Check(AlertCard(view) == null && !InTray(view, row), "切换只看关注再切回来，仍然不出现");

            view = new IslandView(host, null, Theme.Current, false, null);
            Check(!InTray(view, row), "重建浮窗后仍然不出现");

            other.Group = Group.Done;
            view.Refresh();
            alert = AlertCard(view);
            Check(alert != null && alert.Id == other.Id, "没移除的会话照常提醒");

            view.Open();
            click.Invoke(FindButton(Descendants(view).OfType<Tray>().Single().Cards.Single(), tip), null);
            other.Group = Group.Waiting;
            view.Refresh();
            view.Close();
            other.Group = Group.Failed;
            view.Refresh();
            Check(AlertCard(view) == null && !InTray(view, other), "点卡片区里的 × 同样不再出现");

            FullView full = new FullView(host, null, Theme.Current);
            full.Refresh();
            MenuItem[] restore = RestoreItems(full);
            Check(restore.Length == 2, "完整窗口里被移除的会话有「放回浮窗」");
            // “出错”排在“等你处理”后面，第一项是 row。
            restore[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(RestoreItems(full).Length == 1, "放回后菜单项消失");
            view.Refresh();
            Check(InTray(view, row) && !InTray(view, other) && AlertCard(view) == null, "放回后卡片出现，不补发旧提醒");
            row.Group = Group.Done;
            view.Refresh();
            alert = AlertCard(view);
            Check(alert != null && alert.Id == row.Id, "放回后状态变化恢复提醒");
        }

        static SessionCard AlertCard(IslandView view)
        {
            Tray tray = Descendants(view).OfType<Tray>().Single();
            return Descendants(view).OfType<SessionCard>().SingleOrDefault(card => !Ancestors(card).Contains(tray));
        }

        static bool InTray(IslandView view, Row row)
        {
            return Descendants(view).OfType<Tray>().Single().Cards.Any(card => card.Id == row.Id);
        }

        static MenuItem[] RestoreItems(FullView view)
        {
            return Descendants(view).OfType<Button>().Where(button => button.ContextMenu != null)
                .SelectMany(button => button.ContextMenu.Items.OfType<MenuItem>()).Where(item => Equals(item.Header, "放回浮窗")).ToArray();
        }

        static void StaleReasonRefresh()
        {
            FakeHost host = new FakeHost(Session("stale", Group.Stopped));
            Snapshot snap = host.Store.Snapshot;
            snap.WrittenAt = Clock.Now() - 10 * 60000;
            snap.CheckedAt = Clock.Now();
            snap.Error = "原因甲";
            FullView view = new FullView(host, null, Theme.Current);
            view.Refresh();
            Check(HasText(view, "原因甲"), "完整窗口停更时显示读取失败的原因");
            // 只有原因变了，停更时间和会话都没变。
            snap.Error = "原因乙";
            view.Refresh();
            Check(HasText(view, "原因乙") && !HasText(view, "原因甲"), "失败原因变了，完整窗口马上换成新原因");
        }

        /// <summary>停更后不知道会话还在不在跑，不能再转圈；会话自己的插件说还在跑的除外。</summary>
        static void StaleRunning()
        {
            Row alive = Session("alive", Group.Running);
            Row silent = Session("silent", Group.Running);
            silent.PeerAlive = silent.TurnRunning = false;
            FakeHost host = new FakeHost(alive, silent);
            FullView full = new FullView(host, null, Theme.Current);
            IslandView island = new IslandView(host, null, Theme.Current, false, null);
            island.Open();
            full.Refresh();
            Check(Spinners(full) == 2, "数据没停更时，完整窗口里运行中的会话都转圈");

            host.Store.Snapshot.WrittenAt = Clock.Now() - 10 * 60000;
            full.Refresh();
            island.Refresh();
            Check(Spinners(full) == 1, "停更后，完整窗口里只有自己报告还在跑的会话转圈");
            Check(Spinners(FindButton(island, alive.Project)) == 1 && Spinners(FindButton(island, silent.Project)) == 0,
                "停更后，浮窗里只有自己报告还在跑的会话转圈");
            Check(HasText(FindButton(island, silent.Project), "停更前在运行"), "停更后，浮窗写明会话是停更前在运行");

            host.Store.Snapshot.WrittenAt = Clock.Now();
            full.Refresh();
            island.Refresh();
            Check(Spinners(full) == 2 && Spinners(FindButton(island, silent.Project)) == 1, "数据恢复更新后重新转圈");
        }

        /// <summary>第一次排一行要一毫秒多：收着的行要趁空闲先排好，展开时不能再一起排。</summary>
        static void FoldedRowsReady()
        {
            FakeHost host = new FakeHost(Enumerable.Range(0, 20).Select(i => Session("folded-" + i, Group.Stopped)).ToArray());
            FullView view = new FullView(host, null, Theme.Current);
            view.Refresh();
            Size size = new Size(380, 700);
            view.Measure(size);
            view.Arrange(new Rect(size));
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, new Action(delegate { }));
            BoardRow[] rows = Descendants(view).OfType<BoardRow>().ToArray();
            Check(rows.Length == 20 && rows.All(row => row.Ready), "收着的会话空闲时已经排好版");
            Check(rows.All(row => row.Root.Visibility == Visibility.Collapsed), "排好版的会话仍然收着");
        }

        /// <summary>换主题会把整个界面换掉。旧列表不在窗口里了，没排完的行再也排不成：还一直试的话，界面线程会占满一个核。</summary>
        static void DroppedListStops()
        {
            FakeHost host = new FakeHost(Enumerable.Range(0, 20).Select(i => Session("dropped-" + i, Group.Stopped)).ToArray());
            FullView view = new FullView(host, null, Theme.Current);
            Grid window = new Grid();
            window.Children.Add(view);
            view.Refresh();
            Arrange(window, 380);
            window.Children.Clear();
            bool idle = false;
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.SystemIdle, TimeSpan.FromSeconds(3), new Action(delegate { idle = true; }));
            Check(idle && Descendants(view).OfType<BoardRow>().Any(row => !row.Ready), "界面换掉以后，旧列表不再试着排版");
        }

        /// <summary>几个会话一起跑时，一秒要来好几次通知，每次整个列表都过一遍：没变的行不能跟着重新排版。</summary>
        static void UnchangedRowsStay()
        {
            Row talking = Session("talking", Group.Running);
            talking.Activity = "正在读文件";
            FullView view = new FullView(new FakeHost(talking, Session("asking", Group.Waiting), Session("resting", Group.Done)), null, Theme.Current);
            view.Refresh();
            Arrange(view, 380);
            BoardRow[] rows = Descendants(view).OfType<BoardRow>().ToArray();
            view.Refresh();
            Check(rows.Length == 3 && rows.All(row => row.IsMeasureValid), "数据没变时，一行都不重新排版");
            talking.Activity = "正在运行测试";
            view.Refresh();
            Check(rows.All(row => row.IsMeasureValid == (row.Row != talking)), "一个会话说的话变了，只重新排它那一行");
            Arrange(view, 380);
            Check(Shows(view, "正在运行测试"), "变了的话写到那一行上");
        }

        /// <summary>DropShadowEffect 每一帧都重新模糊，展开几张卡片就赶不上屏幕刷新：浮窗里不能用。</summary>
        static void ShadowsArePictures()
        {
            FakeHost host = new FakeHost(Enumerable.Range(0, 6).Select(i => Session("shadow-" + i, Group.Done)).ToArray());
            IslandView view = new IslandView(host, null, Theme.Current, true, null);
            view.Open();
            UIElement[] parts = Descendants(view).OfType<UIElement>().ToArray();
            Check(parts.OfType<GlassShadow>().Count() > 6 && parts.All(part => part.Effect == null), "浮窗的投影是画好的图，没有实时模糊");

            Glass glass = new Glass(Theme.Glass(Theme.Current, Clarity.Regular, true).Floating, 18);
            foreach (double width in new[] { 0, 0.5, 1, 17, 300 })
            {
                glass.Measure(new Size(width, 36));
                glass.Arrange(new Rect(0, 0, width, 36));
            }
            Check(glass.ActualWidth == 300, "玻璃从很窄变宽时投影都画得出来");

            // 工具条贴上贴纸、小卡回来的时候会变宽变窄。
            System.Collections.IList sheets = (System.Collections.IList)typeof(GlassShadow).GetField("recent", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            GlassShadow shadow = new GlassShadow(glass.Skin) { Radius = 18 };
            // 下面按一格一个像素画出来比，投影也要按 100% 的缩放算。
            VisualTreeHelper.SetRootDpi(shadow, new DpiScale(1, 1));
            object sheet = null;
            bool shared = true, joined = true;
            for (double width = 170; width < 320; width += 7)
            {
                shadow.Measure(new Size(width, 36));
                shadow.Arrange(new Rect(40, 40, width, 36));
                sheet = sheet ?? sheets[0];
                shared &= sheets[0] == sheet;
                RenderTargetBitmap picture = new RenderTargetBitmap((int)width + 80, 116, 96, 96, PixelFormats.Pbgra32);
                picture.Render(shadow);
                int stride = picture.PixelWidth * 4, middle = picture.PixelWidth / 2;
                byte[] pixels = new byte[stride * 116];
                picture.CopyPixels(pixels, stride, 0);
                Func<int, int, int> dark = (x, y) => pixels[y * stride + x * 4 + 3];
                joined &= dark(middle, 78) > 5;
                for (int y = 0; y < 116; y++)
                {
                    // 算的时候四舍五入，两边可以差一级。
                    for (int x = 0; x < middle; x++) joined &= Math.Abs(dark(x, y) - dark(picture.PixelWidth - 1 - x, y)) < 2;
                    for (int x = middle - 4; x < middle + 4; x++) joined &= Math.Abs(dark(x, y) - dark(middle, y)) < 2;
                }
            }
            Check(shared, "玻璃变宽变窄时，投影一直用同一张图");
            Check(joined, "图的两头各取一半，左右对称，中间接得上");
        }

        /// <summary>今天的 token 用量写成数字，现在的速度由转速表指着：完整窗口放在最下面，浮窗放在工具条上。</summary>
        static void TokenUsage()
        {
            FakeHost host = new FakeHost(Session("usage", Group.Running));
            FullView full = new FullView(host, null, Theme.Current);
            IslandView island = new IslandView(host, null, Theme.Current, false, null);
            full.Refresh();
            double bare = island.ToolbarWidth;
            Tach large = Descendants(full).OfType<Tach>().Single();
            Tach small = Descendants(island).OfType<Tach>().Single();
            Check(!Shows(full, "token") && !Shown(large) && !Shown(small), "还没数出用量时两边都不写，也没有表");

            Action<long, long> use = (total, rate) =>
            {
                host.Usage = new Usage { CacheRead = total, PerMinute = rate };
                full.ShowUsage();
                island.ShowUsage();
            };
            use(285000000, 1180000);
            double wide = island.ToolbarWidth;
            Check(Shows(full, "今日 token") && Shows(full, "2.85 亿") && Shown(large), "完整窗口写今日用量，旁边是转速表");
            Check(Shows(island, "2.85 亿") && Shown(small) && wide > bare, "浮窗工具条加宽，写今日用量，旁边是转速表");
            Check(Points(large, 1.18 / 8) && Points(small, 1.18 / 8) && Shows(large, "118"), "指针指着现在的速度，大表里写着数字");
            int moves = 0;
            Action count = delegate { moves++; };
            Frames.Changed += count;
            large.Show(2360000, false);
            Frames.Changed -= count;
            Check(moves == 0 && Points(large, 2.36 / 8), "指针只在表里转，转圈和玻璃不用跟着它重算位置");
            Action all = delegate
            {
                full.Refresh();
                full.ShowUsage();
                island.Refresh();
                island.ShowUsage();
            };
            all();
            bool faded = false;
            Frames.Changed += count;
            all();
            Ui.FadeOpacity(full, full.Opacity, 200, 0, delegate { faded = true; });
            Frames.Changed -= count;
            Check(moves == 0 && faded, "每隔一会儿刷新一次，什么都没变就不算动过");
            use(286000000, 85000);
            Check(Points(large, 0.085 / 8) && Points(small, 0.085 / 8) && Shows(large, "8.5") && island.ToolbarWidth == wide, "速度变了指针跟着走，工具条不变宽变窄");
            use(286000000, 23450000);
            Check(Points(large, 8.2 / 8) && Points(small, 8.2 / 8) && Shows(large, "2345"), "速度超出表盘时指针顶在头上，数字照实写");

            use(286000000, 0);
            Check(Points(large, 0) && Points(small, 0) && large.Opacity < 1 && small.Opacity < 1, "没有请求时指针回到 0，表暗下去");
            Check(Shows(full, "2.86 亿") && Shows(island, "2.86 亿") && island.ToolbarWidth == wide, "没有请求时今日用量照常写，工具条宽度不变");

            use(286000000, 1180000);
            host.Store.Snapshot.WrittenAt = Clock.Now() - 10 * 60000;
            full.Refresh();
            island.Refresh();
            Check(Shows(island, "停在") && !Shows(island, "2.86 亿") && !Shown(small), "看板停更时，工具条改写停在什么时候");
            Check(Shows(full, "2.86 亿") && Points(large, 1.18 / 8), "看板停更不影响用量，完整窗口照常写");
            use(287000000, 1180000);
            Check(Shows(island, "停在") && !Shows(island, "2.87 亿"), "停更时用量有变化，工具条上的字也不换");
            host.Store.Snapshot.WrittenAt = Clock.Now();
            island.Refresh();
            Check(Shows(island, "2.87 亿") && Shown(small) && Points(small, 1.18 / 8) && !Shows(island, "停在") && island.ToolbarWidth == wide, "恢复更新后换回最新的用量");
        }

        /// <summary>显示几种工具时，每一行标出是哪个工具的；只有一种时不标。</summary>
        static void ToolMarks()
        {
            Row waiting = Session("codex:waiting", Group.Waiting), running = Session("running", Group.Running), desktop = Session("t3:done", Group.Done);
            waiting.Tool = Tool.Codex;
            desktop.Tool = Tool.T3;
            FakeHost host = new FakeHost(waiting, running, desktop);
            FullView full = new FullView(host, null, Theme.Current);
            IslandView island = new IslandView(host, null, Theme.Current, false, null);
            full.Refresh();
            island.Open();
            Check(!Tips(full).Contains("Claude") && !Tips(island).Contains("Claude") && Tips(full).Contains("在等你"), "只显示一种工具时不标是哪个工具");

            host.Found[Tool.Codex] = host.Found[Tool.T3] = true;
            full.Refresh();
            island.Refresh();
            Check(Tips(full).Contains("Codex，在等你") && Tips(full).Contains("Claude") && Tips(full).Contains("T3 Code"), "显示几种工具时，完整窗口每一行标出工具");
            Check(Tips(island).Contains("Claude") && Tips(island).Contains("T3 Code"), "浮窗的卡片也标出工具");
            Check(Tips(island).Contains("回到会话里回复") && Tips(island).Contains("打开 T3 Code"), "不能直达会话的，回复按钮写明打开的是程序");
            string[] entries = Descendants(full).OfType<Button>().Where(button => button.ContextMenu != null)
                .SelectMany(button => button.ContextMenu.Items.OfType<MenuItem>()).Select(item => item.Header as string).ToArray();
            Check(entries.Count(entry => entry == "打开会话") == 2 && entries.Contains("打开 T3 Code"), "右键菜单也写明打开的是会话还是程序");

            host.Found[Tool.Codex] = host.Found[Tool.T3] = false;
            full.Refresh();
            island.Refresh();
            Check(!Tips(full).Contains("Claude") && !Tips(island).Contains("Claude"), "只剩一种工具时标记收起来");
        }

        /// <summary>点左上角的标记选显示哪些工具：点一项就勾上或去掉，菜单不关。</summary>
        static void ToolMenu()
        {
            FakeHost host = new FakeHost(Session("menu", Group.Running));
            FullView full = new FullView(host, null, Theme.Current);
            full.Refresh();
            ContextMenu menu = Ui.Menu(Theme.Current);
            Func<string> tools = delegate
            {
                full.FillTools(menu);
                return string.Join(" ", menu.Items.OfType<MenuItem>().Select(AutomationProperties.GetName).Where(name => name.Length > 0));
            };
            Check(tools() == "" && menu.Items.Count == 1, "只有一种工具、又显示着，菜单里只有颜色");
            host.Found[Tool.Claude] = false;
            Check(tools() == "Claude", "唯一的工具没显示，要能勾上");
            host.Found[Tool.Claude] = host.Found[Tool.Codex] = true;
            Check(tools() == "Claude Codex" && menu.Items.Count == 4, "找到几种就列几种，隔一条线是颜色");

            MenuItem item = Ui.MenuTool(Theme.Current, Tool.Codex, true, shown => host.Choose(Tool.Codex, shown));
            Check(item.StaysOpenOnClick, "点一项后菜单不关，可以接着选");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Expect(host, "点勾着的一项，不再显示它", "choose:Codex:False");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Expect(host, "再点一下又显示", "choose:Codex:True");
        }

        /// <summary>重点色：每个工具一个圆点，点了换上；换了以后两个窗口都用它的颜色和标记，字压在上面看得清。</summary>
        static void Brands()
        {
            FakeHost host = new FakeHost(Session("brand", Group.Waiting));
            MenuItem item = Ui.MenuBrands(Theme.Current, Ui.Menu(Theme.Current), host.SetBrand);
            Button[] dots = Descendants((DependencyObject)item.Header).OfType<Button>().ToArray();
            Check(dots.Select(dot => (string)dot.ToolTip).SequenceEqual(Tools.All.Select(Tools.Name)), "每个工具一个圆点");
            Check(dots.Count(dot => AutomationProperties.GetItemStatus(dot) == "正在用") == 1 && AutomationProperties.GetItemStatus(dots[0]) == "正在用", "正在用的那个套着圈");
            click.Invoke(dots[1], null);
            Expect(host, "点一个就换成它的", "brand:Codex");

            int changes = 0;
            EventHandler count = delegate { changes++; };
            Theme.Changed += count;
            Theme.Brand = Tool.Claude;
            Check(changes == 0, "还是原来的就不重画");
            Theme.Brand = Tool.Antigravity;
            Check(changes == 1 && Theme.Current.Brand == Tool.Antigravity && !Theme.Current.Dark, "换了颜色通知一次，深浅色不变");
            Theme.Changed -= count;
            Theme.Brand = Tool.Claude;

            foreach (bool dark in new[] { false, true })
            foreach (Tool tool in Tools.All)
            {
                Palette p = Theme.For(dark, tool);
                string name = Tools.Name(tool) + (dark ? "，深色" : "，浅色");
                foreach (GradientStop stop in ((LinearGradientBrush)p.Lamp).GradientStops)
                {
                    Check(Contrast(p.Ink, stop.Color) >= 4.5 && Contrast(p.Ink2, stop.Color) >= 4.5, "点亮的底上，字和底的对比至少 4.5：" + name);
                }
                Check(Contrast(((SolidColorBrush)p.Accent).Color, ((SolidColorBrush)p.Window).Color) >= 2.9, "左上角的标记在窗口底色上看得见：" + name);
            }
        }

        /// <summary>两种颜色的对比度，按网页无障碍标准（WCAG）的算法。</summary>
        static double Contrast(Color a, Color b)
        {
            Func<byte, double> linear = v => v <= 10 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
            Func<Color, double> light = c => 0.2126 * linear(c.R) + 0.7152 * linear(c.G) + 0.0722 * linear(c.B) + 0.05;
            return Math.Max(light(a), light(b)) / Math.Min(light(a), light(b));
        }

        /// <summary>没有会话可列时，窗口中间按情况说怎么才会有。</summary>
        static void NothingListed()
        {
            FakeHost host = new FakeHost();
            FullView full = new FullView(host, null, Theme.Current);
            host.Found.Clear();
            full.Refresh();
            Check(Shows(full, "还没有会话") && Shows(full, "Codex、Antigravity 或 OpenCode") && !Shows(full, "Claude"), "什么工具都没用过，说用哪几个能列出来");
            host.Found[Tool.Claude] = true;
            host.Store.Snapshot.Exists = false;
            full.Refresh();
            Check(Shows(full, "装了插件的 Claude 桌面版"), "用着 Claude，插件还没写过数据，说要装插件");
            host.Store.Snapshot.Exists = true;
            full.Refresh();
            Check(Shows(full, "24 小时内没有会话活动") && !Shows(full, "Claude"), "有数据，只是最近没有会话");
            host.Store.Snapshot.Exists = false;
            host.Found[Tool.Claude] = false;
            host.Found[Tool.Codex] = true;
            full.Refresh();
            Check(Shows(full, "24 小时内没有会话活动"), "去掉了 Claude，不提插件");
        }

        /// <summary>剩余额度：完整窗口每个订阅一块油表，指着最紧的一档；工具条上只有一块，指着所有订阅里最紧的。</summary>
        static void QuotaGauges()
        {
            FakeHost host = new FakeHost(Session("quota", Group.Running));
            host.Usage = new Usage { CacheRead = 285000000, PerMinute = 1180000 };
            FullView full = new FullView(host, null, Theme.Current);
            IslandView island = new IslandView(host, null, Theme.Current, false, null);
            full.Refresh();
            Fuel small = Descendants(island).OfType<Fuel>().Single();
            double bare = island.ToolbarWidth;
            Check(!Descendants(full).OfType<Fuel>().Any() && !Shown(small), "没读到额度时没有油表");

            long now = Clock.Now();
            ToolQuota claude = new ToolQuota(Tool.Claude, now), codex = new ToolQuota(Tool.Codex, now), antigravity = new ToolQuota(Tool.Antigravity, now);
            claude.Add("5 小时", 0.84, now + 3600000);
            claude.Add("本周", 0.35, now + 3 * 86400000L);
            codex.Add("本周", 0.62, now + 2 * 86400000L);
            antigravity.Add("Gemini", 0.91, now + 86400000);
            host.Quotas.Add(claude);
            host.Quotas.Add(codex);
            host.Quotas.Add(antigravity);
            Action refresh = delegate
            {
                full.ShowUsage();
                island.ShowUsage();
            };
            Arrange(full, 380);
            refresh();
            Fuel[] fuels = Descendants(full).OfType<Fuel>().ToArray();
            Check(fuels.Length == 2 && Points(fuels[0], 0.35) && Points(fuels[1], 0.62) && Shows(full, "35%") && Shows(full, "62%"), "窗口窄时放得下两块油表，各指着最紧的一档");
            Arrange(full, 420);
            Check(Descendants(full).OfType<Fuel>().Take(2).SequenceEqual(fuels) && Descendants(full).OfType<Fuel>().Count() == 3 && Shows(full, "91%"), "窗口宽一点放三块，原来的两块不重建");
            double wide = island.ToolbarWidth;
            Check(Shown(small) && Points(small, 0.35) && !Shows(island, "35%") && wide > bare, "工具条上的油表指着所有订阅里最紧的一档，不写数字");

            codex.Lines[0].Left = 0.08;
            refresh();
            Check(Points(small, 0.08) && Shows(island, "8%") && island.ToolbarWidth > wide, "快用完时工具条上写出剩百分之几");
            claude.Lines[0].Left = 0;
            refresh();
            Check(Points(fuels[0], 0) && Shows(full, claude.Lines[0].Resets(now, true)) && !Shows(full, "0%"), "用完了，油表下面写什么时候恢复");
            claude.Lines[0].ResetsAt = now - 1;
            refresh();
            Check(Points(fuels[0], 0.35), "过了恢复的时间就按满的算");

            host.Usage = new Usage();
            refresh();
            Check(Shown(small) && Shows(island, "0"), "刚过零点还没有用量时，额度照样显示");
        }

        /// <summary>“用量”一页：额度、每日用量图和选中那天各工具的用量。</summary>
        static void UsageView()
        {
            FakeHost host = new FakeHost(Session("day", Group.Running));
            host.Found[Tool.Codex] = true;
            host.Usage = new Usage { CacheRead = 300000000 };
            DateTime today = DateTime.Today, busy = today.AddDays(-9);
            host.Days[today] = new long[] { 200000000, 100000000, 0, 0, 0 };
            host.Days[busy] = new long[] { 0, 56780000, 0, 0, 0 };
            ToolQuota codex = new ToolQuota(Tool.Codex, Clock.Now());
            codex.Add("本周", 0.62, 0);
            host.Quotas.Add(codex);
            FullView full = new FullView(host, null, Theme.Current);
            Arrange(full, 380);
            full.Refresh();
            BoardList list = Descendants(full).OfType<BoardList>().Single();
            DayChart chart = Descendants(full).OfType<DayChart>().Single();
            Check(Shown(list) && !Shown(chart), "平时显示会话列表");

            click.Invoke(FindNamed(full, "用量"), null);
            Arrange(full, 380);
            Check(!Shown(list) && Shown(chart) && host.Settings.View == "usage", "点“用量”换成用量那一页");
            Check(Shows(full, "今天") && Shows(full, "3.00 亿") && Shows(full, "2.00 亿") && Shows(full, "1.00 亿") && Shows(full, "本周"), "写着今天各工具用了多少，和各档额度");
            UsagePage page = Descendants(full).OfType<UsagePage>().Single();
            ToolQuota antigravity = new ToolQuota(Tool.Antigravity, Clock.Now());
            antigravity.Add("Gemini", 0.91, Clock.Now() + 2 * 86400000L);
            antigravity.Add("Gemini", 0.4, Clock.Now() + 3600000);
            host.Quotas.Add(antigravity);
            QuotaTip tip = new QuotaTip(Theme.Current);
            Action again = delegate
            {
                full.Refresh();
                tip.Show(host.Quotas, Clock.Now());
            };
            again();
            Check(Shows(page, "40%") && Shows(tip, "40%") && !Shows(page, "91%") && !Shows(tip, "91%"), "一份额度分几档的，只写剩得少的那一档");
            antigravity.Lines[1].ResetsAt = Clock.Now() - 1;
            again();
            Check(Shows(page, "91%") && Shows(tip, "91%") && !Shows(page, "100%") && !Shows(tip, "100%"), "那一档恢复了就换成另一档");
            chart.Hover(busy);
            Check(Shows(full, TimeText.Date(busy)) && Shows(full, "5678 万") && !Shows(full, "今天"), "指针停在哪一天，下面就写哪一天的");
            chart.Hover(null);
            Check(Shows(full, "今天"), "指针移开后回到今天");
            TextBlock heading = Descendants(full).OfType<TextBlock>().Single(block => block.Text == "今天");
            full.Refresh();
            Check(!Shown(list) && Shown(chart), "数据更新后还在用量那一页");
            Check(Descendants(full).Contains(heading), "用量没变时，当天的明细不重建");
            host.Settings.View = "all";
            full.Refresh();
            Check(Shown(list) && !Shown(chart), "回到会话列表");
        }

        /// <summary>一次用掉 0 个 token，算开始攒：送的 10 张这时候就能抽。</summary>
        static void StartCollecting(FakeHost host)
        {
            host.Cards.Collect(DateTime.Today, 0, new UsageDays(), new Moment { Now = Clock.Now(), Rows = new Row[0], Quotas = new ToolQuota[0] });
        }

        /// <summary>工具条上的小卡：点一下抽一张，抽到的可以再抽、收下，没攒够时点了没反应。</summary>
        static void CardOnToolbar()
        {
            FakeHost host = new FakeHost(Session("card", Group.Running));
            IslandView island = new IslandView(host, null, Theme.Current, false, null);
            CardStage stage = Descendants(island).OfType<CardStage>().Single();
            Tray tray = Descendants(island).OfType<Tray>().Single();
            Button tiny = Ancestors(Descendants(island).OfType<TinyCard>().Single()).OfType<Button>().First();
            double bare = island.ToolbarWidth, low = island.ContentBottom;
            Check(!Shown(tiny), "还没数完今天的用量时，工具条上没有小卡");

            StartCollecting(host);
            island.ShowUsage();
            Check(Shown(tiny) && Equals(tiny.ToolTip, "可以抽 10 张") && island.ToolbarWidth > bare, "开始攒以后多一张小卡，提示写着能抽几张");
            click.Invoke(tiny, null);
            Check(stage.IsOpen && host.Cards.Owns(stage.Shown) && host.Cards.Ready == 9 && Equals(tiny.ToolTip, "可以抽 9 张"), "点小卡抽一张，抽到的已经记下");
            Sticker first = stage.Shown;
            Check(Descendants(stage).OfType<UIElement>().Any(card => AutomationProperties.GetName(card) == Sticker.Tiers[first.Tier] + "，" + first.Name + "，" + first.Line), "读屏软件念得出抽到了什么");
            Check(island.ContentBottom > low + CardArt.Height, "卡开着时，浮窗按卡的下沿算自己有多高");
            click.Invoke(tiny, null);
            Check(stage.IsOpen && stage.Shown == first && host.Cards.Ready == 9, "关了动画时双击小卡，第二下不算，不会没看清就收走再抽");
            // 钟表走过一秒才算看清了。
            Action look = () => System.Threading.Thread.Sleep(TimeSpan.FromSeconds(Smash.SeenAfter + 0.1));
            look();
            click.Invoke(FindNamed(island, "再抽一张"), null);
            Check(stage.IsOpen && host.Cards.Ready == 8, "再抽一张");
            click.Invoke(FindNamed(island, "再抽一张"), null);
            Check(stage.IsOpen && host.Cards.Ready == 8, "双击“再抽一张”也只抽一张");
            look();
            click.Invoke(tiny, null);
            Check(stage.IsOpen && host.Cards.Ready == 7, "看清了再点小卡，抽下一张");
            click.Invoke(FindNamed(island, "收下"), null);
            Check(!stage.Active && stage.Shown == null && island.ContentBottom == low, "收下以后卡没了，浮窗变回原来的高度");

            island.Open();
            click.Invoke(tiny, null);
            Check(stage.IsOpen && tray.Visibility != Visibility.Visible, "卡片区开着时抽卡，先收起卡片区");
            island.Open();
            Check(!stage.Active && tray.Visibility == Visibility.Visible, "卡开着时打开卡片区，先收下卡");
            island.Close();

            // 没有 WS_VISIBLE，不会出现在屏幕上。
            using (HwndSource window = new HwndSource(new HwndSourceParameters("card") { WindowStyle = 0 }))
            {
                window.RootVisual = island;
                click.Invoke(tiny, null);
                bool shown = stage.IsOpen;
                window.RootVisual = null;
                Check(shown && !stage.Active, "浮窗藏起来时，开着的卡收掉");
            }

            island.SetDocked(DockEdge.Top, true);
            click.Invoke(tiny, null);
            MethodInfo retract = typeof(IslandView).GetMethod("Retract", BindingFlags.Instance | BindingFlags.NonPublic);
            Spring awake = Awake(island);
            awake.Snap(1);
            retract.Invoke(island, null);
            Check(!stage.Active && awake.Value == 1, "吸边时没人管，先收下卡");
            retract.Invoke(island, null);
            Check(awake.Value == 0, "再缩回边上");
            island.SetDocked(DockEdge.None, true);

            while (host.Cards.Ready > 0) host.Cards.Draw();
            island.ShowUsage();
            click.Invoke(tiny, null);
            Check(!stage.Active && host.Cards.Ready == 0 && Equals(tiny.ToolTip, "还差 5.00 亿"), "没攒够时点了不抽，提示写着还差多少");
            host.DeleteData();
        }

        /// <summary>
        /// 砸窗的动画放着的时候，什么时候算抽了一张、什么时候收走。画面自己一帧一帧推，不等屏幕刷新；声音一直关着。
        /// 除了卡，别的动画都直接到位。
        /// </summary>
        static void SmashOnToolbar()
        {
            if (Theme.ReducedMotion)
            {
                Console.WriteLine("SKIP 这台电脑关了动画效果，砸窗的动画不放");
                return;
            }
            FakeHost host = new FakeHost(Session("smash", Group.Running));
            host.Settings.Muted = true;
            StartCollecting(host);
            IslandView island = new IslandView(host, null, Theme.Current, false, null);
            island.ShowUsage();
            CardStage stage = Descendants(island).OfType<CardStage>().Single();
            StuckSticker stuck = Descendants(island).OfType<StuckSticker>().Single();
            Button tiny = Ancestors(Descendants(island).OfType<TinyCard>().Single()).OfType<Button>().First();
            BindingFlags inner = BindingFlags.Instance | BindingFlags.NonPublic;
            Func<Smash> play = () => (Smash)typeof(CardStage).GetField("play", inner).GetValue(stage);
            Func<bool> moving = () => (bool)typeof(CardStage).GetField("running", inner).GetValue(stage);
            Action<Button> press = button =>
            {
                Spring.Instant = false;
                click.Invoke(button, null);
                Spring.Instant = true;
            };
            Func<double, Func<bool>, bool> within = (seconds, done) =>
            {
                for (double t = 0; t < seconds && !done(); t += 1 / 60.0) stage.Step(1 / 60.0);
                return done();
            };
            Func<bool> waiting = () => stage.Active && play().Now == Smash.Mode.Wait;
            Func<bool> gone = () => !stage.Active;
            // 点小卡就是砸一下，砸到翻开。
            Func<bool> open = () => within(30, () =>
            {
                if (waiting()) press(tiny);
                return stage.IsOpen;
            });
            Point middle = new Point(IslandView.CardWidth / 2, 162);
            double low = island.ContentBottom, bare = island.ToolbarWidth;

            press(tiny);
            Check(within(2, waiting) && host.Cards.Ready == 10 && Equals(tiny.ToolTip, "可以抽 10 张") && stage.Shown == null, "卡掉下来等着砸，还没抽");
            Check(stage.Claims(middle) && !stage.Claims(new Point(middle.X, 340)), "按在卡上是砸，不拖浮窗");
            Button mute = FindNamed(island, "打开声音");
            click.Invoke(mute, null);
            Check(Shown(mute) && !host.Settings.Muted && AutomationProperties.GetName(mute) == "静音", "声音的开关在卡旁边，点一下打开");
            click.Invoke(mute, null);
            Check(host.Settings.Muted && AutomationProperties.GetName(mute) == "打开声音", "再点一下静音");
            within(12, () => !moving());
            Check(!moving() && stage.Active, "没人碰，就停着不动，不占处理器");
            island.Open();
            Check(!Shown(mute) && within(1, gone) && host.Cards.Ready == 10 && island.ContentBottom > low, "没砸就打开卡片区，卡收回去，一张都没花");
            island.Close();

            press(tiny);
            within(2, waiting);
            press(tiny);
            Check(within(1, () => host.Cards.Ready == 9) && !stage.IsOpen && host.Cards.Owns(stage.Shown) && Equals(tiny.ToolTip, "可以抽 9 张"), "第一锤砸到玻璃就抽好、存下了，卡还没翻开");
            Check(open() && host.Cards.Ready == 9, "接着砸到翻开，还是这一张");
            press(tiny);
            within(0.3, () => false);
            press(tiny);
            Check(stage.IsOpen && host.Cards.Ready == 9, "刚翻开时多点的几下不算，不会没看清就收走再抽");
            within(9, () => !moving());
            Check(!moving() && stage.IsOpen && Shown(FindNamed(island, "再抽一张")) && Shown(FindNamed(island, "收下")), "翻开以后动画放完就停，按钮都在");
            Check(new[] { "hammer", "flyer" }.All(name => ((Surface)typeof(CardStage).GetField(name, inner).GetValue(stage)).Room == 0), "翻开停着的时候，锤子和飞的贴纸那两块大图不留着");
            press(FindNamed(island, "再抽一张"));
            within(0.1, () => false);
            UIElement pad = (UIElement)typeof(CardStage).GetField("pad", inner).GetValue(stage);
            Check(Shown(pad), "接着抽，指针还归卡管");
            island.Open();
            Check(!Shown(pad) && play() != null, "卡一开始收，指针就还给底下的会话卡片，不等动画放完");
            Check(within(3, gone) && host.Cards.Ready == 9, "点了再抽一张，前一张还在收时打开卡片区，就不抽了");
            island.Close();
            within(5, () => play() == null);
            Check(play() == null && !moving(), "都收好了，图也放掉");

            press(tiny);
            FieldInfo clock = typeof(Smash).GetField("real", inner);
            int beats = 0, drawn = 0;
            while (!waiting() && beats < 300)
            {
                double was = (double)clock.GetValue(play());
                stage.Step(1 / 144.0);
                beats++;
                if ((double)clock.GetValue(play()) != was) drawn++;
                else Check(stage.InPlace, "没画的那一拍不用通知别人");
            }
            Check(drawn == beats / 2 && beats / 144.0 > 0.26 && beats / 144.0 < 0.3, "144Hz 的屏幕隔一次刷新画一次，快慢不变 " + beats);
            Check(open(), "再抽一张砸开");
            Sticker got = stage.Shown;
            press(FindNamed(island, "贴到浮窗上"));
            Check(host.Cards.Stuck == got && stuck.Sticker == null && within(1, gone) && stuck.Sticker == got && island.ToolbarWidth > bare, "贴到浮窗上：先存好，飞到了再露出来，工具条加长");
            host.Cards.Stick(null);
            foreach (bool still in new[] { false, true })
            {
                within(5, () => play() == null);
                Spring.Instant = still;
                host.Settings.Muted = false;
                stage.Show(got);
                Check(((Sounds)typeof(CardStage).GetField("sound", inner).GetValue(stage)).Muted == still, still ? "关了动画就不出声" : "没静音就有声音");
                host.Settings.Muted = true;
                Spring.Instant = true;
                Smash card = play();
                Action run = () =>
                {
                    typeof(CardStage).GetMethod("Run", inner).Invoke(stage, null);
                    within(0.5, () => false);
                };
                // 走起来才量得到工具条上贴在哪。
                run();
                card.Down(new Vector(10, 0));
                card.Move(new Vector(40, 40));
                run();
                island.ShowUsage();
                Check(stuck.Opacity < 1, "手里抓着贴纸时刷新用量，工具条上那张还是淡的");
                FieldInfo lowered = typeof(SpinLayers).GetField("lowered", BindingFlags.Static | BindingFlags.NonPublic);
                Check((bool)lowered.GetValue(null), "手里抓着贴纸时，工具条上的转圈在它底下");
                card.Move(card.Spot);
                run();
                typeof(CardStage).GetMethod("LetGo", inner).Invoke(stage, null);
                Check(host.Cards.Stuck == got && within(1, gone) && stuck.Sticker == got, "把贴纸拖过去松手也贴上" + (still ? "，关了动画也一样" : ""));
                Check(!(bool)lowered.GetValue(null), "贴好以后转圈回到最上面");
                host.Cards.Stick(null);
                island.ShowUsage();
            }

            island.SetDocked(DockEdge.Top, true);
            MethodInfo retract = typeof(IslandView).GetMethod("Retract", inner);
            press(tiny);
            within(2, waiting);
            long ready = host.Cards.Ready;
            retract.Invoke(island, null);
            Check(within(1, gone) && host.Cards.Ready == ready, "吸边时没砸就走开，卡收回去");
            press(tiny);
            within(2, waiting);
            press(tiny);
            within(1, () => host.Cards.Ready == ready - 1);
            retract.Invoke(island, null);
            Check(stage.Active && within(20, () => stage.IsOpen), "砸了一下就走开，她自己从里面砸开");
            retract.Invoke(island, null);
            Check(within(1, gone) && host.Cards.Ready == ready - 1, "给人看过再收");
            island.SetDocked(DockEdge.None, true);

            // 没有 WS_VISIBLE，不会出现在屏幕上。
            using (HwndSource window = new HwndSource(new HwndSourceParameters("smash") { WindowStyle = 0 }))
            {
                window.RootVisual = island;
                press(tiny);
                within(2, waiting);
                bool was = moving();
                window.RootVisual = null;
                Check(was && play() == null && !moving(), "正抽着浮窗就藏起来：直接收干净，不在看不见的时候接着动");
            }
            host.DeleteData();
        }

        /// <summary>吸边时展开了多少：1 是整条工具条，0 是边上的小块。</summary>
        static Spring Awake(IslandView island)
        {
            return (Spring)typeof(IslandView).GetField("awake", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(island);
        }

        /// <summary>贴在工具条一头的贴纸：平时在左头，吸在屏幕左边时换到右头，工具条给它让出地方。</summary>
        static void StickerOnToolbar()
        {
            FakeHost host = new FakeHost(Session("sticker", Group.Running));
            StartCollecting(host);
            IslandView island = new IslandView(host, null, Theme.Current, false, null);
            StuckSticker stuck = Descendants(island).OfType<StuckSticker>().Single();
            double bare = island.ToolbarWidth;
            click.Invoke(Ancestors(Descendants(island).OfType<TinyCard>().Single()).OfType<Button>().First(), null);
            Sticker got = Descendants(island).OfType<CardStage>().Single().Shown;
            click.Invoke(FindNamed(island, "贴到浮窗上"), null);
            double wide = island.ToolbarWidth;
            Check(host.Cards.Stuck == got && stuck.Sticker == got && wide > bare, "抽到的贴到浮窗上，工具条加长一截");

            Func<DockEdge, double> side = edge =>
            {
                island.SetDocked(edge, true);
                Awake(island).Snap(1);
                Arrange(island, IslandView.ViewWidth);
                return stuck.TranslatePoint(new Point(), island).X - island.CapsuleCenter(edge).X;
            };
            Check(side(DockEdge.None) < -wide / 3 && side(DockEdge.Top) < -wide / 3 && side(DockEdge.Right) < -wide / 3, "平时、吸在顶上和右边时，贴纸在左头");
            Check(side(DockEdge.Left) > wide / 3, "吸在左边时换到右头");
            side(DockEdge.None);

            IslandView again = new IslandView(host, null, Theme.Current, false, island);
            Check(Descendants(again).OfType<StuckSticker>().Single().Sticker == got && again.ToolbarWidth == wide, "换主题以后还贴着");
            host.Cards.Stick(null);
            again.ShowUsage();
            Check(Descendants(again).OfType<StuckSticker>().Single().Sticker == null && again.ToolbarWidth == bare, "揭下来以后工具条变回原来的宽度");
            host.DeleteData();
        }

        /// <summary>工具条上样样都有时比卡片宽，两头照样露全。宽多少跟着屏幕缩放变，100% 时最窄。</summary>
        static void WideToolbar()
        {
            FakeHost host = new FakeHost(Enumerable.Range(0, 100).Select(i => Session("wide" + i, Group.Waiting)).ToArray());
            StartCollecting(host);
            host.Cards.Stick(host.Cards.Draw().Last);
            host.Usage = new Usage { CacheRead = 8888000000, PerMinute = 1180000 };
            ToolQuota quota = new ToolQuota(Tool.Claude, Clock.Now());
            quota.Add("5 小时", 0.08, Clock.Now() + 3600000);
            host.Quotas.Add(quota);
            IslandView island = new IslandView(host, null, Theme.Current, false, null);
            island.Refresh();
            Button bell = FindNamed(island, "会话");
            Glass capsule = Ancestors(bell).OfType<Glass>().Last();
            Border bridge = (Border)typeof(IslandView).GetField("edgeBridge", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(island);
            foreach (DockEdge edge in new[] { DockEdge.None, DockEdge.Top, DockEdge.Left, DockEdge.Right })
            {
                island.SetDocked(edge, true);
                Awake(island).Snap(1);
                Arrange(island, IslandView.ViewWidth);
                Check(capsule.ActualWidth > IslandView.CardWidth && Uncut(capsule, island), "工具条比卡片宽时两头不被裁掉：" + edge);
                if (edge == DockEdge.None) continue;
                Rect bar = new Rect(capsule.TranslatePoint(new Point(), island), capsule.RenderSize), reach = new Rect(bridge.TranslatePoint(new Point(), island), bridge.RenderSize);
                bool covers = edge == DockEdge.Top ? Math.Abs(reach.Left - bar.Left) < 0.01 && Math.Abs(reach.Right - bar.Right) < 0.01
                    : edge == DockEdge.Left ? reach.Left < bar.Left && reach.Right > bar.Left
                    : reach.Right > bar.Right && reach.Left < bar.Right;
                Check(covers && Uncut(bridge, island), "工具条和屏幕边之间那一截跟工具条对齐，也没被裁掉：" + edge);
            }
            host.DeleteData();
        }

        /// <summary>element 整个露着：它自己和 root 里它上面的每一层，排版时都没有把它裁掉一块。</summary>
        static bool Uncut(FrameworkElement element, FrameworkElement root)
        {
            Rect whole = new Rect(element.RenderSize);
            return new[] { element }.Concat(Ancestors(element).OfType<FrameworkElement>().TakeWhile(e => e != root)).All(e =>
            {
                Geometry clip = LayoutInformation.GetLayoutClip(e);
                return clip == null || Rect.Inflate(clip.Bounds, 0.01, 0.01).Contains(e == element ? whole : element.TransformToAncestor(e).TransformBounds(whole));
            });
        }

        /// <summary>“贴纸”一页：抽到的是贴纸，没抽到的是形状；点一张看它是什么，抽到的可以贴到浮窗上。</summary>
        static void StickerAlbum()
        {
            FakeHost host = new FakeHost(Session("album", Group.Running));
            StartCollecting(host);
            Sticker got = host.Cards.Draw().Last;
            FullView full = new FullView(host, null, Theme.Current);
            full.Refresh();
            Arrange(full, 370);
            Button tab = FindNamed(full, "贴纸"), shrink = FindButton(full, "收起为浮窗");
            Check(tab.TranslatePoint(new Point(tab.ActualWidth, 0), full).X <= shrink.TranslatePoint(new Point(), full).X, "窗口最窄时，标题栏放得下四个切换和右边的按钮");

            click.Invoke(tab, null);
            Arrange(full, 380);
            StickerPage page = Descendants(full).OfType<StickerPage>().Single();
            StickerSlot[] slots = Descendants(page).OfType<StickerSlot>().ToArray();
            Check(Shown(page) && !Shown(Descendants(full).OfType<BoardList>().Single()) && host.Settings.View == "stickers", "点“贴纸”换成贴纸册");
            Check(slots.Select(slot => slot.Sticker).SequenceEqual(Sticker.All) && slots.All(slot => slot.Painted && slot.Owned == (slot.Sticker == got)), "每一张都有一格，抽到的才是贴纸");
            Func<int, Point> at = i => slots[i].TranslatePoint(new Point(), page);
            Check(at(4).Y == at(0).Y && at(5).Y > at(4).Y && page.DesiredSize.Height + 50 <= 600, "默认大小的窗口里五张一排，不用滚");
            Arrange(full, 760);
            Check(at(9).Y == at(0).Y && at(10).Y > at(9).Y, "窗口宽了十张一排");
            Arrange(full, 380);

            Action<Sticker> press = sticker => slots.Single(slot => slot.Sticker == sticker).RaiseEvent(
                new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent });
            press(got);
            Check(Shows(page, got.Name) && Shows(page, got.Line), "点抽到的，写着名字和那句话");
            click.Invoke(FindNamed(page, "贴到浮窗上"), null);
            Check(host.Cards.Stuck == got && Shows(page, "揭下来"), "在贴纸册里贴到浮窗上");
            click.Invoke(FindNamed(page, "揭下来"), null);
            Check(host.Cards.Stuck == null && Shows(page, "贴到浮窗上"), "再点一下揭下来");

            Sticker plain = Sticker.All.First(sticker => sticker != got && sticker.Condition == null), limited = Sticker.All.First(sticker => sticker.Condition != null);
            press(plain);
            Check(Shows(page, "还没抽到") && !Shows(page, plain.Name) && !Shows(page, "贴到浮窗上"), "没抽到的不说是什么，也不能贴");
            press(limited);
            Check(Shows(page, limited.Name) && Shows(page, limited.Condition + "，就会出"), "没抽到的限定贴纸写着怎样才会出");
            press(limited);
            Check(!Shows(page, limited.Name), "再点一次收起来");

            MainWindow hidden = new MainWindow(host);
            new WindowInteropHelper(hidden).EnsureHandle();
            Check(Descendants(hidden).OfType<StickerPage>().Any() && !Descendants(hidden).OfType<StickerSlot>().Any(), "完整窗口藏着时不画贴纸册");
            host.DeleteData();
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>任务栏来要图标时，给的正好是它要画的大小；只建窗口句柄，不显示。</summary>
        static void TaskbarIcon()
        {
            const int WmGetIcon = 0x7F;
            IntPtr big = new IntPtr(1);
            IntPtr window = new WindowInteropHelper(new MainWindow(new FakeHost())).EnsureHandle();
            foreach (int percent in new[] { 100, 125, 150, 200 })
            {
                IntPtr icon = SendMessage(window, WmGetIcon, big, new IntPtr(96 * percent / 100));
                BitmapSource picture = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                Check(picture.PixelWidth == 24 * percent / 100, "缩放 " + percent + "% 的任务栏拿到 " + 24 * percent / 100 + " 像素的图标");
            }
        }

        static void Arrange(FrameworkElement view, double width)
        {
            Size size = new Size(width, 700);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
        }

        /// <summary>指针指在 at：0 在 8 点钟方向，顺时针转 240 度是 1。</summary>
        static bool Points(Gauge gauge, double at)
        {
            double angle = gauge.Children.Cast<UIElement>().Select(part => part.RenderTransform).OfType<RotateTransform>().Single().Angle;
            return Math.Abs(angle - (240 * at - 120)) < 0.01;
        }

        /// <summary>看得见的提示文字。</summary>
        static string[] Tips(DependencyObject root)
        {
            return Descendants(root).OfType<FrameworkElement>().Where(Shown).Select(element => element.ToolTip).OfType<string>().ToArray();
        }

        static bool Shows(DependencyObject root, string text)
        {
            // 一行里有几种颜色时字写在几个 Run 里，TextBlock.Text 是空的，要从内容里取。
            return Descendants(root).OfType<TextBlock>().Any(block => new TextRange(block.ContentStart, block.ContentEnd).Text.Contains(text) && Shown(block));
        }

        static bool Shown(DependencyObject element)
        {
            return new[] { element }.Concat(Ancestors(element)).OfType<UIElement>().All(part => part.Visibility == Visibility.Visible);
        }

        static int Spinners(DependencyObject root)
        {
            return Descendants(root).OfType<Spinner>().Count();
        }

        static bool HasText(DependencyObject root, string text)
        {
            return Descendants(root).OfType<TextBlock>().Any(block => block.Text.Contains(text));
        }

        static Button FindButton(DependencyObject root, string tip)
        {
            return Descendants(root).OfType<Button>().Single(b => Equals(b.ToolTip, tip));
        }

        /// <summary>按读屏软件念的名字找按钮：写着字的按钮没有提示文字。</summary>
        static Button FindNamed(DependencyObject root, string name)
        {
            return Descendants(root).OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
        }

        static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject element = child as DependencyObject;
                if (element == null) continue;
                yield return element;
                foreach (DependencyObject nested in Descendants(element)) yield return nested;
            }
        }

        static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
        {
            for (DependencyObject parent = LogicalTreeHelper.GetParent(child); parent != null; parent = LogicalTreeHelper.GetParent(parent))
                yield return parent;
        }

        static void Expect(FakeHost host, string label, params string[] expected)
        {
            Check(host.Actions.SequenceEqual(expected), label + " (actual: " + string.Join(", ", host.Actions) + ")");
            host.Actions.Clear();
        }

        static void Check(bool valid, string label)
        {
            checks++;
            if (!valid) failures++;
            Console.WriteLine((valid ? "PASS " : "FAIL ") + label);
        }

        sealed class FakeHost : IBoardHost
        {
            public readonly List<string> Actions = new List<string>();
            public readonly Dictionary<DateTime, long[]> Days = new Dictionary<DateTime, long[]>();
            readonly string dir = Path.Combine(Path.GetTempPath(), "session-board-ui-" + Guid.NewGuid().ToString("N"));
            readonly BoardStore store;
            readonly Cards cards;
            readonly Settings settings = new Settings();
            readonly List<ToolQuota> quotas = new List<ToolQuota>();
            readonly Dictionary<Tool, bool> found = new Dictionary<Tool, bool> { { Tool.Claude, true } };

            public FakeHost(params Row[] rows)
            {
                // 目录不创建，BoardStore 构造只尝试读取；后续快照全部在内存里。只有攒卡会写进去，用完要删（DeleteData）。
                store = new BoardStore(dir, Dispatcher.CurrentDispatcher);
                cards = new Cards(dir, new Random(1), Note);
                store.Snapshot.Exists = true;
                store.Snapshot.WrittenAt = Clock.Now();
                store.Snapshot.Rows.AddRange(rows);
            }

            public void DeleteData() { Directory.Delete(dir, true); }

            public BoardStore Store { get { return store; } }
            public Settings Settings { get { return settings; } }
            public Usage? Usage { get; set; }
            public long[] UsageOn(DateTime day) { return Days.ContainsKey(day) ? Days[day] : new long[Tools.All.Length]; }
            public IList<ToolQuota> Quotas { get { return quotas; } }
            public Cards Cards { get { return cards; } }
            public IDictionary<Tool, bool> Found { get { return found; } }
            public void Choose(Tool tool, bool shown) { Actions.Add("choose:" + tool + ":" + shown); }
            public bool Quitting { get { return false; } }
            public void SaveSettings() { }
            public void OpenSession(Row row) { Actions.Add("open:" + row.Id); }
            public void ToggleStar(Row row) { Actions.Add("star:" + row.Id); }
            public void StopSession(Row row) { Actions.Add("stop:" + row.Id); }
            public void ShowFull() { Actions.Add("full"); }
            public void ShowIsland() { Actions.Add("island"); }
            public void SetGlass(Clarity clarity) { Actions.Add("glass:" + clarity); }
            public void SetBrand(Tool tool) { Actions.Add("brand:" + tool); }
            public void Quit() { Actions.Add("quit"); }
            public void Note(string text) { Actions.Add("note:" + text); }
        }
    }
}
