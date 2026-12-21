using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>
    /// 完整窗口的内容：标题栏、分组列表、空状态。离屏渲染时不挂在窗口上。
    /// 每组会话放在一个浅灰的托盘里，托盘上面一行组名和数量，下面每个会话一张白卡片。
    /// 照 Tone UI 的规矩，玻璃只用在浮在内容上面的东西上：列表一直延伸到标题栏底下，
    /// 列表停在最上面时标题栏和窗口底色连成一片；往下滚后标题栏变成一条玻璃，透出底下模糊过的卡片。
    /// </summary>
    sealed class FullView : Grid
    {
        const double LaneRadius = 14;
        const double LanePad = 4;
        const double RowRadius = 10;
        const double RowGap = 4;
        const double LaneGap = 8;
        const double HeaderHeight = 46;
        const double SegHeight = 30;

        readonly IBoardHost host;
        readonly Window window;
        readonly Palette p;
        readonly GlassLook glass;
        readonly StackPanel list;
        readonly ScrollViewer scroller;
        readonly Border pane;
        readonly Border unseen;
        readonly Grid bar;
        readonly VisualBrush barContent;
        readonly double barReach;
        readonly Grid emptyHost;
        bool barShown;

        Glass segThumb;
        Spring segX;
        Spring segW;
        Button segAll;
        Button segStar;
        TextBlock segAllText;
        TextBlock segStarText;
        Border pinFill;
        Grid pinGlyphHost;
        bool thumbPlaced;
        string signature;

        public FullView(IBoardHost host, Window window, Palette palette)
        {
            this.host = host;
            this.window = window;
            p = palette;
            glass = Theme.Glass(p, host.Settings.Glass, true);
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextElement.SetFontFamily(this, Ui.Font);
            TextElement.SetFontSize(this, 13);
            TextElement.SetForeground(this, p.Text);

            RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderHeight) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 列表铺满整个窗口，上面留出标题栏的高度。滚到标题栏底下的部分由 unseen 裁掉：
            // 这样合成层上的转圈也跟着被裁掉，不会画到标题栏上面；标题栏的玻璃另外按 pane 画出这部分。
            scroller = new ScrollViewer();
            SetRowSpan(scroller, 2);
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroller.Focusable = false;
            list = new StackPanel();
            pane = new Border();
            pane.Padding = new Thickness(10, HeaderHeight + 2, 10, 12);
            pane.Child = list;
            unseen = new Border();
            unseen.Child = pane;
            scroller.Content = unseen;
            Children.Add(scroller);

            // ── 标题栏的玻璃条：窗口底色上画一份模糊过的列表（多画出一圈，模糊的边缘不发虚），再盖一层半透明底色。
            barReach = glass.BarBlur * 3;
            bar = new Grid();
            bar.IsHitTestVisible = false;
            bar.ClipToBounds = true;
            bar.Opacity = 0;
            bar.Background = p.Window;
            barContent = new VisualBrush(pane);
            barContent.ViewboxUnits = BrushMappingMode.Absolute;
            barContent.ViewportUnits = BrushMappingMode.Absolute;
            barContent.Stretch = Stretch.None;
            barContent.AlignmentX = AlignmentX.Left;
            barContent.AlignmentY = AlignmentY.Top;
            System.Windows.Shapes.Rectangle blurred = new System.Windows.Shapes.Rectangle();
            blurred.Fill = barContent;
            blurred.HorizontalAlignment = HorizontalAlignment.Left;
            blurred.VerticalAlignment = VerticalAlignment.Top;
            blurred.Margin = new Thickness(-barReach, -barReach, 0, 0);
            blurred.Effect = new BlurEffect { Radius = barReach, RenderingBias = RenderingBias.Quality };
            bar.Children.Add(blurred);
            bar.Children.Add(new Border { Background = glass.BarTint });
            bar.Children.Add(new Border { BorderBrush = glass.BarLine, BorderThickness = new Thickness(0, 0, 0, 1) });
            Children.Add(bar);
            Children.Add(BuildHeader());

            OverlayScrollBar scroll = new OverlayScrollBar(scroller, p);
            SetRow(scroll, 1);
            Children.Add(scroll);
            emptyHost = new Grid();
            SetRow(emptyHost, 1);
            emptyHost.Visibility = Visibility.Collapsed;
            Children.Add(emptyHost);

            scroller.ScrollChanged += delegate { PlaceBar(); };
            SizeChanged += delegate { PlaceBar(); };
        }

        /// <summary>按滚动位置重画标题栏底下那一段：裁掉滚到标题栏底下的列表，玻璃条里换成这一段模糊后的样子。</summary>
        void PlaceBar()
        {
            double w = ActualWidth;
            double top = scroller.VerticalOffset;
            unseen.Clip = new RectangleGeometry(new Rect(-barReach, top + HeaderHeight, w + 2 * barReach, Math.Max(0, unseen.ActualHeight - top)));
            Rect area = new Rect(-barReach, top - barReach, w + 2 * barReach, HeaderHeight + 2 * barReach);
            barContent.Viewbox = area;
            barContent.Viewport = new Rect(0, 0, area.Width, area.Height);
            System.Windows.Shapes.Rectangle blurred = (System.Windows.Shapes.Rectangle)bar.Children[0];
            blurred.Width = area.Width;
            blurred.Height = area.Height;
            bool show = top > 0.5;
            if (show == barShown) return;
            barShown = show;
            if (Spring.Instant) Ui.SetOpacity(bar, show ? 1 : 0);
            else Ui.FadeOpacity(bar, show ? 1 : 0, show ? 180 : 240);
        }

        /// <summary>离屏渲染用：直接滚到 y，看标题栏的玻璃。</summary>
        public void ScrollTo(double y)
        {
            scroller.ScrollToVerticalOffset(y);
        }

        bool StarredView
        {
            get { return host.Settings.View == "starred"; }
        }

        // ───────────────────────── 标题栏 ─────────────────────────

        UIElement BuildHeader()
        {
            Grid header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            FrameworkElement spark = Ui.Spark(p.Clay, 15, 2.6);
            spark.Margin = new Thickness(14, 0, 10, 0);
            header.Children.Add(spark);

            UIElement seg = BuildSegmented();
            SetColumn(seg, 1);
            header.Children.Add(seg);

            StackPanel tools = new StackPanel();
            tools.Orientation = Orientation.Horizontal;
            tools.VerticalAlignment = VerticalAlignment.Center;
            tools.Margin = new Thickness(0, 0, 6, 0);
            SetColumn(tools, 3);

            Brush toolInk = p.Text2;
            Button floater = ToolButton("收起为浮窗", Ui.Glyph(24, 16,
                Ui.Line(Ui.RoundRect(3.5, 5, 17, 14, 3.5), toolInk, 1.7),
                Ui.Fill(Ui.RoundRect(11.5, 12, 6.5, 4.5, 1.6), toolInk)), null);
            floater.Click += delegate { host.ShowIsland(); };
            tools.Children.Add(floater);

            pinFill = new Border();
            pinFill.CornerRadius = new CornerRadius(8);
            pinFill.Background = Theme.Solid(p.ToolPress);
            pinGlyphHost = new Grid();
            Button pin = ToolButton("置顶", pinGlyphHost, pinFill);
            pin.Margin = new Thickness(2, 0, 0, 0);
            pin.Click += delegate { TogglePin(); };
            tools.Children.Add(pin);
            UpdatePin();
            header.Children.Add(tools);

            StackPanel caption = new StackPanel();
            caption.Orientation = Orientation.Horizontal;
            SetColumn(caption, 4);
            Button minimize = CaptionButton("M0 5.5h10", "最小化", false);
            minimize.Click += delegate { if (window != null) window.WindowState = WindowState.Minimized; };
            caption.Children.Add(minimize);
            Button close = CaptionButton("M0.5 0.5l9 9M9.5 0.5l-9 9", "关闭", true);
            close.Click += delegate { host.Quit(); };
            caption.Children.Add(close);
            header.Children.Add(caption);
            return header;
        }

        Button ToolButton(string tip, UIElement glyph, Border pressedFill)
        {
            Border surface = new Border();
            surface.Width = 28;
            surface.Height = 28;
            surface.CornerRadius = new CornerRadius(8);
            Grid inner = new Grid();
            if (pressedFill != null) inner.Children.Add(pressedFill);
            inner.Children.Add(glyph);
            surface.Child = inner;
            Button b = Ui.Bare(surface);
            b.ToolTip = tip;
            Ui.Hover(b, surface, p.ToolHover, p.ToolPress);
            Ui.Pressable(b);
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }

        void TogglePin()
        {
            host.Settings.Pinned = !host.Settings.Pinned;
            host.SaveSettings();
            if (window != null) window.Topmost = host.Settings.Pinned;
            UpdatePin();
        }

        void UpdatePin()
        {
            bool on = host.Settings.Pinned;
            pinFill.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            Brush ink = on ? p.Text : p.Text2;
            pinGlyphHost.Children.Clear();
            pinGlyphHost.Children.Add(Ui.Glyph(24, 16,
                Ui.Line("M9.5 3.5h5l-.8 5 3.3 3.2v1.8H7v-1.8l3.3-3.2z", ink, 1.7),
                Ui.Line("M12 13.5V20", ink, 1.7)));
        }

        Button CaptionButton(string data, string tip, bool isClose)
        {
            SolidColorBrush ink = new SolidColorBrush(((SolidColorBrush)p.Text2).Color);
            System.Windows.Shapes.Path path = Ui.Line(data, ink, 1);
            path.StrokeStartLineCap = PenLineCap.Flat;
            path.StrokeEndLineCap = PenLineCap.Flat;
            Border surface = new Border();
            surface.Width = isClose ? 46 : 44;
            surface.Child = Ui.Glyph(10, 10, path);
            Button b = Ui.Bare(surface);
            b.Cursor = Cursors.Arrow;
            b.ToolTip = tip;
            if (isClose)
            {
                Ui.Hover(b, surface, p.CloseHover, Theme.Rgba(p.CloseHover.R, p.CloseHover.G, p.CloseHover.B, 0.8));
                Color rest = ink.Color;
                b.MouseEnter += delegate { Ui.FadeColor(ink, Colors.White, 120); };
                b.MouseLeave += delegate { Ui.FadeColor(ink, rest, 160); };
            }
            else
            {
                Ui.Hover(b, surface, p.ToolHover, p.ToolPress);
            }
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }

        /// <summary>胶囊形的切换：浅灰的槽里一颗水滴状的小玻璃（Tone UI 的 pill-active）滑到选中的那一项下面。</summary>
        UIElement BuildSegmented()
        {
            Border track = new Border();
            track.Height = SegHeight;
            track.CornerRadius = new CornerRadius(SegHeight / 2);
            track.Background = p.SegTrack;
            track.Padding = new Thickness(3);
            track.VerticalAlignment = VerticalAlignment.Center;

            Grid inner = new Grid();
            segThumb = new Glass(glass.Pill, (SegHeight - 6) / 2);
            segThumb.HorizontalAlignment = HorizontalAlignment.Left;
            TranslateTransform shift = new TranslateTransform();
            segThumb.RenderTransform = shift;
            // 水滴横向滑过去时略微冲过头再回来（阻尼 0.72，约 4%）；宽度不回弹，回弹的宽度看起来像被拉伸。
            segX = new Spring(0, 0.32, 0.72, 0.05, v => shift.X = v);
            segW = new Spring(50, 0.32, 1.0, 0.05, v => segThumb.Width = v);
            inner.Children.Add(segThumb);

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            segAll = SegButton("全部", out segAllText);
            segAll.Click += delegate { SetView("all"); };
            segStar = SegButton("关注", out segStarText);
            segStar.Margin = new Thickness(2, 0, 0, 0);
            segStar.Click += delegate { SetView("starred"); };
            row.Children.Add(segAll);
            row.Children.Add(segStar);
            inner.Children.Add(row);
            track.Child = inner;

            StyleSegments();
            // 第一次排好版、按钮有了宽度时把滑块放到位（离屏渲染没有 Loaded，所以看大小）；之后只由切换视图来移动。
            track.SizeChanged += delegate { if (!thumbPlaced) PlaceThumb(false); };
            return track;
        }

        Button SegButton(string label, out TextBlock text)
        {
            text = Ui.Text(label, 12.5, p.Text2, FontWeights.Normal);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            Border surface = new Border();
            surface.Height = 24;
            surface.MinWidth = 50;
            surface.Padding = new Thickness(12, 0, 12, 0);
            surface.Background = Brushes.Transparent;
            surface.Child = text;
            Button b = Ui.Bare(surface);
            Ui.Pressable(b);
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }

        void StyleSegments()
        {
            bool starred = StarredView;
            segAllText.Foreground = starred ? p.Text2 : p.Text;
            segAllText.FontWeight = starred ? FontWeights.Normal : FontWeights.SemiBold;
            segStarText.Foreground = starred ? p.Text : p.Text2;
            segStarText.FontWeight = starred ? FontWeights.SemiBold : FontWeights.Normal;
        }

        void PlaceThumb(bool animate)
        {
            bool starred = StarredView;
            double x = starred ? segAll.ActualWidth + segStar.Margin.Left : 0;
            double w = starred ? segStar.ActualWidth : segAll.ActualWidth;
            if (w <= 0) return;
            thumbPlaced = true;
            if (animate)
            {
                segX.To(x);
                segW.To(w);
            }
            else
            {
                segX.Snap(x);
                segW.Snap(w);
            }
        }

        void SetView(string view)
        {
            if (host.Settings.View == view) return;
            host.Settings.View = view;
            host.SaveSettings();
            StyleSegments();
            // 字重变化会改变按钮宽度，等这一轮布局完成后再移动滑块。
            Dispatcher.BeginInvoke(new Action(delegate { PlaceThumb(true); }), DispatcherPriority.Loaded);
            scroller.ScrollToVerticalOffset(0);
            Refresh();
        }

        // ───────────────────────── 列表 ─────────────────────────

        public void Refresh()
        {
            long now = Clock.Now();
            Snapshot snap = host.Store.Snapshot;
            bool starred = StarredView;
            BoardView view = BoardView.Build(snap, starred, now);
            bool stale = host.Store.IsStale(now);
            string next = Signature(snap, view, starred, stale, now);
            if (next == signature) return;
            signature = next;
            Rebuild(snap, view, starred, stale, now);
        }

        string Signature(Snapshot snap, BoardView view, bool starred, bool stale, long now)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(snap.Exists).Append('|').Append(snap.Rows.Count).Append('|').Append(starred).Append('|');
            sb.Append(stale ? snap.StaleReason(now) : "fresh").Append('\n');
            foreach (List<Row> rows in new[] { view.Waiting, view.Failed, view.Done, view.Running, view.Stopped })
            {
                foreach (Row r in rows)
                {
                    sb.Append(r.Id).Append('|').Append((int)r.Group).Append('|').Append(r.Title).Append('|')
                      .Append(r.Project).Append('|').Append(r.Starred).Append(host.Settings.IslandHidden.Contains(r.Id)).Append('|').Append(TimeText.Ago(r.LastActivityAt, now)).Append('\n');
                }
                sb.Append("--\n");
            }
            return sb.ToString();
        }

        void Rebuild(Snapshot snap, BoardView view, bool starred, bool stale, long now)
        {
            list.Children.Clear();
            emptyHost.Children.Clear();
            emptyHost.Visibility = Visibility.Collapsed;

            if (!snap.Exists || snap.Rows.Count == 0)
            {
                ShowEmpty(true, "还没有会话数据", "打开任意一个 Claude 桌面会话，这里就会列出所有项目的会话");
                return;
            }

            if (stale) list.Children.Add(StaleBanner(snap.StaleReason(now)));

            AddLane("等你处理", view.Waiting, Group.Waiting, now);
            AddLane("出错", view.Failed, Group.Failed, now);
            AddLane("完成未读", view.Done, Group.Done, now);
            AddLane("运行中", view.Running, Group.Running, now);
            if (view.Stopped.Count > 0) list.Children.Add(StoppedLane(view.Stopped, starred, now));

            if (view.Visible == 0)
            {
                if (starred) ShowEmpty(false, "还没有关注的会话", "在「全部」里点会话右端的星标");
                else ShowEmpty(false, "24 小时内没有会话活动", null);
            }

            if (list.Children.Count > 0)
            {
                FrameworkElement last = (FrameworkElement)list.Children[list.Children.Count - 1];
                last.Margin = new Thickness(0);
            }
        }

        void ShowEmpty(bool withFigure, string title, string body)
        {
            StackPanel panel = new StackPanel();
            panel.HorizontalAlignment = HorizontalAlignment.Center;
            panel.VerticalAlignment = VerticalAlignment.Center;
            panel.Margin = new Thickness(14, 0, 14, 60);

            if (withFigure)
            {
                // 一个托盘里放一张卡片，卡片上是火花：和列表用的是同一套形状。
                Border tray = new Border();
                tray.Width = 56;
                tray.Height = 56;
                tray.CornerRadius = new CornerRadius(16);
                tray.Background = p.Lane;
                tray.HorizontalAlignment = HorizontalAlignment.Center;
                tray.Margin = new Thickness(0, 0, 0, 18);
                Sheet card = new Sheet(11, p.Card, p.CardRing, CardShadow(), 1);
                card.Width = 40;
                card.Height = 40;
                card.Content.Child = Ui.Spark(p.Clay, 17, 2.4);
                tray.Child = card;
                panel.Children.Add(tray);
            }

            TextBlock heading = Ui.Text(title, 15, p.Text, FontWeights.SemiBold);
            heading.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(heading);

            if (body != null)
            {
                TextBlock text = Ui.Text(body, 13, p.Text2, FontWeights.Normal);
                text.TextWrapping = TextWrapping.Wrap;
                text.TextTrimming = TextTrimming.None;
                text.TextAlignment = TextAlignment.Center;
                text.MaxWidth = 240;
                text.LineHeight = 20;
                text.Margin = new Thickness(0, 6, 0, 0);
                text.HorizontalAlignment = HorizontalAlignment.Center;
                panel.Children.Add(text);
            }

            emptyHost.Children.Add(panel);
            emptyHost.Visibility = Visibility.Visible;
        }

        UIElement StaleBanner(string reason)
        {
            Border banner = new Border();
            banner.CornerRadius = new CornerRadius(12);
            banner.Background = p.WarnBg;
            banner.BorderBrush = p.WarnRing;
            banner.BorderThickness = new Thickness(1);
            banner.Padding = new Thickness(12, 9, 12, 9);
            banner.Margin = new Thickness(0, 0, 0, LaneGap);
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            FrameworkElement clock = Ui.StaleClock(Theme.Solid(p.Waiting));
            clock.VerticalAlignment = VerticalAlignment.Top;
            clock.Margin = new Thickness(0, 2, 0, 0);
            row.Children.Add(clock);
            TextBlock text = Ui.Text(reason, 12.5, p.Text2, FontWeights.Normal);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            text.LineHeight = 19;
            text.Margin = new Thickness(10, 0, 0, 0);
            SetColumn(text, 1);
            row.Children.Add(text);
            banner.Child = row;
            return banner;
        }

        /// <summary>卡片底下很浅的一道投影。投影源往里收 1px，圆角边上不露出黑边。</summary>
        DropShadowEffect CardShadow()
        {
            return Ui.Shadow(p.Shadow, p.CardShadowOpacity, 4, 2);
        }

        /// <summary>托盘：浅灰底，里面是标题行和一列卡片。</summary>
        Border Lane(UIElement head, UIElement rows)
        {
            Border lane = new Border();
            lane.CornerRadius = new CornerRadius(LaneRadius);
            lane.Background = p.Lane;
            lane.Padding = new Thickness(LanePad);
            lane.Margin = new Thickness(0, 0, 0, LaneGap);
            StackPanel stack = new StackPanel();
            stack.Children.Add(head);
            stack.Children.Add(rows);
            lane.Child = stack;
            return lane;
        }

        /// <summary>托盘上的组名和数量。</summary>
        StackPanel LaneLabel(string label, int count)
        {
            StackPanel head = new StackPanel();
            head.Orientation = Orientation.Horizontal;
            head.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(Ui.Text(label, 12, p.Text2, FontWeights.SemiBold));
            Border chip = new Border();
            chip.MinWidth = 18;
            chip.Height = 18;
            chip.Padding = new Thickness(5, 0, 5, 0);
            chip.CornerRadius = new CornerRadius(6);
            chip.Background = p.Chip;
            chip.Margin = new Thickness(6, 0, 0, 0);
            chip.VerticalAlignment = VerticalAlignment.Center;
            TextBlock n = Ui.Numeric(count.ToString(), 11, p.Text2);
            n.FontWeight = FontWeights.SemiBold;
            n.HorizontalAlignment = HorizontalAlignment.Center;
            chip.Child = n;
            head.Children.Add(chip);
            return head;
        }

        void AddRow(StackPanel rows, UIElement row)
        {
            if (rows.Children.Count > 0) ((FrameworkElement)row).Margin = new Thickness(0, RowGap, 0, 0);
            rows.Children.Add(row);
        }

        void AddLane(string label, List<Row> rows, Group group, long now)
        {
            if (rows.Count == 0) return;
            StackPanel head = LaneLabel(label, rows.Count);
            Border headRow = new Border();
            headRow.Height = 30;
            headRow.Padding = new Thickness(10, 0, 8, 0);
            headRow.Child = head;
            StackPanel stack = new StackPanel();
            foreach (Row r in rows) AddRow(stack, MainRow(r, group, now));
            list.Children.Add(Lane(headRow, stack));
        }

        /// <summary>一个会话一张卡片：状态、标题和项目，右端是时间，指针移上去换成关注按钮。</summary>
        UIElement MainRow(Row row, Group group, long now)
        {
            Grid content = new Grid();
            content.Margin = new Thickness(12, 0, 12, 0);
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.Children.Add(Ui.Status(group, p, false));

            StackPanel texts = new StackPanel();
            texts.VerticalAlignment = VerticalAlignment.Center;
            SetColumn(texts, 2);
            TrailPanel titleLine = new TrailPanel();
            titleLine.Gap = 5;
            titleLine.Children.Add(Ui.Text(row.Title, 13.5, p.Text, FontWeights.Medium));
            if (row.Starred) titleLine.Children.Add(Ui.SmallStar(p.Star));
            texts.Children.Add(titleLine);
            string meta = group == Group.Waiting ? row.Project + " · " + TimeText.Waited(row.LastActivityAt, now) : row.Project;
            TextBlock metaText = Ui.Text(meta, 12, p.Text3, FontWeights.Normal);
            metaText.Margin = new Thickness(0, 1, 0, 0);
            texts.Children.Add(metaText);
            content.Children.Add(texts);

            TextBlock time = group == Group.Failed || group == Group.Done
                ? Ui.Numeric(TimeText.Ago(row.LastActivityAt, now), 12, p.Text3) : null;
            Button star = StarButton(row);
            content.Children.Add(RowEnd(time, star));
            return RowCard(content, 54, row, time, star);
        }

        /// <summary>行的右端：平时是时间（有的话），指针移到行上时换成关注按钮。</summary>
        static Grid RowEnd(TextBlock time, Button star)
        {
            Grid end = new Grid();
            end.Margin = new Thickness(10, 0, 0, 0);
            SetColumn(end, 3);
            if (time != null)
            {
                time.HorizontalAlignment = HorizontalAlignment.Right;
                time.VerticalAlignment = VerticalAlignment.Center;
                end.Children.Add(time);
            }
            end.Children.Add(star);
            return end;
        }

        /// <summary>关注按钮：没关注时是空心星，关注了是实心的关注色。</summary>
        Button StarButton(Row row)
        {
            System.Windows.Shapes.Path glyph = Ui.Line(Ui.StarTool, row.Starred ? p.Star : p.Text2, 1.3);
            if (row.Starred) glyph.Fill = p.Star;
            Border disk = new Border();
            disk.Width = 24;
            disk.Height = 24;
            disk.CornerRadius = new CornerRadius(7);
            disk.Background = Theme.Solid(p.ToolHover);
            Border surface = new Border();
            surface.CornerRadius = new CornerRadius(7);
            surface.Child = Ui.Glyph(16, 14, glyph);
            disk.Child = surface;
            Button b = Ui.Bare(disk);
            b.HorizontalAlignment = HorizontalAlignment.Right;
            b.VerticalAlignment = VerticalAlignment.Center;
            b.ToolTip = row.Starred ? "取消关注" : "关注";
            Ui.Hover(b, surface, p.ToolHover, p.ToolPress);
            Ui.Pressable(b);
            b.Click += delegate { host.ToggleStar(row); };
            return b;
        }

        /// <summary>把一行内容放进一张卡片：白底、细描边、很浅的投影，悬停时整张卡片微微变深，可以点、可以右键。</summary>
        Button RowCard(Grid content, double height, Row row, TextBlock time, Button star)
        {
            Sheet card = new Sheet(RowRadius, p.Card, p.CardRing, CardShadow(), 1);
            card.Height = height;
            Grid inner = new Grid();
            Border surface = new Border();
            surface.CornerRadius = new CornerRadius(RowRadius);
            inner.Children.Add(surface);
            inner.Children.Add(content);
            card.Content.Child = inner;

            Button b = Ui.Bare(card);
            b.Click += (sender, e) =>
            {
                // 关注按钮也在这一行里；它冒泡过来的 Click 不代表点击了整行。
                if (e.OriginalSource == b) host.OpenSession(row);
            };
            Ui.Hover(b, surface, p.RowHover, p.RowPress);
            // 指针在行上时，右端的时间换成关注按钮。点了关注整个列表会重建，新的这一行建好时指针已经在上面，直接显示按钮。
            star.Opacity = 0;
            star.IsHitTestVisible = false;
            Action<bool, double> showStar = (on, ms) =>
            {
                star.IsHitTestVisible = on;
                Ui.FadeOpacity(star, on ? 1 : 0, ms);
                if (time != null) Ui.FadeOpacity(time, on ? 0 : 1, ms);
            };
            b.MouseEnter += delegate { showStar(true, 140); };
            b.MouseLeave += delegate { showStar(false, 180); };
            b.Loaded += delegate { if (b.IsMouseOver) showStar(true, 0); };
            ContextMenu menu = Ui.Menu(p);
            menu.Items.Add(Ui.MenuEntry(row.Starred ? "取消关注" : "关注", delegate { host.ToggleStar(row); }));
            menu.Items.Add(Ui.MenuEntry("打开会话", delegate { host.OpenSession(row); }));
            if (host.Settings.IslandHidden.Contains(row.Id))
            {
                menu.Items.Add(Ui.MenuEntry("放回浮窗", delegate
                {
                    host.Settings.IslandHidden.Remove(row.Id);
                    host.SaveSettings();
                    Refresh();
                }));
            }
            b.ContextMenu = menu;
            return b;
        }

        /// <summary>已停下的会话：托盘标题可以点，收起时只剩标题一行。</summary>
        UIElement StoppedLane(List<Row> rows, bool starred, long now)
        {
            FrameworkElement chevron = Ui.Glyph(24, 12, Ui.Line("M9 6l6 6-6 6", p.Text2, 2.6));
            RotateTransform turn = new RotateTransform();
            chevron.RenderTransform = turn;
            chevron.RenderTransformOrigin = new Point(0.5, 0.5);
            bool open = host.Settings.IdleOpen;
            Spring turnSpring = new Spring(open ? 90 : 0, 0.3, 1.0, 0.2, v => turn.Angle = v);

            StackPanel label = LaneLabel(starred ? "已停下" : "已停下 · 24 小时内", rows.Count);
            chevron.Margin = new Thickness(0, 0, 6, 0);
            label.Children.Insert(0, chevron);

            Border surface = new Border();
            surface.Height = 30;
            surface.CornerRadius = new CornerRadius(LaneRadius - LanePad);
            surface.Padding = new Thickness(8, 0, 8, 0);
            surface.Child = label;
            Button toggle = Ui.Bare(surface);
            Ui.Hover(toggle, surface, p.ToolHover, p.ToolPress);
            Ui.Pressable(toggle);

            StackPanel stack = new StackPanel();
            foreach (Row r in rows) AddRow(stack, StoppedRow(r, now));
            stack.Visibility = open ? Visibility.Visible : Visibility.Collapsed;

            toggle.Click += delegate
            {
                bool next = !host.Settings.IdleOpen;
                host.Settings.IdleOpen = next;
                host.SaveSettings();
                stack.Visibility = next ? Visibility.Visible : Visibility.Collapsed;
                turnSpring.To(next ? 90 : 0);
            };
            return Lane(toggle, stack);
        }

        /// <summary>已停下的一行更紧凑：标题和项目排在同一行。</summary>
        UIElement StoppedRow(Row row, long now)
        {
            Grid content = new Grid();
            content.Margin = new Thickness(12, 0, 12, 0);
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.Children.Add(Ui.Status(Group.Stopped, p, false));

            TrailPanel line = new TrailPanel();
            line.Gap = 8;
            line.AlignBottom = true;
            line.VerticalAlignment = VerticalAlignment.Center;
            TextBlock title = Ui.Text(row.Title, 13, p.Text, FontWeights.Normal);
            if (row.Starred)
            {
                TrailPanel withStar = new TrailPanel();
                withStar.Gap = 5;
                withStar.Children.Add(title);
                withStar.Children.Add(Ui.SmallStar(p.Star));
                line.Children.Add(withStar);
            }
            else
            {
                line.Children.Add(title);
            }
            TextBlock project = Ui.Text(row.Project, 12, p.Text3, FontWeights.Normal);
            project.MaxWidth = 120;
            project.Margin = new Thickness(0, 0, 0, 1);
            line.Children.Add(project);
            SetColumn(line, 2);
            content.Children.Add(line);

            TextBlock time = Ui.Numeric(TimeText.Ago(row.LastActivityAt, now), 12, p.Text3);
            Button star = StarButton(row);
            content.Children.Add(RowEnd(time, star));
            return RowCard(content, 38, row, time, star);
        }
    }

    /// <summary>完整窗口：实色背景 + 自绘标题栏（列表滚动后变成一条玻璃），圆角和投影由系统画。</summary>
    sealed class MainWindow : Window
    {
        readonly IBoardHost host;
        readonly Grid root = new Grid();
        FullView view;

        public MainWindow(IBoardHost host)
        {
            this.host = host;
            Settings s = host.Settings;
            Title = "会话看板";
            Width = s.FullWidth;
            Height = s.FullHeight;
            MinWidth = 320;
            MinHeight = 360;
            // 上次的位置是物理像素，窗口建好后再挪过去：到了缩放比例不同的显示器上，WPF 会按那块屏的比例重排。
            bool placed = OnScreen(s.FullX, s.FullY, s.FullWidth * Native.ScaleAt(new Point(s.FullX, s.FullY)));
            WindowStartupLocation = placed ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen;
            Topmost = s.Pinned;

            WindowChrome chrome = new WindowChrome();
            chrome.CaptionHeight = 46;
            chrome.GlassFrameThickness = new Thickness(-1);
            chrome.ResizeBorderThickness = new Thickness(6);
            chrome.UseAeroCaptionButtons = false;
            chrome.CornerRadius = new CornerRadius(0);
            WindowChrome.SetWindowChrome(this, chrome);

            Content = root;
            SourceInitialized += delegate
            {
                IntPtr handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (placed) Native.MoveWindow(handle, (int)Math.Round(s.FullX), (int)Math.Round(s.FullY));
                SpinLayers.Attach(this, handle, host.Note);
                Native.UseOwnCaptionButtons(this);
                Native.RoundCorners(this);
                ApplyTheme();
            };
            Loaded += delegate { FitToWorkArea(); };
            Deactivated += delegate { RememberBounds(); };
            Closing += OnClosing;
        }

        /// <summary>
        /// 整个窗口放进所在显示器的工作区：笔记本屏幕小、缩放比例大时，默认 700 高的窗口下面会被任务栏挡住，
        /// 上次在大显示器上存下的大小也可能放不下。
        /// </summary>
        void FitToWorkArea()
        {
            PresentationSource source = PresentationSource.FromVisual(this);
            IntPtr handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (source == null || source.CompositionTarget == null || handle == IntPtr.Zero) return;
            double s = source.CompositionTarget.TransformToDevice.M11;
            Native.NativeRect work = Native.WorkArea(handle);
            Rect area = new Rect(work.Left / s, work.Top / s, (work.Right - work.Left) / s, (work.Bottom - work.Top) / s);
            if (Width > area.Width) Width = area.Width;
            if (Height > area.Height) Height = area.Height;
            Left = Math.Max(area.Left, Math.Min(Left, area.Right - Width));
            Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
        }

        /// <summary>窗口左上角在 (x, y)、宽 width 时（都是物理像素），标题栏有没有一块落在某块显示器上：有才拖得回来。</summary>
        public static bool OnScreen(double x, double y, double width)
        {
            if (double.IsNaN(x) || double.IsNaN(y)) return false;
            Native.NativeRect strip = new Native.NativeRect
            {
                Left = (int)Math.Round(x + 40),
                Top = (int)Math.Round(y),
                Right = (int)Math.Round(x + Math.Max(80, width - 40)),
                Bottom = (int)Math.Round(y + 30),
            };
            return Native.OnAnyScreen(strip);
        }

        public void ApplyTheme()
        {
            Palette p = Theme.Current;
            Background = p.Window;
            Native.SetDark(this, p.Dark);
            view = new FullView(host, this, p);
            root.Children.Clear();
            root.Children.Add(view);
            view.Refresh();
        }

        public void Refresh()
        {
            if (view != null) view.Refresh();
        }

        public void RememberBounds()
        {
            if (WindowState != WindowState.Normal || !IsLoaded) return;
            Settings s = host.Settings;
            Point at = Native.WindowPosition(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            s.FullX = at.X;
            s.FullY = at.Y;
            s.FullWidth = ActualWidth;
            s.FullHeight = ActualHeight;
            host.SaveSettings();
        }

        void OnClosing(object sender, CancelEventArgs e)
        {
            RememberBounds();
            // Alt+F4 和标题栏的关闭按钮一样：退出整个看板。
            if (!host.Quitting)
            {
                e.Cancel = true;
                Dispatcher.BeginInvoke(new Action(host.Quit));
            }
        }
    }
}
