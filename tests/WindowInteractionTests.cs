using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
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
            StackedCardActions();
            HiddenSessionStaysQuiet();
            StaleReasonRefresh();
            StaleRunning();
            FoldedRowsReady();
            ShadowsArePictures();
            TokenUsage();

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
            Check(Points(large, 1.18) && Points(small, 1.18) && Shows(large, "118"), "指针指着现在的速度，大表里写着数字");
            use(286000000, 85000);
            Check(Points(large, 0.085) && Points(small, 0.085) && Shows(large, "8.5") && island.ToolbarWidth == wide, "速度变了指针跟着走，工具条不变宽变窄");
            use(286000000, 23450000);
            Check(Points(large, 8.2) && Points(small, 8.2) && Shows(large, "2345"), "速度超出表盘时指针顶在头上，数字照实写");

            use(286000000, 0);
            Check(Points(large, 0) && Points(small, 0) && large.Opacity < 1 && small.Opacity < 1, "没有请求时指针回到 0，表暗下去");
            Check(Shows(full, "2.86 亿") && Shows(island, "2.86 亿") && island.ToolbarWidth == wide, "没有请求时今日用量照常写，工具条宽度不变");

            use(286000000, 1180000);
            host.Store.Snapshot.WrittenAt = Clock.Now() - 10 * 60000;
            full.Refresh();
            island.Refresh();
            Check(Shows(island, "停在") && !Shows(island, "2.86 亿") && !Shown(small), "看板停更时，工具条改写停在什么时候");
            Check(Shows(full, "2.86 亿") && Points(large, 1.18), "看板停更不影响用量，完整窗口照常写");
            use(287000000, 1180000);
            Check(Shows(island, "停在") && !Shows(island, "2.87 亿"), "停更时用量有变化，工具条上的字也不换");
            host.Store.Snapshot.WrittenAt = Clock.Now();
            island.Refresh();
            Check(Shows(island, "2.87 亿") && Shown(small) && Points(small, 1.18) && !Shows(island, "停在") && island.ToolbarWidth == wide, "恢复更新后换回最新的用量");
        }

        /// <summary>指针指着表盘上的第几格：0 在 8 点钟方向，一格 30 度。</summary>
        static bool Points(Tach tach, double mark)
        {
            double angle = tach.Children.Cast<UIElement>().Select(part => part.RenderTransform).OfType<RotateTransform>().Single().Angle;
            return Math.Abs(angle - (30 * mark - 120)) < 0.01;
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
            readonly BoardStore store;
            readonly Settings settings = new Settings();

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
