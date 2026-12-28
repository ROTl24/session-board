using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>实际控件的 Click 路由回归；不显示窗口，不读写用户数据。</summary>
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
            QuotaGauges();
            UsageView();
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

        /// <summary>点火花选显示哪些工具：点一项就勾上或去掉，菜单不关。</summary>
        static void ToolMenu()
        {
            FakeHost host = new FakeHost(Session("menu", Group.Running));
            FullView full = new FullView(host, null, Theme.Current);
            full.Refresh();
            Button spark = FindButton(full, "显示哪些工具");
            Check(!spark.IsHitTestVisible, "只找到 Claude 时，火花不能点");
            host.Found[Tool.Codex] = true;
            full.Refresh();
            Check(spark.IsHitTestVisible, "找到别的工具后，火花可以点");

            MenuItem item = Ui.MenuTool(Theme.Current, Tool.Codex, true, shown => host.Choose(Tool.Codex, shown));
            Check(item.StaysOpenOnClick, "点一项后菜单不关，可以接着选");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Expect(host, "点勾着的一项，不再显示它", "choose:Codex:False");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Expect(host, "再点一下又显示", "choose:Codex:True");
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

            click.Invoke(Descendants(full).OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "用量"), null);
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
            readonly BoardStore store;
            readonly Settings settings = new Settings();
            readonly List<ToolQuota> quotas = new List<ToolQuota>();
            readonly Dictionary<Tool, bool> found = new Dictionary<Tool, bool> { { Tool.Claude, true } };

            public FakeHost(params Row[] rows)
            {
                // 目录不创建，BoardStore 构造只尝试读取；后续快照全部在内存里。
                store = new BoardStore(Path.Combine(Path.GetTempPath(), "session-board-ui-" + Guid.NewGuid().ToString("N")), Dispatcher.CurrentDispatcher);
                store.Snapshot.Exists = true;
                store.Snapshot.WrittenAt = Clock.Now();
                store.Snapshot.Rows.AddRange(rows);
            }

            public BoardStore Store { get { return store; } }
            public Settings Settings { get { return settings; } }
            public Usage? Usage { get; set; }
            public long[] UsageOn(DateTime day) { return Days.ContainsKey(day) ? Days[day] : new long[Tools.All.Length]; }
            public IList<ToolQuota> Quotas { get { return quotas; } }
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
            public void Quit() { Actions.Add("quit"); }
            public void Note(string text) { Actions.Add("note:" + text); }
        }
    }
}
