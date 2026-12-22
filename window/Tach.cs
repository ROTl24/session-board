using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SessionBoard
{
    /// <summary>
    /// 转速表：指针指着现在每分钟用掉多少 token。表盘上一格是一百万，6.5 往上是红区，超过 8 就顶在头上。
    /// 一个会话干活时在 1 上下，像怠速；几个会话一起跑到四五；放出一大群子代理才冲进红区。
    /// 大表有小刻度、数字和读数；放在工具条里的小表只有整格的刻度、红区和指针。
    /// 表一露出来，指针从 0 转到现在的速度；selfTest 的先打到头再落回来，像赛车点火时的自检。
    /// </summary>
    sealed class Tach : Grid
    {
        /// <summary>表盘上一格是每分钟多少 token。</summary>
        const double PerMark = 1000000;
        const int Marks = 8;
        const double RedFrom = 6.5;
        /// <summary>指针顶到头的地方，比最后一格多一点。</summary>
        const double Pin = 8.2;
        /// <summary>0 在 8 点钟方向，每格往顺时针转 30°，8 在 4 点钟方向。</summary>
        const double ZeroAngle = -120;
        const double MarkAngle = 30;
        const double SelfTestMs = 420;

        readonly Palette p;
        readonly TextBlock number;
        readonly RotateTransform turn;
        readonly Spring needle;
        readonly Tween test;
        /// <summary>指针尖挪半个像素是多少格。变化比这还小时先攒着，不为它重画。</summary>
        readonly double least;
        double speed;

        public Tach(Palette palette, double radius, bool detailed, bool selfTest)
        {
            p = palette;
            Width = 2 * radius;
            Height = 2 * radius;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            Children.Add(new Face(p, radius, detailed));
            if (detailed)
            {
                number = Ui.Figure("", 15, p.Text);
                number.HorizontalAlignment = HorizontalAlignment.Center;
                number.VerticalAlignment = VerticalAlignment.Top;
                Ui.LineHeight(number, 16);
                number.Margin = new Thickness(0, Math.Round(radius * 1.24), 0, 0);
                Children.Add(number);
                TextBlock unit = Ui.Text("万/分", 10, p.Text3, FontWeights.Normal);
                unit.HorizontalAlignment = HorizontalAlignment.Center;
                unit.VerticalAlignment = VerticalAlignment.Top;
                Ui.LineHeight(unit, 13);
                unit.Margin = new Thickness(0, Math.Round(radius * 1.24) + 15, 0, 0);
                Children.Add(unit);
            }
            turn = new RotateTransform(ZeroAngle, radius, radius);
            Hand hand = new Hand(p, radius, detailed);
            hand.RenderTransform = turn;
            Children.Add(hand);
            least = 0.5 / (hand.Reach * MarkAngle * Math.PI / 180);
            needle = new Spring(0, 0.5, 0.62, least / 4, PointAt);
            test = new Tween(t => PointAt(Pin * t * t * (3 - 2 * t)));
            test.Done += delegate { needle.Throw(Pin, speed, 0); };
            IsVisibleChanged += delegate
            {
                test.Stop();
                if (!IsVisible) needle.Snap(0);
                else if (selfTest && !Theme.ReducedMotion) test.Play(SelfTestMs);
                else needle.To(speed);
            };
        }

        /// <summary>小表上没有字，读屏软件读这里的名字。</summary>
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new FrameworkElementAutomationPeer(this);
        }

        /// <summary>指针指到第几格；两头有挡，过了头也只停在那里。</summary>
        void PointAt(double mark)
        {
            turn.Angle = ZeroAngle + MarkAngle * Math.Max(0, Math.Min(Pin, mark));
        }

        /// <summary>
        /// 换上最新的速度，没有请求时整块表暗下去。看不见的时候只记着，露出来时再走针。
        /// 指针挪得少的（最多一个像素）和 animate 为 false 时直接到位。
        /// </summary>
        public void Show(long perMinute, bool animate)
        {
            speed = Math.Min(Pin, perMinute / PerMark);
            AutomationProperties.SetName(this, TokenText.Rate(perMinute));
            if (number != null)
            {
                number.Text = (perMinute < 100000 ? perMinute / 1000 / 10m : perMinute / 10000).ToString("0.#", CultureInfo.InvariantCulture);
                number.Foreground = speed >= RedFrom ? p.Redline : p.Text;
            }
            animate = animate && IsVisible;
            double light = perMinute > 0 ? 1 : 0.5;
            if (animate) Ui.FadeOpacity(this, light, 400);
            else Ui.SetOpacity(this, light);
            if (!Spring.Instant && (!IsVisible || test.IsRunning)) return;
            double change = Math.Abs(speed - needle.Target);
            if (speed > 0 && change < least) return;
            if (animate && (needle.IsRunning || change > 2 * least)) needle.To(speed);
            else needle.Snap(speed);
        }

        /// <summary>离表心 r、指着 mark 那一格的点。</summary>
        static Point At(double radius, double r, double mark)
        {
            double a = (ZeroAngle + MarkAngle * mark) * Math.PI / 180;
            return new Point(radius + r * Math.Sin(a), radius - r * Math.Cos(a));
        }

        /// <summary>不动的表盘。</summary>
        sealed class Face : FrameworkElement
        {
            readonly Palette p;
            readonly double radius;
            readonly bool detailed;

            public Face(Palette palette, double radius, bool detailed)
            {
                p = palette;
                this.radius = radius;
                this.detailed = detailed;
            }

            protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
            {
                InvalidateVisual();
            }

            protected override void OnRender(DrawingContext dc)
            {
                dc.DrawEllipse(p.Dial, new Pen(p.DialRing, 1), new Point(radius, radius), radius - 0.5, radius - 0.5);
                double rim = radius - (detailed ? 4 : 2.6);
                double band = detailed ? 3 : 1.6;
                dc.DrawGeometry(null, new Pen(p.Redline, band), Arc(rim - band / 2, RedFrom, Marks));
                int parts = detailed ? 4 : 1;
                for (int i = 0; i <= Marks * parts; i++)
                {
                    double mark = (double)i / parts;
                    bool whole = i % parts == 0;
                    bool half = 2 * i % parts == 0;
                    double length = detailed ? (whole ? 6.5 : half ? 4.5 : 3.5) : 2.8;
                    double width = whole && detailed ? 1.6 : 1.1;
                    dc.PushOpacity(mark >= RedFrom || whole && detailed ? 1 : detailed ? (half ? 0.55 : 0.36) : 0.66);
                    dc.DrawLine(new Pen(mark >= RedFrom ? p.Redline : p.Text, width), At(radius, rim, mark), At(radius, rim - length, mark));
                    dc.Pop();
                }
                if (!detailed) return;
                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                Typeface face = new Typeface(Ui.Figures, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
                for (int i = 0; i <= Marks; i++)
                {
                    FormattedText text = new FormattedText(i.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        face, 10, i >= RedFrom ? p.Redline : p.Text2, null, TextFormattingMode.Display, dpi);
                    Point mid = At(radius, rim - 13.5, i);
                    dc.DrawText(text, new Point(Math.Round((mid.X - text.Width / 2) * dpi) / dpi, Math.Round((mid.Y - text.Height / 2) * dpi) / dpi));
                }
            }

            Geometry Arc(double r, double from, double to)
            {
                StreamGeometry g = new StreamGeometry();
                using (StreamGeometryContext c = g.Open())
                {
                    c.BeginFigure(At(radius, r, from), false, false);
                    c.ArcTo(At(radius, r, to), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                }
                g.Freeze();
                return g;
            }
        }

        /// <summary>指针和表心的盖子，按指着正上方画，转到哪里由外面的旋转决定。</summary>
        sealed class Hand : FrameworkElement
        {
            /// <summary>指针尖离表心多远。</summary>
            public readonly double Reach;
            readonly Palette p;
            readonly double radius;
            readonly bool detailed;

            public Hand(Palette palette, double radius, bool detailed)
            {
                p = palette;
                this.radius = radius;
                this.detailed = detailed;
                Reach = radius - (detailed ? 6.5 : 4);
            }

            protected override void OnRender(DrawingContext dc)
            {
                double tail = detailed ? 8 : 3;
                double wide = detailed ? 1.6 : 1.1;
                double tip = detailed ? 0.6 : 0.55;
                StreamGeometry g = new StreamGeometry();
                using (StreamGeometryContext c = g.Open())
                {
                    c.BeginFigure(new Point(radius - wide, radius + tail), true, true);
                    c.LineTo(new Point(radius - tip, radius - Reach), true, false);
                    c.LineTo(new Point(radius + tip, radius - Reach), true, false);
                    c.LineTo(new Point(radius + wide, radius + tail), true, false);
                }
                g.Freeze();
                dc.DrawGeometry(p.Redline, null, g);
                Point center = new Point(radius, radius);
                if (detailed) dc.DrawEllipse(p.DialCap, new Pen(p.DialRing, 1), center, 5, 5);
                else dc.DrawEllipse(p.Redline, null, center, 1.9, 1.9);
            }
        }
    }

    /// <summary>token 用量的明细，放在提示框里：今天一共多少、分成哪四种。窗口上放不下大表的地方（工具条），右边再放一块。</summary>
    sealed class UsageTip : Grid
    {
        readonly TextBlock[] values = new TextBlock[5];
        readonly Tach tach;

        public UsageTip(Palette p, bool withTach)
        {
            Margin = new Thickness(2, 2, 2, 2);
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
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
            tach = new Tach(p, 44, true, false);
            tach.Margin = new Thickness(24, 6, 0, 6);
            SetColumn(tach, 2);
            SetRowSpan(tach, labels.Length);
            Children.Add(tach);
        }

        /// <summary>挂到 owner 上：出现在它的上边或下边（那边放不下就换另一边），离它 gap，字从 owner 左边往里 x 的地方开始。</summary>
        public void Attach(FrameworkElement owner, bool above, double x, double gap)
        {
            ToolTip tip = new ToolTip();
            tip.Content = this;
            // 位置自己算：别的摆法在系统设成惯用右手时会变成右边对齐。这里给的大小和要还回去的位置都是物理像素。
            tip.Placement = PlacementMode.Custom;
            tip.HorizontalOffset = 0;
            tip.VerticalOffset = 0;
            tip.CustomPopupPlacementCallback = (popup, target, offset) =>
            {
                double scale = VisualTreeHelper.GetDpi(owner).DpiScaleX;
                // 提示框四周有留给投影的边，字的左边还有描边、内边距和这里的 Margin，一共 13。
                double left = (x - Ui.PopupMargin.Left - 13) * scale;
                CustomPopupPlacement over = new CustomPopupPlacement(new Point(left, (Ui.PopupMargin.Bottom - gap) * scale - popup.Height), PopupPrimaryAxis.Horizontal);
                CustomPopupPlacement under = new CustomPopupPlacement(new Point(left, target.Height + (gap - Ui.PopupMargin.Top) * scale), PopupPrimaryAxis.Horizontal);
                return above ? new[] { over, under } : new[] { under, over };
            };
            owner.ToolTip = tip;
            ToolTipService.SetInitialShowDelay(owner, 250);
            ToolTipService.SetShowDuration(owner, 60000);
        }

        public void Show(Usage usage)
        {
            long[] numbers = { usage.Total, usage.CacheRead, usage.CacheWrite, usage.Output, usage.Input };
            for (int i = 0; i < numbers.Length; i++) values[i].Text = TokenText.Short(numbers[i]);
            if (tach != null) tach.Show(usage.PerMinute, true);
        }
    }
}
