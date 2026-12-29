using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>浮窗吸在哪条屏幕边上。</summary>
    enum DockEdge { None, Top, Left, Right }

    /// <summary>一行文字：内容变了时新的一行从下面淡入，旧的一行往上淡出，只动这一行。</summary>
    sealed class TextSwap : Grid
    {
        readonly TextBlock[] lines = new TextBlock[2];
        readonly TranslateTransform[] shifts = new TranslateTransform[2];
        int front;
        Spring swap;
        string text = "";

        public TextSwap(double size, double lineHeight, Brush color)
        {
            ClipToBounds = true;
            for (int i = 0; i < 2; i++)
            {
                TextBlock t = Ui.Text("", size, color, FontWeights.Normal);
                Ui.LineHeight(t, lineHeight);
                shifts[i] = new TranslateTransform();
                t.RenderTransform = shifts[i];
                t.Opacity = i == 0 ? 1 : 0;
                lines[i] = t;
                Children.Add(t);
            }
        }

        public void Set(string value, bool animate)
        {
            if (value == text) return;
            text = value;
            if (swap != null && swap.IsRunning) swap.Snap(1);
            if (!animate || Spring.Instant || Theme.ReducedMotion)
            {
                lines[front].Text = value;
                return;
            }
            TextBlock incoming = lines[1 - front];
            TextBlock outgoing = lines[front];
            TranslateTransform inShift = shifts[1 - front];
            TranslateTransform outShift = shifts[front];
            incoming.Text = value;
            front = 1 - front;
            swap = new Spring(0, 0.3, 1.0, 0.01, v =>
            {
                double t = Math.Max(0, Math.Min(1, v));
                incoming.Opacity = t;
                inShift.Y = 6 * (1 - v);
                outgoing.Opacity = 1 - t;
                outShift.Y = -6 * v;
            });
            // 换完清掉旧的一行，宽度跟着新的一行走（工具条上的状态字要靠它收窄）。
            swap.Settled += delegate { outgoing.Text = ""; };
            swap.To(1);
        }
    }

    /// <summary>左上角的小图标：平时是选了重点色的那个工具的标记，有会话在运行时换成转圈，数据过期时是钟。换的时候淡入淡出。</summary>
    sealed class Indicator : Grid
    {
        public enum Kind { Idle, Running, Stale }

        /// <summary>三种图标都按奇数尺寸画，中心落在同一个像素正中。</summary>
        public const double Size = 17;

        readonly FrameworkElement mark;
        readonly FrameworkElement spinner;
        readonly FrameworkElement clock;
        Kind kind = (Kind)(-1);

        public Indicator(Tool brand, Brush markInk, Brush clockInk, Color arc, Color track)
        {
            Width = Size;
            Height = Size;
            mark = Ui.Mark(brand, markInk, Size);
            spinner = new Spinner(arc, track, true);
            spinner.Width = Size - 2;
            spinner.Height = Size - 2;
            clock = Ui.StaleClock(clockInk);
            clock.Width = Size - 2;
            clock.Height = Size - 2;
            foreach (FrameworkElement e in new[] { mark, spinner, clock })
            {
                e.HorizontalAlignment = HorizontalAlignment.Center;
                e.VerticalAlignment = VerticalAlignment.Center;
                e.Opacity = 0;
                e.Visibility = Visibility.Hidden;
                Children.Add(e);
            }
        }

        public void Set(Kind next, bool animate)
        {
            if (next == kind) return;
            kind = next;
            Ui.Show(mark, next == Kind.Idle, animate);
            Ui.Show(spinner, next == Kind.Running, animate);
            Ui.Show(clock, next == Kind.Stale, animate);
        }
    }

    /// <summary>数字角标：底色说明是哪种状态，数字是有几个。数字变大时弹一下。</summary>
    sealed class Badge : Border
    {
        readonly SolidColorBrush fill = new SolidColorBrush(Colors.Transparent);
        readonly SolidColorBrush ink = new SolidColorBrush(Colors.Transparent);
        readonly TextBlock number;
        readonly ScaleTransform scale = new ScaleTransform(1, 1);
        readonly Spring pop;
        int count = -1;

        public Badge(double size)
        {
            Height = size;
            MinWidth = size;
            CornerRadius = new CornerRadius(size / 2);
            Background = fill;
            Padding = new Thickness(size * 0.28, 0, size * 0.28, 0);
            number = Ui.Numeric("", size * 0.68, ink);
            number.FontWeight = FontWeights.Bold;
            number.HorizontalAlignment = HorizontalAlignment.Center;
            Child = number;
            RenderTransform = scale;
            RenderTransformOrigin = new Point(0.5, 0.5);
            IsHitTestVisible = false;
            pop = new Spring(1, 0.32, 0.55, 0.002, v =>
            {
                scale.ScaleX = v;
                scale.ScaleY = v;
            });
        }

        /// <summary>按现在的数字算出的宽度。不等下一次排版，改完数字马上就能用。</summary>
        public double Extent { get; private set; }

        /// <summary>换底色和数字的颜色。</summary>
        public void Tone(Color background, Color text, bool animate)
        {
            Ui.FadeColor(fill, background, animate ? 220 : 0);
            Ui.FadeColor(ink, text, animate ? 220 : 0);
        }

        /// <summary>改数字；数字变了返回 true。</summary>
        public bool Set(int n, bool animate)
        {
            if (n == count) return false;
            bool grew = count >= 0 && n > count;
            count = n;
            if (n > 0)
            {
                number.Text = n > 99 ? "99+" : n.ToString();
                number.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Extent = Math.Max(MinWidth, number.DesiredSize.Width + Padding.Left + Padding.Right);
            }
            Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (grew && animate)
            {
                pop.Snap(1.4);
                pop.To(1);
            }
            return true;
        }
    }

    /// <summary>
    /// 浮窗里一个会话的卡片：左边是状态和哪个工具的，右边第一行标题和时间，第二行是它现在说的话，占满整行。
    /// 在等你的会话整张点亮成重点色，左边只画哪个工具的。卡片跟着会话一直在，数据变了只改变了的部分。
    /// 指针移上来时操作按钮盖在右端，底下的字往右淡出去让位，平时按钮不占标题的地方。
    /// 位置、缩放、透明度各由一个弹簧带着，目标由 Tray 定。
    /// </summary>
    sealed class SessionCard : Grid
    {
        public const double Radius = 22;
        public const double Left = 15;
        public const double Right = 16;
        const double IconWidth = 17;
        const double IconGap = 10;
        const double MarkSize = 13;
        const double ButtonSize = 26;
        const double ButtonGap = 4;
        /// <summary>按钮左边，字从看得清到看不见的那一段。</summary>
        const double Fade = 28;

        public readonly string Id;
        public Row Row;
        public readonly Spring Y;
        public readonly Spring Scale;
        public readonly Spring Show;
        public readonly Spring Face;
        public readonly Spring Lift;
        /// <summary>刚建出来，还没定过位置。</summary>
        public bool Fresh = true;
        public bool Leaving;
        public Action Moved;
        public Action Rested;

        readonly IslandView view;
        readonly Palette p;
        readonly Glass glass;
        readonly Grid face;
        readonly Border statusHost;
        readonly Border markHost;
        readonly TextBlock title;
        readonly FrameworkElement star;
        readonly TextSwap line;
        readonly TextBlock time;
        readonly Grid texts;
        readonly LinearGradientBrush yield;
        readonly GradientStop yieldEnd = new GradientStop(Colors.Black, 1);
        readonly FrameworkElement actions;
        readonly Button follow;
        readonly GlyphPart followGlyph;
        readonly Button open;
        readonly Button reply;
        readonly Button stop;
        readonly Button dismiss;
        readonly Spring hover;
        readonly Spring lamp;
        // 字和按钮的颜色跟着点亮的程度走，在中性色和压在重点色上的墨色之间过渡。
        readonly SolidColorBrush titleInk = new SolidColorBrush();
        readonly SolidColorBrush lineInk = new SolidColorBrush();
        readonly SolidColorBrush timeInk = new SolidColorBrush();
        readonly SolidColorBrush starInk = new SolidColorBrush();
        readonly SolidColorBrush chip = new SolidColorBrush();
        readonly ScaleTransform scale = new ScaleTransform(1, 1);
        readonly TranslateTransform shift = new TranslateTransform();
        Group shownGroup = (Group)(-1);
        bool wasRunning;
        bool hovered;

        public SessionCard(IslandView view, Palette p, Row row, long now)
        {
            this.view = view;
            this.p = p;
            Id = row.Id;
            Row = row;
            Width = IslandView.CardWidth;
            // 先以底边中点为原点缩放，再挪到卡片区给的位置（见 Top）。
            TransformGroup motion = new TransformGroup();
            motion.Children.Add(scale);
            motion.Children.Add(shift);
            RenderTransform = motion;
            RenderTransformOrigin = new Point(0.5, 1);

            glass = new Glass(view.Glass.Floating, Radius);
            glass.Content.Padding = new Thickness(Left, 9, Right, 9);
            face = new Grid();
            face.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IconWidth) });
            face.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(IconGap) });
            face.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statusHost = new Border();
            face.Children.Add(statusHost);
            markHost = new Border();
            markHost.VerticalAlignment = VerticalAlignment.Bottom;
            markHost.Margin = new Thickness(0, 0, 0, 1);
            face.Children.Add(markHost);

            texts = new Grid();
            texts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            texts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(texts, 2);
            Grid first = new Grid();
            first.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            first.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TrailPanel head = new TrailPanel();
            title = Ui.Text(row.Title, 14, titleInk, FontWeights.Bold);
            Ui.LineHeight(title, 19);
            head.Children.Add(title);
            star = Ui.SmallStar(starInk);
            head.Children.Add(star);
            first.Children.Add(head);
            time = Ui.Numeric("", 11, timeInk);
            time.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(time, 1);
            first.Children.Add(time);
            texts.Children.Add(first);
            line = new TextSwap(12, 17, lineInk);
            Grid.SetRow(line, 1);
            texts.Children.Add(line);
            face.Children.Add(texts);
            yield = new LinearGradientBrush();
            yield.MappingMode = BrushMappingMode.Absolute;
            yield.GradientStops.Add(new GradientStop(Colors.Black, 0));
            yield.GradientStops.Add(yieldEnd);

            StackPanel buttons = new StackPanel();
            buttons.Orientation = Orientation.Horizontal;
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.VerticalAlignment = VerticalAlignment.Center;
            buttons.Margin = new Thickness(0, 0, (54 - ButtonSize) / 2 - Right, 0);
            TranslateTransform slide = new TranslateTransform();
            buttons.RenderTransform = slide;
            Grid.SetColumn(buttons, 2);
            followGlyph = Ui.Line(Ui.StarTool, titleInk, 1.4);
            follow = ActionButton("关注", Ui.Glyph(16, 14, followGlyph));
            follow.Click += delegate { view.ToggleStar(this); };
            buttons.Children.Add(follow);
            reply = ActionButton("", Ui.Glyph(24, 13,
                Ui.Line("M9 14L4 9l5-5M4 9h10.5a5.5 5.5 0 0 1 5.5 5.5V20", titleInk, 2.2)));
            reply.Margin = new Thickness(ButtonGap, 0, 0, 0);
            reply.Click += delegate { view.Reply(this); };
            buttons.Children.Add(reply);
            stop = ActionButton("停止这一轮", Ui.Glyph(24, 11, Ui.Fill(Ui.RoundRect(5, 5, 14, 14, 3), titleInk)));
            stop.Margin = new Thickness(ButtonGap, 0, 0, 0);
            stop.Click += delegate { view.Stop(this); };
            buttons.Children.Add(stop);
            actions = buttons;
            face.Children.Add(buttons);
            glass.Content.Child = face;

            open = Ui.Bare(glass);
            Ui.Pressable(open);
            glass.Interactive(open);
            open.Click += (sender, e) =>
            {
                // 关注、回复和停止各自处理点击，不再顺带打开或展开整张卡片。
                if (e.OriginalSource == open) view.CardClicked(this);
            };
            open.ContextMenu = Ui.Menu(p);
            open.ContextMenuOpening += delegate { FillMenu(); };
            Children.Add(open);

            dismiss = view.DismissBadge("从浮窗移除，不再提醒；可在完整窗口右键放回");
            dismiss.Click += delegate { view.Dismiss(this); };
            Children.Add(dismiss);
            ScaleTransform badgeScale = new ScaleTransform(0.6, 0.6);
            dismiss.RenderTransform = badgeScale;
            dismiss.RenderTransformOrigin = new Point(0.5, 0.5);
            dismiss.IsHitTestVisible = false;
            actions.IsHitTestVisible = false;
            hover = new Spring(0, 0.22, 1.0, 0.004, v =>
            {
                double t = Math.Max(0, Math.Min(1, v));
                dismiss.Opacity = t;
                badgeScale.ScaleX = 0.6 + 0.4 * v;
                badgeScale.ScaleY = 0.6 + 0.4 * v;
                actions.Opacity = t;
                slide.X = 6 * (1 - v);
                yieldEnd.Color = Color.FromArgb((byte)Math.Round(255 * (1 - t)), 0, 0, 0);
                texts.OpacityMask = t > 0 ? yield : null;
            });
            MouseEnter += delegate
            {
                hovered = true;
                UpdateHover();
            };
            MouseLeave += delegate
            {
                hovered = false;
                UpdateHover();
            };

            Y = new Spring(0, 0.4, 0.9, 0.05, v => Changed());
            Scale = new Spring(1, 0.4, 0.9, 0.0005, v =>
            {
                scale.ScaleX = v;
                scale.ScaleY = v;
                Changed();
            });
            Show = new Spring(1, 0.3, 1.0, 0.004, v =>
            {
                Opacity = Math.Max(0, Math.Min(1, v));
                Changed();
            });
            Face = new Spring(1, 0.3, 1.0, 0.004, v => face.Opacity = Math.Max(0, Math.Min(1, v)));
            Lift = new Spring(1, 0.3, 1.0, 0.004, v => glass.ShadowLevel = v);
            lamp = new Spring(row.Group == Group.Waiting ? 1 : 0, 0.34, 1.0, 0.004, Paint);
            Y.Settled += RaiseRested;
            Scale.Settled += RaiseRested;
            Show.Settled += RaiseRested;

            Update(row, now, false);
        }

        public bool IsMoving
        {
            get { return Y.IsRunning || Scale.IsRunning || Show.IsRunning; }
        }

        /// <summary>卡片在卡片区里的纵向位置（DIP），可以是小数。</summary>
        public double Top
        {
            set { shift.Y = value; }
        }

        void Changed()
        {
            if (Moved != null) Moved();
        }

        void RaiseRested()
        {
            if (Rested != null) Rested();
        }

        /// <summary>从没点亮的样子亮起来；没人等的卡片没有变化。</summary>
        public void LightUp()
        {
            double lit = lamp.Target;
            lamp.Snap(0);
            lamp.To(lit);
        }

        /// <summary>按点亮的程度给玻璃、字、按钮上色。</summary>
        void Paint(double lit)
        {
            double t = Math.Max(0, Math.Min(1, lit));
            glass.Lit = t;
            titleInk.Color = Ui.Mix(((SolidColorBrush)p.Text).Color, p.Ink, t);
            lineInk.Color = Ui.Mix(((SolidColorBrush)p.Text2).Color, p.Ink, t);
            timeInk.Color = Ui.Mix(((SolidColorBrush)p.Text2).Color, p.Ink2, t);
            starInk.Color = Ui.Mix(((SolidColorBrush)p.Star).Color, p.Ink, t);
            chip.Color = Ui.Mix(p.Chip, p.ChipOnLamp, t);
        }

        Button ActionButton(string tip, UIElement glyph)
        {
            Border disk = new Border();
            disk.Width = ButtonSize;
            disk.Height = ButtonSize;
            disk.CornerRadius = new CornerRadius(ButtonSize / 2);
            disk.Background = chip;
            Border surface = new Border();
            surface.CornerRadius = new CornerRadius(ButtonSize / 2);
            surface.Child = glyph;
            disk.Child = surface;
            Button b = Ui.Bare(disk);
            b.ToolTip = tip;
            Ui.Hover(b, surface, p.ToolHover, p.ToolPress);
            Ui.Pressable(b);
            return b;
        }

        void FillMenu()
        {
            ContextMenu menu = open.ContextMenu;
            menu.Items.Clear();
            Row row = Row;
            menu.Items.Add(Ui.MenuEntry(row.Starred ? "取消关注" : "关注", delegate { view.ToggleStar(this); }));
            menu.Items.Add(Ui.MenuEntry(Tools.OpenText(row), delegate { view.Reply(this); }));
            if (row.CanStop) menu.Items.Add(Ui.MenuEntry("停止这一轮", delegate { view.Stop(this); }));
        }

        /// <summary>指针在卡片上、并且这张卡片能操作（展开了，或叠起时最前面那张）时，出现 ×、关注、回复和停止。</summary>
        public void UpdateHover()
        {
            bool on = hovered && !Leaving && view.CardHoverable(this);
            dismiss.IsHitTestVisible = on;
            actions.IsHitTestVisible = on;
            hover.To(on ? 1 : 0);
        }

        /// <summary>离屏渲染用：直接画成指针停在上面的样子，玻璃上的高光停在 at 处。</summary>
        public void ForceHover(Point at)
        {
            hover.Snap(1);
            glass.ShowGlint(at);
        }

        public void Update(Row row, long now, bool animate)
        {
            Row = row;
            Group g = row.Group;
            bool was = row.WasRunning(view.IsStale(now));
            string tool = Tools.Name(row.Tool);
            bool marked = view.Marks && g != Group.Waiting;
            if (marked != (markHost.Child != null))
            {
                markHost.Child = marked ? Ui.Mark(row.Tool, p.Text3, MarkSize) : null;
                markHost.ToolTip = marked ? tool : null;
            }
            // 底下有标记时，状态和标题排在一行。
            statusHost.VerticalAlignment = marked ? VerticalAlignment.Top : VerticalAlignment.Center;
            statusHost.Margin = new Thickness(0, marked ? 1 : 0, 0, 0);
            if (g != shownGroup || was != wasRunning)
            {
                shownGroup = g;
                wasRunning = was;
                FrameworkElement icon = Ui.Status(row, was, p, true);
                statusHost.Child = icon;
                if (icon != null && animate && !Spring.Instant)
                {
                    icon.Opacity = 0;
                    Ui.FadeOpacity(icon, 1, 220);
                }
                double lit = g == Group.Waiting ? 1 : 0;
                if (animate) lamp.To(lit);
                else lamp.Snap(lit);
            }
            if (title.Text != row.Title) title.Text = row.Title;
            AutomationProperties.SetName(open, view.Marks ? tool + "，" + row.Title : row.Title);
            reply.ToolTip = Tools.Direct(row) ? "回到会话里回复" : Tools.OpenText(row);
            // 只看关注时每张卡片都是关注的，不用再标。
            star.Visibility = row.Starred && !view.StarredOnly ? Visibility.Visible : Visibility.Collapsed;
            followGlyph.Fill = row.Starred ? titleInk : null;
            follow.ToolTip = row.Starred ? "取消关注" : "关注";
            line.Set(IslandView.LineOf(row, was), animate);
            string ago = g == Group.Running ? "" : TimeText.Short(row.LastActivityAt, now);
            if (time.Text != ago) time.Text = ago;
            // 只有装了新版插件、这一轮正在跑的会话才能从这里停止。
            stop.Visibility = row.PeerAlive && row.TurnRunning ? Visibility.Visible : Visibility.Collapsed;
            stop.IsEnabled = row.CanStop;
            stop.Opacity = row.Stopping ? 0.4 : 1;
            stop.ToolTip = row.Stopping ? "正在停止" : "停止这一轮";
            // 字让到第一个按钮左边为止：按钮的数量变了，让的位置跟着变。
            double room = Width - Left - Right - IconWidth - IconGap;
            double buttons = (stop.Visibility == Visibility.Visible ? 3 : 2) * (ButtonSize + ButtonGap);
            yield.EndPoint = new Point(room - buttons, 0);
            yield.StartPoint = new Point(room - buttons - Fade, 0);
            open.ToolTip = row.Project;
            // 菜单在打开时才填；开着的时候数据变了，跟着换。
            if (open.ContextMenu.IsOpen) FillMenu();
        }
    }

    /// <summary>
    /// 卡片区。叠起时只看得到最前面一张，后面最多两张缩小一点、从底下各露出一条边；展开后排成一列。
    /// 每张卡片自己的弹簧带着它去目标位置：叠起和展开、新卡片进来、旧卡片离开、换顺序，都是同一套动作。
    /// 动画期间按起止两种布局里较高的那个占位，停稳后再收成实际高度，窗口高度不会每帧变。
    /// </summary>
    sealed class Tray : Panel
    {
        public const double Gap = 8;
        const double Peek = 8;
        const double HintPeek = 4;
        const double Shrink = 0.05;
        const int Layers = 2;

        readonly List<SessionCard> active = new List<SessionCard>();
        readonly Spring footerShow;
        UIElement footer;
        bool footerSpreadOnly;
        bool spread;
        bool hinting;
        double reserved;

        public Tray()
        {
            footerShow = new Spring(0, 0.3, 1.0, 0.004, v => InvalidateArrange());
            // 指针停在叠起的卡片堆上时，后面几张往下多露一点，提示可以点开。
            MouseEnter += delegate
            {
                if (spread || active.Count < 2) return;
                hinting = true;
                Relayout(true);
            };
            MouseLeave += delegate
            {
                if (!hinting) return;
                hinting = false;
                Relayout(true);
            };
        }

        public int Count
        {
            get { return active.Count; }
        }

        public bool Spread
        {
            get { return spread; }
        }

        public int IndexOf(SessionCard card)
        {
            return active.IndexOf(card);
        }

        public IEnumerable<SessionCard> Cards
        {
            get { return active; }
        }

        public void SetSpread(bool on, bool animate)
        {
            if (spread == on) return;
            spread = on;
            hinting = false;
            Relayout(animate);
        }

        public void SetCards(List<SessionCard> next, bool animate)
        {
            foreach (SessionCard c in active)
            {
                if (!next.Contains(c)) Leave(c, animate);
            }
            foreach (SessionCard c in next)
            {
                if (c.Parent != this)
                {
                    Children.Add(c);
                    c.Moved = InvalidateArrange;
                    c.Rested = OnRested;
                }
                if (c.Leaving)
                {
                    c.Leaving = false;
                    c.UpdateHover();
                }
            }
            active.Clear();
            active.AddRange(next);
            Relayout(animate);
        }

        public void SetFooter(UIElement element, bool spreadOnly)
        {
            if (footer != element)
            {
                if (footer != null) Children.Remove(footer);
                footer = element;
                if (element != null) Children.Add(element);
            }
            footerSpreadOnly = spreadOnly;
            InvalidateMeasure();
        }

        void Leave(SessionCard c, bool animate)
        {
            c.Leaving = true;
            c.UpdateHover();
            if (!animate)
            {
                Children.Remove(c);
                return;
            }
            c.Show.To(0);
            c.Scale.To(c.Scale.Target * 0.96);
        }

        void OnRested()
        {
            foreach (SessionCard c in Children.OfType<SessionCard>().Where(c => c.Leaving && !c.Show.IsRunning && c.Show.Value < 0.01).ToList())
            {
                Children.Remove(c);
            }
            InvalidateMeasure();
        }

        double CardHeight(int i)
        {
            return active[i].DesiredSize.Height;
        }

        double FoldedBottom(double peek)
        {
            int n = active.Count;
            return n == 0 ? 0 : CardHeight(0) + Math.Min(n - 1, Layers) * peek;
        }

        double SpreadBottom()
        {
            double y = -Gap;
            for (int i = 0; i < active.Count; i++) y += CardHeight(i) + Gap;
            return Math.Max(0, y);
        }

        /// <summary>按当前的叠起 / 展开状态给每张卡片定目标。animate 为 false 时直接到位。</summary>
        void Relayout(bool animate)
        {
            double w = double.IsNaN(Width) ? IslandView.CardWidth : Width;
            foreach (SessionCard c in active) c.Measure(new Size(w, double.PositiveInfinity));
            int n = active.Count;
            double peek = Peek + (hinting ? HintPeek : 0);
            double h0 = n > 0 ? CardHeight(0) : 0;
            double y = 0;
            for (int i = 0; i < n; i++)
            {
                SessionCard c = active[i];
                double h = CardHeight(i);
                double ty, ts, tf, show, lift;
                if (spread)
                {
                    ty = y;
                    ts = 1;
                    tf = 1;
                    show = 1;
                    lift = 1;
                    y += h + Gap;
                }
                else
                {
                    // 叠起时每张卡片的底边比前一张低 peek，以底边中点为原点缩小。
                    // 后面还压着卡片的，投影调淡，最底下那张保留完整投影。
                    int layer = Math.Min(i, Layers);
                    ty = h0 + layer * peek - h;
                    ts = 1 - Shrink * layer;
                    tf = i == 0 ? 1 : 0;
                    show = i <= Layers ? 1 : 0;
                    lift = i < Math.Min(n - 1, Layers) ? 0.2 : 1;
                }
                if (c.Fresh)
                {
                    c.Fresh = false;
                    c.Lift.Snap(lift);
                    if (animate && !spread && n > 1)
                    {
                        // 叠着时和从后面翻上来的一样：从最底下那层的位置长出来，字和重点色再亮起来。
                        c.Y.Snap(h0 + Layers * peek - h);
                        c.Scale.Snap(1 - Shrink * Layers);
                        c.Face.Snap(0);
                        c.Show.Snap(show);
                        c.LightUp();
                    }
                    else
                    {
                        // 新卡片从目标位置上方一点淡入。
                        c.Y.Snap(animate ? ty - 10 : ty);
                        c.Scale.Snap(animate ? ts * 0.97 : ts);
                        c.Face.Snap(tf);
                        c.Show.Snap(animate ? 0 : show);
                    }
                }
                else if (!spread && show > 0 && c.Show.Value < 1)
                {
                    // 叠着时露出来的卡片不淡入：前面的卡片会裁掉后面的，自己却还是透明的，那一块就只剩没上色的模糊层。
                    c.Show.Snap(1);
                }
                if (animate)
                {
                    c.Y.To(ty);
                    c.Scale.To(ts);
                    c.Face.To(tf);
                    c.Lift.To(lift);
                    c.Show.To(show);
                }
                else
                {
                    c.Y.Snap(ty);
                    c.Scale.Snap(ts);
                    c.Face.Snap(tf);
                    c.Lift.Snap(lift);
                    c.Show.Snap(show);
                }
                c.UpdateHover();
            }
            if (animate) footerShow.To(spread ? 1 : 0);
            else footerShow.Snap(spread ? 1 : 0);
            InvalidateMeasure();
            InvalidateArrange();
        }

        /// <summary>现在这个样子（叠起或展开）要多高。</summary>
        public double ShownHeight
        {
            get
            {
                int n = active.Count;
                double fh = footer != null ? footer.DesiredSize.Height : 0;
                if (n == 0) return fh;
                if (spread) return SpreadBottom() + (footer != null ? Gap + fh : 0);
                return FoldedBottom(Peek + HintPeek) + (footer != null && !footerSpreadOnly ? Gap + fh : 0);
            }
        }

        /// <summary>这些卡片最高能到多高：展开成列表的样子，总不比叠起矮。</summary>
        double ReachHeight()
        {
            double fh = footer != null ? footer.DesiredSize.Height : 0;
            if (active.Count == 0) return fh;
            return Math.Max(ShownHeight, SpreadBottom() + (footer != null ? Gap + fh : 0));
        }

        bool AnyMoving()
        {
            foreach (UIElement e in InternalChildren)
            {
                SessionCard c = e as SessionCard;
                if (c != null && c.IsMoving) return true;
            }
            return false;
        }

        protected override Size MeasureOverride(Size available)
        {
            double w = double.IsNaN(Width) ? IslandView.CardWidth : Width;
            foreach (UIElement c in InternalChildren) c.Measure(new Size(w, double.PositiveInfinity));
            // 总是占着展开成列表的高度：叠起、展开、悬停露出后面几张都不改窗口大小（见 IslandView 里的说明）。
            // 有卡片在动（离开的还没淡完）时只增不减，停稳了再按现在的卡片收。
            double target = ReachHeight();
            reserved = AnyMoving() ? Math.Max(reserved, target) : target;
            return new Size(w, reserved);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double w = size.Width;
            // 展开时还在淡入的排到其他卡片后面，别的卡片让开后露出来；放在前面会把别的卡片裁空，自己又还没显出来。
            List<SessionCard> order = active.OrderBy(c => spread && c.Show.Value < 1 ? 1 : 0).ToList();
            foreach (UIElement e in InternalChildren)
            {
                SessionCard c = e as SessionCard;
                if (c != null && c.Leaving) order.Add(c);
            }
            int n = active.Count;
            List<Rect> fronts = new List<Rect>();
            List<double> frontScales = new List<double>();
            for (int k = 0; k < order.Count; k++)
            {
                SessionCard c = order[k];
                double h = c.DesiredSize.Height;
                double top = c.Y.Value;
                double s = Math.Max(0.01, c.Scale.Value);
                // 排版位置固定在顶上，纵向位置交给位移变换：排版会对齐到整像素，
                // 慢慢移的几个像素（指针停到卡片堆上时后面几张往下多露一点、每次移动快停下的那一段）会一格一格地跳。
                // 停稳时的位置是排版量出来的卡片高度和固定间距相加，本身就对齐整像素。
                c.Arrange(new Rect(0, 0, w, h));
                c.Top = top;
                int z = c.Leaving ? 0 : n - k + 1;
                if (GetZIndex(c) != z) SetZIndex(c, z);
                Rect seen = new Rect(w / 2 - w * s / 2, top + h - h * s, w * s, h * s);
                c.Clip = c.Leaving ? null : Behind(fronts, frontScales, seen, s, w, h, top);
                c.IsHitTestVisible = !c.Leaving && (spread || k <= Layers);
                fronts.Add(seen);
                frontScales.Add(s);
            }

            if (footer != null)
            {
                double fh = footer.DesiredSize.Height;
                double ftop = n == 0 ? 0 : (spread ? SpreadBottom() : FoldedBottom(Peek)) + Gap;
                footer.Arrange(new Rect(0, ftop, w, fh));
                double o = footerSpreadOnly && n > 0 ? Math.Max(0, Math.Min(1, footerShow.Value * 2 - 1)) : 1;
                footer.Opacity = o;
                footer.IsHitTestVisible = o > 0.5;
            }
            return size;
        }

        /// <summary>
        /// 后面卡片的裁剪：去掉被前面卡片挡住的部分。玻璃是半透明的，不裁掉的话前面卡片里会透出后面卡片的轮廓。
        /// 坐标换算到这张卡片自己的坐标系（缩放前，缩放原点在底边中点）。没有重叠时不裁剪。
        /// </summary>
        static Geometry Behind(List<Rect> fronts, List<double> frontScales, Rect seen, double s, double w, double h, double top)
        {
            GeometryGroup front = null;
            for (int j = 0; j < fronts.Count; j++)
            {
                Rect r = fronts[j];
                if (!r.IntersectsWith(seen) || r.Width < 1 || r.Height < 1) continue;
                Rect overlap = Rect.Intersect(r, seen);
                if (overlap.Width < 0.5 || overlap.Height < 0.5) continue;
                if (front == null)
                {
                    front = new GeometryGroup();
                    front.FillRule = FillRule.Nonzero;
                }
                double x = w / 2 + (r.X - w / 2) / s;
                double y = h + (r.Y - top - h) / s;
                double radius = SessionCard.Radius * frontScales[j] / s;
                front.Children.Add(new RectangleGeometry(new Rect(x, y, r.Width / s, r.Height / s), radius, radius));
            }
            if (front == null) return null;
            return new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(-80, -80, w + 160, h + 160)), front);
        }
    }

    /// <summary>
    /// 浮窗内容：上面是一条工具条（玻璃胶囊），下面是会话卡片。
    /// 平时只有工具条，铃铛上的角标说明最要紧的那种状态有几个会话；点铃铛，卡片叠成一摞出现在工具条下面，铃铛变成收起箭头；
    /// 点这摞卡片展开成列表。吸在屏幕顶边或左右边上时，工具条平时缩成边上的一小块，指针移上去再展开；
    /// 有会话在等你时，这一小块整个点亮成重点色。
    /// 吸在左右边上时小块是竖的，状态图标和数字上下排，展开的工具条和卡片靠那条边。
    /// 工具条上还有一张小卡，攒够了点它抽一张，卡从那里飞到工具条下面（见 CardStage）；抽到的贴纸能贴在工具条的一头。
    /// 动画都只动发生变化的那部分：卡片区、单张卡片、卡片里的一行字、铃铛、胶囊本身。
    /// </summary>
    sealed class IslandView : Grid
    {
        public const double CardWidth = 316;
        /// <summary>
        /// 工具条字多、又贴着贴纸时比卡片宽得多，抽卡的特效比它还宽：两边留够，不会被窗口的边切掉。
        /// 平时两边全透明，点得到下面的东西。
        /// </summary>
        public const double ViewWidth = Smash.Columns * PixelLayer.Cell;
        public const double TopMargin = 14;
        public const double CapsuleHeight = 36;
        /// <summary>卡片列两边留的空。</summary>
        public const double SideMargin = (ViewWidth - CardWidth) / 2;
        const double BottomMargin = 36;
        const double FullRadius = 18;
        const double CompactRadius = 13;
        /// <summary>吸边时，小块有这么宽（DIP）的一截藏在屏幕外，露出来的是带圆角的另一截。</summary>
        public const double DockHide = 13;
        /// <summary>吸边、展开时，工具条离屏幕边 6px：比收起时往屏幕里多移这么多。</summary>
        public const double DockDrop = DockHide + 6;
        /// <summary>吸在顶边时，窗口上边在屏幕顶边上方这么远。</summary>
        public const double DockOffset = TopMargin + DockHide;
        const int MaxCards = 6;
        const int RetractMs = 650;
        /// <summary>提醒卡片停留多久；指针移开后再留一会儿。吸着边时抽到的卡也一样。</summary>
        const int AlertMs = 6500;
        const int AlertLingerMs = 2500;

        /// <summary>工具条和下面的卡片隔多远。</summary>
        const double CardGap = 8;

        const double ToolWidth = 34;
        const double ToolHeight = 30;
        const double ToolGap = 2;
        /// <summary>
        /// 铃铛角标左端那个圆的圆心，在铃铛按钮里的位置：压在铃铛右上肩上。
        /// 工具条右边留出 ToolbarEnd，一位数的角标整个落在胶囊右端的半圆里，不被圆角裁掉；
        /// 数字多、角标变宽时往右伸，铃铛按钮右边多留出同样的宽度，工具条跟着变宽，铃铛不被盖住。
        /// </summary>
        const double BellBadgeSize = 14;
        const double BellBadgeX = 27;
        const double BellBadgeY = 8;
        /// <summary>铃铛在角标周围让出的一圈空。</summary>
        const double BellBadgeGap = 1.5;
        const double ToolbarStart = 12;
        const double ToolbarEnd = 6;
        /// <summary>贴着贴纸的那一头改成留这么多（左头、右头），贴纸的中心离胶囊的那一头 StickerInset。</summary>
        const double StickerStart = 27;
        const double StickerEnd = 24;
        const double StickerInset = 2;
        /// <summary>小卡的按钮比小卡宽，左右伸进旁边的空里，工具条只变宽 24。</summary>
        const double TinyWidth = 27;
        const double TinyOverlap = 6;
        const double TinyGap = 3;
        /// <summary>
        /// 工具条上状态图标后面的字和两块表：字的行高，表离字多远、两块表隔多远，用量和“停在……”各自离图标多远，
        /// 它们右边到分隔线留多少；什么都没有时分隔线离图标 WordsNone。
        /// </summary>
        const double WordsHeight = 16;
        const double GaugeGap = 8;
        const double GaugesGap = 5;
        const double UsageLeft = 7;
        const double UsageRight = 9;
        const double StatusLeft = 6;
        const double StatusRight = 8;
        const double WordsNone = 6;
        /// <summary>小块里状态图标和数字之间的空：横排（吸顶边）和竖排（吸左右边）。</summary>
        const double CompactGapTop = 6;
        const double CompactGapSide = 4;
        /// <summary>小块点亮时，数字直接写在重点色上，不用角标：字号和行高。</summary>
        const double LitNumberSize = 12;
        const double LitNumberHeight = 14;

        const string BellPath = "M18 8.5a6 6 0 0 0-12 0c0 6.5-2.5 8.5-2.5 8.5h17s-2.5-2-2.5-8.5";
        const string BellClapper = "M13.7 20.5a2 2 0 0 1-3.4 0";
        const string ChevronUp = "M6 14.5l6-6 6 6";
        static readonly double[] RingAngles = { 0, -16, 14, -10, 7, -4, 2, 0 };
        const double RingBeatMs = 110;

        readonly IBoardHost host;
        readonly IslandWindow window;
        readonly Palette p;
        readonly GlassLook glass;
        readonly StackPanel column;
        readonly Grid slot;
        readonly Grid body;
        readonly Glass capsule;
        readonly TranslateTransform capsuleShift = new TranslateTransform();
        readonly Grid compactLayer;
        readonly Grid fullLayer;
        readonly StackPanel compactRow;
        readonly StackPanel litRow;
        readonly StackPanel fullRow;
        readonly Spring fullWidth;
        readonly Indicator compactIndicator;
        readonly Indicator litIndicator;
        readonly TextBlock litNumber;
        /// <summary>小块点亮的程度：有会话在等你时是 1。</summary>
        readonly Spring lamp;
        readonly Indicator fullIndicator;
        /// <summary>工具条的左半：状态图标和它后面的字。</summary>
        readonly StackPanel statusArea;
        readonly TranslateTransform statusShift = new TranslateTransform();
        /// <summary>状态图标后面：平时是今天的 token 用量、油表和转速表，数据停了时写停在什么时候。</summary>
        readonly Canvas words;
        readonly RectangleGeometry wordsClip = new RectangleGeometry();
        /// <summary>这一截露出来多宽，分隔线就在它的右边。</summary>
        readonly Spring wordsWidth;
        /// <summary>工具条的右半：分隔线和按钮。</summary>
        readonly StackPanel tools;
        readonly TranslateTransform toolsShift = new TranslateTransform();
        /// <summary>工具条左头留的空，贴上、揭下贴纸时跟着变。</summary>
        readonly Spring startWidth;
        readonly TinyCard tiny;
        readonly Button tinyButton;
        /// <summary>贴着的贴纸，放在胶囊外面，不被圆角裁掉。</summary>
        readonly StuckSticker stuck = new StuckSticker();
        readonly Canvas stuckLayer = new Canvas();
        readonly TranslateTransform stuckPlace = new TranslateTransform();
        /// <summary>贴在右头。只有吸在屏幕左边时是，那时左头贴着屏幕边。</summary>
        bool stuckRight;
        readonly CardStage stage;
        readonly TranslateTransform stageShift = new TranslateTransform();
        readonly TextSwap statusLabel;
        readonly StackPanel usageRow;
        readonly TextBlock usageTotal;
        /// <summary>指着所有订阅里最紧的一档；快用完时后面写着剩百分之几。</summary>
        readonly Fuel fuel;
        readonly TextBlock fuelLow;
        readonly Tach tach;
        readonly UsageTip usageTip;
        readonly QuotaTip quotaTip;
        readonly FrameworkElement quotaPart;
        readonly Grid alertSlot;
        readonly TranslateTransform alertShift = new TranslateTransform();
        readonly ScaleTransform alertScale = new ScaleTransform(1, 1);
        readonly Spring alertReveal;
        readonly DispatcherTimer alertTimer;
        SessionCard alertCard;
        readonly FrameworkElement bell;
        readonly FrameworkElement chevron;
        readonly Border bellBadgeHost;
        readonly GeometryDrawing bellKeep = new GeometryDrawing(Brushes.Black, null, Geometry.Empty);
        readonly SolidColorBrush bellHoleFill = new SolidColorBrush(Colors.Black);
        readonly GeometryDrawing bellHole = new GeometryDrawing(null, null, Geometry.Empty);
        readonly RotateTransform bellSwing = new RotateTransform(0);
        readonly ScaleTransform bellScale = new ScaleTransform(1, 1);
        readonly ScaleTransform chevronScale = new ScaleTransform(1, 1);
        readonly Badge compactBadge;
        readonly Badge bellBadge;
        readonly Button bellButton;
        readonly Glass starPressed;
        readonly GlyphPart starGlyph;
        readonly Tray tray;
        readonly TranslateTransform trayShift = new TranslateTransform();
        readonly Spring awake;
        readonly Spring reveal;
        readonly Spring bellMorph;
        readonly Tween ring;
        readonly DispatcherTimer retract;
        readonly Border edgeBridge;
        readonly Dictionary<string, SessionCard> cards = new Dictionary<string, SessionCard>();
        Dictionary<string, Group> lastGroups = new Dictionary<string, Group>();
        bool primed;
        bool open;
        bool spreadOpen;
        DockEdge dock;
        bool dragging;
        bool peeking;
        /// <summary>吸在顶边时的小块：横排，宽度随待处理数变。</summary>
        Size topCompact = new Size(64, CapsuleHeight);
        /// <summary>吸在左右边上时的小块：竖排，有一截藏在屏幕外。</summary>
        Size sideCompact = new Size(CapsuleHeight, CapsuleHeight);
        /// <summary>这块屏上 1 DIP 是几个物理像素。胶囊自己算位置和大小，靠它把停稳时的边对齐到整像素。</summary>
        double pixel = 1;
        string footerKey;
        /// <summary>工具条上现在写着的字；没有的是空的。</summary>
        string statusText = "";
        string usageText = "";

        /// <param name="blurred">玻璃底下有背景模糊（模糊层开着，或离屏渲染里模拟的）；没有时玻璃用不透明的底色。</param>
        public IslandView(IBoardHost host, IslandWindow window, Palette palette, bool blurred, IslandView previous)
        {
            this.host = host;
            this.window = window;
            p = palette;
            glass = Theme.Glass(p, host.Settings.Glass, blurred);
            Width = ViewWidth;
            // 排版对齐到整像素：居中的图标、角标、胶囊不会落在半个像素上发虚。
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextElement.SetFontFamily(this, Ui.Font);
            TextElement.SetFontSize(this, 13);
            TextElement.SetForeground(this, p.Text);
            Resources.Add(typeof(ToolTip), Ui.Tips(p));

            column = new StackPanel();
            column.Width = CardWidth;
            column.HorizontalAlignment = HorizontalAlignment.Center;
            column.VerticalAlignment = VerticalAlignment.Top;
            column.Margin = new Thickness(SideMargin, TopMargin, SideMargin, BottomMargin);
            Children.Add(column);

            // ── 工具条胶囊：完整的一条和吸边时的小块是同一块玻璃，宽度、圆角、位置连续变化。
            slot = new Grid();
            slot.Height = CapsuleHeight;
            column.Children.Add(slot);
            // 吸边展开时工具条往屏幕里滑开，和屏幕边隔着一截。指针顶在屏幕边上时，这一截也算在浮窗上，
            // 不然工具条一滑开指针就“离开”了，收回的小块又碰到指针再展开，来回跳。
            // 底色几乎透明但不是全透明：分层窗口在全透明的地方不接收鼠标。
            edgeBridge = new Border();
            edgeBridge.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            edgeBridge.VerticalAlignment = VerticalAlignment.Top;
            edgeBridge.Visibility = Visibility.Collapsed;
            slot.Children.Add(edgeBridge);
            // 胶囊的位置和大小每帧都在变，不让排版把它们取整到整像素：取整后变形慢下来的那一段，
            // 左右两边轮流一格一格地跳，居中的图标跟着左右晃。收起、展开两头的位置由 ShapeAt 对齐到整像素，中间是小数。
            // 里面两层内容各有固定的大小、在胶囊里居中，同样不取整；内容自己（fullRow、compactRow）照常对齐整像素。
            capsule = new Glass(glass.Floating, FullRadius);
            capsule.Interactive(capsule);
            capsule.UseLayoutRounding = false;
            capsule.HorizontalAlignment = HorizontalAlignment.Left;
            capsule.VerticalAlignment = VerticalAlignment.Top;
            capsule.Height = CapsuleHeight;
            capsule.ClipContent = true;
            capsule.RenderTransform = capsuleShift;
            Grid layers = new Grid();
            layers.Background = Brushes.Transparent;
            capsule.Content.Child = layers;
            slot.Children.Add(capsule);
            stuckLayer.HorizontalAlignment = HorizontalAlignment.Left;
            stuckLayer.VerticalAlignment = VerticalAlignment.Top;
            stuckLayer.RenderTransform = stuckPlace;
            stuckLayer.Children.Add(stuck);
            slot.Children.Add(stuckLayer);

            StackPanel full = new StackPanel();
            fullRow = full;
            full.UseLayoutRounding = true;
            full.Orientation = Orientation.Horizontal;
            full.Margin = new Thickness(ToolbarStart, 0, ToolbarEnd, 0);
            full.VerticalAlignment = VerticalAlignment.Center;
            full.HorizontalAlignment = HorizontalAlignment.Center;
            statusArea = new StackPanel();
            statusArea.Orientation = Orientation.Horizontal;
            statusArea.VerticalAlignment = VerticalAlignment.Center;
            statusArea.Background = Brushes.Transparent;
            statusArea.RenderTransform = statusShift;
            ToolTipService.SetInitialShowDelay(statusArea, 250);
            fullIndicator = CalmIndicator();
            statusArea.Children.Add(fullIndicator);
            // 字和表放在 Canvas 上，占多宽由 FitToolbar 定：正在淡出的还画着，但不占位置。
            words = new Canvas();
            words.Height = 2 * Tach.Small;
            words.Clip = wordsClip;
            statusArea.Children.Add(words);
            usageRow = new StackPanel();
            usageRow.Orientation = Orientation.Horizontal;
            usageRow.Background = Brushes.Transparent;
            Canvas.SetLeft(usageRow, UsageLeft);
            usageTotal = Ui.Numeric("", 13, p.Text);
            Ui.LineHeight(usageTotal, WordsHeight);
            usageRow.Children.Add(usageTotal);
            fuel = new Fuel(p, null, true);
            fuel.Margin = new Thickness(GaugeGap, 0, 0, 0);
            fuel.Visibility = Visibility.Collapsed;
            usageRow.Children.Add(fuel);
            fuelLow = Ui.Figure("", 13, p.Redline);
            Ui.LineHeight(fuelLow, WordsHeight);
            fuelLow.Margin = new Thickness(5, 0, 1, 0);
            fuelLow.Visibility = Visibility.Collapsed;
            usageRow.Children.Add(fuelLow);
            tach = new Tach(p, false, true);
            tach.Margin = new Thickness(GaugeGap, 0, 0, 0);
            usageRow.Children.Add(tach);
            StackPanel detail = new StackPanel();
            detail.Width = CardWidth - 2 * Ui.DetailInset;
            usageTip = new UsageTip(p, true);
            detail.Children.Add(usageTip);
            StackPanel quota = new StackPanel();
            quota.Children.Add(new Border { Height = 1, Background = p.Separator, Margin = new Thickness(0, 11, 0, 7) });
            quotaTip = new QuotaTip(p);
            quota.Children.Add(quotaTip);
            quotaPart = quota;
            detail.Children.Add(quota);
            Ui.Show(usageRow, false, false);
            words.Children.Add(usageRow);
            statusLabel = new TextSwap(12, WordsHeight, p.Text2);
            Canvas.SetLeft(statusLabel, StatusLeft);
            Canvas.SetTop(statusLabel, Tach.Small - WordsHeight / 2);
            words.Children.Add(statusLabel);
            full.Children.Add(statusArea);
            tools = new StackPanel();
            tools.Orientation = Orientation.Horizontal;
            tools.VerticalAlignment = VerticalAlignment.Center;
            tools.RenderTransform = toolsShift;
            full.Children.Add(tools);
            // 开始攒卡以前（第一次数完今天的用量）不出现，见 ShowCards。
            tiny = new TinyCard(p);
            tinyButton = ToolButton(null, tiny, null);
            ((Border)tinyButton.Content).Width = TinyWidth;
            tinyButton.Margin = new Thickness(-TinyOverlap, 0, TinyGap, 0);
            tinyButton.Visibility = Visibility.Collapsed;
            tinyButton.Click += delegate
            {
                if (!stage.Active && host.Cards.Ready == 0) return;
                Close();
                HideAlert(true);
                stage.Tap();
            };
            tools.Children.Add(tinyButton);
            Border divider = new Border();
            divider.Width = 1;
            divider.Height = 16;
            divider.Background = p.Separator;
            divider.Margin = new Thickness(0, 0, 3, 0);
            divider.VerticalAlignment = VerticalAlignment.Center;
            tools.Children.Add(divider);

            FrameworkElement fullGlyph = Ui.Glyph(24, 16,
                Ui.Line(Ui.RoundRect(3.5, 4.5, 17, 15, 3.5), p.Text2, 1.7),
                Ui.Line("M7.5 9h9M7.5 12.5h9M7.5 16h5", p.Text2, 1.7));
            Button fullButton = ToolButton("打开完整窗口", fullGlyph, null);
            fullButton.Click += delegate { host.ShowFull(); };
            tools.Children.Add(fullButton);

            // 只看关注时按钮底下是一颗水滴状的小玻璃。
            starPressed = new Glass(glass.Pill, ToolHeight / 2);
            starGlyph = Ui.Line(Ui.StarTool, p.Text2, 1.3);
            FrameworkElement star = Ui.Glyph(16, 16, starGlyph);
            Button starButton = ToolButton("只看关注", star, starPressed);
            starPressed.Interactive(starButton);
            starButton.Click += delegate
            {
                host.Settings.IslandStarred = !host.Settings.IslandStarred;
                host.SaveSettings();
                primed = false;
                Refresh();
            };
            tools.Children.Add(starButton);

            Grid bellGlyphs = new Grid();
            bell = Ui.Glyph(24, 17, Ui.Line(BellPath, p.Text2, 1.8), Ui.Line(BellClapper, p.Text2, 1.8));
            TransformGroup bellTransform = new TransformGroup();
            bellTransform.Children.Add(bellScale);
            bellTransform.Children.Add(bellSwing);
            bell.RenderTransform = bellTransform;
            bell.RenderTransformOrigin = new Point(0.5, 0.12);
            bellGlyphs.Children.Add(bell);
            chevron = Ui.Glyph(24, 14, Ui.Line(ChevronUp, p.Text2, 2.2));
            chevron.RenderTransform = chevronScale;
            chevron.RenderTransformOrigin = new Point(0.5, 0.5);
            bellGlyphs.Children.Add(chevron);
            bellBadge = new Badge(BellBadgeSize);
            // 角标比按钮里剩下的地方宽，放在 Canvas 上按原本的宽度画，不被按钮的格子挤窄、裁掉。
            bellBadgeHost = new Border();
            bellBadgeHost.Child = bellBadge;
            Canvas.SetLeft(bellBadgeHost, BellBadgeX - BellBadgeSize / 2);
            Canvas.SetTop(bellBadgeHost, BellBadgeY - BellBadgeSize / 2);
            Canvas bellBadgeLayer = new Canvas();
            bellBadgeLayer.IsHitTestVisible = false;
            bellBadgeLayer.Children.Add(bellBadgeHost);
            // 铃铛和收起箭头按遮罩画：角标所在的地方挖空，铃铛摇动时空的地方不动，角标始终不贴着铃铛的线。
            bellHole.Brush = bellHoleFill;
            DrawingGroup bellMask = new DrawingGroup();
            bellMask.Children.Add(bellKeep);
            bellMask.Children.Add(bellHole);
            DrawingBrush bellMaskBrush = new DrawingBrush(bellMask);
            bellMaskBrush.ViewboxUnits = BrushMappingMode.Absolute;
            bellMaskBrush.Viewbox = new Rect(0, 0, ToolWidth, ToolHeight);
            bellMaskBrush.Stretch = Stretch.Fill;
            bellGlyphs.OpacityMask = bellMaskBrush;
            bellButton = ToolButton("会话", bellGlyphs, null);
            ((Grid)((Border)bellButton.Content).Child).Children.Add(bellBadgeLayer);
            FitBellBadge();
            bellButton.Click += delegate
            {
                if (open) Close();
                else Open();
            };
            tools.Children.Add(bellButton);

            // 字或者角标变了，工具条的宽度跟着弹过去。内容马上按新的宽度排好，在胶囊里居中，
            // 还没到位的时候由 PlaceTools 把左右两半挪回各自该在的地方。两根弹簧手感一样，一起出发就一直对得上。
            // Spring 建的时候就回调一次，那时胶囊的其他部分还没建好。
            fullWidth = new Spring(0, 0.32, 1.0, 0.3, v =>
            {
                if (awake == null) return;
                ApplyAwake(awake.Value);
                PlaceTools();
            });
            wordsWidth = new Spring(0, 0.32, 1.0, 0.3, v => { if (awake != null) PlaceTools(); });
            startWidth = new Spring(ToolbarStart, 0.32, 1.0, 0.3, v => { if (awake != null) PlaceTools(); });
            fullLayer = new Grid();
            fullLayer.HorizontalAlignment = HorizontalAlignment.Center;
            fullLayer.VerticalAlignment = VerticalAlignment.Center;
            fullLayer.Children.Add(full);
            layers.Children.Add(fullLayer);

            compactLayer = new Grid();
            compactLayer.HorizontalAlignment = HorizontalAlignment.Center;
            compactLayer.VerticalAlignment = VerticalAlignment.Center;
            compactLayer.IsHitTestVisible = false;
            // 小块有两副样子叠在一起：平时是状态图标加角标；有会话在等你时，图标和数字换成重点色上的墨色。
            compactRow = CompactRow();
            compactIndicator = CalmIndicator();
            compactRow.Children.Add(compactIndicator);
            compactBadge = new Badge(14);
            // 竖排时不跟着状态图标拉宽，一位数还是圆的。
            compactBadge.HorizontalAlignment = HorizontalAlignment.Center;
            compactRow.Children.Add(compactBadge);
            compactLayer.Children.Add(compactRow);
            Brush ink = Theme.Solid(p.Ink);
            litRow = CompactRow();
            litIndicator = new Indicator(p.Brand, ink, ink, p.SpinOnLamp, p.SpinTrackOnLamp);
            litRow.Children.Add(litIndicator);
            litNumber = Ui.Numeric("", LitNumberSize, ink);
            litNumber.FontWeight = FontWeights.Bold;
            litNumber.HorizontalAlignment = HorizontalAlignment.Center;
            Ui.LineHeight(litNumber, LitNumberHeight);
            litRow.Children.Add(litNumber);
            compactLayer.Children.Add(litRow);
            layers.Children.Add(compactLayer);
            lamp = new Spring(0, 0.34, 1.0, 0.004, v =>
            {
                double t = Math.Max(0, Math.Min(1, v));
                compactRow.Opacity = 1 - t;
                litRow.Opacity = t;
                if (awake != null) ApplyAwake(awake.Value);
            });

            // 胶囊和贴纸上右键都是这份菜单。
            slot.ContextMenu = Ui.Menu(p);
            FillMenu(slot.ContextMenu);
            slot.ContextMenuOpening += delegate { FillMenu(slot.ContextMenu); };

            // ── 工具条下面一格，提醒、卡片区和抽到的卡叠在里面，同一时间只出现一样。
            // 卡片区收起时也占着位置，这一格总是卡片区展开成列表的高度，至少放得下抽到的卡，浮窗窗口跟着内容定高：
            // 打开卡片区、展开列表、落下提醒、抽卡都不改窗口大小。改一次窗口大小 WPF 要停一帧等它，动画一开头就卡一下。
            // 多出来的地方全透明，分层窗口在那里不接收鼠标，点得到下面的东西。
            body = new Grid();
            body.MinHeight = CardStage.Reach;
            column.Children.Add(body);

            // ── 提醒：有会话刚做完、在等你或出错时，那张卡片从工具条下面落下来，停几秒再收回去。
            alertSlot = new Grid();
            alertSlot.Width = CardWidth;
            alertSlot.Margin = new Thickness(0, CardGap, 0, 0);
            alertSlot.VerticalAlignment = VerticalAlignment.Top;
            alertSlot.Visibility = Visibility.Collapsed;
            TransformGroup alertMotion = new TransformGroup();
            alertMotion.Children.Add(alertScale);
            alertMotion.Children.Add(alertShift);
            alertSlot.RenderTransform = alertMotion;
            alertSlot.RenderTransformOrigin = new Point(0.5, 0);
            alertSlot.MouseEnter += delegate { alertTimer.Stop(); };
            alertSlot.MouseLeave += delegate
            {
                // 拖动时浮窗抓着指针，卡片也算指针离开；松手后再按指针在不在上面决定。
                if (!dragging) LingerAlert();
            };
            alertReveal = new Spring(0, 0.32, 0.86, 0.002, ApplyAlert);
            alertReveal.Settled += delegate
            {
                if (alertReveal.Target > 0) return;
                alertSlot.Children.Clear();
                alertSlot.Visibility = Visibility.Collapsed;
                alertCard = null;
            };
            alertTimer = new DispatcherTimer(DispatcherPriority.Normal);
            alertTimer.Tick += delegate { HideAlert(true); };

            // ── 卡片区
            tray = new Tray();
            tray.Width = CardWidth;
            tray.Margin = new Thickness(0, CardGap, 0, 0);
            tray.VerticalAlignment = VerticalAlignment.Top;
            tray.RenderTransform = trayShift;
            tray.Visibility = Visibility.Hidden;
            // 打开卡片区时提醒正在收回，两张同样的卡片在同一个位置一个淡出、一个淡入。
            body.Children.Add(tray);
            body.Children.Add(alertSlot);

            // ── 抽卡
            stage = new CardStage(host, p, glass, new Toolbar(capsule, tiny, bellBadgeHost, stuck, tach, fullIndicator, usageTotal, fuel, tach, null, fullGlyph, star, bellGlyphs));
            stage.RenderTransform = stageShift;
            stage.Under.RenderTransform = stageShift;
            stage.Sinking += () => ApplyAwake(awake.Value);
            stage.Changed += delegate
            {
                ShowCards(Animating);
                // 翻开了、收好了，指针都不在浮窗上：过一会儿自己收起。
                RetractIn(stage.Active ? AlertMs : RetractMs);
            };
            body.Children.Add(stage);
            Children.Insert(0, stage.Under);
            FitColumn();
            // 用量的细目和卡片一样宽，摆在卡片的位置。
            Ui.Detail(usageRow, p, detail, Ui.PlaceAt(usageRow, tray, 0, capsule, false, CardGap));

            pixel = VisualTreeHelper.GetDpi(this).DpiScaleX;
            Loaded += delegate { SetPixel(VisualTreeHelper.GetDpi(this).DpiScaleX); };
            awake = new Spring(1, 0.36, 0.84, 0.002, ApplyAwake);
            reveal = new Spring(0, 0.3, 1.0, 0.002, ApplyReveal);
            reveal.Settled += delegate
            {
                if (open) return;
                // 卡片区收好后藏起来（位置还留着）；下次打开从叠起的样子开始。
                tray.Visibility = Visibility.Hidden;
                spreadOpen = false;
                tray.SetSpread(false, false);
            };
            bellMorph = new Spring(0, 0.28, 1.0, 0.002, ApplyBellMorph);
            ring = new Tween(ApplyRing);

            retract = new DispatcherTimer(DispatcherPriority.Normal);
            retract.Interval = TimeSpan.FromMilliseconds(RetractMs);
            retract.Tick += delegate
            {
                retract.Stop();
                Retract();
            };
            MouseEnter += delegate
            {
                retract.Stop();
                stage.Resume();
                if (Docked) awake.To(1);
            };
            MouseLeave += delegate { RetractIn(stage.Active ? AlertLingerMs : RetractMs); };
            WireDrag();

            FitToolbar(false);
            if (previous != null)
            {
                Sticker shown = previous.stage.Shown;
                if (shown != null) stage.Show(shown);
                open = previous.open;
                SetDocked(previous.dock, true);
                if (open)
                {
                    bellButton.ToolTip = "收起";
                    tray.Visibility = Visibility.Visible;
                    reveal.Snap(1);
                    bellMorph.Snap(1);
                    spreadOpen = previous.spreadOpen;
                }
            }
            Refresh();
            if (spreadOpen) tray.SetSpread(true, false);
        }

        public IBoardHost Host
        {
            get { return host; }
        }

        public bool Docked
        {
            get { return dock != DockEdge.None; }
        }

        public DockEdge Dock
        {
            get { return dock; }
        }

        static bool IsSide(DockEdge edge)
        {
            return edge == DockEdge.Left || edge == DockEdge.Right;
        }

        public bool StarredOnly
        {
            get { return host.Settings.IslandStarred; }
        }

        /// <summary>卡片上要不要标出是哪个工具的：只显示一种工具时不用。</summary>
        public bool Marks { get; private set; }

        public bool IsStale(long now)
        {
            return host.Store.IsStale(now);
        }

        bool Animating
        {
            get { return !Spring.Instant && IsVisible; }
        }

        // ───────────────────────── 胶囊：吸边小块 ⇄ 完整工具条 ─────────────────────────

        /// <summary>胶囊在放它的那一格里的位置和大小（DIP），和它往屏幕里移开的量。</summary>
        struct CapsuleShape
        {
            public double Left;
            public double Width;
            public double Height;
            public Vector Shift;
            /// <summary>收起的小块、整条工具条各自的大小：里面两层内容按它们定大小。</summary>
            public Size Compact;
            public Size Full;
        }

        Size CompactSize(DockEdge edge)
        {
            return IsSide(edge) ? sideCompact : topCompact;
        }

        /// <summary>对齐到最近的物理像素（DIP 进、DIP 出）。</summary>
        double Px(double dip)
        {
            return Math.Round(dip * pixel) / pixel;
        }

        /// <summary>往大对齐到整个物理像素：大小用它，内容不会被挤掉不到一个像素的一条。</summary>
        double PxUp(double dip)
        {
            return Math.Ceiling(dip * pixel - 0.001) / pixel;
        }

        void SetPixel(double scale)
        {
            if (scale <= 0 || scale == pixel) return;
            pixel = scale;
            if (awake == null) return;
            ApplyAwake(awake.Value);
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            SetPixel(newDpi.DpiScaleX);
        }

        /// <summary>宽 width 的胶囊吸在 edge 边上时左边在哪：吸左右边时靠那条边，否则居中。</summary>
        double CapsuleLeft(DockEdge edge, double width)
        {
            if (edge == DockEdge.Left) return 0;
            if (edge == DockEdge.Right) return CardWidth - width;
            return Px((CardWidth - width) / 2);
        }

        /// <summary>
        /// 吸在 edge 边上、展开程度为 v 时胶囊的样子。收起（v=0）和展开（v=1）两头的边都落在整像素上，
        /// 中间左右两边各自按 v 走，是小数；竖的小块比工具条高，展开时上边不动，变回工具条的高度。
        /// 工具条的宽度在变（状态字出现、消失）时，宽度离目标还差多少就照样差多少，到了目标正好是整像素。
        /// </summary>
        CapsuleShape ShapeAt(DockEdge edge, double v)
        {
            double t = Math.Max(0, Math.Min(1, v));
            double grow = Math.Max(0, v);
            Size compact = CompactSize(edge);
            double bar = Px(CapsuleHeight);
            CapsuleShape shape = new CapsuleShape();
            shape.Compact = new Size(PxUp(compact.Width), Math.Max(bar, PxUp(compact.Height)));
            double rest = Math.Max(shape.Compact.Width, PxUp(fullWidth.Target));
            shape.Full = new Size(rest, bar);
            double wide = Math.Max(shape.Compact.Width, rest + fullWidth.Value - fullWidth.Target);
            double from = CapsuleLeft(edge, shape.Compact.Width);
            double to = edge == DockEdge.Left ? 0
                : edge == DockEdge.Right ? CardWidth - wide
                : CapsuleLeft(edge, rest) - (wide - rest) / 2;
            shape.Width = shape.Compact.Width + (wide - shape.Compact.Width) * grow;
            shape.Left = from + (to - from) * grow;
            shape.Height = bar + (shape.Compact.Height - bar) * (1 - t);
            double drop = Px(DockDrop) * v;
            switch (edge)
            {
                case DockEdge.Top: shape.Shift = new Vector(0, drop); break;
                case DockEdge.Left: shape.Shift = new Vector(drop, 0); break;
                case DockEdge.Right: shape.Shift = new Vector(-drop, 0); break;
            }
            return shape;
        }

        void ApplyAwake(double v)
        {
            double t = Math.Max(0, Math.Min(1, v));
            CapsuleShape shape = ShapeAt(dock, v);
            capsule.Width = shape.Width;
            capsule.Height = shape.Height;
            // 竖的小块比放它的格子高，往下伸出去，格子的高度（下面卡片的位置）不变。
            capsule.Margin = new Thickness(shape.Left, 0, 0, shape.Full.Height - shape.Height);
            capsule.Radius = CompactRadius + (FullRadius - CompactRadius) * t;
            // 点亮的是收起的小块；展开成工具条时重点色退回到铃铛的角标上。
            capsule.Lit = lamp.Value * (1 - t);
            fullLayer.Width = shape.Full.Width;
            fullLayer.Height = shape.Full.Height;
            compactLayer.Width = shape.Compact.Width;
            compactLayer.Height = shape.Compact.Height;
            capsuleShift.X = shape.Shift.X;
            capsuleShift.Y = shape.Shift.Y + stage.Sink;
            // 吸在左右边上时，卡片跟着工具条一起离开屏幕边。
            trayShift.X = shape.Shift.X;
            alertShift.X = shape.Shift.X;
            stageShift.X = shape.Shift.X;
            PlaceBridge(shape.Shift);
            compactLayer.Opacity = Math.Max(0, Math.Min(1, 1 - v * 2.2));
            fullLayer.Opacity = Math.Max(0, Math.Min(1, v * 2 - 1));
            fullLayer.IsHitTestVisible = v > 0.5;
            // 贴纸压在胶囊的一头上，跟着那一头走；收成小块时和工具条一起淡出。
            stuckPlace.X = shape.Shift.X + shape.Left + (stuckRight ? shape.Width - Px(StickerInset) : Px(StickerInset));
            stuckPlace.Y = shape.Shift.Y + Px(CapsuleHeight / 2) + stage.Sink;
            stuckLayer.Opacity = fullLayer.Opacity;
        }

        /// <summary>
        /// 屏幕边和展开的工具条之间那一截。吸在左右边上时它和竖的小块一样高：
        /// 指针停在屏幕边上小块的范围里，工具条展开后指针还在浮窗上。
        /// </summary>
        void PlaceBridge(Vector shift)
        {
            double reach = Math.Abs(shift.X) + Math.Abs(shift.Y);
            edgeBridge.Visibility = reach > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (reach <= 0) return;
            if (dock == DockEdge.Top)
            {
                edgeBridge.HorizontalAlignment = HorizontalAlignment.Center;
                edgeBridge.Width = capsule.Width;
                edgeBridge.Height = reach + CapsuleHeight / 2;
                edgeBridge.Margin = new Thickness(0);
                return;
            }
            double h = Math.Max(CapsuleHeight, sideCompact.Height);
            edgeBridge.HorizontalAlignment = dock == DockEdge.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            edgeBridge.Width = reach + capsule.Width / 2;
            edgeBridge.Height = h;
            edgeBridge.Margin = new Thickness(0, 0, 0, CapsuleHeight - h);
        }

        /// <summary>
        /// 工具条中心在浮窗里的位置（DIP），按吸在 edge 上、现在的展开程度算；不吸边时总是展开的。
        /// 窗口换吸边状态时按前后的差挪自己，工具条看起来不动。
        /// </summary>
        public Vector CapsuleCenter(DockEdge edge)
        {
            CapsuleShape shape = ShapeAt(edge, edge == DockEdge.None ? 1 : awake.Value);
            return new Vector(SideMargin + shape.Left + shape.Width / 2 + shape.Shift.X, TopMargin + CapsuleHeight / 2 + shape.Shift.Y);
        }

        /// <summary>不吸边时整条工具条的宽度（DIP）。</summary>
        public double ToolbarWidth
        {
            get { return ShapeAt(DockEdge.None, 1).Width; }
        }

        /// <summary>吸在左右边上时竖的小块的高度（DIP）。</summary>
        public double SideCompactHeight
        {
            get { return sideCompact.Height; }
        }

        /// <summary>
        /// 看得见的内容（工具条、提醒、卡片区、抽到的卡）下沿离浮窗上边多远（DIP），按它们要到的样子算，
        /// 不算卡片区收着时留的位置，也不算下面留给投影的空。
        /// </summary>
        public double ContentBottom
        {
            get
            {
                double below = 0;
                if (open) below = tray.Margin.Top + tray.ShownHeight;
                if (stage.Stays) below = Math.Max(below, CardStage.Reach);
                if (alertCard != null && alertReveal.Target > 0) below = Math.Max(below, alertSlot.Margin.Top + alertSlot.DesiredSize.Height);
                return TopMargin + Math.Max(slot.Height + below, IsSide(dock) ? sideCompact.Height : 0);
            }
        }

        /// <summary>小块里的状态图标和数字：吸顶边时横排、在下面露出来的那截里；吸左右边时竖排、在屏幕里的那截里。</summary>
        void LayoutCompact()
        {
            bool side = IsSide(dock);
            Thickness gap = side ? new Thickness(0, CompactGapSide, 0, 0) : new Thickness(CompactGapTop, 0, 0, 0);
            compactBadge.Margin = gap;
            litNumber.Margin = gap;
            foreach (StackPanel row in new[] { compactRow, litRow })
            {
                row.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
                row.Margin = dock == DockEdge.Left ? new Thickness(DockHide, 0, 0, 0)
                    : dock == DockEdge.Right ? new Thickness(0, 0, DockHide, 0)
                    : new Thickness(0, DockHide, 0, 0);
            }
        }

        /// <summary>按角标（点亮时是数字）的宽度算出两种小块的大小，变了就重新摆胶囊。</summary>
        void FitCompact()
        {
            const double icon = Indicator.Size;
            bool badge = compactBadge.Visibility == Visibility.Visible && compactBadge.Extent > 0;
            double b = badge ? compactBadge.Extent : 0;
            Size top = new Size(Math.Max(64, Math.Ceiling(icon + (badge ? CompactGapTop + b : 0)) + 30), CapsuleHeight);
            Size side = new Size(
                DockHide + Math.Max(CapsuleHeight - DockHide, Math.Ceiling(Math.Max(icon, b)) + 8),
                badge ? Math.Ceiling(icon + CompactGapSide + compactBadge.Height) + 20 : CapsuleHeight);
            if (top == topCompact && side == sideCompact) return;
            topCompact = top;
            sideCompact = side;
            FitColumn();
            ApplyAwake(awake.Value);
        }

        /// <summary>竖的小块往下伸出格子，下面多留出同样的高度给它的阴影。</summary>
        void FitColumn()
        {
            double extra = IsSide(dock) ? Math.Max(0, sideCompact.Height - CapsuleHeight) : 0;
            column.Margin = new Thickness(SideMargin, TopMargin, SideMargin, BottomMargin + extra);
            stage.Under.Margin = new Thickness(SideMargin, TopMargin + slot.Height, 0, 0);
        }

        /// <summary>
        /// 吸到某条屏幕边上或离开。吸顶边时工具条的位置要往下多留 DockDrop：展开的胶囊在那里，收起的小块在最上面、
        /// 上半截在屏幕外；吸左右边时胶囊靠那条边，竖的小块有一截在屏幕外。窗口自己负责挪位置，让胶囊看起来没动。
        /// </summary>
        public void SetDocked(DockEdge edge, bool instant)
        {
            dock = edge;
            stage.Dock = edge;
            slot.Height = edge == DockEdge.Top ? CapsuleHeight + DockDrop : CapsuleHeight;
            LayoutCompact();
            FitColumn();
            // 贴纸可能要换到另一头。
            ShowCards(!instant && Animating);
            retract.Stop();
            if (edge == DockEdge.None)
            {
                peeking = false;
                awake.Snap(1);
                return;
            }
            if (instant) awake.Snap(IsMouseOver || open || stage.Active ? 1 : 0);
            else ApplyAwake(awake.Value);
            RetractIn(stage.Active ? AlertMs : RetractMs);
        }

        /// <summary>吸着边、指针不在浮窗上：过 ms 毫秒收起。</summary>
        void RetractIn(int ms)
        {
            if (!Docked || IsMouseOver || dragging) return;
            retract.Stop();
            retract.Interval = TimeSpan.FromMilliseconds(ms);
            retract.Start();
        }

        /// <summary>
        /// 吸边时，指针离开后收起：先收起卡片，胶囊缩回边上的小块。
        /// 卡还在的话先收走它，砸到一半的等她自己砸完；翻开、收好时都会再到这里来（stage.Changed）。
        /// </summary>
        void Retract()
        {
            if (!Docked || IsMouseOver || dragging || peeking) return;
            if (stage.Active)
            {
                stage.WindUp();
                return;
            }
            Close();
            awake.To(0);
        }

        // ───────────────────────── 提醒 ─────────────────────────

        void ApplyAlert(double v)
        {
            double t = Math.Max(0, Math.Min(1, v));
            alertSlot.Opacity = t;
            alertShift.Y = -10 * (1 - v);
            alertScale.ScaleX = 0.94 + 0.06 * v;
            alertScale.ScaleY = 0.94 + 0.06 * v;
        }

        /// <summary>
        /// 这个会话刚做完、在等你或出错：卡片从工具条下面落下来，停几秒再收回去，指针停在上面时不收。
        /// 卡片区开着时不另外提醒，列表里就有它；抽到的卡正开着时也不挡住它，看铃铛就行。
        /// 吸边收着时胶囊先展开，提醒收回后再缩回去。
        /// </summary>
        void ShowAlert(Row row, long now)
        {
            if (open || stage.Active) return;
            bool animate = Animating;
            if (alertCard != null && alertCard.Id == row.Id) alertCard.Update(row, now, animate);
            else
            {
                alertCard = new SessionCard(this, p, row, now);
                alertSlot.Children.Clear();
                alertSlot.Children.Add(alertCard);
                // 换成另一张时从头落一次。
                if (animate && alertReveal.Value > 0.01) alertReveal.Snap(0.4);
            }
            alertSlot.Visibility = Visibility.Visible;
            if (animate) alertReveal.To(1);
            else alertReveal.Snap(1);
            alertTimer.Stop();
            alertTimer.Interval = TimeSpan.FromMilliseconds(AlertMs);
            if (!alertSlot.IsMouseOver) alertTimer.Start();
            if (Docked)
            {
                peeking = true;
                retract.Stop();
                awake.To(1);
            }
        }

        void HideAlert(bool animate)
        {
            alertTimer.Stop();
            peeking = false;
            if (alertCard == null) return;
            if (animate && Animating) alertReveal.To(0);
            else
            {
                alertReveal.Snap(0);
                alertSlot.Children.Clear();
                alertSlot.Visibility = Visibility.Collapsed;
                alertCard = null;
            }
            RetractIn(RetractMs);
        }

        /// <summary>指针离开提醒卡片后，再停一会儿收回。</summary>
        void LingerAlert()
        {
            if (alertCard == null || alertReveal.Target < 1 || alertSlot.IsMouseOver || alertTimer.IsEnabled) return;
            alertTimer.Interval = TimeSpan.FromMilliseconds(AlertLingerMs);
            alertTimer.Start();
        }

        void DragStarted()
        {
            dragging = true;
            retract.Stop();
        }

        void DragEnded()
        {
            dragging = false;
            RetractIn(stage.Active ? AlertLingerMs : RetractMs);
            LingerAlert();
        }

        // ───────────────────────── 卡片区 ─────────────────────────

        void ApplyReveal(double v)
        {
            tray.Opacity = Math.Max(0, Math.Min(1, v));
            trayShift.Y = -10 * (1 - v);
        }

        void ApplyBellMorph(double v)
        {
            double t = Math.Max(0, Math.Min(1, v));
            bell.Opacity = 1 - t;
            bellScale.ScaleX = 1 - 0.35 * t;
            bellScale.ScaleY = 1 - 0.35 * t;
            chevron.Opacity = t;
            chevronScale.ScaleX = 0.65 + 0.35 * t;
            chevronScale.ScaleY = 0.65 + 0.35 * t;
            bellBadgeHost.Opacity = 1 - t;
            bellHoleFill.Opacity = t;
        }

        /// <summary>
        /// 按角标现在的宽度：铃铛按钮右边让出角标比一位数多出的宽度；铃铛上挖出角标的位置，四周多留 BellBadgeGap。
        /// 没有角标时不让也不挖。
        /// </summary>
        void FitBellBadge()
        {
            Geometry hole = Geometry.Empty;
            double extra = 0;
            if (bellBadge.Visibility == Visibility.Visible && bellBadge.Extent > 0)
            {
                double badge = bellBadge.Extent;
                extra = Math.Max(0, badge - BellBadgeSize);
                double h = BellBadgeSize + 2 * BellBadgeGap;
                hole = new RectangleGeometry(new Rect(BellBadgeX - h / 2, BellBadgeY - h / 2, badge + 2 * BellBadgeGap, h), h / 2, h / 2);
            }
            Thickness m = bellButton.Margin;
            bellButton.Margin = new Thickness(m.Left, m.Top, ToolGap + extra, m.Bottom);
            bellKeep.Geometry = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(0, 0, ToolWidth, ToolHeight)), hole);
            bellHole.Geometry = hole;
        }

        public void Open()
        {
            if (open) return;
            open = true;
            HideAlert(true);
            stage.Keep();
            bellButton.ToolTip = "收起";
            tray.Visibility = Visibility.Visible;
            if (Docked) awake.To(1);
            Refresh();
            reveal.To(1);
            bellMorph.To(1);
        }

        public void Close()
        {
            if (!open) return;
            open = false;
            bellButton.ToolTip = "会话";
            reveal.To(0);
            bellMorph.To(0);
        }

        void SpreadStack()
        {
            if (spreadOpen || tray.Count < 2) return;
            spreadOpen = true;
            tray.SetSpread(true, Animating);
        }

        public bool CardHoverable(SessionCard card)
        {
            return card == alertCard || spreadOpen || tray.Count < 2 || tray.IndexOf(card) == 0;
        }

        public void CardClicked(SessionCard card)
        {
            if (card == alertCard)
            {
                host.OpenSession(card.Row);
                HideAlert(true);
            }
            else if (!spreadOpen && tray.Count > 1) SpreadStack();
            else host.OpenSession(card.Row);
        }

        public void Reply(SessionCard card)
        {
            host.OpenSession(card.Row);
            if (card == alertCard) HideAlert(true);
        }

        public void Stop(SessionCard card)
        {
            host.StopSession(card.Row);
        }

        public void ToggleStar(SessionCard card)
        {
            host.ToggleStar(card.Row);
        }

        /// <summary>点 ×：提醒卡片和卡片区里的卡片一样，都是把这个会话从浮窗移除。</summary>
        public void Dismiss(SessionCard card)
        {
            if (card == alertCard) HideAlert(true);
            host.Settings.IslandHidden.Add(card.Id);
            host.SaveSettings();
            Refresh();
        }

        /// <summary>重新显示浮窗时调用：隐藏期间的变化不再补发提醒。</summary>
        public void ResetAlerts()
        {
            primed = false;
            HideAlert(false);
        }

        /// <summary>离屏渲染用：直接画成某个状态。</summary>
        public void Preview(string state)
        {
            // docked、docked-left、docked-right 是吸在边上收着的样子，后面再接 - 和别的状态，是展开以后的样子。
            if (state.StartsWith("docked"))
            {
                string side = state.StartsWith("docked-left") ? "docked-left" : state.StartsWith("docked-right") ? "docked-right" : "docked";
                SetDocked(side == "docked-left" ? DockEdge.Left : side == "docked-right" ? DockEdge.Right : DockEdge.Top, true);
                awake.Snap(state == side ? 0 : 1);
                if (state == side) return;
                state = state.Substring(side.Length + 1);
            }
            // card- 后面是贴纸的名字（Sticker.Key）：抽到它、翻开了的样子。
            if (state.StartsWith("card-"))
            {
                stage.Show(Sticker.All.Single(sticker => sticker.Key == state.Substring(5)));
                return;
            }
            switch (state)
            {
                case "toolbar":
                    break;
                case "spread":
                    Open();
                    SpreadStack();
                    break;
                case "hover":
                    Open();
                    SpreadStack();
                    SessionCard first = tray.Cards.FirstOrDefault();
                    if (first != null) first.ForceHover(new Point(CardWidth - 70, 18));
                    break;
                case "alert":
                    Row done = host.Store.Snapshot.Rows.FirstOrDefault(r => r.Group == Group.Done)
                        ?? host.Store.Snapshot.Rows.FirstOrDefault(r => r.Group == Group.Waiting);
                    if (done != null) ShowAlert(done, Clock.Now());
                    break;
                default:
                    Open();
                    break;
            }
        }

        // ───────────────────────── 数据 ─────────────────────────

        public void Refresh()
        {
            long now = Clock.Now();
            Snapshot snap = host.Store.Snapshot;
            BoardView board = BoardView.Build(snap, StarredOnly, now);
            TrackTransitions(snap, now);
            Marks = host.Found.Values.Count(shown => shown) > 1;

            // 卡片顺序和完整窗口一致：在等你、出错、做完未读、正在跑的。要你处理的排在前面。
            // 角标只数最要紧的那一种：颜色说明是哪种状态，数字就是这种状态有几个。
            List<Row> rows = new List<Row>();
            Group urgent = Group.Running;
            int count = 0;
            foreach (List<Row> list in new[] { board.Waiting, board.Failed, board.Done, board.Running })
            {
                List<Row> seen = list.Where(r => !host.Settings.IslandHidden.Contains(r.Id)).ToList();
                rows.AddRange(seen);
                if (count > 0 || seen.Count == 0 || seen[0].Group == Group.Running) continue;
                urgent = seen[0].Group;
                count = seen.Count;
            }

            bool animate = Animating;
            bool stale = host.Store.IsStale(now);
            int running = board.Running.Count(row => !row.WasRunning(stale));
            bool noData = host.Store.NoData(now);
            Indicator.Kind kind = noData ? Indicator.Kind.Stale
                : running > 0 ? Indicator.Kind.Running : Indicator.Kind.Idle;
            fullIndicator.Set(kind, animate);
            compactIndicator.Set(kind, animate);
            litIndicator.Set(kind, animate);
            ShowStatus(snap, noData, running, now, animate);
            ShowUsage();
            if (count > 0)
            {
                Color fill = urgent == Group.Waiting ? ((SolidColorBrush)p.Accent).Color : urgent == Group.Failed ? p.Failed : p.Done;
                Color ink = urgent == Group.Waiting ? p.Ink : p.BadgeInk;
                bellBadge.Tone(fill, ink, animate);
                compactBadge.Tone(fill, ink, animate);
            }
            if (bellBadge.Set(count, animate))
            {
                FitBellBadge();
                FitToolbar(animate);
            }
            if (compactBadge.Set(count, animate)) FitCompact();
            if (urgent == Group.Waiting) litNumber.Text = count > 99 ? "99+" : count.ToString();
            double lit = urgent == Group.Waiting ? 1 : 0;
            if (animate) lamp.To(lit);
            else if (lamp.Target != lit || lamp.IsRunning) lamp.Snap(lit);
            starGlyph.Stroke = StarredOnly ? p.Text : p.Text2;
            starGlyph.Fill = StarredOnly ? p.Text : null;
            starPressed.Visibility = StarredOnly ? Visibility.Visible : Visibility.Hidden;

            // 提醒卡片跟着这个会话的最新状态走；又跑起来了或者不在列表里了就收回去。
            if (alertCard != null && alertReveal.Target > 0)
            {
                Row latest = snap.Rows.FirstOrDefault(r => r.Id == alertCard.Id);
                if (latest == null || latest.Group == Group.Running || latest.Group == Group.Stopped) HideAlert(true);
                else alertCard.Update(latest, now, animate);
            }

            string cause = noData || stale && rows.Any(row => row.Tool == Tool.Claude) ? snap.StaleCause(now) : null;
            UpdateTray(rows, cause, now, animate && open && reveal.Value > 0.01);
        }

        /// <summary>
        /// 工具条左边：转圈表示有会话在运行，选了重点色的那个工具的标记表示空闲；指针停在上面时说明详情。
        /// 数据停了时写停在什么时候，字出现、消失时工具条的宽度跟着弹过去，只动这一处。
        /// </summary>
        void ShowStatus(Snapshot snap, bool noData, int running, long now, bool animate)
        {
            string text = "";
            string tip;
            if (noData)
            {
                text = snap.WrittenAt == 0 ? "无数据" : "停在 " + TimeText.Ago(snap.WrittenAt, now);
                tip = snap.StaleReason(now);
            }
            else tip = running > 0 ? running + " 个会话正在运行" : "没有会话在运行";
            if (!Equals(statusArea.ToolTip, tip)) statusArea.ToolTip = tip;
            // 字没变，宽度也不变；量宽度要排一遍工具条，只在字变了时做。
            if (text == statusText) return;
            statusText = text;
            statusLabel.Set(text, animate);
            FitToolbar(animate);
        }

        /// <summary>
        /// 换上最新的 token 用量和额度。数字直接换，不做动画，指针自己走过去。数据停了时这里写着停在什么时候，不显示用量。
        /// </summary>
        public void ShowUsage()
        {
            long now = Clock.Now();
            Usage usage = host.Usage.GetValueOrDefault();
            IList<ToolQuota> quotas = host.Quotas;
            QuotaLine tightest = quotas.Select(quota => quota.Tightest(now)).OrderBy(line => line.LeftAt(now)).FirstOrDefault();
            bool animate = Animating;
            usageTip.Show(usage);
            quotaPart.Visibility = tightest != null ? Visibility.Visible : Visibility.Collapsed;
            quotaTip.Show(quotas, now);
            // 工具条收成小块时看不见表，指针直接到位，不走针。
            bool sweep = animate && awake.Value > 0.5;
            tach.Show(usage.PerMinute, sweep);
            if (tightest != null) fuel.Show(tightest, now, sweep);
            ShowCards(animate);

            // 刚过零点还没有用量时，有额度也照样显示；第一遍还没数完时都不显示。
            bool shown = statusText.Length == 0 && host.Usage.HasValue && (usage.Total > 0 || tightest != null);
            string low = tightest != null && tightest.IsLow(now) ? tightest.Percent(now) + "%" : "";
            string text = shown ? TokenText.Short(usage.Total) + "|" + (tightest != null) + low : "";
            if (text == usageText) return;
            usageText = text;
            // 没有了的不擦掉，让它淡出去。
            if (shown)
            {
                usageTotal.Text = TokenText.Short(usage.Total);
                fuel.Visibility = tightest != null ? Visibility.Visible : Visibility.Collapsed;
                fuelLow.Text = low;
                fuelLow.Visibility = low.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                tach.Margin = new Thickness(tightest != null ? GaugesGap : GaugeGap, 0, 0, 0);
            }
            Ui.Show(usageRow, shown, animate);
            FitToolbar(animate);
        }

        /// <summary>换上最新的攒卡进度和贴着的贴纸；贴着贴纸的那一头多让出一块，字和按钮不被它盖住。</summary>
        void ShowCards(bool animate)
        {
            Sticker sticker = host.Cards.Stuck;
            bool right = dock == DockEdge.Left;
            // 正从卡上飞过来的那张，落到工具条上才换上；手里正抓着一张时，贴着的那张先不动它。
            if (!stage.Peeling && !stage.Grabbing) PutSticker(sticker, right, animate);
            tiny.Show(host.Cards.Ready, host.Cards.Part, animate);
            string tip = host.Cards.Ready > 0 ? "可以抽 " + host.Cards.Ready + " 张" : "还差 " + TokenText.Short(host.Cards.Lacking);
            if (!Equals(tinyButton.ToolTip, tip)) tinyButton.ToolTip = tip;

            Visibility shown = host.Cards.Started ? Visibility.Visible : Visibility.Collapsed;
            Thickness ends = new Thickness(sticker != null && !right ? StickerStart : ToolbarStart, 0, sticker != null && right ? StickerEnd : ToolbarEnd, 0);
            if (tinyButton.Visibility == shown && fullRow.Margin == ends) return;
            tinyButton.Visibility = shown;
            fullRow.Margin = ends;
            FitToolbar(animate);
        }

        /// <summary>工具条的一头贴上 sticker，null 是不贴。揭下来，或者换到另一头，原来那张先淡出。</summary>
        void PutSticker(Sticker sticker, bool right, bool animate)
        {
            bool same = sticker == stuck.Sticker && right == stuckRight;
            if (!same && animate && stuck.Sticker != null && (sticker == null || right != stuckRight))
            {
                Ui.FadeOpacity(stuck, 0, 140, 0, delegate { PutSticker(sticker, right, false); });
                return;
            }
            if (!same)
            {
                bool appears = sticker != null && (stuck.Sticker == null || right != stuckRight);
                stuck.Sticker = sticker;
                stuckRight = right;
                ApplyAwake(awake.Value);
                Ui.SetOpacity(stuck, appears && Animating ? 0 : 1);
            }
            Ui.FadeOpacity(stuck, 1, 180);
        }

        /// <summary>还没放进窗口的一行字排出来多宽。</summary>
        static double WidthOf(TextBlock text)
        {
            text.FontFamily = Ui.Font;
            TextOptions.SetTextFormattingMode(text, TextFormattingMode.Display);
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return text.DesiredSize.Width;
        }

        /// <summary>按状态图标后面的内容和铃铛角标量出工具条的宽度，宽度变了就弹过去。</summary>
        void FitToolbar(bool animate)
        {
            Size any = new Size(double.PositiveInfinity, double.PositiveInfinity);
            double wide = WordsNone;
            // TextSwap 里旧的一行在换完之前还占着位置，按新字单独量。
            if (statusText.Length > 0) wide = StatusLeft + WidthOf(Ui.Text(statusText, 12, p.Text2, FontWeights.Normal)) + StatusRight;
            else if (usageText.Length > 0)
            {
                // 刚换过的字还没有报给这一排，要它重新量。
                usageRow.InvalidateMeasure();
                usageRow.Measure(any);
                wide = UsageLeft + usageRow.DesiredSize.Width + UsageRight;
            }
            words.Width = PxUp(wide);
            // 里面的大小变了，外面一层才会重新量，所以从里往外量。
            foreach (UIElement part in new UIElement[] { words, statusArea, tinyButton, bellButton, tools, fullRow }) part.Measure(any);
            double target = Math.Ceiling(fullRow.DesiredSize.Width);
            if (!animate)
            {
                startWidth.Snap(fullRow.Margin.Left);
                wordsWidth.Snap(words.Width);
                fullWidth.Snap(target);
                return;
            }
            startWidth.To(fullRow.Margin.Left);
            wordsWidth.To(words.Width);
            fullWidth.To(target);
            // 内容马上按新的宽度排，这一帧就要挪回原来的位置，后面由弹簧带过去。
            ApplyAwake(awake.Value);
            PlaceTools();
        }

        /// <summary>
        /// 工具条的宽度还没到位时，左右两半各自该在哪里：状态图标跟着胶囊的左端走，分隔线和按钮跟着中间露出来的宽度走。
        /// 分隔线滑开多少，中间就露出来多少；图标和按钮一直在胶囊里，不会被裁掉。
        /// </summary>
        void PlaceTools()
        {
            double start = (fullWidth.Target - fullWidth.Value) / 2 - (startWidth.Target - startWidth.Value);
            statusShift.X = start;
            toolsShift.X = start - (wordsWidth.Target - wordsWidth.Value);
            wordsClip.Rect = new Rect(0, 0, wordsWidth.Value, 2 * Tach.Small);
        }

        /// <param name="staleCause">Claude 的数据为什么停了；没停、没有显示 Claude 的会话时是 null。</param>
        void UpdateTray(List<Row> rows, string staleCause, long now, bool animate)
        {
            int shown = Math.Min(MaxCards, rows.Count);
            List<SessionCard> list = new List<SessionCard>();
            HashSet<string> keep = new HashSet<string>();
            for (int i = 0; i < shown; i++)
            {
                Row r = rows[i];
                SessionCard card;
                if (cards.TryGetValue(r.Id, out card)) card.Update(r, now, animate);
                else
                {
                    card = new SessionCard(this, p, r, now);
                    cards[r.Id] = card;
                }
                list.Add(card);
                keep.Add(r.Id);
            }
            foreach (string id in cards.Keys.ToList())
            {
                if (!keep.Contains(id)) cards.Remove(id);
            }
            if (shown < 2 && spreadOpen)
            {
                spreadOpen = false;
                tray.SetSpread(false, animate);
            }
            tray.SetCards(list, animate);

            string key;
            if (staleCause != null)
            {
                // 数据停了：不管有没有卡片，都说明为什么（卡片是停之前的样子）。
                key = "stale|" + staleCause;
                if (key != footerKey) tray.SetFooter(QuietCard(staleCause, true), false);
            }
            else if (shown == 0)
            {
                string text = StarredOnly ? "关注的会话都处理完了" : "都处理完了";
                key = "quiet|" + text;
                if (key != footerKey) tray.SetFooter(QuietCard(text, false), false);
            }
            else if (rows.Count > shown)
            {
                key = "more|" + (rows.Count - shown);
                if (key != footerKey) tray.SetFooter(MorePill(rows.Count - shown), true);
            }
            else
            {
                key = null;
                tray.SetFooter(null, false);
            }
            footerKey = key;
        }

        /// <summary>
        /// 找出刚进入“等你处理”“出错”“完成未读”的会话（第一次读数据时不算）：铃铛摇一摇，
        /// 最要紧的那一个弹出提醒卡片。刚出现在列表里就是已完成的会话不算（列表只取最近的会话，可能是挤进来的旧会话）。
        /// 被 × 移除的会话只记状态，不提醒。
        /// </summary>
        void TrackTransitions(Snapshot snap, long now)
        {
            Dictionary<string, Group> groups = new Dictionary<string, Group>();
            Row alert = null;
            int alertRank = int.MaxValue;
            foreach (Row row in snap.Rows)
            {
                if (StarredOnly && !row.Starred) continue;
                groups[row.Id] = row.Group;
                if (!primed) continue;
                int rank = AlertRank(row.Group);
                if (rank < 0 || host.Settings.IslandHidden.Contains(row.Id)) continue;
                Group before;
                bool known = lastGroups.TryGetValue(row.Id, out before);
                if (known && before == row.Group) continue;
                if (!known && row.Group == Group.Done) continue;
                if (rank < alertRank || (rank == alertRank && row.LastActivityAt > alert.LastActivityAt))
                {
                    alert = row;
                    alertRank = rank;
                }
            }
            lastGroups = groups;
            bool wasPrimed = primed;
            primed = true;
            if (alert != null && wasPrimed)
            {
                Ring();
                ShowAlert(alert, now);
            }
        }

        /// <summary>提醒的先后：在等你最要紧，其次出错，再次做完了；其他状态不提醒。</summary>
        static int AlertRank(Group g)
        {
            switch (g)
            {
                case Group.Waiting: return 0;
                case Group.Failed: return 1;
                case Group.Done: return 2;
                default: return -1;
            }
        }

        /// <summary>铃铛摇一摇：左右摆 7 下，一下比一下小，每一下慢起慢停。</summary>
        void Ring()
        {
            if (!Animating || Theme.ReducedMotion) return;
            ring.Play((RingAngles.Length - 1) * RingBeatMs);
        }

        void ApplyRing(double t)
        {
            double at = t * (RingAngles.Length - 1);
            int i = Math.Min(RingAngles.Length - 2, (int)at);
            double ease = (1 - Math.Cos(Math.PI * (at - i))) / 2;
            bellSwing.Angle = RingAngles[i] + (RingAngles[i + 1] - RingAngles[i]) * ease;
        }

        // ───────────────────────── 玻璃 ─────────────────────────

        /// <summary>
        /// 各块玻璃相对 root 的位置、圆角，和模糊层在那里该画多浓（玻璃沿途的不透明度）；
        /// 看不见的、不垫模糊层的不算。一块玻璃里面的小玻璃（工具条里的水滴）跟着外面那块，不单独算。
        /// </summary>
        public List<GlassShape> GlassShapes(Visual root)
        {
            List<GlassShape> list = new List<GlassShape>();
            Collect(this, root, list);
            return list;
        }

        static void Collect(DependencyObject d, Visual root, List<GlassShape> list)
        {
            UIElement u = d as UIElement;
            if (u != null && (u.Visibility != Visibility.Visible || u.Opacity < 0.01)) return;
            Glass g = d as Glass;
            if (g != null)
            {
                AddShape(g, root, list);
                return;
            }
            int count = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < count; i++) Collect(VisualTreeHelper.GetChild(d, i), root, list);
        }

        static void AddShape(Glass g, Visual root, List<GlassShape> list)
        {
            if (!g.Skin.Backdrop || g.ActualWidth < 1 || g.ActualHeight < 1) return;
            double opacity;
            if (!Shown(g, root, out opacity) || opacity < 0.01) return;
            Rect r = g.TransformToAncestor(root).TransformBounds(new Rect(0, 0, g.ActualWidth, g.ActualHeight));
            GlassShape shape = new GlassShape();
            shape.Bounds = r;
            shape.Radius = Math.Min(g.Radius, Math.Min(g.ActualWidth, g.ActualHeight) / 2) * r.Width / g.ActualWidth;
            shape.Opacity = Math.Min(1, opacity);
            list.Add(shape);
        }

        /// <summary>从元素一直往上到 root 都可见时为 true，并算出沿途不透明度的乘积。</summary>
        static bool Shown(DependencyObject element, Visual root, out double opacity)
        {
            opacity = 1;
            DependencyObject d = element;
            while (d != null)
            {
                UIElement u = d as UIElement;
                if (u != null)
                {
                    if (u.Visibility != Visibility.Visible) return false;
                    opacity *= u.Opacity;
                }
                if (d == root) return true;
                d = VisualTreeHelper.GetParent(d);
            }
            return false;
        }

        // ───────────────────────── 小部件 ─────────────────────────

        /// <summary>卡片第二行：这个会话现在说的话；没有内容时写它的状态。</summary>
        public static string LineOf(Row row, bool wasRunning)
        {
            string says = row.Says;
            if (says.Length > 0) return says;
            switch (row.Group)
            {
                case Group.Waiting: return "等你回复";
                case Group.Failed: return "出错了";
                case Group.Done: return "已完成";
                case Group.Running: return wasRunning ? "停更前在运行" : "运行中";
                default: return "已停下";
            }
        }

        Indicator CalmIndicator()
        {
            return new Indicator(p.Brand, p.Accent, p.Text2, p.Spin, p.SpinTrack);
        }

        static StackPanel CompactRow()
        {
            StackPanel row = new StackPanel();
            row.UseLayoutRounding = true;
            row.HorizontalAlignment = HorizontalAlignment.Center;
            row.VerticalAlignment = VerticalAlignment.Center;
            return row;
        }

        public GlassLook Glass
        {
            get { return glass; }
        }

        public Button DismissBadge(string tip)
        {
            Glass surface = new Glass(glass.Small, 10);
            surface.Width = 20;
            surface.Height = 20;
            surface.Content.Child = Ui.Glyph(24, 8, Ui.Line(Ui.Cross, p.Text2, 3.4));
            Button b = Ui.Bare(surface);
            surface.Interactive(b);
            b.ToolTip = tip;
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.VerticalAlignment = VerticalAlignment.Top;
            // 压在卡片左上圆角的弧线上。
            b.Margin = new Thickness(-3, -4, 0, 0);
            b.Opacity = 0;
            return b;
        }

        Button ToolButton(string tip, UIElement glyph, FrameworkElement pressedFill)
        {
            Border surface = new Border();
            surface.Width = ToolWidth;
            surface.Height = ToolHeight;
            surface.CornerRadius = new CornerRadius(ToolHeight / 2);
            Grid inner = new Grid();
            if (pressedFill != null) inner.Children.Add(pressedFill);
            inner.Children.Add(glyph);
            surface.Child = inner;
            Button b = Ui.Bare(surface);
            b.ToolTip = tip;
            b.Margin = new Thickness(0, 0, ToolGap, 0);
            Ui.Hover(b, surface, p.ToolHover, p.ToolPress);
            Ui.Pressable(b);
            return b;
        }

        UIElement QuietCard(string text, bool stale)
        {
            Glass card = new Glass(glass.Floating, SessionCard.Radius);
            card.Content.Padding = new Thickness(SessionCard.Left, 13, SessionCard.Right, 14);
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            FrameworkElement icon = stale ? Ui.StaleClock(p.Text2) : Ui.Check(p.Text2);
            icon.VerticalAlignment = VerticalAlignment.Top;
            icon.Margin = new Thickness(0, 1, 0, 0);
            row.Children.Add(icon);
            // 过期原因可能很长（带着读失败的报错），换行显示。
            TextBlock label = Ui.Text(text, 13, p.Text, FontWeights.Normal);
            label.TextWrapping = TextWrapping.Wrap;
            label.TextTrimming = TextTrimming.None;
            Ui.LineHeight(label, 18);
            label.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            card.Content.Child = row;
            return card;
        }

        UIElement MorePill(int count)
        {
            Glass pill = new Glass(glass.Small, 12);
            Border surface = new Border();
            surface.CornerRadius = new CornerRadius(11);
            surface.Height = 24;
            surface.Padding = new Thickness(11, 0, 11, 0);
            surface.Child = Ui.Text("还有 " + count + " 个，打开完整窗口", 12, p.Text2, FontWeights.Normal);
            pill.Content.Child = surface;
            Button b = Ui.Bare(pill);
            b.HorizontalAlignment = HorizontalAlignment.Center;
            Ui.Hover(b, surface, p.ToolHover, p.ToolPress);
            Ui.Pressable(b);
            pill.Interactive(b);
            b.Click += delegate { host.ShowFull(); };
            return b;
        }

        void FillMenu(ContextMenu menu)
        {
            menu.Items.Clear();
            menu.Items.Add(Ui.MenuEntry("打开完整窗口", delegate { host.ShowFull(); }));
            if (host.Cards.Stuck != null)
            {
                menu.Items.Add(Ui.MenuEntry("揭下贴纸", delegate
                {
                    host.Cards.Stick(null);
                    ShowCards(Animating);
                }));
            }
            if (window != null)
            {
                menu.Items.Add(Ui.MenuDivider(p));
                foreach (DockEdge edge in new[] { DockEdge.Top, DockEdge.Left, DockEdge.Right })
                {
                    DockEdge target = edge;
                    string name = edge == DockEdge.Top ? "顶边" : edge == DockEdge.Left ? "左边" : "右边";
                    menu.Items.Add(Ui.MenuEntry((dock == edge ? "离开屏幕" : "吸到屏幕") + name, delegate { window.ToggleDock(target); }));
                }
                menu.Items.Add(Ui.MenuDivider(p));
                foreach (Clarity c in new[] { Clarity.Clear, Clarity.Regular, Clarity.Frosted })
                {
                    Clarity target = c;
                    string name = c == Clarity.Clear ? "清透" : c == Clarity.Regular ? "标准" : "雾面";
                    menu.Items.Add(Ui.MenuChoice(p, "玻璃" + name, host.Settings.Glass == c, delegate { host.SetGlass(target); }));
                }
                menu.Items.Add(Ui.MenuBrands(p, menu, host.SetBrand));
            }
            menu.Items.Add(Ui.MenuDivider(p));
            menu.Items.Add(Ui.MenuEntry("退出会话看板", delegate { host.Quit(); }));
        }

        /// <summary>
        /// 在工具条或卡片的任何地方按下去拖都能拖动浮窗，按钮上也行。按下时先交给下面的按钮（按下的反馈照常），
        /// 指针移动超过系统的拖动阈值才算拖动：浮窗抓住指针，按钮失去它，松手时不会触发点击。
        /// 用的是隧道事件，比按钮自己的事件先到。
        /// </summary>
        void WireDrag()
        {
            Point start = new Point();
            bool pressed = false;
            bool moving = false;
            PreviewMouseLeftButtonDown += (s, e) =>
            {
                // 按在卡上是砸玻璃、抓贴纸，不是拖浮窗。
                pressed = !stage.Claims(e.GetPosition(stage));
                moving = false;
                start = e.GetPosition(this);
            };
            PreviewMouseMove += (s, e) =>
            {
                if (!pressed || window == null) return;
                if (moving)
                {
                    window.DragUpdate();
                    e.Handled = true;
                    return;
                }
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    pressed = false;
                    return;
                }
                Vector moved = e.GetPosition(this) - start;
                if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
                    && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                // 先记下抓住的位置再抓指针：抓指针时 WPF 会当场补发一次移动事件。
                DragStarted();
                window.DragBegin(moved);
                moving = true;
                CaptureMouse();
                e.Handled = true;
            };
            PreviewMouseLeftButtonUp += (s, e) =>
            {
                pressed = false;
                if (!moving) return;
                moving = false;
                ReleaseMouseCapture();
                window.DragEnd();
                DragEnded();
                e.Handled = true;
            };
            // 拖到一半被别的窗口抢走了指针（比如弹出了系统对话框）：就地松手。
            // 这个事件会冒泡：开始拖动时按钮失去指针也会传到这里，只认浮窗自己的。
            LostMouseCapture += (s, e) =>
            {
                if (!moving || e.OriginalSource != this) return;
                moving = false;
                pressed = false;
                window.DragEnd();
                DragEnded();
            };
        }
    }

    /// <summary>
    /// 浮窗：始终置顶的透明分层窗口，宽度固定，高度随内容变化，顶边位置不动。
    /// 背后有一个模糊层窗口（浮窗归它所有，所以总在它上面），两者一起移动。
    /// 拖动时窗口紧跟指针；松手时按指针的速度往前滑一段再停（甩出去），停的地方收进屏幕。
    /// 工具条停在屏幕顶边或左右边附近（包括甩到那里）就吸在那条边上，吸顶边时靠近中间就吸到正中。
    /// 吸着时沿着边拖动；往屏幕里拉先带着阻力跟一点，拉开一段或往里甩就离开那条边。
    /// </summary>
    sealed class IslandWindow : Window
    {
        /// <summary>松手（按甩出去的落点算）时工具条离屏幕顶边或左右边不到这么远（DIP）就吸上去。</summary>
        const double DockSnap = 28;
        /// <summary>吸着时往屏幕里拉这么远（DIP）就离开那条边。</summary>
        const double UndockPull = 30;
        /// <summary>吸在左右边上时，工具条上下离工作区边缘至少这么远（DIP）。</summary>
        const double SideInset = 8;
        /// <summary>吸着时往屏幕里拉的阻力：越拉越跟不上，这个值越小阻力越大（DIP）。</summary>
        const double PullGive = 100;
        /// <summary>吸边时离屏幕水平中线这么近（DIP）就吸到正中。</summary>
        const double CenterMagnet = 56;
        /// <summary>窗口左右各有这么宽（DIP）的透明边，可以伸出屏幕。</summary>
        const double Side = (IslandView.ViewWidth - IslandView.CardWidth) / 2;
        /// <summary>存下的横坐标是卡片列往左这么远（DIP）的地方：窗口以前只有这么宽的边，改宽以后，存过的位置照样能用。</summary>
        const double SavedSide = 30;
        /// <summary>按松手前这么长时间（秒）里指针走的距离算速度；这段时间里没动就是放下，不是甩。</summary>
        const double VelocityWindow = 0.06;
        /// <summary>甩出去的速度上限（DIP/秒）。</summary>
        const double MaxThrow = 5000;

        struct Trace
        {
            public double Time;
            public Point At;
        }

        readonly IBoardHost host;
        readonly Spring glideX;
        readonly Spring glideY;
        readonly Spring catchUp;
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        readonly List<Trace> trace = new List<Trace>();
        IslandView view;
        IGlassPlate plate;
        bool plateFailed;
        DockEdge dock;
        /// <summary>
        /// 浮窗本来停的纵坐标（物理像素）。卡片区展开、提醒落下时看得见的内容变高，下面出了工作区就往上挪；
        /// 变矮后回到这里。NaN 表示没挪过，就在现在的位置。
        /// </summary>
        double homeY = double.NaN;
        /// <summary>上次排版后看得见的内容下沿（DIP），变了就重新看浮窗出没出屏幕。</summary>
        double contentBottom;
        /// <summary>catchUp 收拢的方向：刚离开的那条边往屏幕里的方向。</summary>
        Vector catchDir = new Vector(0, 1);
        bool holdGlide;
        bool dragActive;
        Point dragWindow;
        Point dragCursor;
        /// <summary>窗口建好后先去的位置（物理像素）：上次的位置，或者主显示器顶边正中。</summary>
        Point start;
        const int WmDpiChanged = 0x02E0;

        public IslandWindow(IBoardHost host)
        {
            this.host = host;
            Title = "会话看板浮窗";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            Width = IslandView.ViewWidth;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;

            // 第一次打开时吸在主屏幕顶边正中。上次停在顶边附近的（包括有吸边之前存下的位置）也吸上去，和拖到顶边松手是同一条规则。
            // 位置按物理像素和那块显示器的缩放比例算。窗口建好后先挪到 start，到了缩放比例不同的显示器上 WPF 会换比例重排；
            // 吸着边的再按所在显示器的工作区摆正。
            Settings s = host.Settings;
            Point saved = new Point(s.IslandX, s.IslandY);
            double sc = double.IsNaN(saved.X) || double.IsNaN(saved.Y) ? Native.PrimaryScale() : Native.ScaleAt(saved);
            bool placed = MainWindow.OnScreen(saved.X, saved.Y + IslandView.TopMargin * sc, (IslandView.CardWidth + 2 * SavedSide) * sc);
            saved.X -= (Side - SavedSide) * sc;
            Native.NativeRect work = placed ? Native.WorkAreaAt(CapsuleCenter(saved, sc)) : Native.PrimaryWorkArea();
            bool nearTop = placed && s.IslandDock == DockEdge.None
                && saved.Y >= work.Top - (IslandView.DockOffset + 1) * sc
                && saved.Y + IslandView.TopMargin * sc - work.Top < DockSnap * sc;
            dock = !placed || nearTop ? DockEdge.Top : s.IslandDock;
            start = placed ? saved : new Point(work.Left + (work.Right - work.Left - Width * sc) / 2, work.Top);
            Left = start.X / sc;
            Top = start.Y / sc;

            // 横竖两个方向各一个弹簧（物理像素），两个方向的速度不同也不会互相拖累。
            glideX = new Spring(0, 0.36, 0.84, 0.5, v => ApplyGlide());
            glideY = new Spring(0, 0.36, 0.84, 0.5, v => ApplyGlide());
            glideX.Settled += GlideSettled;
            glideY.Settled += GlideSettled;
            // 拉离边的那一刻工具条比指针落后一点（阻力），这段差距很快收拢，不跳。
            catchUp = new Spring(0, 0.2, 1.0, 0.5, v => { if (dragActive) DragUpdate(); });
            SourceInitialized += delegate
            {
                Native.MakeToolWindow(this);
                SpinLayers.Attach(this, Handle, host.Note);
                // 模糊层跟着浮窗窗口真实的位置和大小走。WPF 的 SizeChanged 在布局时就触发，
                // 那时窗口还是旧尺寸，跟着它会落后一步。
                HwndSource.FromHwnd(Handle).AddHook(OnMessage);
                MoveNow(start.X, start.Y);
                // 吸边的位置按浮窗所在显示器的工作区算。
                if (dock != DockEdge.None) Dock(false);
            };
            // IsVisibleChanged 在 Show() 建窗口的中途就触发，这时窗口还没定下大小；
            // 此刻去显示模糊层（浮窗的所有者）会让系统把半成品的浮窗压成模糊层的尺寸。显示等这次 Show 做完，隐藏立刻跟上。
            IsVisibleChanged += delegate
            {
                if (IsVisible) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ShowPlate));
                else ShowPlate();
                // 藏着的时候，完整窗口里的动画不用带着它一起排版。
                if (IsVisible) Frames.Changed += InvalidateArrange;
                else Frames.Changed -= InvalidateArrange;
            };
            SizeChanged += delegate
            {
                SyncGlass();
                // 等这次排版和窗口改完大小再看下面有没有出屏幕。
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FitOnScreen));
            };
            // 模糊层只在排版之后同步：动画改了玻璃块的位置或透明度时让这一帧排一次版，
            // 一帧里不管动了多少个弹簧，模糊层都只按排好的结果同步一次。
            LayoutUpdated += delegate
            {
                SyncGlass();
                // 打开、收起卡片区，落下、收回提醒都不改窗口大小（见 IslandView），看得见的内容变了也要看看下面出没出屏幕。
                double bottom = view != null ? view.ContentBottom : 0;
                if (bottom == contentBottom) return;
                contentBottom = bottom;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FitOnScreen));
            };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            Closing += (sender, e) =>
            {
                // 系统让它关闭时，和完整窗口一样退出整个看板；只关掉浮窗，进程会留在后台，再也打不开。
                if (host.Quitting) return;
                e.Cancel = true;
                Dispatcher.BeginInvoke(new Action(host.Quit));
            };
            Closed += delegate
            {
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            };
            ApplyTheme();
        }

        bool GlassOn
        {
            get { return plate != null && Theme.Transparency; }
        }

        IntPtr Handle
        {
            get { return new WindowInteropHelper(this).Handle; }
        }

        IntPtr Follower
        {
            get { return plate != null && plate.Window.IsVisible ? plate.Handle : IntPtr.Zero; }
        }

        double Scale
        {
            get
            {
                PresentationSource source = PresentationSource.FromVisual(this);
                return source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice.M11 : 1;
            }
        }

        public void ApplyTheme()
        {
            if (Theme.Transparency && plate == null && !plateFailed)
            {
                string error;
                plate = GlassPlates.TryCreate(out error);
                if (plate == null)
                {
                    plateFailed = true;
                    host.Note("浮窗的背景模糊不可用，改用不透明玻璃：" + error);
                }
                else
                {
                    // 浮窗归模糊层所有，才能保证一直叠在它上面。设所有者只要求模糊层已有窗口句柄；
                    // 什么时候显示由 ShowPlate 跟着浮窗决定。
                    Owner = plate.Window;
                    HwndSource.FromHwnd(plate.Handle).AddHook(PlateDpi);
                }
            }
            IslandView previous = view;
            view = new IslandView(host, this, Theme.Current, GlassOn, previous);
            if (previous == null) view.SetDocked(dock, true);
            Content = view;
            view.Refresh();
            ShowPlate();
        }

        void ShowPlate()
        {
            if (plate == null) return;
            if (IsVisible && Theme.Transparency)
            {
                if (!plate.Window.IsVisible) plate.Window.Show();
                FollowPlate();
                SyncGlass();
            }
            else if (plate.Window.IsVisible)
            {
                plate.Window.Hide();
            }
        }

        void FollowPlate()
        {
            if (plate == null || !plate.Window.IsVisible || Handle == IntPtr.Zero) return;
            Native.MatchBounds(plate.Handle, Handle);
        }

        void SyncGlass()
        {
            if (!GlassOn || !IsVisible || view == null) return;
            PresentationSource source = PresentationSource.FromVisual(this);
            if (source == null || source.CompositionTarget == null) return;
            plate.Update(view.GlassShapes(this), source.CompositionTarget.TransformToDevice.M11);
        }

        /// <summary>模糊层到了缩放比例不同的显示器上：不按系统建议的大小改，和浮窗保持一样的位置和大小。</summary>
        IntPtr PlateDpi(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmDpiChanged && Handle != IntPtr.Zero) Native.WriteRect(lParam, Native.WindowRect(Handle));
            return IntPtr.Zero;
        }

        public void Refresh()
        {
            view.Refresh();
        }

        public void ShowUsage()
        {
            view.ShowUsage();
        }

        public void ResetAlerts()
        {
            view.ResetAlerts();
        }

        public void RememberPosition()
        {
            if (Handle == IntPtr.Zero) return;
            Point at = Native.WindowPosition(Handle);
            host.Settings.IslandDock = dock;
            host.Settings.IslandX = at.X + (Side - SavedSide) * Scale;
            // 为了让卡片放得下临时往上挪的，记本来的位置。
            host.Settings.IslandY = double.IsNaN(homeY) ? at.Y : homeY;
            host.SaveSettings();
        }

        IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WmWindowPosChanged = 0x0047;
            if (msg == WmWindowPosChanged) FollowPlate();
            else if (msg == WmDpiChanged) Rescale(wParam, lParam);
            return IntPtr.Zero;
        }

        /// <summary>
        /// 浮窗到了缩放比例不同的显示器上（或这块显示器改了缩放）。这个钩子比 WPF 先收到消息：WPF 接着按新的比例重排，
        /// 并把窗口放到 lParam 给的位置和大小。大小用系统建议的，位置在这里定：
        /// 拖着的时候，指针抓住的那一点留在指针下，同时窗口中心要在新显示器上，否则大半个窗口又回到旧显示器，比例会来回跳；
        /// 滑动中的左上角不动，照常滑向目标，目标已按那块屏的比例算好；
        /// 停着的胶囊中心不动（吸在顶边正中的还在正中），等 WPF 重排完再按新的比例吸边或收进屏幕。
        /// </summary>
        void Rescale(IntPtr wParam, IntPtr lParam)
        {
            double old = Scale;
            double now = (wParam.ToInt64() & 0xFFFF) / 96.0;
            if (now <= 0 || Math.Abs(now - old) < 0.001) return;
            Native.NativeRect suggested = Native.ReadRect(lParam);
            int w = suggested.Right - suggested.Left;
            int h = suggested.Bottom - suggested.Top;
            Point at = Native.WindowPosition(Handle);
            if (dragActive)
            {
                Point cursor = Native.CursorPosition();
                at = cursor - (cursor - at) / old * now;
                Native.NativeRect screen = Native.MonitorArea(Handle);
                at.X = Math.Max(screen.Left - w / 2.0 + 1, Math.Min(screen.Right - w / 2.0 - 1, at.X));
                at.Y = Math.Max(screen.Top - h / 2.0 + 1, Math.Min(screen.Bottom - h / 2.0 - 1, at.Y));
                at = Regrab(at, cursor - dragCursor, now);
            }
            else if (!glideX.IsRunning && !glideY.IsRunning)
            {
                at += CapsuleCenter(new Point(), old) - CapsuleCenter(new Point(), now);
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Settle));
            }
            int x = (int)Math.Round(at.X);
            int y = (int)Math.Round(at.Y);
            Native.WriteRect(lParam, new Native.NativeRect { Left = x, Top = y, Right = x + w, Bottom = y + h });
        }

        /// <summary>拖着换了缩放比例，窗口要到 at：倒推拖动的起点，之后照常跟着指针。吸着边的贴回新显示器的边上。返回窗口该在的位置。</summary>
        Point Regrab(Point at, Vector moved, double s)
        {
            if (dock == DockEdge.None)
            {
                dragWindow = at - moved - catchDir * catchUp.Value;
                return at;
            }
            Point spot = DockSpot(dock, Native.WorkArea(Handle), at, s);
            dragWindow = dock == DockEdge.Top ? new Point(at.X - moved.X, spot.Y) : new Point(spot.X, at.Y - moved.Y);
            return DragPlace(moved, s);
        }

        /// <summary>换了缩放比例、WPF 按新比例重排完以后：吸着的摆回边上，没吸的收进屏幕。</summary>
        void Settle()
        {
            if (Handle == IntPtr.Zero || dragActive || glideX.IsRunning || glideY.IsRunning) return;
            if (dock != DockEdge.None)
            {
                Dock(false);
                return;
            }
            double s = Scale;
            Native.NativeRect work = Native.WorkArea(Handle);
            Point at = Native.WindowPosition(Handle);
            if (!double.IsNaN(homeY)) at.Y = homeY;
            Point free = Lifted(Keep(at, work, s), work, s);
            MoveTo(free.X, free.Y, false);
        }

        // ───────────────────────── 移动与吸边 ─────────────────────────

        void MoveNow(double x, double y)
        {
            Native.MoveTogether(Handle, Follower, (int)Math.Round(x), (int)Math.Round(y));
        }

        void MoveTo(double x, double y, bool animate)
        {
            if (!animate || Spring.Instant || Theme.ReducedMotion)
            {
                HaltGlide();
                MoveNow(x, y);
                RememberPosition();
                return;
            }
            // 正在滑的话保留现在的速度改道过去。
            GlideTo(x, y, new Vector(glideX.Velocity, glideY.Velocity));
        }

        /// <summary>从窗口现在的位置滑到 (x, y)，初速度 velocity 是物理像素/秒。</summary>
        void GlideTo(double x, double y, Vector velocity)
        {
            Point from = Native.WindowPosition(Handle);
            // 两个弹簧都设好再动窗口，否则先设的那个会带着另一个方向的旧值把窗口挪过去。
            holdGlide = true;
            glideX.Throw(from.X, x, velocity.X);
            glideY.Throw(from.Y, y, velocity.Y);
            holdGlide = false;
            if (glideX.IsRunning || glideY.IsRunning) return;
            MoveNow(x, y);
            RememberPosition();
        }

        void HaltGlide()
        {
            glideX.Halt();
            glideY.Halt();
        }

        void ApplyGlide()
        {
            // 弹簧建的时候就回调一次，那时另一个还没建好。
            if (holdGlide || glideX == null || glideY == null || Handle == IntPtr.Zero) return;
            MoveNow(glideX.Value, glideY.Value);
        }

        void GlideSettled()
        {
            if (holdGlide || glideX.IsRunning || glideY.IsRunning) return;
            RememberPosition();
        }

        /// <summary>窗口在 at 时胶囊中心的屏幕坐标：按它找所在的显示器。</summary>
        Point CapsuleCenter(Point at, double s)
        {
            return new Point(at.X + Width * s / 2, at.Y + (IslandView.TopMargin + IslandView.CapsuleHeight / 2) * s);
        }

        /// <summary>
        /// 窗口在 at（按现在的比例 s 算）时胶囊所在显示器的工作区，scale 是那块屏的缩放比例。
        /// 还在窗口现在这块屏上就用窗口自己的比例：WPF 换比例的那一刻，以它为准。
        /// </summary>
        Native.NativeRect ScreenAt(Point at, double s, out double scale)
        {
            Point center = CapsuleCenter(at, s);
            scale = Native.MonitorAt(center) == Native.MonitorOf(Handle) ? s : Native.ScaleAt(center);
            return Native.WorkAreaAt(center);
        }

        /// <summary>
        /// 吸在 work 这块工作区的 edge 边上时窗口的位置（物理像素）。at 是想去的位置：
        /// 吸顶边时取它的横坐标，靠近中间时对齐正中，左右不出屏幕；吸左右边时取它的纵坐标，工具条上下不出工作区。
        /// </summary>
        Point DockSpot(DockEdge edge, Native.NativeRect work, Point at, double s)
        {
            double w = Width * s;
            if (edge == DockEdge.Top)
            {
                double x = at.X;
                double center = work.Left + (work.Right - work.Left - w) / 2;
                if (Math.Abs(x - center) < CenterMagnet * s) x = center;
                return new Point(Inside(x, work, s), work.Top - IslandView.DockOffset * s);
            }
            double left = edge == DockEdge.Left
                ? work.Left - (Side + IslandView.DockHide) * s
                : work.Right - (Side + IslandView.CardWidth - IslandView.DockHide) * s;
            double tall = Math.Max(IslandView.CapsuleHeight, view.SideCompactHeight);
            double top = at.Y + IslandView.TopMargin * s;
            top = Math.Max(work.Top + SideInset * s, Math.Min(work.Bottom - (tall + SideInset) * s, top));
            return new Point(left, top - IslandView.TopMargin * s);
        }

        /// <summary>
        /// 窗口落在 land 时（不吸边的样子）该吸到哪条边：工具条离顶边、左边或右边不到 DockSnap 的，取最近的一条。
        /// 边外面紧挨着另一块显示器的不吸。work 是工具条所在显示器的工作区，ts 是那块屏的缩放比例。
        /// </summary>
        DockEdge SnapEdge(Point land, double s, out Native.NativeRect work, out double ts)
        {
            Point center = CapsuleCenter(land, s);
            work = ScreenAt(land, s, out ts);
            double half = view.ToolbarWidth / 2 * s;
            double snap = DockSnap * ts;
            DockEdge best = DockEdge.None;
            double nearest = double.MaxValue;
            foreach (DockEdge edge in new[] { DockEdge.Top, DockEdge.Left, DockEdge.Right })
            {
                double gap = edge == DockEdge.Top ? land.Y + IslandView.TopMargin * s - work.Top
                    : edge == DockEdge.Left ? center.X - half - work.Left
                    : work.Right - (center.X + half);
                if (gap >= snap || gap >= nearest) continue;
                if (Native.BordersOtherScreen(work, edge, edge == DockEdge.Top ? center.X : center.Y)) continue;
                best = edge;
                nearest = gap;
            }
            return best;
        }

        /// <summary>窗口的横坐标收到这个范围里：卡片那一列和工具条，哪个宽就按哪个，左右不出屏幕。</summary>
        double Inside(double x, Native.NativeRect work, double s)
        {
            double spare = (Width - Math.Max(IslandView.CardWidth, view.ToolbarWidth)) / 2 * s;
            return Math.Max(work.Left - spare, Math.Min(work.Right - Width * s + spare, x));
        }

        /// <summary>不吸边时把窗口收进工作区：左右不出屏幕，工具条不出底边，离顶边比吸边范围再远 10 DIP，下次打开不会吸回去。</summary>
        Point Keep(Point at, Native.NativeRect work, double s)
        {
            double top = work.Top + (DockSnap + 10 - IslandView.TopMargin) * s;
            double bottom = work.Bottom - (IslandView.TopMargin + IslandView.CapsuleHeight + 8) * s;
            return new Point(Inside(at.X, work, s), Math.Max(top, Math.Min(bottom, at.Y)));
        }

        /// <summary>
        /// 窗口要去 at（物理像素）：看得见的内容下沿出了工作区就往上挪，最多挪到不吸边时的顶边范围外（吸左右边时到工作区上沿）。
        /// 挪了就记下 at 的纵坐标，内容变矮后回去。吸顶边时不挪：窗口就在最上面。
        /// </summary>
        Point Lifted(Point at, Native.NativeRect work, double s)
        {
            homeY = double.NaN;
            if (dock == DockEdge.Top) return at;
            double lowest = work.Bottom - (view.ContentBottom + SideInset) * s;
            double highest = work.Top + ((dock == DockEdge.None ? DockSnap + 10 : SideInset) - IslandView.TopMargin) * s;
            double y = Math.Max(highest, Math.Min(at.Y, lowest));
            if (y < at.Y) homeY = at.Y;
            return new Point(at.X, y);
        }

        /// <summary>
        /// 浮窗变高或变矮后：下面出了工作区就往上挪，变矮了就回到本来的位置。正在滑的按滑到的地方算。
        /// 藏起来时抽到一半的卡会收掉，那时直接挪好，下次打开就在本来的位置。
        /// </summary>
        void FitOnScreen()
        {
            if (Handle == IntPtr.Zero || dragActive || view == null) return;
            bool gliding = glideX.IsRunning || glideY.IsRunning;
            Point target = gliding ? new Point(glideX.Target, glideY.Target) : Native.WindowPosition(Handle);
            Point want = new Point(target.X, double.IsNaN(homeY) ? target.Y : homeY);
            double ts;
            Native.NativeRect work = ScreenAt(want, Scale, out ts);
            Point fit = Lifted(want, work, ts);
            if (Math.Abs(fit.Y - target.Y) < 1) return;
            MoveTo(fit.X, fit.Y, IsVisible);
        }

        /// <summary>从吸着的边往屏幕里的方向。</summary>
        static Vector Inward(DockEdge edge)
        {
            switch (edge)
            {
                case DockEdge.Top: return new Vector(0, 1);
                case DockEdge.Left: return new Vector(1, 0);
                case DockEdge.Right: return new Vector(-1, 0);
                default: return new Vector();
            }
        }

        /// <summary>
        /// 换吸边状态。工具条在窗口里的位置跟着变，返回窗口要挪多少（DIP）才能让工具条看起来不动；调用方乘上比例去挪。
        /// </summary>
        Vector ChangeDock(DockEdge edge)
        {
            Vector before = view.CapsuleCenter(dock);
            dock = edge;
            view.SetDocked(edge, false);
            return before - view.CapsuleCenter(edge);
        }

        /// <summary>按所在显示器的工作区把窗口放到吸着的边上。</summary>
        void Dock(bool animate)
        {
            if (Handle == IntPtr.Zero || dock == DockEdge.None) return;
            double s = Scale;
            Native.NativeRect work = Native.WorkArea(Handle);
            Point at = Native.WindowPosition(Handle);
            if (!double.IsNaN(homeY)) at.Y = homeY;
            Point spot = Lifted(DockSpot(dock, work, at, s), work, s);
            MoveTo(spot.X, spot.Y, animate);
        }

        /// <summary>
        /// 右键菜单：吸到 edge 边上，已经吸在那里就离开。工具条在窗口里换了位置，窗口先挪同样多，工具条看起来不动，再滑过去。
        /// </summary>
        public void ToggleDock(DockEdge edge)
        {
            double s = Scale;
            Point pos = Native.WindowPosition(Handle);
            Native.NativeRect work = Native.WorkArea(Handle);
            pos += ChangeDock(dock == edge ? DockEdge.None : edge) * s;
            MoveNow(pos.X, pos.Y);
            if (dock != DockEdge.None)
            {
                Dock(true);
                return;
            }
            Point free = Lifted(Keep(pos, work, s), work, s);
            MoveTo(free.X, free.Y, true);
        }

        void OnDisplayChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(delegate { Dock(false); }));
        }

        /// <summary>
        /// 开始拖动。moved 是按下之后指针已经移动的距离（DIP），这段距离也算进去。
        /// 正在滑的窗口就在当前位置被抓住。
        /// </summary>
        public void DragBegin(Vector moved)
        {
            HaltGlide();
            double s = Scale;
            Point cursor = Native.CursorPosition();
            dragCursor = new Point(cursor.X - moved.X * s, cursor.Y - moved.Y * s);
            dragWindow = Native.WindowPosition(Handle);
            trace.Clear();
            catchUp.Snap(0);
            dragActive = true;
            // 拖到哪里，哪里就是本来的位置。
            homeY = double.NaN;
            DragUpdate();
        }

        /// <summary>窗口跟着指针走；吸着时往屏幕里拉开一段就离开那条边。</summary>
        public void DragUpdate()
        {
            if (!dragActive) return;
            Point cursor = Native.CursorPosition();
            Record(cursor);
            double s = Scale;
            Vector moved = cursor - dragCursor;
            Point at = DragPlace(moved, s);
            if (dock != DockEdge.None && moved * Inward(dock) > UndockPull * s)
            {
                // 拉离边：工具条在窗口里换了位置，窗口跟着挪，工具条不动；
                // 它因为阻力落后于指针的那段距离交给 catchUp 收拢（catchUp 每一帧再调这里）。
                Vector inward = Inward(dock);
                Vector shift = ChangeDock(DockEdge.None) * s;
                dragWindow += shift;
                catchDir = inward;
                catchUp.Snap((at + shift - (dragWindow + moved)) * inward);
                catchUp.To(0);
                return;
            }
            MoveNow(at.X, at.Y);
        }

        /// <summary>拖了 moved（物理像素）时窗口的位置：没吸边时跟着指针；吸着时沿边照常跟，往屏幕里拉带阻力。</summary>
        Point DragPlace(Vector moved, double s)
        {
            if (dock == DockEdge.None) return dragWindow + moved + catchDir * catchUp.Value;
            Vector inward = Inward(dock);
            double pull = moved * inward;
            return dragWindow + (moved - inward * pull) + inward * Rubber(pull, PullGive * s);
        }

        /// <summary>
        /// 松手：按松手前的速度算出甩到哪里（落点），再带着这个速度滑过去。
        /// 落点在顶边或左右边附近就吸上去；吸着时往屏幕里拉开或甩够远就离开那条边，否则弹回去。
        /// </summary>
        public void DragEnd()
        {
            dragActive = false;
            catchUp.Snap(0);
            if (Handle == IntPtr.Zero) return;
            double s = Scale;
            Vector v = ReleaseVelocity(s);
            Vector toss = new Vector(Project(v.X), Project(v.Y));
            Point pos = Native.WindowPosition(Handle);
            if (dock != DockEdge.None)
            {
                // 按指针拉了多远算，不按带阻力的窗口。
                Vector inward = Inward(dock);
                Vector moved = Native.CursorPosition() - dragCursor + toss;
                double pull = moved * inward;
                if (pull <= UndockPull * s)
                {
                    Native.NativeRect edgeWork = Native.WorkArea(Handle);
                    Point spot = Lifted(DockSpot(dock, edgeWork, dragWindow + (moved - inward * pull), s), edgeWork, s);
                    GlideTo(spot.X, spot.Y, v - inward * (v * inward));
                    return;
                }
                Vector shift = ChangeDock(DockEdge.None) * s;
                pos += shift;
                MoveNow(pos.X, pos.Y);
                Point free = dragWindow + shift + moved;
                double fs;
                Native.NativeRect freeWork = ScreenAt(free, s, out fs);
                free = Lifted(Keep(free, freeWork, fs), freeWork, fs);
                GlideTo(free.X, free.Y, v);
                return;
            }
            // 落点的位置、吸边和收进屏幕都按落点那块屏的缩放比例算：滑过去的路上换了比例，窗口照样停在算好的地方。
            Point land = pos + toss;
            Native.NativeRect work;
            double ts;
            DockEdge edge = SnapEdge(land, s, out work, out ts);
            if (edge != DockEdge.None)
            {
                Vector shift = ChangeDock(edge);
                pos += shift * s;
                MoveNow(pos.X, pos.Y);
                Point spot = Lifted(DockSpot(edge, work, land + shift * s, ts), work, ts);
                GlideTo(spot.X, spot.Y, v);
                return;
            }
            land = Lifted(Keep(land, work, ts), work, ts);
            GlideTo(land.X, land.Y, v);
        }

        /// <summary>记下指针位置和时间，只留最近 VelocityWindow 秒的，外加最后一个。</summary>
        void Record(Point cursor)
        {
            double now = clock.Elapsed.TotalSeconds;
            trace.Add(new Trace { Time = now, At = cursor });
            int old = 0;
            while (old < trace.Count - 1 && now - trace[old].Time > VelocityWindow) old++;
            if (old > 0) trace.RemoveRange(0, old);
        }

        /// <summary>松手时指针的速度（物理像素/秒）。松手前停住了就是 0。</summary>
        Vector ReleaseVelocity(double s)
        {
            Record(Native.CursorPosition());
            Trace first = trace[0];
            Trace last = trace[trace.Count - 1];
            double span = last.Time - first.Time;
            if (span < 0.01) return new Vector();
            Vector v = (last.At - first.At) / span;
            double max = MaxThrow * s;
            if (v.Length > max) v *= max / v.Length;
            return v;
        }

        /// <summary>按初速度（每秒）滑下去、每毫秒保留 0.99 的速度，最后滑出多远。和 iOS 滚动减速是同一个公式。</summary>
        static double Project(double velocity)
        {
            const double rate = 0.99;
            return velocity / 1000 * rate / (1 - rate);
        }

        /// <summary>越界 overshoot 时实际跟上的距离：越往外越跟不上，但不会突然停住。dimension 越小阻力越大。</summary>
        static double Rubber(double overshoot, double dimension)
        {
            const double c = 0.55;
            return overshoot * dimension * c / (dimension + c * Math.Abs(overshoot));
        }
    }
}
