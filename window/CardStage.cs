using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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
        const double Pressed = 2;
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
        bool pressed;
        BitmapSource image;

        public TinyCard(Palette p)
        {
            text = Argb(((SolidColorBrush)p.Text).Color);
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;
            RenderTransform = shift;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            lift = new Spring(0, 0.26, 0.55, 0.02, v => shift.Y = v);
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

        /// <summary>抽的时候按下去一下，再弹回来。</summary>
        public void Press(bool down)
        {
            if (down == pressed) return;
            pressed = down;
            Rest(true);
        }

        void Rest(bool animate)
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double y = Math.Round((pressed ? Pressed : copies > 0 ? -Raised : 0) * scale) / scale;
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
    /// 抽卡：从工具条上的小卡里飞出一张卡，背面的颜色一档一档往上跳，停在抽到的那一档，翻过来是贴纸。
    /// 之后可以再抽一张、把贴纸贴到工具条上，或者收下：卡飞进“打开完整窗口”，贴纸册就在那里面。
    /// 同一档凑够三张重复的时候，三张叠成一张，再翻过来是换到的那张。
    /// 平时这一层什么都不画：卡面和贴纸的图在收下以后都放掉，投影的图留着（缩放 100% 时约 0.3 MB），抽的时候不用现算。
    /// 抽到什么在动画开始之前就存好了。
    /// </summary>
    sealed class CardStage : Canvas
    {
        enum Stage { Idle, Rise, Climb, Flip, Merge, Turn, Open, Keep, Peel }

        /// <summary>卡离工具条多远，按钮离卡多远、多高（DIP）。</summary>
        const double Above = 22;
        const double Below = 15;
        const double PillHeight = 28;
        /// <summary>按钮的下沿离这一层上边多远：浮窗按它留地方。</summary>
        public const double Reach = Above + CardArt.Height + Below + PillHeight;

        // 各段多长（秒）。
        const double RiseTime = 0.5;
        /// <summary>背面的颜色跳到绿、蓝、紫、红、金、彩之后各停多久；抽到白的不跳，停 WhiteTime。最后都再停 HoldTime 才翻。</summary>
        static readonly double[] climbTimes = { 0.16, 0.17, 0.19, 0.22, 0.26, 0.32 };
        const double WhiteTime = 0.2;
        const double HoldTime = 0.2;
        const double FlipTime = 0.42;
        const double MergeTime = 0.8;
        const double KeepTime = 0.3;
        const double PeelTime = 0.6;
        /// <summary>按钮淡入多久，火花最多亮多久。</summary>
        const double PillsTime = 0.21;
        const double SparksTime = 0.95;

        /// <summary>卡缩成小卡那么大时的比例。</summary>
        const double TinySize = 0.065;

        readonly IBoardHost host;
        readonly TinyCard tiny;
        readonly FrameworkElement album;
        readonly StuckSticker stuck;
        readonly Card card;
        /// <summary>凑够三张重复的时候，从后面露出来又合进去的两张。</summary>
        readonly Card[] doubles;
        /// <summary>揭下来飞向工具条的贴纸。</summary>
        readonly Image flyer = new Image();
        readonly MatrixTransform flyerPlace = new MatrixTransform();
        readonly Grid row;
        readonly Button again;
        readonly Button stick;
        readonly Spring pop;
        readonly Tween clock;
        readonly Random random = new Random();
        Stage stage = Stage.Idle;
        double length;
        Pull pull;
        ImageSource[] backs;
        ImageSource front;
        ImageSource swapFront;
        /// <summary>卡停着时的中心，和小卡、“打开完整窗口”的图标在这一层里的位置。</summary>
        Point rest;
        Point from;
        Point to;
        /// <summary>开始收走时卡是什么样子：动画没放完就收的，从那一刻接着走。</summary>
        Pose left;
        /// <summary>收下以后接着抽下一张。</summary>
        bool drawAgain;
        bool popped;
        /// <summary>火花散到第几秒了。</summary>
        double lit;
        double cell;

        /// <summary>火花画在工具条和卡的后面，由浮窗放到最底下。</summary>
        public readonly Sparks Sparks = new Sparks();

        /// <summary>抽了一张、翻开了、贴上了或者收好了。</summary>
        public event Action Changed;

        /// <param name="album">“打开完整窗口”的图标，收下的卡飞进这里。</param>
        public CardStage(IBoardHost host, Palette p, GlassLook glass, TinyCard tiny, FrameworkElement album, StuckSticker stuck)
        {
            this.host = host;
            this.tiny = tiny;
            this.album = album;
            this.stuck = stuck;
            Width = IslandView.CardWidth;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            doubles = new[] { new Card(glass.Floating), new Card(glass.Floating) };
            card = new Card(glass.Floating);
            foreach (Card one in new[] { doubles[0], doubles[1], card }) Children.Add(one);
            flyer.Visibility = Visibility.Hidden;
            flyer.IsHitTestVisible = false;
            flyer.RenderTransform = flyerPlace;
            Children.Add(flyer);

            StackPanel pills = new StackPanel();
            pills.Orientation = Orientation.Horizontal;
            pills.HorizontalAlignment = HorizontalAlignment.Center;
            again = Pill(p, glass, "再抽一张", true, Tap);
            stick = Pill(p, glass, "贴到浮窗上", false, Peel);
            foreach (Button b in new[] { again, stick, Pill(p, glass, "收下", false, Keep) }) pills.Children.Add(b);
            row = new Grid();
            row.Width = IslandView.CardWidth;
            row.Visibility = Visibility.Hidden;
            row.Children.Add(pills);
            SetTop(row, Reach - PillHeight);
            Children.Add(row);

            ScaleTransform bump = new ScaleTransform(1, 1);
            album.RenderTransform = bump;
            album.RenderTransformOrigin = new Point(0.5, 0.5);
            pop = new Spring(1, 0.3, 0.5, v => { bump.ScaleX = v; bump.ScaleY = v; });
            clock = new Tween(k => Paint(k * length));
            clock.Done += Next;
            // 浮窗藏起来、换掉这一层时，动画没放完也直接收干净：不在看不见的时候接着动、接着抽，图也不留着。
            IsVisibleChanged += delegate { if (!IsVisible) Reset(); };
        }

        static Button Pill(Palette p, GlassLook glass, string text, bool solid, Action action)
        {
            TextBlock label = Ui.Text(text, 12, solid ? p.Window : p.Text, FontWeights.Normal);
            label.Margin = new Thickness(14, 0, 14, 0);
            Border surface = new Border();
            surface.Height = PillHeight;
            surface.CornerRadius = new CornerRadius(PillHeight / 2);
            surface.Child = label;
            Color ink = ((SolidColorBrush)p.Window).Color;
            UIElement body;
            if (solid)
            {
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
                body = stack;
            }
            else
            {
                Glass pill = new Glass(glass.Small, PillHeight / 2);
                pill.Content.Child = surface;
                body = pill;
            }
            Button b = Ui.Bare(body);
            AutomationProperties.SetName(b, text);
            b.Margin = new Thickness(3.5, 0, 3.5, 0);
            if (solid) Ui.Hover(b, surface, Color.FromArgb(28, ink.R, ink.G, ink.B), Color.FromArgb(56, ink.R, ink.G, ink.B));
            else
            {
                Ui.Hover(b, surface, p.ToolHover, p.ToolPress);
                ((Glass)body).Interactive(b);
            }
            Ui.Pressable(b);
            b.Click += delegate { action(); };
            return b;
        }

        public bool Active
        {
            get { return stage != Stage.Idle; }
        }

        /// <summary>已经翻开、停着给人看。</summary>
        public bool IsOpen
        {
            get { return stage == Stage.Open; }
        }

        /// <summary>卡还要在这里待着，不是正在收走。</summary>
        public bool Stays
        {
            get { return Active && stage != Stage.Keep && stage != Stage.Peel; }
        }

        /// <summary>正把贴纸揭下来贴过去，工具条上还没换。</summary>
        public bool Peeling
        {
            get { return stage == Stage.Peel; }
        }

        /// <summary>开着的卡上的贴纸；没有卡，或者正在收走时是 null。</summary>
        public Sticker Shown
        {
            get { return Stays ? pull.Last : null; }
        }

        double PixelScale
        {
            get { return VisualTreeHelper.GetDpi(this).DpiScaleX; }
        }

        /// <summary>点小卡、点“再抽一张”：没有卡就抽；动画没放完就跳到翻开；已经翻开的先收下再抽。</summary>
        public void Tap()
        {
            if (stage == Stage.Keep || stage == Stage.Peel) return;
            if (Active && !IsOpen)
            {
                Begin(Stage.Open);
                return;
            }
            if (host.Cards.Ready == 0) return;
            if (IsOpen) Leave(true);
            else Draw();
        }

        void Draw()
        {
            Prepare(host.Cards.Draw());
            from = Center(tiny);
            Begin(Theme.ReducedMotion ? Stage.Open : Stage.Rise);
            Notify();
        }

        /// <summary>直接摆出一张翻开的卡：换了配色重建浮窗时接着开着，离屏渲染时也用它。</summary>
        public void Show(Sticker sticker)
        {
            Prepare(new Pull { First = sticker });
            Begin(Stage.Open, true);
        }

        /// <summary>屏幕的缩放比例变了，图按新的重画。换配色时新的这一层先摆好卡才放进窗口，放进去的那一下也会走到这里。</summary>
        protected override void OnDpiChanged(DpiScale before, DpiScale now)
        {
            base.OnDpiChanged(before, now);
            if (!Stays) return;
            Prepare(pull);
            if (IsOpen) Begin(Stage.Open, true);
        }

        void Prepare(Pull next)
        {
            pull = next;
            double scale = PixelScale;
            Sprite[] sprites = CardArt.Sprites(new[] { pull.First, pull.Last });
            backs = CardArt.Backs();
            front = CardArt.Front(pull.First, sprites[0], scale);
            swapFront = pull.Swap != null ? CardArt.Front(pull.Swap, sprites[1], scale) : null;
            cell = CardArt.CellOnCard(sprites[1], scale);
            // 左上角对齐到整像素，停着的时候卡上的格子和字都是清楚的。
            rest = new Point(Math.Round((Width - CardArt.Width) / 2 * scale) / scale + CardArt.Width / 2, Math.Round(Above * scale) / scale + CardArt.Height / 2);
        }

        Point Center(FrameworkElement el)
        {
            return el.TranslatePoint(new Point(el.ActualWidth / 2, el.ActualHeight / 2), this);
        }

        /// <summary>收下：卡飞进“打开完整窗口”。本来收好以后要接着抽的，也不抽了。</summary>
        public void Keep()
        {
            drawAgain = false;
            if (Stays) Leave(false);
        }

        /// <param name="again">收好以后接着抽一张。</param>
        void Leave(bool again)
        {
            drawAgain = again;
            popped = false;
            left = card.At;
            to = Center(album);
            card.Show(swapFront ?? front);
            tiny.Press(false);
            Begin(Stage.Keep);
        }

        /// <summary>贴到浮窗上：贴纸从卡上揭下来，飞到工具条的一头。先存好再放动画。</summary>
        void Peel()
        {
            if (!IsOpen) return;
            Sticker sticker = pull.Last;
            host.Cards.Stick(sticker);
            double scale = PixelScale;
            Sprite sprite = CardArt.Sprites(new[] { sticker })[0];
            double size = 2 * Math.Ceiling((Math.Max(sprite.Width, sprite.Height) / 2.0 + 2 * CardArt.Rim) * cell * scale) / scale;
            flyer.Source = CardArt.Paint(size, size, scale, dc => CardArt.DrawSticker(dc, sprite, sticker.Tier, new Point(size / 2, size / 2), cell, CardArt.Rim * cell, 0, scale));
            flyer.Width = size;
            flyer.Height = size;
            flyer.Visibility = Visibility.Visible;
            card.Show(CardArt.Front(sticker, null, scale));
            Begin(Stage.Peel);
            Notify();
        }

        void Reset()
        {
            if (!Active) return;
            clock.Stop();
            End();
        }

        void Notify()
        {
            if (Changed != null) Changed();
        }

        // ───────────────────────── 一段接一段 ─────────────────────────

        /// <param name="instant">直接画成这一段放完的样子。</param>
        void Begin(Stage next, bool instant = false)
        {
            stage = next;
            length = Length(next);
            if (next != Stage.Merge) foreach (Card one in doubles) one.Show(null);
            if (next == Stage.Open)
            {
                card.Show(swapFront ?? front);
                AutomationProperties.SetName(card, Sticker.Tiers[pull.Last.Tier] + "，" + pull.Last.Name + "，" + pull.Last.Line);
                again.Visibility = host.Cards.Ready > 0 ? Visibility.Visible : Visibility.Collapsed;
                stick.Visibility = host.Cards.Stuck != pull.Last ? Visibility.Visible : Visibility.Collapsed;
                tiny.Press(false);
                Sparks.Light(pull.Last.Tier, TranslatePoint(rest, Sparks), random);
            }
            clock.Play(instant || Theme.ReducedMotion ? 0 : length * 1000);
        }

        double Length(Stage of)
        {
            switch (of)
            {
                case Stage.Rise: return RiseTime;
                case Stage.Climb: return ClimbTime + HoldTime;
                case Stage.Flip:
                case Stage.Turn: return FlipTime;
                case Stage.Merge: return MergeTime;
                case Stage.Keep: return KeepTime;
                case Stage.Peel: return PeelTime;
                default: return Sparks.CountOf(pull.Last.Tier) > 0 ? SparksTime : PillsTime;
            }
        }

        double ClimbTime
        {
            get { return pull.First.Tier == 0 ? WhiteTime : climbTimes.Take(pull.First.Tier).Sum(); }
        }

        void Next()
        {
            switch (stage)
            {
                case Stage.Rise: Begin(Stage.Climb); break;
                case Stage.Climb: Begin(Stage.Flip); break;
                case Stage.Flip: Begin(pull.Swap != null ? Stage.Merge : Stage.Open); break;
                case Stage.Merge: Begin(Stage.Turn); break;
                case Stage.Turn: Begin(Stage.Open); break;
                case Stage.Open:
                    Sparks.Clear();
                    Notify();
                    break;
                case Stage.Keep:
                    End();
                    if (drawAgain) Draw();
                    break;
                case Stage.Peel:
                    stuck.Sticker = pull.Last;
                    End();
                    break;
            }
        }

        void End()
        {
            stage = Stage.Idle;
            card.Show(null);
            foreach (Card one in doubles) one.Show(null);
            flyer.Visibility = Visibility.Hidden;
            flyer.Source = null;
            row.Visibility = Visibility.Hidden;
            Sparks.Clear();
            tiny.Press(false);
            backs = null;
            front = null;
            swapFront = null;
            Notify();
        }

        // ───────────────────────── 每一帧 ─────────────────────────

        static double Between(double a, double b, double t)
        {
            return a + (b - a) * t;
        }

        static double Unit(double t)
        {
            return Math.Max(0, Math.Min(1, t));
        }

        /// <summary>冲过头一点再回来。</summary>
        static double Overshoot(double t)
        {
            double r = Unit(t) - 1;
            return 1 + 2.1 * r * r * r + 1.1 * r * r;
        }

        void Paint(double t)
        {
            switch (stage)
            {
                case Stage.Rise: PaintRise(t); break;
                case Stage.Climb: PaintClimb(t); break;
                case Stage.Flip: PaintTurn(t, backs[pull.First.Tier], front); break;
                case Stage.Merge: PaintMerge(t); break;
                case Stage.Turn: PaintTurn(t, front, swapFront); break;
                case Stage.Open: PaintOpen(t); break;
                case Stage.Keep: PaintKeep(t); break;
                case Stage.Peel: PaintPeel(t); break;
            }
        }

        void PaintRise(double t)
        {
            double e = Overshoot(t / RiseTime);
            double q = Ui.EaseOut(Unit(t / RiseTime));
            double size = Between(TinySize, 1, e);
            card.Show(backs[0]);
            card.Place(new Point(Between(from.X, rest.X, q), Between(from.Y, rest.Y, e)), size, size, -9 * (1 - q), 1);
            tiny.Press(t < 0.3);
        }

        void PaintClimb(double t)
        {
            int tier = 0;
            double since = t;
            while (tier < pull.First.Tier && since >= climbTimes[tier]) since -= climbTimes[tier++];
            double size = tier > 0 ? 1 + (0.022 + 0.006 * tier) * Math.Exp(-since * 13) : 1;
            card.Show(backs[tier]);
            card.Place(rest, size, size, 0, 1);
        }

        void PaintTurn(double t, ImageSource before, ImageSource after)
        {
            double degrees = t < 0.14 ? 90 * Math.Pow(t / 0.14, 1.6) : Between(90, 180, Overshoot((t - 0.14) / 0.28));
            card.Show(degrees > 90 ? after : before);
            card.Place(rest, Math.Max(0.01, Math.Abs(Math.Cos(degrees * Math.PI / 180))), 1, 0, 1);
        }

        void PaintMerge(double t)
        {
            double r = Unit((t - 0.5) / 0.24);
            double open = Ui.EaseOut(Unit(t / 0.26)) * (1 - r * r);
            for (int i = 0; i < doubles.Length; i++)
            {
                int side = i == 0 ? -1 : 1;
                doubles[i].Show(front);
                doubles[i].Place(rest + new Vector(side * 34, 3) * open, 1, 1, side * 7 * open, 1);
            }
            // 合到一起的那一下，前面这张鼓一下。
            double size = r < 1 ? 1 : 1 + 0.05 * Math.Exp(-(t - 0.74) * 30);
            card.Place(rest, size, size, 0, 1);
        }

        void PaintOpen(double t)
        {
            card.Place(rest, 1, 1, 0, 1);
            double ready = Unit((t - 0.05) / (PillsTime - 0.05));
            row.Opacity = ready;
            row.Visibility = ready > 0 ? Visibility.Visible : Visibility.Hidden;
            lit = t;
            Sparks.Paint(t);
        }

        void PaintKeep(double t)
        {
            double k = Unit(t / 0.28);
            double e = k * k * k;
            card.Place(left.Center + (to - left.Center) * e, Between(left.Across, 0.05, e), Between(left.Down, 0.05, e), Between(left.Degrees, 10, e), 1 - Unit((k - 0.8) / 0.2));
            FadeAround(t);
            if (popped || t < 0.24) return;
            popped = true;
            pop.Throw(1.18, 1, 0);
        }

        void PaintPeel(double t)
        {
            double k = Unit((t - 0.06) / 0.3);
            double size = 1 - 0.05 * k;
            card.Place(rest + new Vector(0, 13 * k * k), size, size, 0, 1 - k);
            FadeAround(t);

            // 工具条正给贴纸让地方，两头还在动，所以每一帧都重新看要落到哪里。
            Point start = rest + (CardArt.OnCard - new Point(CardArt.Width / 2, CardArt.Height / 2));
            Point end = stuck.TranslatePoint(new Point(), this);
            double u = Unit((t - 0.08) / 0.4);
            double e = u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(2 - 2 * u, 3) / 2;
            double arc = Math.Sin(e * Math.PI);
            double lifted = 1 + 0.07 * Math.Sin(Unit(t / 0.16) * Math.PI);
            double pressed = t > 0.48 ? 1.16 - 0.16 * Unit((t - 0.48) / 0.12) : 1;
            double scale = Between(1, 1 / cell, e) * lifted * pressed;
            Point at = start + (end - start) * e - new Vector(0, 30 * arc);
            Matrix m = Matrix.Identity;
            m.Translate(-flyer.Width / 2, -flyer.Height / 2);
            m.Scale(scale, scale);
            m.Rotate(-14 * arc);
            m.Translate(at.X, at.Y);
            flyerPlace.Matrix = m;
        }

        /// <summary>卡收走的时候按钮淡出，还没散完的火花赶在这一段里散完。</summary>
        void FadeAround(double t)
        {
            Sparks.Paint(Between(lit, SparksTime, t / length));
            row.Opacity = Math.Min(row.Opacity, 1 - Unit(t / 0.12));
            if (row.Opacity <= 0) row.Visibility = Visibility.Hidden;
        }

        /// <summary>一张卡的中心在哪里，横竖各放大多少（翻面时横着变窄），转了多少度。</summary>
        struct Pose
        {
            public Point Center;
            public double Across;
            public double Down;
            public double Degrees;
        }

        /// <summary>一张卡：影子和图一起放大、转动。</summary>
        sealed class Card : Grid
        {
            readonly Image face = new Image();
            readonly MatrixTransform place = new MatrixTransform();

            /// <summary>现在的样子。</summary>
            public Pose At { get; private set; }

            public Card(GlassSkin skin)
            {
                Width = CardArt.Width;
                Height = CardArt.Height;
                Visibility = Visibility.Hidden;
                RenderTransform = place;
                RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.NearestNeighbor);
                face.Stretch = Stretch.Fill;
                Children.Add(new GlassShadow(skin) { Radius = 8 });
                Children.Add(face);
            }

            protected override AutomationPeer OnCreateAutomationPeer()
            {
                return new FrameworkElementAutomationPeer(this);
            }

            /// <summary>换一面；null 是藏起来。</summary>
            public void Show(ImageSource image)
            {
                if (face.Source == image) return;
                face.Source = image;
                Visibility = image != null ? Visibility.Visible : Visibility.Hidden;
            }

            public void Place(Point center, double across, double down, double degrees, double opacity)
            {
                At = new Pose { Center = center, Across = across, Down = down, Degrees = degrees };
                Matrix m = Matrix.Identity;
                m.Translate(-Width / 2, -Height / 2);
                m.Scale(across, down);
                m.Rotate(degrees);
                m.Translate(center.X, center.Y);
                place.Matrix = m;
                Opacity = opacity;
            }
        }
    }

    /// <summary>翻开紫的和更高的卡时，从卡边上往外散的四角星。越来越小，一格一格地缩，都落在整格上。</summary>
    sealed class Sparks : FrameworkElement
    {
        static readonly int[] counts = { 0, 0, 0, 26, 34, 46, 72 };
        static readonly Brush[][] inks =
        {
            Inks("#9A5CF6", "#D9BCFF", "#FFFFFF"),
            Inks("#F2483D", "#FFB1A3", "#FFFFFF"),
            Inks("#FFC629", "#FFF3A8", "#FFFFFF"),
            CardArt.Rainbow.Select(color => (Brush)Theme.Solid(color)).ToArray(),
        };

        struct Spark
        {
            public Point From;
            public Vector Way;
            public double Far;
            /// <summary>四个角开始时伸出去几格。</summary>
            public int Arm;
            public double Life;
            public Brush Ink;
        }

        readonly DrawingVisual drawn = new DrawingVisual();
        Spark[] sparks = new Spark[0];

        public Sparks()
        {
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            IsHitTestVisible = false;
            RenderOptions.SetEdgeMode(drawn, EdgeMode.Aliased);
            AddVisualChild(drawn);
        }

        static Brush[] Inks(params string[] colors)
        {
            return colors.Select(color => (Brush)Theme.Solid(Theme.Hex(color))).ToArray();
        }

        protected override int VisualChildrenCount
        {
            get { return 1; }
        }

        protected override Visual GetVisualChild(int index)
        {
            return drawn;
        }

        public static int CountOf(int tier)
        {
            return counts[tier];
        }

        /// <summary>以卡的中心为准，沿着卡边排好一圈，等着往外散。</summary>
        public void Light(int tier, Point center, Random random)
        {
            sparks = new Spark[counts[tier]];
            for (int i = 0; i < sparks.Length; i++)
            {
                double angle = i * 2 * Math.PI / sparks.Length + random.NextDouble() * 0.4;
                Vector way = new Vector(Math.Cos(angle), Math.Sin(angle));
                double edge = Math.Min(CardArt.Width / 2 / Math.Abs(way.X), CardArt.Height / 2 / Math.Abs(way.Y));
                Brush[] colors = inks[tier - 3];
                sparks[i] = new Spark
                {
                    From = center + way * edge * 0.94,
                    Way = way,
                    Far = 14 + random.NextDouble() * 52,
                    Arm = new[] { 1, 2, 2, 3 }[random.Next(4)],
                    Life = 0.5 + random.NextDouble() * 0.45,
                    Ink = colors[random.Next(colors.Length)],
                };
            }
        }

        public void Paint(double t)
        {
            using (DrawingContext dc = drawn.RenderOpen())
            {
                foreach (Spark spark in sparks)
                {
                    double k = t / spark.Life;
                    if (k >= 1) continue;
                    Point at = spark.From + spark.Way * spark.Far * Ui.EaseOut(k);
                    double x = Math.Round(at.X);
                    double y = Math.Round(at.Y);
                    double arm = Math.Round(spark.Arm * (1 - k * k));
                    dc.DrawRectangle(spark.Ink, null, new Rect(x - arm, y, 2 * arm + 1, 1));
                    dc.DrawRectangle(spark.Ink, null, new Rect(x, y - arm, 1, 2 * arm + 1));
                    if (arm > 1) dc.DrawRectangle(spark.Ink, null, new Rect(x - 1, y - 1, 3, 3));
                }
            }
        }

        public void Clear()
        {
            sparks = new Spark[0];
            Paint(0);
        }
    }
}
