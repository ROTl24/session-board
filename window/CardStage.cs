using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>
    /// 工具条上的小卡，13×18 格，一格一个 DIP。没攒够时是一扇单色的窗，人从窗台后面一行一行冒出来，攒了多少看露出多少；
    /// 攒够了变成彩色，往上抬起一点。能抽好几张时，后面露出另外几张的边，最多画三张。
    /// </summary>
    sealed class TinyCard : FrameworkElement
    {
        const int Columns = 13;
        const int Rows = 18;
        /// <summary>窗台在第几行，人贴着它往上长。</summary>
        const int Sill = 14;
        const int MostCopies = 3;
        /// <summary>后面一张比前面一张往右错开几格。</summary>
        const int CopyShift = 3;
        const double Raised = 3;
        /// <summary>H 头发，F 脸，P 手，E 眼睛。</summary>
        static readonly string[] girl =
        {
            "...HH......",
            "..HH.......",
            "...HHHH....",
            "..HHHHHHH..",
            ".HHHHHHHHH.",
            ".HHHHHHHHH.",
            ".HHFHFHFHH.",
            ".HFEFFFEFH.",
            ".HFEFFFEFH.",
            ".HFFFFFFFH.",
            ".HPPFFFPPH.",
        };

        readonly int text;
        readonly TranslateTransform shift = new TranslateTransform();
        readonly Spring lift;
        int copies;
        int part = -1;
        double hop;
        BitmapSource image;

        public TinyCard(Palette p)
        {
            text = Argb(((SolidColorBrush)p.Text).Color);
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;
            RenderTransform = shift;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            lift = new Spring(0, 0.26, 0.55, 0.02, v => shift.Y = v + hop);
        }

        static int Argb(Color c)
        {
            return 255 << 24 | c.R << 16 | c.G << 8 | c.B;
        }

        /// <param name="ready">能抽几张。</param>
        /// <param name="part">下一张攒到第几格，见 Cards.Part。</param>
        public void Show(long ready, int part, bool animate)
        {
            int next = (int)Math.Min(MostCopies, ready);
            if (next == copies && (next > 0 || part == this.part)) return;
            copies = next;
            this.part = part;
            image = null;
            InvalidateVisual();
            Rest(animate);
        }

        /// <summary>卡飞回来的时候从下面冒上来：现在离它该在的地方多远。</summary>
        public double Hop
        {
            set
            {
                if (value == hop) return;
                hop = value;
                shift.Y = lift.Value + hop;
            }
        }

        void Rest(bool animate)
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double y = Math.Round((copies > 0 ? -Raised : 0) * scale) / scale;
            if (animate) lift.To(y);
            else lift.Snap(y);
        }

        Sprite Draw()
        {
            int width = Columns + (MostCopies - 1) * CopyShift;
            int[] cells = new int[width * Rows];
            for (int copy = Math.Max(1, copies) - 1; copy >= 0; copy--)
            {
                int left = copy * CopyShift;
                // 前面一张盖住后面一张，右边再空出一格，两张的边不粘在一起。
                for (int y = 1; y < Rows - 1; y++) for (int x = left; x <= left + Columns && x < width; x++) cells[y * width + x] = 0;
                for (int y = 0; y < Rows; y++) for (int x = 0; x < Columns; x++)
                {
                    int color = copies > 0 ? Bright(x, y) : Plain(x, y);
                    if (color != 0) cells[y * width + left + x] = color;
                }
            }
            return new Sprite(width, Rows, cells);
        }

        /// <summary>四边的框，四个角空着。</summary>
        static bool IsFrame(int x, int y)
        {
            bool side = x == 0 || x == Columns - 1;
            bool end = y == 0 || y == Rows - 1;
            return side != end;
        }

        /// <summary>人露出来 up 行时，这一格是她的哪里；不是她的地方是 '.'。</summary>
        static char Girl(int x, int y, int up)
        {
            int row = y - (Sill - up);
            return x < 1 || x > girl[0].Length || row < 0 || row >= up ? '.' : girl[row][x - 1];
        }

        int Plain(int x, int y)
        {
            char at = Girl(x, y, Math.Max(0, part));
            bool sill = y == Sill && x > 0 && x < Columns - 1;
            return IsFrame(x, y) || sill || at != '.' && at != 'E' ? text : 0;
        }

        int Bright(int x, int y)
        {
            if (IsFrame(x, y)) return text;
            if (x == 0 || y == 0 || x == Columns - 1 || y == Rows - 1) return 0;
            switch (Girl(x, y, girl.Length))
            {
                case 'H': return Argb(Theme.Hex("#FF8F60"));
                case 'F': return Argb(Theme.Hex("#FFEFE0"));
                case 'P': return Argb(Colors.White);
                case 'E': return Argb(Theme.Hex("#1A0302"));
            }
            // 窗台以上是天，中间一个白色的十字窗格。
            return Argb(y < Sill && x != 6 && y != 5 ? Theme.Hex("#8CC9EA") : Colors.White);
        }

        protected override Size MeasureOverride(Size available)
        {
            return new Size(Columns, Rows);
        }

        protected override void OnDpiChanged(DpiScale before, DpiScale now)
        {
            base.OnDpiChanged(before, now);
            image = null;
            InvalidateVisual();
            Rest(false);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (image == null) image = Draw().Scaled(scale);
            dc.DrawImage(image, new Rect(0, 0, image.PixelWidth / scale, image.PixelHeight / scale));
        }
    }

    /// <summary>贴在工具条一头的贴纸：一格一个 DIP，白边外面一圈等级色。中心在 (0, 0)，放在哪里由浮窗定。</summary>
    sealed class StuckSticker : FrameworkElement
    {
        Sticker sticker;
        BitmapSource image;

        public StuckSticker()
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        }

        public Sticker Sticker
        {
            get { return sticker; }
            set
            {
                if (value == sticker) return;
                sticker = value;
                image = null;
                InvalidateVisual();
            }
        }

        protected override void OnDpiChanged(DpiScale before, DpiScale now)
        {
            base.OnDpiChanged(before, now);
            image = null;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (sticker == null) return;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (image == null) image = CardArt.Cut(CardArt.Sprites(new[] { sticker })[0], sticker.Tier, null, 1, CardArt.Rim, 1, scale);
            CardArt.DrawCentered(dc, image, new Point(), scale);
        }
    }

    /// <summary>
    /// 工具条上跟着抽卡一起动的地方：挨一锤整条往下沉，图标一个接一个地跳，转速表的指针甩一下，小卡和贴纸冒出来的时候弹一下。
    /// 整条往下沉由浮窗自己来，其余的都在这里。
    /// </summary>
    sealed class Toolbar
    {
        /// <summary>小卡和“打开完整窗口”从左往右排第几。小卡不跟着跳。</summary>
        const int TinyAt = 4;
        const int AlbumAt = 5;

        readonly FrameworkElement capsule;
        readonly TinyCard tiny;
        readonly FrameworkElement badge;
        readonly StuckSticker stuck;
        readonly Tach tach;
        readonly FrameworkElement[] icons;
        readonly TranslateTransform[] jumps;
        readonly ScaleTransform bump = new ScaleTransform(1, 1);
        readonly ScaleTransform land = new ScaleTransform(1, 1);
        bool lent;

        /// <param name="badge">铃铛上的角标，特效要让开它。</param>
        /// <param name="icons">从左到右会跳的图标，第五个空着，那里是小卡。</param>
        public Toolbar(FrameworkElement capsule, TinyCard tiny, FrameworkElement badge, StuckSticker stuck, Tach tach, params FrameworkElement[] icons)
        {
            this.capsule = capsule;
            this.tiny = tiny;
            this.badge = badge;
            this.stuck = stuck;
            this.tach = tach;
            this.icons = icons;
            jumps = Array.ConvertAll(icons, icon => new TranslateTransform());
            for (int i = 0; i < icons.Length; i++)
            {
                if (i == TinyAt) continue;
                TransformGroup motion = new TransformGroup();
                if (i == AlbumAt) motion.Children.Add(bump);
                motion.Children.Add(jumps[i]);
                icons[i].RenderTransform = motion;
                icons[i].RenderTransformOrigin = new Point(0.5, 0.5);
            }
            stuck.RenderTransform = land;
        }

        /// <summary>量好各样东西现在在哪，从 stage 里的 center 算；工具条正沉下去多少要减掉。</summary>
        public void Measure(Smash play, UIElement stage, Point center)
        {
            Vector zero = (Vector)center + new Vector(0, play.BarY);
            play.Tiny = Center(tiny, stage) - zero;
            play.Album = Center(icons[AlbumAt], stage) - zero;
            play.Spot = (Vector)stuck.TranslatePoint(new Point(), stage) - zero;
            play.Bar = new Rect(capsule.TranslatePoint(new Point(), stage) - zero, new Size(capsule.ActualWidth, capsule.ActualHeight));
            play.Badge = badge.IsVisible && badge.Opacity > 0 && badge.ActualWidth > 0 ? new Rect(badge.TranslatePoint(new Point(), stage) - zero, badge.RenderSize) : Rect.Empty;
        }

        static Vector Center(FrameworkElement el, UIElement stage)
        {
            return (Vector)el.TranslatePoint(new Point(el.ActualWidth / 2, el.ActualHeight / 2), stage);
        }

        public void Apply(Smash play)
        {
            for (int i = 0; i < jumps.Length; i++) jumps[i].Y = play.Jump(i);
            bump.ScaleX = bump.ScaleY = play.AlbumSize;
            land.ScaleX = play.LandSize;
            land.ScaleY = 1.4 - 0.4 * play.LandSize;
            tach.Kick = play.Needle;
            tiny.Hop = play.TinyY;
            tiny.Opacity = play.Now != Smash.Mode.Idle ? 0.25 : 1;
            SpinLayers.Lowered = play.Grabbing || play.Now == Smash.Mode.Peel;
            // 手里抓着一张的时候，贴着的那张让出来，看得见要贴到哪。
            if (play.Grabbing == lent) return;
            lent = play.Grabbing;
            stuck.Opacity = lent ? 0.35 : 1;
        }

        /// <summary>都放回原样。</summary>
        public void Rest()
        {
            foreach (TranslateTransform jump in jumps) jump.Y = 0;
            bump.ScaleX = bump.ScaleY = land.ScaleX = land.ScaleY = 1;
            tach.Kick = 0;
            tiny.Hop = 0;
            tiny.Opacity = 1;
            SpinLayers.Lowered = false;
            if (lent) stuck.Opacity = 1;
            lent = false;
        }

        /// <summary>贴纸到了，换上去。</summary>
        public void Stick(Sticker sticker)
        {
            stuck.Sticker = sticker;
        }
    }

    /// <summary>
    /// 抽卡：工具条上的小卡掉下来变成一张大卡，她站在窗户里，拿锤子砸开玻璃看抽到了什么（玩法见 Smash）。
    /// 之后可以再抽一张、把贴纸贴到工具条上，或者收下：卡飞进“打开完整窗口”，贴纸册就在那里面。
    /// 这里管把画面摆到窗口上、把指针和按钮交给玩法、什么时候算停。砸下第一锤时才真的抽，抽到什么当场存好；
    /// 在那之前收起来，卡回到小卡里。平时这一层什么都没有，图和声音都是开始抽的时候才准备，收好以后放掉。
    /// </summary>
    sealed class CardStage : Canvas, IAnimated
    {
        /// <summary>卡离工具条多远；卡底下露出 8 的厚度，再空一截是按钮（DIP）。</summary>
        const double Above = 22;
        const double Below = 22;
        const double PillHeight = 28;
        /// <summary>按钮的下沿离这一层上边多远：浮窗按它留地方。</summary>
        public const double Reach = Above + CardArt.Height + Below + PillHeight;
        /// <summary>声音开关在卡的右下角旁边，隔这么远。</summary>
        const double MuteGap = 12;
        /// <summary>锤子在卡外面这么近就跟着指针（DIP），和 Smash 里一样。</summary>
        const double PadWidth = 206;
        const double PadHeight = 286;
        /// <summary>指针多久没动她就不再眨眼，免得一直占着处理器。</summary>
        static readonly TimeSpan bored = TimeSpan.FromSeconds(40);
        /// <summary>两次重画至少隔这么多秒：144Hz 的屏幕隔一次刷新画一次，一秒 72 帧已经很顺，每次都画要多花一倍处理器。</summary>
        const double Pace = 0.0095;

        /// <summary>收指针的一块，盖在卡上，自己不画东西。读屏软件也从这里认出卡。</summary>
        sealed class Pad : FrameworkElement
        {
            protected override AutomationPeer OnCreateAutomationPeer()
            {
                return new FrameworkElementAutomationPeer(this);
            }

            protected override void OnRender(DrawingContext dc)
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            }
        }

        readonly IBoardHost host;
        readonly Toolbar bar;
        readonly Random random = new Random();
        readonly PixelLayer behind = new PixelLayer();
        readonly PixelLayer above = new PixelLayer();
        readonly Surface card = new Surface();
        readonly Surface flyer = new Surface();
        readonly Surface fresh = new Surface();
        readonly Surface hammer = new Surface();
        readonly Surface[] surfaces;
        readonly Pad pad = new Pad();
        readonly Button again;
        readonly Button stick;
        readonly FrameworkElement[] pills;
        readonly ScaleTransform[] grown;
        readonly Button mute;
        readonly FrameworkElement loud;
        readonly FrameworkElement silent;
        readonly DispatcherTimer blink;

        // 抽着卡的时候才有的，收好以后都放掉。
        Smash play;
        Sounds sound;
        Pixels low;
        Pixels top;
        Picture cards;
        CardRear rear;
        CardFront front;
        /// <summary>凑够三张重复、换到的那张，合到一起以后才露面。</summary>
        CardFront later;
        Sheet shadow;
        /// <summary>卡停着时的中心（像素，从这一层的左上角算）。</summary>
        Vector center;
        double scale;
        DockEdge dock;
        /// <summary>要花几毫秒的准备，趁砸中后定住的那几帧做，一帧做一件。</summary>
        readonly Queue<Action> chores = new Queue<Action>();
        bool running;
        /// <summary>攒着还没走的时间。</summary>
        double pending;
        bool still = true;
        DateTime stirred;
        DateTime openedAt;
        Point seen;

        /// <summary>画在工具条和卡后面的那一层特效，由浮窗放到最底下，和这一层对齐。</summary>
        public readonly Canvas Under = new Canvas();

        /// <summary>开始抽了、抽到了、翻开了、贴上了或者收好了。</summary>
        public event Action Changed;
        /// <summary>工具条该跟着 Sink 挪一下。</summary>
        public event Action Sinking;

        public CardStage(IBoardHost host, Palette p, GlassLook glass, Toolbar bar)
        {
            this.host = host;
            this.bar = bar;
            Width = IslandView.CardWidth;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            Under.HorizontalAlignment = HorizontalAlignment.Left;
            Under.VerticalAlignment = VerticalAlignment.Top;
            Under.Children.Add(behind);
            surfaces = new[] { card, flyer, fresh, hammer };
            foreach (UIElement part in new UIElement[] { card, flyer, above, fresh, pad }) Children.Add(part);

            pad.Width = PadWidth;
            pad.Height = PadHeight;
            pad.Visibility = Visibility.Hidden;
            SetLeft(pad, (Width - PadWidth) / 2);
            SetTop(pad, Above + (CardArt.Height - PadHeight) / 2);
            WirePad();

            again = Pill(p, glass, "再抽一张", true, Next);
            stick = Pill(p, glass, "贴到浮窗上", false, Peel);
            pills = Array.ConvertAll(new[] { again, stick, Pill(p, glass, "收下", false, Keep) }, pill => (FrameworkElement)new Border { Child = pill, RenderTransformOrigin = new Point(0.5, 0.5), Visibility = Visibility.Hidden });
            grown = Array.ConvertAll(pills, pill => new ScaleTransform());
            StackPanel line = new StackPanel();
            line.Orientation = Orientation.Horizontal;
            line.HorizontalAlignment = HorizontalAlignment.Center;
            for (int i = 0; i < pills.Length; i++)
            {
                pills[i].RenderTransform = grown[i];
                line.Children.Add(pills[i]);
            }
            Grid row = new Grid();
            row.Width = Width;
            row.Children.Add(line);
            SetTop(row, Reach - PillHeight);
            Children.Add(row);

            loud = Ui.Glyph(24, 15, Ui.Line("M4 9.5v5h3.6l4.9 4v-13l-4.9 4z", p.Text, 1.8), Ui.Line("M16 9a4.2 4.2 0 0 1 0 6M18.7 6.3a8 8 0 0 1 0 11.4", p.Text, 1.8));
            silent = Ui.Glyph(24, 15, Ui.Line("M4 9.5v5h3.6l4.9 4v-13l-4.9 4z", p.Text2, 1.8), Ui.Line("M16.5 9.5l5 5M21.5 9.5l-5 5", p.Text2, 1.8));
            Grid speaker = new Grid();
            speaker.Children.Add(loud);
            speaker.Children.Add(silent);
            mute = Round(p, glass, speaker, () =>
            {
                host.Settings.Muted = !host.Settings.Muted;
                host.SaveSettings();
                ShowMuted();
            });
            mute.Visibility = Visibility.Hidden;
            SetLeft(mute, (Width + CardArt.Width) / 2 + MuteGap);
            SetTop(mute, Above + CardArt.Height - PillHeight);
            Children.Add(mute);
            Children.Add(hammer);

            blink = new DispatcherTimer(DispatcherPriority.Background);
            blink.Tick += delegate
            {
                blink.Interval = TimeSpan.FromSeconds(random.Between(1.6, 3.4));
                if (play.Now != Smash.Mode.Wait || DateTime.UtcNow - stirred > bored)
                {
                    blink.Stop();
                    return;
                }
                play.Blink();
                Run();
            };
            // 浮窗藏起来、换掉这一层时直接收干净：不在看不见的时候接着动，图也不留着。抽到的早就存好了。
            IsVisibleChanged += delegate
            {
                if (IsVisible || play == null) return;
                Release();
                Notify();
            };
        }

        static Button Pill(Palette p, GlassLook glass, string text, bool solid, Action action)
        {
            TextBlock label = Ui.Text(text, 12, solid ? p.Window : p.Text, FontWeights.Normal);
            label.Margin = new Thickness(14, 0, 14, 0);
            Button b;
            if (solid)
            {
                Border surface = new Border();
                surface.Height = PillHeight;
                surface.CornerRadius = new CornerRadius(PillHeight / 2);
                surface.Child = label;
                Color ink = ((SolidColorBrush)p.Window).Color;
                Grid stack = new Grid();
                stack.Children.Add(new GlassShadow(glass.Small) { Radius = PillHeight / 2 });
                // 一圈细边：浅色时按钮是黑的，在黑色的桌面上靠它看出轮廓。
                stack.Children.Add(new Border
                {
                    Background = p.Text,
                    BorderBrush = Theme.Solid(Color.FromArgb(56, ink.R, ink.G, ink.B)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = surface.CornerRadius,
                });
                stack.Children.Add(surface);
                b = Ui.Bare(stack);
                Ui.Hover(b, surface, Color.FromArgb(28, ink.R, ink.G, ink.B), Color.FromArgb(56, ink.R, ink.G, ink.B));
                Ui.Pressable(b);
                b.Click += delegate { action(); };
            }
            else b = Round(p, glass, label, action);
            AutomationProperties.SetName(b, text);
            b.Margin = new Thickness(3.5, 0, 3.5, 0);
            return b;
        }

        /// <summary>一颗两头圆的玻璃按钮，至少是个正圆。</summary>
        static Button Round(Palette p, GlassLook glass, FrameworkElement content, Action action)
        {
            Border surface = new Border();
            surface.Height = PillHeight;
            surface.MinWidth = PillHeight;
            surface.CornerRadius = new CornerRadius(PillHeight / 2);
            surface.Child = content;
            Glass pill = new Glass(glass.Small, PillHeight / 2);
            pill.Content.Child = surface;
            Button b = Ui.Bare(pill);
            Ui.Hover(b, surface, p.ToolHover, p.ToolPress);
            pill.Interactive(b);
            Ui.Pressable(b);
            b.Click += delegate { action(); };
            return b;
        }

        // ───────────────────────── 浮窗看的 ─────────────────────────

        public bool Active
        {
            get { return play != null && play.Now != Smash.Mode.Idle; }
        }

        /// <summary>已经翻开、停着给人看。</summary>
        public bool IsOpen
        {
            get { return play != null && play.IsOpen; }
        }

        /// <summary>翻开有一会儿了，看得清是什么了。关了动画时卡一翻开就不再往前走，只能按钟表算。</summary>
        bool SeenEnough
        {
            get { return play.Still ? IsOpen && DateTime.UtcNow - openedAt > TimeSpan.FromSeconds(Smash.SeenAfter) : play.Seen; }
        }

        /// <summary>这里还要有卡，不是收走了就完。</summary>
        public bool Stays
        {
            get { return Active && !Peeling && (play.Now != Smash.Mode.Keep || play.Again); }
        }

        /// <summary>正把贴纸揭下来贴过去，工具条上还没换。</summary>
        public bool Peeling
        {
            get { return play != null && play.Now == Smash.Mode.Peel; }
        }

        /// <summary>贴纸正抓在手里，工具条上贴着的那张先淡着。</summary>
        public bool Grabbing
        {
            get { return play != null && play.Grabbing; }
        }

        /// <summary>抽到的贴纸；没有卡、还没砸，或者正在收走时是 null。</summary>
        public Sticker Shown
        {
            get { return Stays && !play.Again ? play.Last : null; }
        }

        /// <summary>工具条这一刻被震得沉下去多少。</summary>
        public double Sink
        {
            get { return play != null ? play.BarY : 0; }
        }

        /// <summary>工具条吸在屏幕的哪条边上。</summary>
        public DockEdge Dock
        {
            set
            {
                dock = value;
                if (play != null) play.Dock = value;
            }
        }

        /// <summary>在这一层的 at 按下去是冲着卡来的，不是要拖浮窗。</summary>
        public bool Claims(Point at)
        {
            return play != null && play.Claims(FromCenter(at));
        }

        Vector FromCenter(Point at)
        {
            return (Vector)at - center / scale;
        }

        // ───────────────────────── 开始、收走 ─────────────────────────

        /// <summary>
        /// 点小卡：没有卡就开始抽，卡还没碎就算砸一下，翻开了就抽下一张。刚翻开的一秒里不理：
        /// 连着点小卡把它砸开的，多点的那几下不能把还没看清的收走、再抽掉一张。
        /// </summary>
        public void Tap()
        {
            if (Active && !SeenEnough)
            {
                play.Knock();
                Run();
                return;
            }
            Next();
        }

        /// <summary>抽一张，翻开着的先收下。关了动画时新的一张当场翻开，“再抽一张”还在原处，连着点它的第二下也不算。</summary>
        void Next()
        {
            if (host.Cards.Ready == 0 || IsOpen && play.Still && !SeenEnough) return;
            Prepare();
            AutomationProperties.SetName(pad, "还没砸开的卡");
            bar.Measure(play, this, (Point)(center / scale));
            play.Start(Draw);
            if (IsOpen) Opened();
            pad.Visibility = Visibility.Visible;
            ShowMute(true);
            stirred = DateTime.UtcNow;
            blink.Interval = TimeSpan.FromSeconds(2);
            blink.Start();
            Paint();
            Run();
            Notify();
        }

        /// <summary>砸下第一锤，真的抽一张。图趁玻璃定住的那几帧画。</summary>
        Pull Draw()
        {
            Pull pull = host.Cards.Draw();
            chores.Clear();
            later = null;
            chores.Enqueue(() => Load(pull.First));
            if (pull.Swap != null) chores.Enqueue(() => later = new CardFront(pull.Swap, cards, scale));
            return pull;
        }

        void Load(Sticker sticker)
        {
            front = new CardFront(sticker, cards, scale);
            shadow = null;
        }

        /// <summary>正面要露出来了：没画好的赶紧画好，换到的那张这时候顶上。</summary>
        CardFront Front()
        {
            while (chores.Count > 0) chores.Dequeue()();
            if (front.Sticker != play.Sticker)
            {
                front = later;
                shadow = null;
            }
            play.Shrink = front.Shrink;
            return front;
        }

        /// <summary>直接摆出一张翻开的卡：换了配色重建浮窗时接着开着，离屏渲染时也用它。</summary>
        public void Show(Sticker sticker)
        {
            Prepare();
            Load(sticker);
            play.Place(sticker);
            pad.Visibility = Visibility.Visible;
            ShowMute(true);
            Opened();
            Paint();
        }

        /// <summary>屏幕的缩放比例变了，图按新的重画。换配色时新的这一层先摆好卡才放进窗口，放进去的那一下也会走到这里。</summary>
        protected override void OnDpiChanged(DpiScale before, DpiScale now)
        {
            base.OnDpiChanged(before, now);
            if (play == null) return;
            while (chores.Count > 0) chores.Dequeue()();
            Fit();
            if (front != null) Load(front.Sticker);
            if (later != null) later = new CardFront(later.Sticker, cards, scale);
            Paint();
        }

        void Prepare()
        {
            if (play != null) return;
            CardArt.Open();
            cards = CardArt.Read("cards.png");
            rear = new CardRear(cards);
            low = new Pixels(Smash.Columns, Smash.Rows);
            top = new Pixels(Smash.Columns, Smash.Rows);
            sound = new Sounds();
            play = new Smash(sound, random) { Dock = dock, Still = Theme.ReducedMotion || Spring.Instant };
            play.Stuck += () => bar.Stick(play.Sticker);
            Fit();
            ShowMuted();
        }

        /// <summary>按屏幕的缩放比例备好几块画面。卡的中心落在整像素上，停着的时候格子和字都是清楚的。</summary>
        void Fit()
        {
            scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            center = new Vector(Math.Round(Width / 2 * scale), Math.Round((Above + CardArt.Height / 2) * scale));
            card.Prepare(154, 198, scale);
            fresh.Prepare(18, 22, scale);
            hammer.Release();
            flyer.Release();
        }

        /// <summary>收下：砸开过的飞进“打开完整窗口”，一下都没砸的回到小卡里。</summary>
        public void Keep()
        {
            if (!Stays) return;
            play.Keep();
            Leave();
        }

        /// <summary>卡走了，把剩下的动画放完；关了动画的话已经收好了，直接收干净。指针现在就还给底下的卡片。</summary>
        void Leave()
        {
            pad.Visibility = Visibility.Hidden;
            ShowMute(false);
            if (Active) Run();
            else Release();
            Notify();
        }

        /// <summary>吸着边、指针早就走了：翻开了的、还没砸过的收起来；砸到一半的等她自己从里面砸开，翻开了会再到这里来。</summary>
        public void WindUp()
        {
            if (IsOpen || play.Sticker == null || play.Again)
            {
                Keep();
                return;
            }
            play.Alone = true;
            Run();
        }

        /// <summary>指针回来了，还是人来砸。</summary>
        public void Resume()
        {
            if (play != null) play.Alone = false;
        }

        /// <summary>贴到浮窗上：贴纸从卡上揭下来，飞到工具条的一头。先存好再放动画。</summary>
        void Peel()
        {
            if (!IsOpen) return;
            host.Cards.Stick(play.Sticker);
            play.Peel();
            Leave();
        }

        void Opened()
        {
            openedAt = DateTime.UtcNow;
            Sticker sticker = play.Sticker;
            AutomationProperties.SetName(pad, Sticker.Tiers[sticker.Tier] + "，" + sticker.Name + "，" + sticker.Line);
            pills[0].Visibility = host.Cards.Ready > 0 ? Visibility.Visible : Visibility.Collapsed;
            pills[1].Visibility = host.Cards.Stuck != sticker ? Visibility.Visible : Visibility.Collapsed;
            pills[2].Visibility = Visibility.Visible;
        }

        /// <summary>声音的开关只在有卡的时候在。系统里关了动画就直接翻开，什么声音都没有，用不着它。</summary>
        void ShowMute(bool on)
        {
            Ui.Show(mute, on && !Theme.ReducedMotion, IsVisible);
        }

        void ShowMuted()
        {
            bool muted = host.Settings.Muted;
            sound.Muted = muted || play.Still;
            loud.Visibility = muted ? Visibility.Hidden : Visibility.Visible;
            silent.Visibility = muted ? Visibility.Visible : Visibility.Hidden;
            mute.ToolTip = muted ? "打开声音" : "静音";
            AutomationProperties.SetName(mute, (string)mute.ToolTip);
        }

        void Release()
        {
            Stop();
            blink.Stop();
            sound.Hush();
            chores.Clear();
            play = null;
            sound = null;
            bar.Rest();
            if (Sinking != null) Sinking();
            low = top = null;
            cards = new Picture();
            rear = null;
            front = later = null;
            shadow = null;
            foreach (Surface surface in surfaces) surface.Release();
            behind.Release();
            above.Release();
            pad.Visibility = Visibility.Hidden;
            foreach (FrameworkElement pill in pills) pill.Visibility = Visibility.Hidden;
            ShowMute(false);
            // 这些图加起来有好几 MB，等定时的回收要三秒，这期间接着再抽，两份都占着。等窗口换掉画面、不再用它们了就收。
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => GC.Collect(2, GCCollectionMode.Forced, false)));
        }

        void Notify()
        {
            if (Changed != null) Changed();
        }

        // ───────────────────────── 指针 ─────────────────────────

        void WirePad()
        {
            pad.MouseLeftButtonDown += (s, e) =>
            {
                Point at = e.GetPosition(this);
                if (!Claims(at)) return;
                pad.CaptureMouse();
                play.Down(FromCenter(at));
                Stir();
                e.Handled = true;
            };
            pad.MouseMove += (s, e) =>
            {
                // 卡一动，WPF 会拿原来的位置再报一次；只认真的挪了的，不然没人碰它也停不下来。
                Point at = e.GetPosition(this);
                if (play == null || at == seen) return;
                seen = at;
                play.Move(FromCenter(at));
                Stir();
            };
            pad.MouseEnter += delegate { if (!play.Still) sound.Wake(); };
            pad.MouseLeave += delegate
            {
                // 别的窗口盖过来又走开，指针回到原处也算挪了，锤子才会再出来。
                seen = new Point(double.NaN, double.NaN);
                if (play == null || pad.IsMouseCaptured) return;
                play.Out();
                Run();
            };
            // 松手，或者按着的时候指针被别的窗口抢走了。
            pad.MouseLeftButtonUp += delegate { pad.ReleaseMouseCapture(); };
            pad.LostMouseCapture += delegate { LetGo(); };
        }

        /// <summary>松手。抓着贴纸到了浮窗跟前的，就贴上。</summary>
        void LetGo()
        {
            if (play == null) return;
            bool stays = Stays;
            play.Up();
            if (!pad.IsMouseOver) play.Out();
            if (Stays == stays)
            {
                Run();
                return;
            }
            host.Cards.Stick(play.Sticker);
            Leave();
        }

        void Stir()
        {
            stirred = DateTime.UtcNow;
            blink.Start();
            Run();
        }

        // ───────────────────────── 每一帧 ─────────────────────────

        /// <summary>至少走一帧；还有东西在动就一直走，都停了自己停。</summary>
        void Run()
        {
            if (running || play == null) return;
            running = true;
            Frames.Run(this);
        }

        void Stop()
        {
            if (!running) return;
            running = false;
            Frames.Stop(this);
        }

        /// <summary>只有卡和特效在动时不用通知别人；工具条、按钮停下来的那一帧还要再通知一次。</summary>
        public bool InPlace { get; private set; }

        public void Step(double dt)
        {
            if (!running) return;
            pending += dt;
            InPlace = true;
            if (pending < Pace) return;
            dt = pending;
            pending = 0;
            Smash.Mode before = play.Now;
            bool opened = IsOpen, struck = play.Sticker != null;
            // 砸中的那一帧要抽、要存，声音也要赶紧出来；图留到后面几帧画。
            if (chores.Count > 0) chores.Dequeue()();
            bar.Measure(play, this, (Point)(center / scale));
            play.Step(dt);
            sound.Send();
            bool calm = play.InPlace;
            InPlace = calm && still;
            still = calm;
            if (IsOpen && !opened) Opened();
            Paint();
            bool changed = IsOpen != opened || play.Sticker != null != struck || play.Now != before && play.Now == Smash.Mode.Idle;
            if (!play.Busy)
            {
                Stop();
                if (!Active) Release();
                else if (IsOpen)
                {
                    // 翻开着放多久都行，这两块大图用不着了，再要用时重新备。
                    hammer.Release();
                    flyer.Release();
                }
            }
            if (changed) Notify();
        }

        void Paint()
        {
            play.Paint(low, top);
            Vector quake = play.Quake;
            Vector at = center + new Vector(Pixels.Round(quake.X * scale), Pixels.Round(quake.Y * scale));
            double left = at.X / scale - Smash.CenterX * PixelLayer.Cell, up = Math.Round(at.Y - Smash.CenterY * PixelLayer.Cell * scale) / scale;
            behind.Show(low, left, up);
            above.Show(top, left, up);

            Smash.Pose pose = play.Card;
            if (pose.Opacity <= 0) card.Hide();
            else if (play.Rear) card.Show(at, new Surface.Layer(rear.Show(play), pose));
            else if (play.Apart == 0) card.Show(at, new Surface.Layer(Front().Show(play), pose));
            else
            {
                // 凑够三张重复的：两张旧的从后面滑出来，再合回去。
                Sheet sheet = Front().Show(play);
                Smash.Pose one = pose, other = pose;
                one.At += new Vector(-34, 3) * play.Apart;
                one.Turn -= 7 * play.Apart;
                other.At += new Vector(34, 3) * play.Apart;
                other.Turn += 7 * play.Apart;
                card.Show(at, new Surface.Layer(sheet, one), new Surface.Layer(sheet, other), new Surface.Layer(sheet, pose));
            }

            Smash.Flight fly = play.Flyer;
            if (fly.Size > 0) ShowFlyer(at, fly);
            else flyer.Hide();
            Smash.Flight hit = play.Hammer;
            if (hit.Size > 0)
            {
                if (hammer.Room == 0) hammer.Prepare(118, 118, scale);
                hammer.Show(at, new Surface.Layer(rear.Mallet, hit.Pose));
            }
            else hammer.Hide();
            if (play.Fresh > 0) fresh.Show(at, new Surface.Layer(rear.Fresh, new Smash.Flight { At = Smash.FreshAt, Size = play.Fresh }.Pose));
            else fresh.Hide();

            for (int i = 0, shown = 0; i < pills.Length; i++)
            {
                if (pills[i].Visibility == Visibility.Collapsed) continue;
                double size = play.Pill(shown++);
                pills[i].Visibility = size > 0 ? Visibility.Visible : Visibility.Hidden;
                grown[i].ScaleX = grown[i].ScaleY = size;
            }
            Cursor cursor = play.Now == Smash.Mode.Wait ? Cursors.None : IsOpen ? Cursors.Hand : Cursors.Arrow;
            if (pad.Cursor != cursor)
            {
                pad.Cursor = cursor;
                if (pad.IsMouseOver) Mouse.UpdateCursor();
            }
            bar.Apply(play);
            if (!InPlace && Sinking != null) Sinking();
        }

        void ShowFlyer(Vector at, Smash.Flight fly)
        {
            CardFront face = Front();
            // 最大的时候是卡上的 1.7 倍，还在转。
            if (flyer.Room < 1.72 * face.Reach) flyer.Prepare(1.72 * face.Reach, 1.72 * face.Reach, scale);
            Surface.Layer sticker = new Surface.Layer(face.Fly(fly.Inked), fly.Pose);
            if (!fly.Held)
            {
                flyer.Show(at, sticker);
                return;
            }
            if (shadow == null) shadow = face.Shadow();
            Smash.Pose under = fly.Pose;
            under.At.Y += 9;
            flyer.Show(at, new Surface.Layer(shadow, under), sticker);
        }
    }
}
