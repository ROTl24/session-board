using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
            StaleReasonRefresh();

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
            public bool Quitting { get { return false; } }
            public void SaveSettings() { }
            public void OpenSession(Row row) { Actions.Add("open:" + row.Id); }
            public void ToggleStar(Row row) { Actions.Add("star:" + row.Id); }
            public void StopSession(Row row) { Actions.Add("stop:" + row.Id); }
            public void ShowFull() { Actions.Add("full"); }
            public void ShowIsland() { Actions.Add("island"); }
            public void Quit() { Actions.Add("quit"); }
            public void Note(string text) { Actions.Add("note:" + text); }
        }
    }
}
