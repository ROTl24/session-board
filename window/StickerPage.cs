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
    /// 完整窗口的“贴纸”一页：全部贴纸从低到高排好，还没抽到的只有一个灰色的形状。点一张看它的名字和那句话，
    /// 抽到了的可以贴到浮窗上。图只在看着这一页时留着，离开就放掉。
    /// </summary>
    sealed class StickerPage : Panel
    {
        /// <summary>一格多大，第一排上面和最后一排下面各空多少（DIP）。</summary>
        const double SlotWidth = 72;
        const double SlotHeight = 68;
        const double Edge = 2;
        /// <summary>一排放几张：这几种都能把 40 张排满，窗口放得下哪种用哪种。</summary>
        static readonly int[] columnChoices = { 10, 8, 5 };
        /// <summary>方格纸一格多大；它从标题栏下边铺起，比这一页高出来这么多。</summary>
        const double Paper = 12;
        const double PaperAbove = 4;
        /// <summary>气泡离那一格的下边、上边多远，离窗口的边至少多远。</summary>
        const double Under = 5;
        const double Over = 9;
        const double Aside = 4;

        readonly IBoardHost host;
        readonly Palette p;
        readonly ScrollViewer scroller;
        readonly List<StickerSlot> slots = new List<StickerSlot>();
        readonly Brush paper;
        readonly Brush blank;
        readonly Grid bubble = new Grid();
        readonly TextBlock name;
        readonly TextBlock line;
        readonly TextBlock stickLabel;
        readonly Button stick;
        StickerSlot picked;
        int columns = 5;

        public StickerPage(IBoardHost host, Palette palette, GlassLook glass, ScrollViewer scroller)
        {
            this.host = host;
            p = palette;
            this.scroller = scroller;
            Background = Brushes.Transparent;
            // 每一格都落在整像素上，图才清楚。
            UseLayoutRounding = true;
            paper = Theme.Solid(p.Dark ? Theme.Rgba(255, 255, 255, 0.035) : Theme.Rgba(38, 30, 20, 0.05));
            blank = Theme.Solid(Theme.Hex(p.Dark ? "#3A3835" : "#DDDAD3"));

            name = Ui.Text("", 13, p.Window, FontWeights.Bold);
            Ui.LineHeight(name, 18);
            line = Ui.Text("", 12, p.Window, FontWeights.Normal);
            Ui.LineHeight(line, 16);
            stickLabel = Ui.Text("", 12, p.Window, FontWeights.Normal);
            stickLabel.Margin = new Thickness(12, 0, 12, 0);
            Color ink = ((SolidColorBrush)p.Window).Color;
            Border surface = new Border { Height = 24, CornerRadius = new CornerRadius(12), Child = stickLabel };
            Grid face = new Grid();
            face.Children.Add(new Border { CornerRadius = surface.CornerRadius, Background = Theme.Solid(Color.FromArgb(38, ink.R, ink.G, ink.B)) });
            face.Children.Add(surface);
            stick = Ui.Bare(face);
            stick.HorizontalAlignment = HorizontalAlignment.Center;
            stick.Margin = new Thickness(0, 7, 0, 3);
            Ui.Hover(stick, surface, Color.FromArgb(28, ink.R, ink.G, ink.B), Color.FromArgb(56, ink.R, ink.G, ink.B));
            Ui.Pressable(stick);
            stick.Click += delegate
            {
                host.Cards.Stick(host.Cards.Stuck == picked.Sticker ? null : picked.Sticker);
                ShowStick();
            };

            StackPanel words = new StackPanel();
            foreach (FrameworkElement one in new FrameworkElement[] { name, line, stick })
            {
                one.HorizontalAlignment = HorizontalAlignment.Center;
                words.Children.Add(one);
            }
            bubble.Children.Add(new GlassShadow(glass.Small) { Radius = 8 });
            bubble.Children.Add(new Border { Background = p.Text, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 7), Child = words });
            bubble.MinWidth = 150;
            bubble.Visibility = Visibility.Collapsed;
            bubble.MouseLeftButtonDown += (s, e) => e.Handled = true;
            SetZIndex(bubble, 2);
            Children.Add(bubble);

            MouseLeftButtonDown += (s, e) => Pick(e.Source as StickerSlot);
            IsVisibleChanged += delegate { if (!IsVisible) Clear(); };
        }

        /// <summary>显示这一页。animate 时一有空画一张：一起画要一百多毫秒，窗口会卡住。</summary>
        public void Show(bool animate)
        {
            if (slots.Count > 0) return;
            Sprite[] sprites = CardArt.Sprites(Sticker.All);
            for (int i = 0; i < sprites.Length; i++)
            {
                StickerSlot slot = new StickerSlot(Sticker.All[i], sprites[i], host.Cards.Owns(Sticker.All[i]) ? null : blank);
                slots.Add(slot);
                Children.Add(slot);
            }
            if (animate) PaintNext();
            else slots.ForEach(slot => slot.Paint());
        }

        void PaintNext()
        {
            StickerSlot next = slots.Find(slot => !slot.Painted);
            if (next == null) return;
            next.Paint();
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(PaintNext));
        }

        void Clear()
        {
            picked = null;
            bubble.Visibility = Visibility.Collapsed;
            foreach (StickerSlot slot in slots) Children.Remove(slot);
            slots.Clear();
        }

        /// <summary>离屏渲染用：点开这一张。</summary>
        public void Preview(string key)
        {
            Pick(slots.Find(slot => slot.Sticker.Key == key));
        }

        /// <summary>拿起这一张，旁边写上它是什么；再点一次，或者点别的地方，放回去。</summary>
        void Pick(StickerSlot slot)
        {
            StickerSlot before = picked;
            picked = slot == before ? null : slot;
            if (before != null)
            {
                SetZIndex(before, 0);
                before.Lift(false);
            }
            bubble.Visibility = picked != null ? Visibility.Visible : Visibility.Collapsed;
            if (picked == null) return;
            SetZIndex(picked, 1);
            picked.Lift(true);
            Sticker sticker = picked.Sticker;
            name.Text = picked.Title;
            line.Text = picked.Owned ? sticker.Line : sticker.Condition != null ? sticker.Condition + "，就会出" : "还没抽到";
            stick.Visibility = picked.Owned ? Visibility.Visible : Visibility.Collapsed;
            ShowStick();
            Ui.SetOpacity(bubble, 0);
            Ui.FadeOpacity(bubble, 1, 140);
            InvalidateArrange();
        }

        void ShowStick()
        {
            stickLabel.Text = host.Cards.Stuck == picked.Sticker ? "揭下来" : "贴到浮窗上";
            AutomationProperties.SetName(stick, stickLabel.Text);
        }

        protected override Size MeasureOverride(Size available)
        {
            foreach (UIElement child in InternalChildren) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            columns = columnChoices.FirstOrDefault(n => n * SlotWidth <= available.Width);
            if (columns == 0) columns = columnChoices.Last();
            return new Size(0, Sticker.All.Length / columns * SlotHeight + 2 * Edge);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double left = Math.Floor((size.Width - columns * SlotWidth) / 2);
            for (int i = 0; i < slots.Count; i++)
            {
                slots[i].Arrange(new Rect(left + i % columns * SlotWidth, Edge + i / columns * SlotHeight, SlotWidth, SlotHeight));
            }
            if (picked != null)
            {
                int at = slots.IndexOf(picked);
                double middle = left + (at % columns + 0.5) * SlotWidth;
                double top = Edge + at / columns * SlotHeight;
                Size want = bubble.DesiredSize;
                // 放在下面，窗口里看不全就放到上面。
                double room = scroller.ViewportHeight - TranslatePoint(new Point(0, top + SlotHeight + Under), scroller).Y;
                bubble.Arrange(new Rect(
                    Math.Max(Aside, Math.Min(size.Width - Aside - want.Width, middle - want.Width / 2)),
                    room >= want.Height ? top + SlotHeight + Under : top - Over - want.Height, want.Width, want.Height));
            }
            return size;
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double thin = 1 / scale;
            for (double y = Paper - PaperAbove; y < ActualHeight; y += Paper)
            {
                dc.DrawRectangle(paper, null, new Rect(0, Math.Round(y * scale) / scale, ActualWidth, thin));
            }
            for (double x = ActualWidth / 2 % Paper; x < ActualWidth; x += Paper)
            {
                dc.DrawRectangle(paper, null, new Rect(Math.Round(x * scale) / scale, -PaperAbove, thin, ActualHeight + PaperAbove));
            }
        }
    }

    /// <summary>贴纸册里的一格。拿起来的比平常大一点、高一点，另外画一张图，停稳时一样清楚。</summary>
    sealed class StickerSlot : FrameworkElement
    {
        /// <summary>白边和等级色各多宽（DIP）。</summary>
        const double Rim = 2.4;
        const double Ring = 1.5;
        const double Zoom = 1.06;
        const double Rise = 3;

        public readonly Sticker Sticker;
        public bool Painted { get; private set; }
        readonly Sprite sprite;
        readonly Brush blank;
        /// <summary>像素画的一格画多大：大多数 1.5 DIP，小的几张 2 DIP，和别的差不多大。</summary>
        readonly double cell;
        readonly MatrixTransform pose = new MatrixTransform();
        readonly Spring lift;
        BitmapSource flat;
        BitmapSource raised;
        bool up;

        /// <param name="blank">还没抽到时涂成这个颜色；抽到了是 null。</param>
        public StickerSlot(Sticker sticker, Sprite sprite, Brush blank)
        {
            Sticker = sticker;
            this.sprite = sprite;
            this.blank = blank;
            cell = sprite.Width <= 30 && sprite.Height <= 28 ? 2 : 1.5;
            Cursor = Cursors.Hand;
            RenderTransform = pose;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            AutomationProperties.SetName(this, Title);
            lift = new Spring(0, 0.2, 1.0, Pose);
        }

        public bool Owned
        {
            get { return blank == null; }
        }

        /// <summary>没抽到的不说是什么；限定的说，好让人去碰那个条件。</summary>
        public string Title
        {
            get { return Owned || Sticker.Condition != null ? Sticker.Name : "？？？"; }
        }

        public void Paint()
        {
            Painted = true;
            flat = Draw(1);
            InvalidateVisual();
        }

        public void Lift(bool on)
        {
            if (on && !up)
            {
                up = true;
                InvalidateVisual();
            }
            lift.To(on ? 1 : 0);
        }

        void Pose(double k)
        {
            if (k == 0 && up)
            {
                up = false;
                raised = null;
                InvalidateVisual();
            }
            double size = up ? (1 + (Zoom - 1) * k) / Zoom : 1;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            pose.Matrix = new Matrix(size, 0, 0, size, ActualWidth / 2 * (1 - size), ActualHeight / 2 * (1 - size) - k * Math.Round(Rise * scale) / scale);
        }

        BitmapSource Draw(double zoom)
        {
            return CardArt.Cut(sprite, Sticker.Tier, blank, cell * zoom, Rim * zoom, Ring * zoom, VisualTreeHelper.GetDpi(this).DpiScaleX);
        }

        protected override void OnDpiChanged(DpiScale before, DpiScale now)
        {
            base.OnDpiChanged(before, now);
            flat = null;
            raised = null;
            InvalidateVisual();
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new FrameworkElementAutomationPeer(this);
        }

        protected override void OnRender(DrawingContext dc)
        {
            // 整格都能点。
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (!Painted) return;
            if (up && raised == null) raised = Draw(Zoom);
            if (!up && flat == null) flat = Draw(1);
            CardArt.DrawCentered(dc, up ? raised : flat, new Point(ActualWidth / 2, ActualHeight / 2), VisualTreeHelper.GetDpi(this).DpiScaleX);
        }
    }
}
