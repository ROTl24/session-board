using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>
    /// 完整窗口的内容：标题栏，会话列表（全部或者只看关注）、用量或者贴纸，最下面是仪表盘。离屏渲染时不挂在窗口上。
    /// 玻璃只用在浮在内容上面的东西上：内容一直延伸到标题栏底下，停在最上面时标题栏和窗口底色连成一片；
    /// 往下滚后标题栏变成一条玻璃，透出底下模糊过的行。
    /// 标题栏最左边的标记对齐列表的图标列，点它选显示哪些工具、用谁的颜色；切换的水滴左边对齐列表的文字列。
    /// </summary>
    sealed class FullView : Grid
    {
        const double HeaderHeight = 46;
        const double FooterHeight = 100;
        const double SegWidth = 43;
        const double SegHeight = 26;
        /// <summary>仪表盘上，“今日 token”最多占多宽，它和油表、油表和转速表各隔多远，油表之间隔多远。</summary>
        const double TodayWidth = 76;
        const double TodayGap = 10;
        const double TachGap = 12;
        const double FuelGap = 8;
        /// <summary>切换的几格，存进设置里的写法和显示的字。</summary>
        static readonly string[] Views = { "all", "starred", "usage", "stickers" };
        static readonly string[] ViewNames = { "全部", "关注", "用量", "贴纸" };

        readonly IBoardHost host;
        readonly Window window;
        readonly Palette p;
        readonly GlassLook glass;
        readonly BoardList list;
        readonly UsagePage usagePage;
        readonly StickerPage stickerPage;
        readonly ScrollViewer scroller;
        readonly Border pane;
        readonly Border unseen;
        readonly Grid bar;
        readonly Border blurred;
        readonly VisualBrush barContent;
        readonly double barReach;
        readonly Grid emptyHost;
        string emptyShown;
        bool barShown;

        Border footerLine;
        Grid usageRow;
        Button todayButton;
        TextBlock usageTotal;
        Button fuelsButton;
        StackPanel fuels;
        Tach tach;
        UsageTip usageTip;
        QuotaTip quotaTip;
        bool footerLineShown;

        Button toolsButton;
        ContextMenu toolsMenu;
        Spring segX;
        readonly SolidColorBrush[] segInks = new SolidColorBrush[Views.Length];
        readonly TextBlock[] segTexts = new TextBlock[Views.Length];
        Border pinFill;
        Grid pinGlyphHost;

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
            Resources.Add(typeof(ToolTip), Ui.Tips(p));

            RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderHeight) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(FooterHeight) });

            // 内容从窗口顶边铺到仪表盘上边，上面留出标题栏的高度。滚到标题栏底下的部分由 unseen 裁掉：
            // 这样合成层上的转圈也跟着被裁掉，不会画到标题栏上面；标题栏的玻璃另外按 pane 画出这部分。
            scroller = new ScrollViewer();
            SetRowSpan(scroller, 2);
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroller.Focusable = false;
            list = new BoardList(host, p, Refresh);
            usagePage = new UsagePage(host, p);
            usagePage.Visibility = Visibility.Collapsed;
            stickerPage = new StickerPage(host, p, glass, scroller);
            stickerPage.Visibility = Visibility.Collapsed;
            // 下面不留空，700 高的窗口正好放下全部贴纸，不用滚。
            stickerPage.Margin = new Thickness(0, 2, 0, -10);
            Grid content = new Grid();
            content.Children.Add(list);
            content.Children.Add(usagePage);
            content.Children.Add(stickerPage);
            pane = new Border();
            pane.Padding = new Thickness(0, HeaderHeight + 2, 0, 10);
            pane.Child = content;
            unseen = new Border();
            unseen.Child = pane;
            scroller.Content = unseen;
            Children.Add(scroller);

            // ── 标题栏的玻璃条：窗口底色上画一份模糊过的内容（多画出一圈，模糊的边缘不发虚），再盖一层半透明底色。
            // 模糊在缩到四分之一的图上做：模糊过的画面没有细节，放大回来看不出差别，滚动时每一帧要算的像素少十几倍。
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
            blurred = new Border();
            blurred.HorizontalAlignment = HorizontalAlignment.Left;
            blurred.VerticalAlignment = VerticalAlignment.Top;
            blurred.Margin = new Thickness(-barReach, -barReach, 0, 0);
            blurred.CacheMode = new BitmapCache(0.25);
            blurred.Child = new Border { Background = barContent, Effect = new BlurEffect { Radius = barReach, RenderingBias = RenderingBias.Quality } };
            bar.Children.Add(blurred);
            bar.Children.Add(new Border { Background = glass.BarTint });
            bar.Children.Add(new Border { BorderBrush = glass.BarLine, BorderThickness = new Thickness(0, 0, 0, 1) });
            Children.Add(bar);
            Children.Add(BuildHeader());
            UIElement footer = BuildFooter();
            SetRow(footer, 2);
            Children.Add(footer);

            OverlayScrollBar scroll = new OverlayScrollBar(scroller, p);
            SetRow(scroll, 1);
            Children.Add(scroll);
            emptyHost = new Grid();
            SetRow(emptyHost, 1);
            emptyHost.Visibility = Visibility.Collapsed;
            Children.Add(emptyHost);

            scroller.ScrollChanged += delegate { PlaceBar(); };
            SizeChanged += delegate
            {
                PlaceBar();
                ShowQuotas(Clock.Now());
            };
        }

        /// <summary>按滚动位置重画标题栏底下那一段：裁掉滚到标题栏底下的内容，玻璃条里换成这一段模糊后的样子。</summary>
        void PlaceBar()
        {
            double w = ActualWidth;
            double top = scroller.VerticalOffset;
            unseen.Clip = new RectangleGeometry(new Rect(-barReach, top + HeaderHeight, w + 2 * barReach, Math.Max(0, unseen.ActualHeight - top)));
            Rect area = new Rect(-barReach, top - barReach, w + 2 * barReach, HeaderHeight + 2 * barReach);
            barContent.Viewbox = area;
            barContent.Viewport = new Rect(0, 0, area.Width, area.Height);
            blurred.Width = area.Width;
            blurred.Height = area.Height;
            Reveal(bar, top > 0.5, ref barShown);
            Reveal(footerLine, top < scroller.ScrollableHeight - 0.5, ref footerLineShown);
        }

        /// <summary>内容有一截在标题栏底下时出现玻璃条，下面还有没露出来的时出现分隔线。</summary>
        static void Reveal(UIElement edge, bool show, ref bool shown)
        {
            if (show == shown) return;
            shown = show;
            if (Spring.Instant) Ui.SetOpacity(edge, show ? 1 : 0);
            else Ui.FadeOpacity(edge, show ? 1 : 0, show ? 180 : 240);
        }

        /// <summary>离屏渲染用：直接滚到 y，看标题栏的玻璃。</summary>
        public void ScrollTo(double y)
        {
            scroller.ScrollToVerticalOffset(y);
        }

        /// <summary>离屏渲染用：在贴纸册里点开这一张。</summary>
        public void PickSticker(string key)
        {
            stickerPage.Preview(key);
        }

        /// <summary>离屏渲染时没有窗口，直接画成最后的样子。</summary>
        bool Animating
        {
            get { return window != null && window.IsVisible; }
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

            // 宽是单数，17px 的标记落在正中的整像素上。
            const double size = 29;
            Border opened = new Border();
            opened.CornerRadius = new CornerRadius(size / 2);
            opened.Background = Theme.Solid(p.ToolHover);
            opened.Visibility = Visibility.Hidden;
            toolsButton = ToolButton("工具和颜色", Ui.Mark(p.Brand, p.Accent, BoardRow.IconSize), opened, size);
            double around = (size - BoardRow.IconSize) / 2;
            toolsButton.Margin = new Thickness(BoardRow.IconX - around, 0, BoardRow.TextX - BoardRow.IconX - BoardRow.IconSize - around, 0);
            toolsButton.VerticalAlignment = VerticalAlignment.Center;
            BuildToolsMenu(opened);
            header.Children.Add(toolsButton);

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
                Ui.Fill(Ui.RoundRect(11.5, 12, 6.5, 4.5, 1.6), toolInk)), null, 28);
            floater.Click += delegate { host.ShowIsland(); };
            tools.Children.Add(floater);

            pinFill = new Border();
            pinFill.CornerRadius = new CornerRadius(14);
            pinFill.Background = Theme.Solid(p.ToolPress);
            pinGlyphHost = new Grid();
            Button pin = ToolButton("置顶", pinGlyphHost, pinFill, 28);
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

        /// <summary>点左上角的标记打开的菜单。</summary>
        void BuildToolsMenu(Border opened)
        {
            toolsMenu = Ui.Menu(p);
            toolsMenu.PlacementTarget = this;
            toolsMenu.Placement = PlacementMode.Custom;
            toolsMenu.HorizontalOffset = 0;
            toolsMenu.VerticalOffset = 0;
            toolsMenu.CustomPopupPlacementCallback = Ui.PlaceAt(this, toolsButton, -3, toolsButton, false, 5.5);
            // 菜单开着时再点一下，按下时菜单先收起，紧接着的点击不能又把它打开。
            bool closedByPress = false;
            toolsButton.Click += delegate
            {
                if (closedByPress)
                {
                    closedByPress = false;
                    return;
                }
                FillTools(toolsMenu);
                opened.Visibility = Visibility.Visible;
                toolsMenu.IsOpen = true;
            };
            toolsMenu.Closed += delegate
            {
                opened.Visibility = Visibility.Hidden;
                closedByPress = Mouse.LeftButton == MouseButtonState.Pressed && new Rect(toolsButton.RenderSize).Contains(Mouse.GetPosition(toolsButton));
            };
        }

        /// <summary>这台电脑上找到的工具，勾了的才显示；最下面选重点色。</summary>
        public void FillTools(ContextMenu menu)
        {
            menu.Items.Clear();
            IDictionary<Tool, bool> found = host.Found;
            // 只有一种工具、又显示着，没有什么可选的。
            if (found.Count > 1 || found.Values.Contains(false))
            {
                foreach (KeyValuePair<Tool, bool> one in found)
                {
                    Tool tool = one.Key;
                    menu.Items.Add(Ui.MenuTool(p, tool, one.Value, shown => host.Choose(tool, shown)));
                }
                menu.Items.Add(Ui.MenuDivider(p));
            }
            menu.Items.Add(Ui.MenuBrands(p, menu, host.SetBrand));
        }

        Button ToolButton(string tip, UIElement glyph, Border pressedFill, double size)
        {
            Border surface = new Border();
            surface.Width = size;
            surface.Height = size;
            surface.CornerRadius = new CornerRadius(size / 2);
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
            GlyphPart path = Ui.Line(data, ink, 1);
            path.Cap = PenLineCap.Flat;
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

        /// <summary>切换看全部、只看关注、看用量还是看贴纸：一颗水滴状的小玻璃滑到选中的那一项下面。</summary>
        UIElement BuildSegmented()
        {
            Grid track = new Grid();
            track.VerticalAlignment = VerticalAlignment.Center;
            Glass thumb = new Glass(glass.Pill, SegHeight / 2);
            thumb.HorizontalAlignment = HorizontalAlignment.Left;
            thumb.Width = SegWidth;
            TranslateTransform shift = new TranslateTransform();
            thumb.RenderTransform = shift;
            // 水滴滑过去时略微冲过头再回来（阻尼 0.72，约 4%）。
            segX = new Spring(ViewIndex * SegWidth, 0.32, 0.72, 0.05, v => shift.X = v);
            track.Children.Add(thumb);

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            for (int i = 0; i < Views.Length; i++)
            {
                int at = i;
                SolidColorBrush ink = new SolidColorBrush();
                segInks[i] = ink;
                segTexts[i] = Ui.Text(ViewNames[i], 13, ink, FontWeights.Normal);
                segTexts[i].HorizontalAlignment = HorizontalAlignment.Center;
                Border surface = new Border();
                surface.Width = SegWidth;
                surface.Height = SegHeight;
                surface.Background = Brushes.Transparent;
                surface.Child = segTexts[i];
                Button b = Ui.Bare(surface);
                AutomationProperties.SetName(b, ViewNames[i]);
                Ui.Pressable(b);
                WindowChrome.SetIsHitTestVisibleInChrome(b, true);
                b.MouseEnter += delegate { Ui.FadeColor(ink, ((SolidColorBrush)p.Text).Color, 140); };
                b.MouseLeave += delegate { ShadeSegment(at, 180); };
                b.Click += delegate { SetView(Views[at]); };
                row.Children.Add(b);
                ShadeSegment(i, 0);
            }
            track.Children.Add(row);
            return track;
        }

        int ViewIndex
        {
            get { return Array.IndexOf(Views, host.Settings.View); }
        }

        void ShadeSegment(int i, double ms)
        {
            bool on = i == ViewIndex;
            segTexts[i].FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            Ui.FadeColor(segInks[i], ((SolidColorBrush)(on ? p.Text : p.Text2)).Color, ms);
        }

        void SetView(string view)
        {
            if (host.Settings.View == view) return;
            host.Settings.View = view;
            host.SaveSettings();
            for (int i = 0; i < Views.Length; i++) ShadeSegment(i, 140);
            segX.To(ViewIndex * SegWidth);
            scroller.ScrollToVerticalOffset(0);
            Refresh();
        }

        // ───────────────────────── 仪表盘 ─────────────────────────

        /// <summary>
        /// 窗口最下面的仪表盘：左边是今天用掉的 token，对齐列表的文字；中间每个订阅一块油表，指着最紧的那一档还剩多少；
        /// 右边的转速表是现在每分钟用多少，对齐列表的时间。点总数或者油表看用量那一页。
        /// </summary>
        UIElement BuildFooter()
        {
            Grid footer = new Grid();
            footerLine = new Border();
            footerLine.BorderBrush = glass.BarLine;
            footerLine.BorderThickness = new Thickness(0, 1, 0, 0);
            footerLine.Opacity = 0;
            footer.Children.Add(footerLine);

            usageRow = new Grid();
            usageRow.Background = Brushes.Transparent;
            footer.Children.Add(usageRow);
            StackPanel today = new StackPanel();
            TextBlock label = Ui.Text("今日 token", 12, p.Text3, FontWeights.Normal);
            Ui.LineHeight(label, 16);
            today.Children.Add(label);
            usageTotal = Ui.Figure("", 24, p.Text);
            Ui.LineHeight(usageTotal, 30);
            today.Children.Add(usageTotal);
            todayButton = UsageButton(today);
            todayButton.HorizontalAlignment = HorizontalAlignment.Left;
            todayButton.VerticalAlignment = VerticalAlignment.Top;
            todayButton.Margin = new Thickness(BoardRow.TextX, 18, 0, 0);
            usageRow.Children.Add(todayButton);

            fuels = new StackPanel();
            fuels.Orientation = Orientation.Horizontal;
            fuels.Background = Brushes.Transparent;
            fuelsButton = UsageButton(fuels);
            fuelsButton.HorizontalAlignment = HorizontalAlignment.Right;
            fuelsButton.VerticalAlignment = VerticalAlignment.Center;
            fuelsButton.Margin = new Thickness(0, 0, BoardRow.End + 2 * Tach.Large + TachGap, 0);
            usageRow.Children.Add(fuelsButton);

            tach = new Tach(p, true, true);
            tach.HorizontalAlignment = HorizontalAlignment.Right;
            tach.VerticalAlignment = VerticalAlignment.Center;
            tach.Margin = new Thickness(0, 0, BoardRow.End, 0);
            usageRow.Children.Add(tach);
            usageTip = new UsageTip(p, false);
            // 细目里的字也对齐列表的文字。
            Ui.Detail(usageRow, p, usageTip, Ui.PlaceAt(usageRow, usageRow, BoardRow.TextX - Ui.DetailInset, usageRow, true, 4));
            quotaTip = new QuotaTip(p);
            Ui.Detail(fuelsButton, p, quotaTip, Ui.PlaceAt(fuelsButton, usageRow, BoardRow.TextX - Ui.DetailInset, usageRow, true, 4));
            // 第一遍还没数完，或者这台电脑上没有会话记录时，什么都不写。
            Ui.Show(usageRow, false, false);
            return footer;
        }

        Button UsageButton(UIElement content)
        {
            Button b = Ui.Bare(content);
            Ui.Pressable(b);
            b.Click += delegate { SetView("usage"); };
            return b;
        }

        /// <summary>换上最新的用量和额度。数字直接换，不做动画；指针自己走过去。</summary>
        public void ShowUsage()
        {
            long now = Clock.Now();
            ShowQuotas(now);
            if (usagePage.Visibility == Visibility.Visible) usagePage.Show(now);
            if (!host.Usage.HasValue) return;
            Usage usage = host.Usage.Value;
            usageTip.Show(usage);
            Ui.ShowTokens(usageTotal, usage.Total, 13, p.Text2);
            AutomationProperties.SetName(todayButton, "今日 token " + TokenText.Short(usage.Total));
            tach.Show(usage.PerMinute, Animating);
            Ui.Show(usageRow, true, Animating);
        }

        /// <summary>油表按工具的顺序放，窗口放得下几块放几块。</summary>
        void ShowQuotas(long now)
        {
            double room = ActualWidth - BoardRow.TextX - TodayWidth - TodayGap - TachGap - 2 * Tach.Large - BoardRow.End;
            IList<ToolQuota> all = host.Quotas;
            int fit = Math.Max(0, Math.Min(all.Count, (int)((room + FuelGap) / (2 * Fuel.Large + FuelGap))));
            // 前面没变的几块留着，不重新走针。
            int kept = 0;
            while (kept < Math.Min(fit, fuels.Children.Count) && ((FuelReading)fuels.Children[kept]).Tool == all[kept].Tool) kept++;
            fuels.Children.RemoveRange(kept, fuels.Children.Count - kept);
            for (int i = 0; i < fit; i++)
            {
                if (i == fuels.Children.Count)
                {
                    FuelReading added = new FuelReading(p, all[i].Tool);
                    added.Margin = new Thickness(i > 0 ? FuelGap : 0, 0, 0, 0);
                    fuels.Children.Add(added);
                }
                ((FuelReading)fuels.Children[i]).Show(all[i].Tightest(now), now, Animating);
            }
            AutomationProperties.SetName(fuelsButton, string.Join("，", all.Select(quota => Tools.Name(quota.Tool) + " 剩 " + quota.Tightest(now).Percent(now) + "%")));
            quotaTip.Show(all, now);
        }

        // ───────────────────────── 列表 ─────────────────────────

        public void Refresh()
        {
            IDictionary<Tool, bool> found = host.Found;
            string view = host.Settings.View;
            UIElement next = view == "usage" ? usagePage : view == "stickers" ? (UIElement)stickerPage : list;
            // 换了一页：新的一页整个淡入，列表里的行不再各自从旧位置滑过来。
            bool turned = next.Visibility != Visibility.Visible;
            if (turned)
            {
                foreach (UIElement one in new UIElement[] { list, usagePage, stickerPage }) one.Visibility = one == next ? Visibility.Visible : Visibility.Collapsed;
                Ui.SetOpacity(next, Animating ? 0 : 1);
                Ui.FadeOpacity(next, 1, 180);
            }
            if (next == list) ShowSessions(found, Animating && !turned);
            else ShowEmpty(null, null);
            // 窗口藏着时换配色也会走到这里，不画；再打开时会重来一遍，那时才看得到又抽到了什么。
            if (next == stickerPage && (window == null || window.IsVisible)) stickerPage.Show(Animating);
            ShowUsage();
        }

        void ShowSessions(IDictionary<Tool, bool> found, bool animate)
        {
            long now = Clock.Now();
            Snapshot snap = host.Store.Snapshot;
            bool starred = host.Settings.View == "starred";
            BoardView view = BoardView.Build(snap, starred, now);
            string stale = host.Store.IsStale(now) && view.Any(Tool.Claude) ? snap.StaleReason(now) : null;
            list.Show(view, starred, stale, found.Values.Count(shown => shown) > 1, now, animate);
            bool claude;
            found.TryGetValue(Tool.Claude, out claude);
            if (view.Visible > 0) ShowEmpty(null, null);
            else if (found.Count == 0) ShowEmpty("还没有会话", "用 Codex、Antigravity 或 OpenCode\n开一个，就会列在这里");
            else if (claude && !snap.Exists && snap.Rows.Count == 0) ShowEmpty("还没有会话", "在装了插件的 Claude 桌面版里开一个\n这里就会列出所有项目的会话");
            else if (starred) ShowEmpty("还没有关注的会话", "在「全部」里点会话右端的星标");
            else ShowEmpty("24 小时内没有会话活动", null);
        }

        /// <summary>没有会话可列时，窗口中间写清楚原因；title 为 null 时收起。</summary>
        void ShowEmpty(string title, string body)
        {
            if (title + body == emptyShown) return;
            emptyShown = title + body;
            emptyHost.Children.Clear();
            emptyHost.Visibility = title != null ? Visibility.Visible : Visibility.Collapsed;
            if (title == null) return;

            StackPanel panel = new StackPanel();
            panel.HorizontalAlignment = HorizontalAlignment.Center;
            panel.VerticalAlignment = VerticalAlignment.Center;
            // 标题栏和最下面的仪表盘不一样高，补上差的这一截，正好在整个窗口的中间。
            panel.Margin = new Thickness(20, 0, 20, HeaderHeight - FooterHeight);
            FrameworkElement mark = Ui.Mark(p.Brand, p.Accent, 33);
            mark.Margin = new Thickness(0, 0, 0, 16);
            panel.Children.Add(mark);
            TextBlock heading = Ui.Text(title, 14, p.Text, FontWeights.Bold);
            heading.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(heading);
            if (body != null)
            {
                TextBlock text = Ui.Text(body, 13, p.Text2, FontWeights.Normal);
                text.TextWrapping = TextWrapping.Wrap;
                text.TextTrimming = TextTrimming.None;
                text.TextAlignment = TextAlignment.Center;
                text.MaxWidth = 240;
                Ui.LineHeight(text, 20);
                text.Margin = new Thickness(0, 6, 0, 0);
                panel.Children.Add(text);
            }
            emptyHost.Children.Add(panel);
        }
    }

    /// <summary>
    /// 完整窗口的列表。在等你的会话排在最上面，底下垫着同一块重点色；出错、做完、运行中的接着排，每个两行；
    /// 停下的收在一个可以折叠的标题下面，每个一行。
    /// 一行跟着它的会话一直在，数据变了只改变了的部分：前后有增减的滑过去补位，新来的淡入，离开的淡出。
    /// 换了分组的会话当成离开再新来：旧的一行在原地淡出，新的在新位置淡入，不从别的行上面穿过去。
    /// </summary>
    sealed class BoardList : Panel
    {
        const double SectionGap = 8;
        /// <summary>重点色比上面垫着的行多出来的一圈。</summary>
        const double LampPad = 4;
        /// <summary>淡入多久；晚这么久开始，先让别的行让出位置（毫秒）。</summary>
        const double EnterMs = 200;
        const double EnterDelay = 90;
        const double LeaveMs = 120;
        /// <summary>展开停下的会话时逐行淡入：每行比上一行晚多少，第几行以后不再晚。</summary>
        const double StaggerMs = 16;
        const int StaggerRows = 12;

        readonly IBoardHost host;
        readonly Palette p;
        readonly Action refresh;
        readonly LampPlate lamp;
        readonly Grid banner;
        readonly TextBlock bannerText;
        readonly Button stoppedHead;
        readonly Slide stoppedHeadSlide;
        readonly TextBlock stoppedLabel;
        readonly TextBlock stoppedCount;
        readonly Spring turn;
        readonly Dictionary<string, BoardRow> rows = new Dictionary<string, BoardRow>();
        readonly List<BoardRow> order = new List<BoardRow>();
        readonly List<BoardRow> leaving = new List<BoardRow>();
        /// <summary>下一次排版是数据变了引起的：位置变了的滑过去。窗口改大小、收起停下的会话时直接到位。</summary>
        bool glide;

        public BoardList(IBoardHost host, Palette palette, Action refresh)
        {
            this.host = host;
            p = palette;
            this.refresh = refresh;

            lamp = new LampPlate(p);
            Children.Add(lamp);

            banner = new Grid();
            banner.Visibility = Visibility.Collapsed;
            FrameworkElement clock = Ui.StaleClock(p.Text2);
            clock.HorizontalAlignment = HorizontalAlignment.Left;
            clock.VerticalAlignment = VerticalAlignment.Top;
            clock.Margin = new Thickness(BoardRow.IconX, 5, 0, 0);
            banner.Children.Add(clock);
            bannerText = Ui.Text("", 12, p.Text2, FontWeights.Normal);
            bannerText.TextWrapping = TextWrapping.Wrap;
            bannerText.TextTrimming = TextTrimming.None;
            Ui.LineHeight(bannerText, 18);
            bannerText.Margin = new Thickness(BoardRow.TextX, 4, BoardRow.End, 12);
            banner.Children.Add(bannerText);
            Children.Add(banner);

            Grid head = new Grid();
            head.Height = 32;
            Border surface = new Border();
            surface.CornerRadius = new CornerRadius(BoardRow.Radius);
            surface.Margin = new Thickness(BoardRow.Side, 0, BoardRow.Side, 0);
            head.Children.Add(surface);
            FrameworkElement chevron = Ui.Glyph(24, 13, Ui.Line("M9 6l6 6-6 6", p.Text2, 2.6));
            chevron.HorizontalAlignment = HorizontalAlignment.Left;
            chevron.Margin = new Thickness(BoardRow.IconX + (BoardRow.IconSize - 13) / 2, 0, 0, 0);
            RotateTransform angle = new RotateTransform();
            chevron.RenderTransform = angle;
            chevron.RenderTransformOrigin = new Point(0.5, 0.5);
            head.Children.Add(chevron);
            StackPanel label = new StackPanel();
            label.Orientation = Orientation.Horizontal;
            label.Margin = new Thickness(BoardRow.TextX, 0, 0, 0);
            stoppedLabel = Ui.Text("", 12, p.Text2, FontWeights.Normal);
            label.Children.Add(stoppedLabel);
            stoppedCount = Ui.Numeric("", 12, p.Text3);
            stoppedCount.Margin = new Thickness(6, 0, 0, 0);
            label.Children.Add(stoppedCount);
            head.Children.Add(label);
            stoppedHead = Ui.Bare(head);
            stoppedHead.Visibility = Visibility.Collapsed;
            stoppedHeadSlide = new Slide(stoppedHead);
            Ui.Hover(stoppedHead, surface, p.RowHover, p.RowPress);
            stoppedHead.Click += delegate { Toggle(); };
            Children.Add(stoppedHead);
            turn = new Spring(host.Settings.IdleOpen ? 90 : 0, 0.3, 1.0, 0.2, v => angle.Angle = v);
        }

        /// <summary>换上最新的数据。stale 是数据停更的原因，没停是 null；marks 是要不要标出每一行是哪个工具的。</summary>
        public void Show(BoardView view, bool starred, string stale, bool marks, long now, bool animate)
        {
            bannerText.Text = stale ?? "";
            Reveal(banner, stale != null, EnterDelay, animate);
            stoppedLabel.Text = starred ? "已停下" : "24 小时内停下";
            AutomationProperties.SetName(stoppedHead, stoppedLabel.Text);
            stoppedCount.Text = view.Stopped.Count.ToString();
            Reveal(stoppedHead, view.Stopped.Count > 0, EnterDelay, animate);

            List<BoardRow> before = order.ToList();
            order.Clear();
            foreach (List<Row> group in new[] { view.Waiting, view.Failed, view.Done, view.Running, view.Stopped })
            {
                string above = null;
                foreach (Row row in group)
                {
                    BoardRow item;
                    if (!rows.TryGetValue(row.Id, out item) || item.Group != row.Group)
                    {
                        item = new BoardRow(host, p, row.Group, refresh);
                        rows[row.Id] = item;
                        Children.Add(item.Root);
                    }
                    order.Add(item);
                    above = item.Update(row, above, starred, marks, now);
                    Reveal(item.Root, row.Group != Group.Stopped || host.Settings.IdleOpen, EnterDelay, animate);
                }
            }
            foreach (BoardRow gone in before.Except(order).ToList())
            {
                BoardRow item = gone;
                if (rows[item.Row.Id] == item) rows.Remove(item.Row.Id);
                item.Root.IsHitTestVisible = false;
                leaving.Add(item);
                Ui.FadeOpacity(item.Root, 0, animate && item.Slide.Placed ? LeaveMs : 0, 0, delegate
                {
                    leaving.Remove(item);
                    Children.Remove(item.Root);
                });
            }
            glide = animate;
            InvalidateMeasure();
            InvalidateArrange();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Prepare));
        }

        /// <summary>
        /// 收着的行还没排过版。第一次排一行要一毫秒多，几十个停下的会话等到展开时一起排，窗口会卡住好几帧。
        /// 所以趁空闲一行一行先排好，展开时只剩显示。没排成就停下：换主题时旧的列表已经不在窗口里，再试也排不成。
        /// </summary>
        void Prepare()
        {
            BoardRow next = order.Find(item => !item.Ready && item.Root.Visibility == Visibility.Collapsed);
            if (next == null || ActualWidth <= 0) return;
            next.Root.Visibility = Visibility.Hidden;
            next.Root.Measure(new Size(ActualWidth, double.PositiveInfinity));
            next.Root.Arrange(new Rect(0, 0, ActualWidth, next.Root.DesiredSize.Height));
            next.Root.Visibility = Visibility.Collapsed;
            if (next.Ready) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Prepare));
        }

        /// <summary>出现时晚 delay 毫秒开始淡入，收起时直接不见。</summary>
        static void Reveal(UIElement e, bool on, double delay, bool animate)
        {
            if (on == (e.Visibility == Visibility.Visible)) return;
            e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Ui.SetOpacity(e, on && animate ? 0 : 1);
            if (on && animate) Ui.FadeOpacity(e, 1, EnterMs, delay, null);
        }

        /// <summary>展开或收起停下的会话。</summary>
        void Toggle()
        {
            bool open = !host.Settings.IdleOpen;
            host.Settings.IdleOpen = open;
            host.SaveSettings();
            turn.To(open ? 90 : 0);
            int i = 0;
            foreach (BoardRow item in order.Where(item => item.Group == Group.Stopped))
            {
                Reveal(item.Root, open, Math.Min(i++, StaggerRows) * StaggerMs, true);
            }
            InvalidateMeasure();
        }

        protected override Size MeasureOverride(Size available)
        {
            foreach (UIElement child in InternalChildren) child.Measure(new Size(available.Width, double.PositiveInfinity));
            return new Size(available.Width, Place(available.Width, false));
        }

        protected override Size ArrangeOverride(Size size)
        {
            Place(size.Width, true);
            glide = false;
            return size;
        }

        /// <summary>从上往下排一遍，返回总高。arrange 为 false 时只算不摆。</summary>
        double Place(double width, bool arrange)
        {
            double y = banner.DesiredSize.Height;
            if (arrange) banner.Arrange(new Rect(0, 0, width, y));

            int waiting = order.Count(item => item.Group == Group.Waiting);
            double top = y;
            if (waiting > 0) y += LampPad;
            for (int i = 0; i < waiting; i++) y = Put(order[i], y, width, arrange);
            if (waiting > 0) y += LampPad;
            if (arrange) lamp.Cover(new Rect(BoardRow.Side, top, Math.Max(0, width - 2 * BoardRow.Side), y - top), glide);
            if (waiting > 0) y += SectionGap;

            for (int i = waiting; i < order.Count; i++)
            {
                // 停下的排在最后，第一个前面是它们的标题。
                if (order[i].Group == Group.Stopped && (i == 0 || order[i - 1].Group != Group.Stopped))
                {
                    if (i > waiting) y += SectionGap;
                    if (arrange) stoppedHeadSlide.MoveTo(new Rect(0, y, width, stoppedHead.DesiredSize.Height), glide);
                    y += stoppedHead.DesiredSize.Height;
                }
                y = Put(order[i], y, width, arrange);
            }
            if (arrange)
            {
                foreach (BoardRow gone in leaving) gone.Slide.Stay(width);
            }
            return y;
        }

        double Put(BoardRow item, double y, double width, bool arrange)
        {
            // 收起来的高度是 0。
            double height = item.Root.DesiredSize.Height;
            if (arrange) item.Slide.MoveTo(new Rect(0, y, width, height), glide);
            return y + height;
        }
    }

    /// <summary>列表里的一样东西在纵向上的位置：数据变了换位置时，从现在看到的地方滑过去；刚出现的直接到位。</summary>
    sealed class Slide
    {
        public const double Response = 0.34;

        readonly UIElement element;
        readonly Spring spring;
        Rect place;

        public Slide(UIElement element)
        {
            this.element = element;
            TranslateTransform shift = new TranslateTransform();
            element.RenderTransform = shift;
            spring = new Spring(0, Response, 1.0, 0.1, v => shift.Y = v);
        }

        /// <summary>现在摆在列表里；还没摆过、收起来了是 false。</summary>
        public bool Placed { get; private set; }

        public void MoveTo(Rect next, bool glide)
        {
            if (next.Y != place.Y)
            {
                double from = glide && Placed ? spring.Value + place.Y - next.Y : 0;
                spring.Snap(from);
                spring.To(0);
            }
            place = next;
            Placed = element.Visibility == Visibility.Visible;
            element.Arrange(next);
        }

        /// <summary>留在原地，只跟着窗口改宽度。</summary>
        public void Stay(double width)
        {
            element.Arrange(new Rect(0, place.Y, width, place.Height));
        }
    }

    /// <summary>垫在“在等你”那几行底下的重点色：位置和高度跟着那几行走，没人等你时淡出。</summary>
    sealed class LampPlate : FrameworkElement
    {
        const double Radius = 14;

        readonly Palette p;
        readonly Slide slide;
        readonly Spring extent;
        Rect area;
        double height;
        bool shown;

        public LampPlate(Palette palette)
        {
            p = palette;
            IsHitTestVisible = false;
            Opacity = 0;
            slide = new Slide(this);
            extent = new Spring(0, Slide.Response, 1.0, 0.1, v =>
            {
                height = v;
                InvalidateVisual();
            });
        }

        /// <summary>盖住这一块；高度是 0 时没有要盖的，留在原来的位置淡出。</summary>
        public void Cover(Rect next, bool glide)
        {
            bool on = next.Height > 0;
            if (on)
            {
                // 从没有到有时直接是该有的位置和高度，不从旧的样子变过来。
                bool grow = glide && shown;
                area = next;
                if (grow) extent.To(next.Height);
                else if (extent.Target != next.Height) extent.Snap(next.Height);
                slide.MoveTo(next, grow);
            }
            else
            {
                Arrange(area);
            }
            if (shown == on) return;
            shown = on;
            // 出现时和压在上面的行一样，等别的行让开再淡入。
            Ui.FadeOpacity(this, on ? 1 : 0, !glide ? 0 : on ? 200 : 140, glide && on ? 60 : 0, null);
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (height <= 1 || ActualWidth <= 1) return;
            dc.DrawRoundedRectangle(p.Lamp, null, new Rect(0, 0, ActualWidth, height), Radius, Radius);
            dc.DrawRoundedRectangle(null, new Pen(p.LampRing, 1), new Rect(0.5, 0.5, ActualWidth - 1, height - 1), Radius - 0.5, Radius - 0.5);
        }
    }

    /// <summary>
    /// 完整窗口里的一行，画法由会话所在的分组定，换了分组就换一行。两行高的：标题和时间一行，
    /// 它现在说的话和项目一行，没有话时第二行直接写项目；停下的只有一行：标题、项目、时间。
    /// 在等你的压在重点色上，说的话和项目一行放不下时占满宽度换行，最多三行，项目另起一行。
    /// 每一行的图标、文字、时间都落在同样的几条竖线上，标题栏也用这几条线。图标列上面是状态，下面是哪个工具的；
    /// 在等你的不画状态，重点色已经说明了，只画工具；停下的没有状态，也只画工具。
    /// 指针移上来时右端的时间换成关注按钮。
    /// </summary>
    sealed class BoardRow : Panel
    {
        /// <summary>离窗口左边的距离：图标列、文字列。右边的字离窗口右边 End，悬停的底色离两边 Side。</summary>
        public const double IconX = 17;
        public const double IconSize = 17;
        public const double TextX = 44;
        public const double End = 18;
        public const double Side = 8;
        public const double Radius = 10;

        const double Gap = 10;
        const double StarGap = 5;
        const double TitleHeight = 20;
        const double LineHeight = 18;
        const double SingleHeight = 32;
        /// <summary>停下的行里时间固定占这么宽，项目名在它左边对齐。</summary>
        const double TimeColumn = 56;
        const double ProjectMax = 110;
        const double FollowSize = 26;
        const double MarkSize = 13;

        /// <summary>整行按钮，内容就是这一行；列表里摆的是它。</summary>
        public readonly Button Root;
        public readonly Slide Slide;
        public readonly Group Group;
        public Row Row { get; private set; }
        /// <summary>排过一次版：里面的按钮和文字都建好了，再显示很快。</summary>
        public bool Ready { get; private set; }

        readonly IBoardHost host;
        readonly Palette p;
        readonly Action refresh;
        /// <summary>在等你，压在重点色上。</summary>
        readonly bool lit;
        /// <summary>停下的，只有一行高。</summary>
        readonly bool single;
        readonly Border surface = new Border();
        readonly Border divider = new Border();
        readonly Border icon = new Border();
        readonly Border mark = new Border();
        readonly TextBlock title;
        readonly TextBlock body;
        readonly TextBlock project;
        readonly TextBlock time;
        readonly FrameworkElement star;
        readonly Button follow;
        readonly GlyphPart followGlyph;
        readonly SolidColorBrush fill = new SolidColorBrush();
        readonly SolidColorBrush titleInk = new SolidColorBrush();
        readonly Brush bodyInk;
        readonly Brush noteInk;
        bool hovered;
        bool pressed;
        bool? wasRunning;
        bool? menuStarred;
        bool menuHidden;
        /// <summary>项目另起一行，写在说的话下面。</summary>
        bool below;

        public BoardRow(IBoardHost host, Palette palette, Group group, Action refresh)
        {
            this.host = host;
            p = palette;
            Group = group;
            this.refresh = refresh;
            lit = group == Group.Waiting;
            single = group == Group.Stopped;
            bodyInk = lit ? Theme.Solid(p.Ink) : p.Text2;
            noteInk = lit ? Theme.Solid(p.Ink2) : p.Text3;

            surface.CornerRadius = new CornerRadius(Radius);
            surface.Background = fill;
            divider.Background = Theme.Solid(p.SpinTrackOnLamp);
            title = Ui.Text("", single ? 13 : 14, titleInk, single ? FontWeights.Normal : FontWeights.Bold);
            Ui.LineHeight(title, TitleHeight);
            star = Ui.SmallStar(lit ? bodyInk : p.Star);
            body = Ui.Text("", 13, bodyInk, FontWeights.Normal);
            Ui.LineHeight(body, LineHeight);
            if (lit) body.TextWrapping = TextWrapping.Wrap;
            if (single) body.Visibility = Visibility.Collapsed;
            project = Ui.Text("", 12, noteInk, FontWeights.Normal);
            Ui.LineHeight(project, LineHeight);
            time = Ui.Numeric("", 12, noteInk);
            Ui.LineHeight(time, TitleHeight);

            followGlyph = Ui.Line(Ui.StarTool, titleInk, 1.4);
            Border disk = new Border();
            disk.Width = FollowSize;
            disk.Height = FollowSize;
            disk.CornerRadius = new CornerRadius(FollowSize / 2);
            disk.Child = Ui.Glyph(16, 15, followGlyph);
            follow = Ui.Bare(disk);
            Ui.Hover(follow, disk, p.ToolHover, p.ToolPress);
            Ui.Pressable(follow);
            follow.Click += delegate { host.ToggleStar(Row); };
            foreach (UIElement e in new UIElement[] { surface, divider, icon, mark, title, star, body, project, time, follow }) Children.Add(e);

            Root = Ui.Bare(this);
            Root.Visibility = Visibility.Collapsed;
            Slide = new Slide(Root);
            Root.Click += (sender, e) =>
            {
                // 关注按钮也在这一行里；它冒泡过来的 Click 不代表点击了整行。
                if (e.OriginalSource == Root) host.OpenSession(Row);
            };
            Root.MouseEnter += delegate { hovered = true; Shade(140); };
            Root.MouseLeave += delegate { hovered = false; pressed = false; Shade(180); };
            Root.PreviewMouseLeftButtonDown += delegate { pressed = !follow.IsMouseOver; Shade(60); };
            Root.PreviewMouseLeftButtonUp += delegate { pressed = false; Shade(140); };
            Root.ContextMenu = Ui.Menu(p);
            Shade(0);
        }

        /// <summary>
        /// 换上这个会话最新的数据，返回写在这一行的时间。above 是上一行的时间：停下的几行时间一样时只写第一行。
        /// </summary>
        public string Update(Row row, string above, bool starredOnly, bool marks, long now)
        {
            Row = row;
            string tool = Tools.Name(row.Tool);
            bool was = row.WasRunning(host.Store.IsStale(now));
            if (wasRunning != was)
            {
                wasRunning = was;
                icon.Child = Ui.Status(row, was, p, false);
                icon.ToolTip = Group == Group.Failed ? "出错了" : Group == Group.Done ? "做完了，还没看"
                    : Group == Group.Running ? (was ? "停更前在运行" : "运行中") : null;
            }
            if (lit) icon.ToolTip = marks ? tool + "，在等你" : "在等你";
            else if (marks != (mark.Child != null))
            {
                mark.Child = marks ? Ui.Mark(row.Tool, noteInk, MarkSize) : null;
                mark.ToolTip = marks ? tool : null;
            }
            string says = row.Says;
            title.Text = row.Title;
            AutomationProperties.SetName(Root, marks ? tool + "，" + row.Title : row.Title);
            string words = says.Length > 0 ? says : row.Project;
            if (body.Text != words)
            {
                body.Text = words;
                // 说的话占几行、项目要不要另起一行，都要重新量才知道。别的字变了，WPF 会按它自己的宽度决定要不要重排这一行。
                InvalidateMeasure();
            }
            body.Foreground = says.Length > 0 ? bodyInk : noteInk;
            project.Text = row.Project;
            project.Visibility = single || says.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            string at = Group == Group.Running ? "" : lit ? TimeText.Waited(row.LastActivityAt, now) : TimeText.Ago(row.LastActivityAt, now);
            time.Text = single && at == above ? "" : at;
            divider.Visibility = lit && above != null ? Visibility.Visible : Visibility.Collapsed;
            // 只看关注时每一行都是关注的，不用再标。
            star.Visibility = row.Starred && !starredOnly ? Visibility.Visible : Visibility.Collapsed;

            bool hidden = host.Settings.IslandHidden.Contains(row.Id);
            if (menuStarred != row.Starred || menuHidden != hidden)
            {
                menuStarred = row.Starred;
                menuHidden = hidden;
                followGlyph.Fill = row.Starred ? titleInk : null;
                follow.ToolTip = row.Starred ? "取消关注" : "关注";
                FillMenu();
            }
            return at;
        }

        void FillMenu()
        {
            ItemCollection items = Root.ContextMenu.Items;
            items.Clear();
            items.Add(Ui.MenuEntry(Row.Starred ? "取消关注" : "关注", delegate { host.ToggleStar(Row); }));
            items.Add(Ui.MenuEntry(Tools.OpenText(Row), delegate { host.OpenSession(Row); }));
            if (!menuHidden) return;
            items.Add(Ui.MenuEntry("放回浮窗", delegate
            {
                host.Settings.IslandHidden.Remove(Row.Id);
                host.SaveSettings();
                refresh();
            }));
        }

        /// <summary>按指针的状态上色：底色、停下的会话的标题，右端的时间和关注按钮互换。</summary>
        void Shade(double ms)
        {
            Color over = lit ? p.LampHover : p.RowHover;
            Ui.FadeColor(fill, pressed ? (lit ? p.LampPress : p.RowPress) : hovered ? over : Theme.Clear(over), ms);
            Ui.FadeColor(titleInk, lit ? p.Ink : ((SolidColorBrush)(single && !hovered ? p.Text2 : p.Text)).Color, ms);
            follow.IsHitTestVisible = hovered;
            Ui.FadeOpacity(follow, hovered ? 1 : 0, ms);
            Ui.FadeOpacity(time, hovered ? 0 : 1, ms);
            Ui.FadeOpacity(project, hovered && !single ? 0 : 1, ms);
        }

        /// <summary>第一行离这一行上边多远。</summary>
        double Lead
        {
            get { return single ? (SingleHeight - TitleHeight) / 2 : lit ? 9 : 7; }
        }

        double TimeWidth
        {
            get { return Math.Max(single ? TimeColumn : FollowSize, time.DesiredSize.Width); }
        }

        protected override Size MeasureOverride(Size available)
        {
            Size free = new Size(double.PositiveInfinity, double.PositiveInfinity);
            foreach (UIElement e in new UIElement[] { surface, divider, icon, mark, star, time, follow }) e.Measure(free);
            double room = Math.Max(0, available.Width - TextX - End);
            project.Measure(new Size(Math.Min(ProjectMax, room * 0.34), double.PositiveInfinity));
            double name = project.Visibility == Visibility.Visible ? project.DesiredSize.Width + Gap : 0;
            double starred = star.Visibility == Visibility.Visible ? star.DesiredSize.Width + StarGap : 0;
            title.Measure(new Size(Math.Max(0, room - TimeWidth - Gap - starred - (single ? name : 0)), double.PositiveInfinity));
            if (single) return new Size(available.Width, SingleHeight);
            body.Measure(free);
            below = lit && name > 0 && body.DesiredSize.Width + name > room;
            body.Measure(new Size(below ? room : Math.Max(0, room - name), below ? 3 * LineHeight : LineHeight));
            return new Size(available.Width, 2 * Lead + TitleHeight + body.DesiredSize.Height + (below ? LineHeight : 0));
        }

        protected override Size ArrangeOverride(Size size)
        {
            Ready = true;
            double inset = lit ? 2 * Side - 4 : Side;
            double right = size.Width - End;
            double lead = Lead;
            surface.Arrange(new Rect(inset, 0, Math.Max(0, size.Width - 2 * inset), size.Height));
            divider.Arrange(new Rect(TextX, 0, Math.Max(0, right - TextX), 1));
            icon.Arrange(new Rect(IconX, lead + 2, IconSize, IconSize));
            mark.Arrange(new Rect(IconX + (IconSize - MarkSize) / 2, single ? lead + 4 : lead + TitleHeight + 3, MarkSize, MarkSize));
            title.Arrange(new Rect(TextX, lead, title.DesiredSize.Width, TitleHeight));
            star.Arrange(new Rect(TextX + title.DesiredSize.Width + StarGap, lead + 5, star.DesiredSize.Width, star.DesiredSize.Height));
            time.Arrange(new Rect(right - time.DesiredSize.Width, lead, time.DesiredSize.Width, TitleHeight));
            follow.Arrange(new Rect(right - FollowSize + 5, Math.Round((size.Height - FollowSize) / 2), FollowSize, FollowSize));
            double name = project.DesiredSize.Width;
            if (single)
            {
                project.Arrange(new Rect(right - TimeWidth - Gap - name, lead + 1, name, LineHeight));
                return size;
            }
            body.Arrange(new Rect(TextX, lead + TitleHeight, body.DesiredSize.Width, body.DesiredSize.Height));
            project.Arrange(new Rect(below ? TextX : right - name, size.Height - lead - LineHeight, name, LineHeight));
            return size;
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
            // 再窄标题栏放不下。
            MinWidth = 370;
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
                Native.GiveTaskbarIcon(this);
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

        public void ShowUsage()
        {
            view.ShowUsage();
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
