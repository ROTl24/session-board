using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SessionBoard
{
    /// <summary>
    /// 汽车仪表盘上的一块表：盘面、刻度、红区和一根指针。位置用 0 到 1 表示：0 在 8 点钟方向，顺时针转 240° 到 1，在 4 点钟方向。
    /// 表一露出来，指针从 0 转到该指的地方；selfTest 的先打到头再落回来，像汽车点火时的自检。
    /// </summary>
    abstract class Gauge : Grid
    {
        const double ZeroAngle = -120;
        const double Sweep = 240;
        const double SelfTestMs = 420;
        /// <summary>印在盘面上的字。</summary>
        static readonly Typeface Printed = new Typeface(Ui.Figures, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        protected readonly Palette P;
        protected readonly double Radius;
        /// <summary>刻度外端离表心多远。</summary>
        protected readonly double Rim;
        /// <summary>指针顶到头的地方。</summary>
        readonly double pin;
        readonly RotateTransform turn;
        readonly Spring needle;
        readonly Tween test;
        /// <summary>指针尖挪半个像素是多少。变化比这还小时先攒着，不为它重画。</summary>
        readonly double least;
        readonly Hand hand;
        double level;
        double at;
        double kick;

        protected Gauge(Palette palette, double radius, double rim, double pin, HandShape shape, bool selfTest)
        {
            P = palette;
            Radius = radius;
            Rim = rim;
            this.pin = pin;
            Width = 2 * radius;
            Height = 2 * radius;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            turn = new RotateTransform(ZeroAngle, radius, radius);
            hand = new Hand(palette, radius, shape);
            hand.RenderTransform = turn;
            Children.Add(hand);
            least = 0.5 / (shape.Reach * Sweep * Math.PI / 180);
            needle = new Spring(0, 0.5, 0.62, least / 4, Turn) { InPlace = true };
            test = new Tween(t => Turn(pin * t * t * (3 - 2 * t))) { InPlace = true };
            test.Done += delegate { needle.Throw(pin, level, 0); };
            IsVisibleChanged += delegate
            {
                test.Stop();
                if (!IsVisible) needle.Snap(0);
                else if (selfTest && !Theme.ReducedMotion) test.Play(SelfTestMs);
                else needle.To(level);
            };
        }

        /// <summary>表上没有字，或者字不成句，读屏软件读这里的名字。</summary>
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new FrameworkElementAutomationPeer(this);
        }

        protected Brush HandInk
        {
            set { hand.Ink = value; }
        }

        /// <summary>印在盘面上，指针从它上面扫过。</summary>
        protected void Print(FrameworkElement e, double left, double top)
        {
            e.HorizontalAlignment = HorizontalAlignment.Left;
            e.VerticalAlignment = VerticalAlignment.Top;
            e.Margin = new Thickness(left, top, 0, 0);
            Children.Insert(Children.Count - 1, e);
        }

        /// <summary>两头有挡，过了头也只停在那里。</summary>
        void Turn(double to)
        {
            at = to;
            turn.Angle = ZeroAngle + Sweep * Math.Max(0, Math.Min(pin, to + kick / Sweep));
        }

        /// <summary>表挨了一下震，指针在读数上面多甩出去几度。</summary>
        public double Kick
        {
            set
            {
                if (value == kick) return;
                kick = value;
                Turn(at);
            }
        }

        /// <summary>
        /// 指到 next。看不见的时候只记着，露出来时再走针；指针挪得少的（最多一个像素）和 animate 为 false 时直接到位。
        /// </summary>
        protected void PointTo(double next, bool animate)
        {
            level = Math.Min(pin, next);
            if (!Spring.Instant && (!IsVisible || test.IsRunning)) return;
            double change = Math.Abs(level - needle.Target);
            if (level > 0 && change < least) return;
            if (animate && (needle.IsRunning || change > 2 * least)) needle.To(level);
            else needle.Snap(level);
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawEllipse(P.Dial, new Pen(P.DialRing, 1), new Point(Radius, Radius), Radius - 0.5, Radius - 0.5);
            DrawFace(dc);
        }

        protected abstract void DrawFace(DrawingContext dc);

        /// <summary>离表心 r、指着 at 的点。</summary>
        protected Point Spot(double r, double at)
        {
            double a = (ZeroAngle + Sweep * at) * Math.PI / 180;
            return new Point(Radius + r * Math.Sin(a), Radius - r * Math.Cos(a));
        }

        /// <summary>贴着刻度外端的一段红弧。</summary>
        protected void DrawRed(DrawingContext dc, double from, double to, double band)
        {
            double r = Rim - band / 2;
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(Spot(r, from), false, false);
                c.ArcTo(Spot(r, to), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            dc.DrawGeometry(null, new Pen(P.Redline, band), g);
        }

        /// <summary>淡的刻度用半透明的画刷，不用 PushOpacity：在处理器上画时，它用一次就多垫一整层，窗口底下几块表的刻度加起来，一帧要多画十毫秒。</summary>
        protected void DrawTick(DrawingContext dc, double at, double length, double width, double opacity, bool red)
        {
            Brush ink = (red ? P.Redline : P.Text).Clone();
            if (!red) ink.Opacity = opacity;
            ink.Freeze();
            dc.DrawLine(new Pen(ink, width), Spot(Rim, at), Spot(Rim - length, at));
        }

        protected void DrawLabel(DrawingContext dc, string text, double size, Point middle, bool red)
        {
            Ui.DrawLabel(dc, this, text, Printed, size, red ? P.Redline : P.Text2, middle, 0.5);
        }

        /// <summary>指针的样子：尖和尾离表心多远，尾和尖的半宽，表心盖子的半径。Dot 是小表，盖子只是一个和指针同色的圆点。</summary>
        protected struct HandShape
        {
            public double Reach, Tail, Wide, Tip, Cap;
            public bool Dot;
        }

        protected static readonly HandShape SmallHand = new HandShape { Reach = 10.5, Tail = 3, Wide = 1.1, Tip = 0.55, Cap = 1.9, Dot = true };

        /// <summary>指针和表心的盖子，按指着正上方画，转到哪里由外面的旋转决定。</summary>
        sealed class Hand : FrameworkElement
        {
            readonly Palette p;
            readonly double radius;
            readonly HandShape shape;
            Brush ink;

            public Hand(Palette palette, double radius, HandShape shape)
            {
                p = palette;
                this.radius = radius;
                this.shape = shape;
                ink = p.Redline;
            }

            public Brush Ink
            {
                set
                {
                    if (ink == value) return;
                    ink = value;
                    InvalidateVisual();
                }
            }

            protected override void OnRender(DrawingContext dc)
            {
                StreamGeometry g = new StreamGeometry();
                using (StreamGeometryContext c = g.Open())
                {
                    c.BeginFigure(new Point(radius - shape.Wide, radius + shape.Tail), true, true);
                    c.LineTo(new Point(radius - shape.Tip, radius - shape.Reach), true, false);
                    c.LineTo(new Point(radius + shape.Tip, radius - shape.Reach), true, false);
                    c.LineTo(new Point(radius + shape.Wide, radius + shape.Tail), true, false);
                }
                g.Freeze();
                dc.DrawGeometry(ink, null, g);
                dc.DrawEllipse(shape.Dot ? ink : p.DialCap, shape.Dot ? null : new Pen(p.DialRing, 1), new Point(radius, radius), shape.Cap, shape.Cap);
            }
        }
    }

    /// <summary>
    /// 转速表：指针指着现在每分钟用掉多少 token。表盘上一格是一百万，6.5 往上是红区，超过 8 就顶在头上。
    /// 一个会话干活时在 1 上下，像怠速；几个会话一起跑到四五；放出一大群子代理才冲进红区。
    /// 大表有小刻度、数字和读数；放在工具条里的小表只有整格的刻度、红区和指针。
    /// </summary>
    sealed class Tach : Gauge
    {
        public const double Large = 44;
        /// <summary>工具条里的小表。表宽是单数，正中的刻度和指针落在整像素上。</summary>
        public const double Small = 14.5;
        /// <summary>表盘上一格是每分钟多少 token。</summary>
        const double PerMark = 1000000;
        const int Marks = 8;
        const double RedFrom = 6.5;
        /// <summary>比最后一格多一点。</summary>
        const double Pin = 8.2;

        readonly TextBlock number;

        public Tach(Palette palette, bool large, bool selfTest)
            : base(palette, large ? Large : Small, large ? 40 : 11.9, Pin / Marks,
                large ? new HandShape { Reach = 37.5, Tail = 8, Wide = 1.6, Tip = 0.6, Cap = 5 } : SmallHand, selfTest)
        {
            if (!large) return;
            number = Ui.Figure("", 15, P.Text);
            number.TextAlignment = TextAlignment.Center;
            number.Width = Width;
            Ui.LineHeight(number, 16);
            Print(number, 0, 55);
            TextBlock unit = Ui.Text("万/分", 10, P.Text3, FontWeights.Normal);
            unit.TextAlignment = TextAlignment.Center;
            unit.Width = Width;
            Ui.LineHeight(unit, 13);
            Print(unit, 0, 70);
        }

        /// <summary>这个速度指针在不在红区里。</summary>
        public static bool InRed(long perMinute)
        {
            return perMinute / PerMark >= RedFrom;
        }

        /// <summary>换上最新的速度，没有请求时整块表暗下去。</summary>
        public void Show(long perMinute, bool animate)
        {
            double speed = Math.Min(Pin, perMinute / PerMark);
            AutomationProperties.SetName(this, "每分钟 " + TokenText.Short(perMinute) + " token");
            if (number != null)
            {
                number.Text = (perMinute < 100000 ? perMinute / 1000 / 10m : perMinute / 10000).ToString("0.#", CultureInfo.InvariantCulture);
                number.Foreground = InRed(perMinute) ? P.Redline : P.Text;
            }
            animate = animate && IsVisible;
            double light = perMinute > 0 ? 1 : 0.5;
            if (animate) Ui.FadeOpacity(this, light, 400);
            else Ui.SetOpacity(this, light);
            PointTo(speed / Marks, animate);
        }

        protected override void DrawFace(DrawingContext dc)
        {
            bool large = number != null;
            DrawRed(dc, RedFrom / Marks, 1, large ? 3 : 1.6);
            int parts = large ? 4 : 1;
            for (int i = 0; i <= Marks * parts; i++)
            {
                double mark = (double)i / parts;
                bool whole = i % parts == 0;
                bool half = 2 * i % parts == 0;
                if (large) DrawTick(dc, mark / Marks, whole ? 6.5 : half ? 4.5 : 3.5, whole ? 1.6 : 1.1, whole ? 1 : half ? 0.55 : 0.36, mark >= RedFrom);
                else DrawTick(dc, mark / Marks, 2.8, 1.1, 0.66, mark >= RedFrom);
                if (large && whole) DrawLabel(dc, mark.ToString(CultureInfo.InvariantCulture), 10, Spot(Rim - 13.5, mark / Marks), mark >= RedFrom);
            }
        }
    }

    /// <summary>
    /// 油表：指针指着订阅额度还剩多少，E 是用完，F 是满的，剩得不多时进红区，指针跟着变红。
    /// 大表中间印着是哪个工具的；放在工具条里的小表指着所有订阅里最紧的一档。
    /// </summary>
    sealed class Fuel : Gauge
    {
        public const double Large = 26;

        readonly bool large;

        /// <param name="tool">印在表上的标记；null 是小表。</param>
        public Fuel(Palette palette, Tool? tool, bool selfTest)
            : base(palette, tool.HasValue ? Large : Tach.Small, tool.HasValue ? 23 : 11.9, 1,
                tool.HasValue ? new HandShape { Reach = 21.5, Tail = 5, Wide = 1.3, Tip = 0.5, Cap = 3 } : SmallHand, selfTest)
        {
            large = tool.HasValue;
            // 指针扫不到正下方，标记印在那里。
            if (large) Print(Ui.Mark(tool.Value, P.Text2, 13), 19.5, 34);
        }

        public void Show(QuotaLine line, long now, bool animate)
        {
            HandInk = line.IsLow(now) ? P.Redline : P.Text;
            PointTo(line.LeftAt(now), animate && IsVisible);
        }

        protected override void DrawFace(DrawingContext dc)
        {
            const double low = QuotaLine.LowPercent / 100.0;
            DrawRed(dc, 0, low, large ? 2 : 1.6);
            int parts = large ? 8 : 4;
            for (int i = 0; i <= parts; i++)
            {
                double at = (double)i / parts;
                if (large) DrawTick(dc, at, i % 2 == 0 ? 4.5 : 3, i % 2 == 0 ? 1.4 : 1, i % 2 == 0 ? 1 : 0.5, at <= low);
                else DrawTick(dc, at, 2.8, 1.1, 0.66, at <= low);
            }
            if (!large) return;
            DrawLabel(dc, "E", 9, new Point(13.6, 34), true);
            DrawLabel(dc, "F", 9, new Point(38.4, 34), false);
        }
    }

    /// <summary>窗口最下面一块油表和它的读数：剩百分之几，用完了写什么时候恢复。</summary>
    sealed class FuelReading : StackPanel
    {
        public readonly Tool Tool;
        readonly Palette p;
        readonly Fuel fuel;
        readonly TextBlock number;

        public FuelReading(Palette palette, Tool tool)
        {
            p = palette;
            Tool = tool;
            Width = 2 * Fuel.Large;
            fuel = new Fuel(p, tool, true);
            Children.Add(fuel);
            number = Ui.Figure("", 13, p.Text);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            Ui.LineHeight(number, 14);
            number.Margin = new Thickness(0, 4, 0, 0);
            Children.Add(number);
        }

        public void Show(QuotaLine line, long now, bool animate)
        {
            string back = line.Percent(now) == 0 ? line.Resets(now, true) : "";
            number.Text = back.Length > 0 ? back : line.Percent(now) + "%";
            number.Foreground = line.IsLow(now) ? p.Redline : p.Text;
            fuel.Show(line, now, animate);
        }
    }

    /// <summary>一排灯条，剩多少亮多少，和电动车上的电量格一样。</summary>
    sealed class Lamps : FrameworkElement
    {
        const double Block = 4;
        const double Step = 6;

        readonly int count;
        readonly int lit;
        readonly Brush on;
        readonly Brush off;

        public Lamps(Palette p, int count, QuotaLine line, long now)
        {
            this.count = count;
            lit = (int)Math.Ceiling(line.Percent(now) * count / 100.0);
            on = line.IsLow(now) ? p.Redline : p.Text;
            off = p.Unlit;
            Width = count * Step - (Step - Block);
            Height = 8;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Center;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double[] edges = Enumerable.Range(0, count).SelectMany(i => new[] { i * Step, i * Step + Block }).ToArray();
            dc.PushGuidelineSet(new GuidelineSet(edges, new[] { 0, Height }));
            for (int i = 0; i < count; i++) dc.DrawRectangle(i < lit ? on : off, null, new Rect(i * Step, 0, Block, Height));
            dc.Pop();
        }
    }

    /// <summary>token 用量的明细，放在提示框里：今天一共多少、分成哪四种。窗口上放不下大表的地方（工具条），右边再放一块。</summary>
    sealed class UsageTip : Grid
    {
        readonly TextBlock[] values = new TextBlock[5];
        readonly Tach tach;

        public UsageTip(Palette p, bool withTach)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            string[] labels = { "今日 token", "缓存读取", "缓存写入", "输出", "输入" };
            for (int i = 0; i < labels.Length; i++)
            {
                RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                // 四种用量是总数的细目，字浅一级。
                Brush ink = i == 0 ? p.Text : p.Text2;
                TextBlock label = Ui.Text(labels[i], 12, ink, FontWeights.Normal);
                Ui.LineHeight(label, 20);
                TextBlock value = Ui.Numeric("", 12, ink);
                Ui.LineHeight(value, 20);
                value.HorizontalAlignment = HorizontalAlignment.Right;
                value.Margin = new Thickness(28, 0, 0, 0);
                SetRow(label, i);
                SetRow(value, i);
                SetColumn(value, 1);
                Children.Add(label);
                Children.Add(value);
                values[i] = value;
            }
            if (!withTach) return;
            tach = new Tach(p, true, false);
            tach.HorizontalAlignment = HorizontalAlignment.Right;
            tach.Margin = new Thickness(24, 6, 0, 6);
            SetColumn(tach, 2);
            SetRowSpan(tach, labels.Length);
            Children.Add(tach);
        }

        public void Show(Usage usage)
        {
            long[] numbers = { usage.Total, usage.CacheRead, usage.CacheWrite, usage.Output, usage.Input };
            for (int i = 0; i < numbers.Length; i++) values[i].Text = TokenText.Short(numbers[i]);
            if (tach != null) tach.Show(usage.PerMinute, true);
        }
    }

    /// <summary>各订阅还剩多少，放在提示框里：每一档一行，工具的标记写在它的第一档前面。</summary>
    sealed class QuotaTip : Grid
    {
        const int LampCount = 10;

        readonly Palette p;
        string shown;

        public QuotaTip(Palette palette)
        {
            p = palette;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(27) });
            // 名字长的（“Claude/GPT”）把这一列撑宽，不贴着灯条。
            ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 66, Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        public void Show(IList<ToolQuota> quotas, long now)
        {
            string next = ToolQuota.Describe(quotas, now);
            if (next == shown) return;
            shown = next;
            Children.Clear();
            RowDefinitions.Clear();
            AddRow(20);
            TextBlock left = Put(Ui.Text("剩余", 12, p.Text3, FontWeights.Normal), 3);
            left.Margin = new Thickness(6, 0, 0, 0);
            Put(Ui.Text("恢复", 12, p.Text3, FontWeights.Normal), 4).HorizontalAlignment = HorizontalAlignment.Right;
            foreach (ToolQuota quota in quotas)
            {
                List<QuotaLine> lines = quota.Shown(now);
                foreach (QuotaLine line in lines)
                {
                    bool first = line == lines[0];
                    // 两个工具之间空出 6。
                    if (first && quota != quotas[0]) AddRow(6);
                    AddRow(21);
                    if (first) Put(Ui.Mark(quota.Tool, p.Text, 15), 0).HorizontalAlignment = HorizontalAlignment.Left;
                    Put(Ui.Text(line.Name, 12, p.Text2, FontWeights.Normal), 1).Margin = new Thickness(0, 0, 8, 0);
                    Put(new Lamps(p, LampCount, line, now), 2);
                    TextBlock percent = Put(Ui.Figure(line.Percent(now) + "%", 13, line.IsLow(now) ? p.Redline : p.Text), 3);
                    percent.Margin = new Thickness(6, 0, 0, 0);
                    TextBlock back = Put(Ui.Numeric(line.Resets(now, false), 12, p.Text3), 4);
                    back.HorizontalAlignment = HorizontalAlignment.Right;
                }
            }
        }

        void AddRow(double height)
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
        }

        /// <summary>放进最后一行的第 column 列。</summary>
        T Put<T>(T e, int column) where T : UIElement
        {
            SetRow(e, RowDefinitions.Count - 1);
            SetColumn(e, column);
            Children.Add(e);
            return e;
        }
    }
}
