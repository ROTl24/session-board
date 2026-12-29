using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinComp = Windows.UI.Composition;

namespace SessionBoard
{
    /// <summary>
    /// 一块玻璃，从下往上：形状外面的投影，半透明底色，上沿淡出的柔光，点亮时的重点色，
    /// 跟着指针的高光，内容，最上面是一圈 1px 的细环。
    /// 背景模糊不在这里：浮窗底下的模糊层按这些块的位置、圆角画出背后桌面的模糊（见 IGlassPlate）。
    /// 圆角可以随时改，浮窗工具条变形时用。
    /// </summary>
    sealed class Glass : Grid
    {
        readonly GlassSkin skin;
        readonly GlassShadow shadow;
        readonly Border tint;
        readonly Border fill;
        readonly Border lamp;
        readonly Border glint;
        readonly Border press;
        readonly RadialGradientBrush glintBrush;
        readonly RadialGradientBrush pressBrush;
        readonly Border ring;
        readonly Border lampRing;
        public readonly Border Content;
        double radius;
        bool clipContent;

        public Glass(GlassSkin skin, double radius)
        {
            this.skin = skin;

            shadow = new GlassShadow(skin);
            Children.Add(shadow);

            tint = Layer(skin.Background, 1);
            tint.IsHitTestVisible = true;
            fill = Layer(skin.Fill, 1);
            lamp = Layer(skin.Lamp, 0);
            glintBrush = Spot(skin.Glint, skin.GlintRadius);
            glint = Layer(glintBrush, 0);
            pressBrush = Spot(skin.PressGlow, skin.GlintRadius + 10);
            press = Layer(pressBrush, 0);

            Content = new Border();
            Children.Add(Content);

            // 细环不对齐整像素：1px 的线按小数位置画，跟着玻璃本身的位置走。
            Grid decor = new Grid();
            decor.UseLayoutRounding = false;
            decor.IsHitTestVisible = false;
            Children.Add(decor);
            ring = Edge(decor, skin.Ring);
            lampRing = Edge(decor, skin.LampRing);
            lampRing.Opacity = 0;

            SizeChanged += delegate { Reshape(); };
            SetRadius(radius);
        }

        static RadialGradientBrush Spot(Color color, double size)
        {
            RadialGradientBrush b = new RadialGradientBrush();
            b.MappingMode = BrushMappingMode.Absolute;
            b.RadiusX = size;
            b.RadiusY = size;
            b.GradientStops.Add(new GradientStop(color, 0));
            b.GradientStops.Add(new GradientStop(Theme.Clear(color), 0.68));
            return b;
        }

        static void Tint(RadialGradientBrush spot, Color color)
        {
            spot.GradientStops[0].Color = color;
            spot.GradientStops[1].Color = Theme.Clear(color);
        }

        Border Layer(Brush background, double opacity)
        {
            Border b = new Border();
            b.Background = background;
            b.Opacity = opacity;
            b.IsHitTestVisible = false;
            Children.Add(b);
            return b;
        }

        static Border Edge(Grid decor, Brush brush)
        {
            Border b = new Border();
            b.BorderBrush = brush;
            b.BorderThickness = new Thickness(1);
            decor.Children.Add(b);
            return b;
        }

        public GlassSkin Skin
        {
            get { return skin; }
        }

        public double Radius
        {
            get { return radius; }
            set { if (value != radius) SetRadius(value); }
        }

        /// <summary>投影深浅，0 到 1。叠起时前面的卡片投影要淡，不然后面那张露出的边会被压成一道灰条。</summary>
        public double ShadowLevel
        {
            set { shadow.Level = Math.Max(0, Math.Min(1, value)); }
        }

        /// <summary>点亮的程度，0 到 1：盖上不透明的重点色，细环和高光跟着换。</summary>
        public double Lit
        {
            set
            {
                double t = Math.Max(0, Math.Min(1, value));
                lamp.Opacity = t;
                lampRing.Opacity = t;
                ring.Opacity = 1 - t;
                Tint(glintBrush, Ui.Mix(skin.Glint, skin.LampGlint, t));
                Tint(pressBrush, Ui.Mix(skin.PressGlow, skin.LampGlint, t));
            }
        }

        /// <summary>内容按圆角裁剪：胶囊变窄时，里面放不下的部分不露出去。</summary>
        public bool ClipContent
        {
            set
            {
                clipContent = value;
                Reshape();
            }
        }

        /// <summary>
        /// 指针在 trigger 上时，玻璃上跟着指针亮起一团柔光；按下时那一处更亮，松开后淡掉。
        /// trigger 一般是包着这块玻璃的按钮。
        /// </summary>
        public void Interactive(UIElement trigger)
        {
            trigger.MouseEnter += (sender, e) =>
            {
                Aim(e.GetPosition(this));
                Ui.FadeOpacity(glint, 1, 220);
            };
            trigger.MouseMove += (sender, e) => Aim(e.GetPosition(this));
            trigger.MouseLeave += delegate
            {
                Ui.FadeOpacity(glint, 0, 260);
                Ui.FadeOpacity(press, 0, 200);
            };
            trigger.PreviewMouseLeftButtonDown += (sender, e) =>
            {
                Aim(e.GetPosition(this));
                Ui.FadeOpacity(press, 1, 70);
            };
            trigger.PreviewMouseLeftButtonUp += delegate { Ui.FadeOpacity(press, 0, 240); };
        }

        /// <summary>离屏渲染用：直接画成指针停在 at 处的样子。</summary>
        public void ShowGlint(Point at)
        {
            Aim(at);
            Ui.SetOpacity(glint, 1);
        }

        void Aim(Point at)
        {
            glintBrush.Center = at;
            glintBrush.GradientOrigin = at;
            pressBrush.Center = at;
            pressBrush.GradientOrigin = at;
        }

        void SetRadius(double r)
        {
            radius = r;
            shadow.Radius = r;
            foreach (Border b in new[] { tint, fill, lamp, glint, press, ring, lampRing }) b.CornerRadius = new CornerRadius(r);
            Reshape();
        }

        void Reshape()
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double r = Math.Min(radius, Math.Min(w, h) / 2);
            Content.Clip = clipContent ? new RectangleGeometry(new Rect(0, 0, w, h), r, r) : null;
        }
    }

    /// <summary>
    /// 玻璃外面的投影。按玻璃的大小、圆角和屏幕缩放比例算成一张图，动画里每帧只贴图。
    /// 不用 DropShadowEffect：旁边有东西在动，它每帧都要重新模糊。展开六张卡片时一帧要模糊十几次，赶不上屏幕刷新。
    /// 图里挖掉了玻璃自己的形状：玻璃是半透明的，底下压着投影会透出一块灰。
    /// </summary>
    sealed class GlassShadow : FrameworkElement
    {
        sealed class Sheet
        {
            public GlassSkin Skin;
            public Size Size;
            public double Radius;
            public double Scale;
            public BitmapSource Image;
            /// <summary>这张图贴在哪（DIP，相对玻璃左上角）。</summary>
            public Rect Area;
        }

        /// <summary>最近算出的几张。卡片都一样大，共用一张；工具条收起、展开时每帧一个高度，旧的随后丢掉。</summary>
        static readonly List<Sheet> recent = new List<Sheet>();
        const int Keep = 6;
        /// <summary>够宽的玻璃，图的宽度取它的整数倍（DIP）：工具条变宽变窄时一直用同一张。</summary>
        const double Room = 160;

        readonly GlassSkin skin;
        /// <summary>左右两半各用一个画刷，图是同一张。</summary>
        readonly ImageBrush left = new ImageBrush { ViewportUnits = BrushMappingMode.Absolute };
        readonly ImageBrush right = new ImageBrush { ViewportUnits = BrushMappingMode.Absolute };
        double radius;

        public GlassShadow(GlassSkin skin)
        {
            this.skin = skin;
            // 贴图不插值：在处理器上画，插值要慢五倍，展开卡片时一大半时间花在这里。停稳的玻璃对齐整像素，画出来一样；
            // 动的时候投影最多偏半个像素，它本来就是糊的，看不出来。
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            // 左右两半接着的地方不抗锯齿：落在半个像素上时，两边各画半透明的一列，会叠出一条浅线。
            RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
            IsHitTestVisible = false;
        }

        /// <summary>玻璃的圆角。</summary>
        public double Radius
        {
            set
            {
                if (value == radius) return;
                radius = value;
                InvalidateVisual();
            }
        }

        /// <summary>深浅，0 到 1。改的是画刷的透明度，不用为它多垫一层。</summary>
        public double Level
        {
            set { left.Opacity = right.Opacity = value; }
        }

        protected override void OnDpiChanged(DpiScale before, DpiScale now)
        {
            base.OnDpiChanged(before, now);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = RenderSize.Width;
            double height = RenderSize.Height;
            if (skin.Shadows.Length == 0 || width <= 0 || height <= 0) return;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            // 离两头够远的地方，投影每一列都一样。玻璃比这宽，就从宽一些的图的两头各取一半，不用每个宽度算一张。
            double ends = 2 * skin.Shadows.Max(s => Math.Max(radius, Inset(s)) + Blur.Tail * s.Blur / 3);
            Size size = new Size(width < ends ? width : Math.Ceiling(Math.Ceiling(width / Room) * Room * scale) / scale, height);
            Sheet sheet = recent.Find(x => x.Skin == skin && x.Size == size && x.Radius == radius && x.Scale == scale);
            if (sheet == null) sheet = Draw(skin, size, radius, scale);
            else recent.Remove(sheet);
            recent.Insert(0, sheet);
            if (recent.Count > Keep) recent.RemoveAt(Keep);
            left.ImageSource = right.ImageSource = sheet.Image;
            Rect area = sheet.Area;
            double middle = Math.Round(width * scale / 2) / scale;
            double spare = Math.Round((size.Width - width) * scale) / scale;
            left.Viewport = area;
            right.Viewport = Rect.Offset(area, -spare, 0);
            dc.DrawRectangle(left, null, new Rect(area.TopLeft, new Point(middle, area.Bottom)));
            dc.DrawRectangle(right, null, new Rect(new Point(middle, area.Top), right.Viewport.BottomRight));
        }

        static Sheet Draw(GlassSkin skin, Size size, double radius, double scale)
        {
            double w = size.Width * scale;
            double h = size.Height * scale;
            double r = Math.Min(radius * scale, Math.Min(w, h) / 2);
            // 投影超出玻璃多远：左右、上、下各取最远的那一层，对齐整像素。
            double beside = 0, above = 0, below = 0;
            foreach (ShadowSpec s in skin.Shadows)
            {
                double reach = s.Blur - Inset(s);
                beside = Math.Max(beside, reach);
                above = Math.Max(above, reach - s.Depth);
                below = Math.Max(below, reach + s.Depth);
            }
            int left = (int)Math.Ceiling(beside * scale);
            int top = (int)Math.Ceiling(above * scale);
            int columns = (int)Math.Ceiling(w) + 2 * left;
            int rows = (int)Math.Ceiling(h) + top + (int)Math.Ceiling(below * scale);
            Blur[] blurs = skin.Shadows.Select(s =>
            {
                double inset = Inset(s) * scale;
                Rect source = new Rect(left + inset, top + inset + s.Depth * scale, Math.Max(0, w - 2 * inset), Math.Max(0, h - 2 * inset));
                return new Blur(source, Math.Max(0, r - inset), s.Blur * scale / 3, s.Opacity, columns);
            }).ToArray();

            Color c = skin.ShadowColor;
            int[] pixels = new int[columns * rows];
            // 这一行每个像素还透过多少光：几层投影叠在一起是相乘。
            double[] clear = new double[columns];
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < columns; x++) clear[x] = 1;
                foreach (Blur blur in blurs) blur.Darken(clear, y + 0.5);
                for (int x = 0; x < columns; x++)
                {
                    double a = (1 - clear[x]) * (1 - Cover(x + 0.5 - left, y + 0.5 - top, w, h, r));
                    pixels[y * columns + x] = (int)(a * 255 + 0.5) << 24 | (int)(a * c.R + 0.5) << 16 | (int)(a * c.G + 0.5) << 8 | (int)(a * c.B + 0.5);
                }
            }
            Sheet sheet = new Sheet();
            sheet.Skin = skin;
            sheet.Size = size;
            sheet.Radius = radius;
            sheet.Scale = scale;
            sheet.Image = BitmapSource.Create(columns, rows, 96, 96, PixelFormats.Pbgra32, null, pixels, columns * 4);
            sheet.Image.Freeze();
            sheet.Area = new Rect(-left / scale, -top / scale, columns / scale, rows / scale);
            return sheet;
        }

        /// <summary>投影源比玻璃四边各小多少：CSS 的负扩散，再多收 1px，玻璃边上不会留下一圈黑边。</summary>
        static double Inset(ShadowSpec s)
        {
            return s.Spread + 1;
        }

        /// <summary>以 (x, y) 为中心的那个像素被 w×h、圆角 r 的玻璃盖住多少。</summary>
        static double Cover(double x, double y, double w, double h, double r)
        {
            double dx = Math.Abs(x - w / 2) - (w / 2 - r);
            double dy = Math.Abs(y - h / 2) - (h / 2 - r);
            double outside = dx > 0 && dy > 0 ? Math.Sqrt(dx * dx + dy * dy) - r : Math.Max(dx, dy) - r;
            return Math.Max(0, Math.Min(1, 0.5 - outside));
        }

        /// <summary>
        /// 一层投影：圆角矩形按高斯分布模糊开。σ 取模糊半径的三分之一，和 DropShadowEffect 画出来的一样。
        /// 矩形的高斯模糊可以横竖分开算。圆角按高度切成薄片，上下对称的两片是一个窄一点的矩形的两截；
        /// 中间的直边是最后一片。一个像素的浓度就是各片“横向 × 纵向”加起来，要算多少和模糊半径无关。
        /// </summary>
        sealed class Blur
        {
            /// <summary>标准正态分布的累积函数，从 -Tail 到 Tail，每 1 分成 Steps 格。</summary>
            public const int Tail = 4;
            const int Steps = 128;
            static readonly double[] phi = Cumulative();

            readonly Rect source;
            readonly double r;
            readonly double sigma;
            readonly double opacity;
            readonly int slices;
            /// <summary>每一片在每一列上的横向浓度。</summary>
            readonly double[][] across;
            readonly double[] sum;

            public Blur(Rect source, double radius, double sigma, double opacity, int columns)
            {
                this.source = source;
                this.sigma = sigma;
                this.opacity = opacity;
                r = Math.Min(radius, Math.Min(source.Width, source.Height) / 2);
                // 薄片比 σ 薄得多，再细也看不出差别。
                slices = (int)Math.Ceiling(3 * r / sigma);
                sum = new double[columns];
                across = new double[slices + 1][];
                for (int i = 0; i <= slices; i++)
                {
                    // 圆弧在这一片里平均往里缩多少。
                    double indent = i < slices ? r - (Arc(r - Edge(i)) - Arc(r - Edge(i + 1))) / (Edge(i + 1) - Edge(i)) : 0;
                    across[i] = new double[columns];
                    for (int x = 0; x < columns; x++) across[i][x] = Between(x + 0.5, source.Left + indent, source.Right - indent);
                }
            }

            /// <summary>第 i 片的外沿离上下边多远。</summary>
            double Edge(int i)
            {
                return slices == 0 ? 0 : i * r / slices;
            }

            /// <summary>圆从圆心到高度 t 之间的半边面积。</summary>
            double Arc(double t)
            {
                return (t * Math.Sqrt(Math.Max(0, r * r - t * t)) + r * r * Math.Asin(Math.Min(1, t / r))) / 2;
            }

            /// <summary>把这一层叠进中心高度是 y 的那一行。</summary>
            public void Darken(double[] clear, double y)
            {
                Array.Clear(sum, 0, sum.Length);
                for (int i = 0; i <= slices; i++)
                {
                    double down = i < slices
                        ? Between(y, source.Top + Edge(i), source.Top + Edge(i + 1)) + Between(y, source.Bottom - Edge(i + 1), source.Bottom - Edge(i))
                        : Between(y, source.Top + r, source.Bottom - r);
                    if (down < 0.0002) continue;
                    double[] row = across[i];
                    for (int x = 0; x < sum.Length; x++) sum[x] += down * row[x];
                }
                for (int x = 0; x < sum.Length; x++) clear[x] *= 1 - opacity * sum[x];
            }

            /// <summary>高斯分布以 at 为中心时，落在 from 到 to 之间的比例。</summary>
            double Between(double at, double from, double to)
            {
                return Phi((to - at) / sigma) - Phi((from - at) / sigma);
            }

            static double Phi(double x)
            {
                double at = (x + Tail) * Steps;
                if (at <= 0) return 0;
                int i = (int)at;
                return i >= phi.Length - 1 ? 1 : phi[i] + (phi[i + 1] - phi[i]) * (at - i);
            }

            static double[] Cumulative()
            {
                double[] table = new double[2 * Tail * Steps + 1];
                for (int i = 1; i < table.Length; i++)
                {
                    double x = (i - 0.5) / Steps - Tail;
                    table[i] = table[i - 1] + Math.Exp(-x * x / 2);
                }
                double total = table[table.Length - 1];
                for (int i = 0; i < table.Length; i++) table[i] /= total;
                return table;
            }
        }
    }

    /// <summary>浮窗里的一块玻璃：相对浮窗左上角的位置（DIP）、圆角，和模糊层在这块上画出的不透明度。</summary>
    struct GlassShape
    {
        public Rect Bounds;
        public double Radius;
        public double Opacity;
    }

    /// <summary>
    /// 浮窗玻璃背后的模糊层。
    /// 浮窗是透明分层窗口，系统给它的模糊只能铺满整个窗口矩形，不能只铺在玻璃块上；
    /// 所以另开一个普通窗口排在浮窗正下方（浮窗归它所有），只在玻璃块的位置画出背后桌面的模糊。
    /// 浮窗自己画着色、高光、描边和文字。
    /// </summary>
    interface IGlassPlate
    {
        Window Window { get; }
        IntPtr Handle { get; }

        /// <summary>按浮窗当前的玻璃块重画模糊层。scale 是 DIP 到物理像素的倍数。</summary>
        void Update(IList<GlassShape> shapes, double scale);
    }

    static class GlassPlates
    {
        /// <summary>建不出来（系统太旧、缺组件）时返回 null，并给出原因；浮窗退回不透明的玻璃。</summary>
        public static IGlassPlate TryCreate(out string error)
        {
            error = null;
            try
            {
                return Create();
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return null;
            }
        }

        // 单独一个方法：缺少 Windows.UI.Composition 时，类型加载失败发生在这里，能被上面接住。
        [MethodImpl(MethodImplOptions.NoInlining)]
        static IGlassPlate Create()
        {
            return new CompositionPlate();
        }
    }

    /// <summary>用 Windows.UI.Composition 的宿主背景画刷实现的模糊层，圆角是抗锯齿的，任意半径。</summary>
    sealed class CompositionPlate : IGlassPlate
    {
        sealed class Pane
        {
            public WinComp.SpriteVisual Visual;
            public WinComp.CompositionRoundedRectangleGeometry Shape;
            // 上次设下去的值。没变的不再设：每设一次合成器就要提交一次，系统也要为它多合成一帧。
            public bool Shown;
            public Vector3 Offset;
            public Vector2 Size;
            public float Radius = -1;
            public float Opacity = -1;
        }

        readonly Window window;
        readonly IntPtr hwnd;
        readonly WinComp.Compositor compositor;
        readonly WinComp.CompositionTarget target;
        readonly WinComp.ContainerVisual root;
        readonly WinComp.CompositionBrush backdrop;
        readonly List<Pane> panes = new List<Pane>();
        string region = "";

        public CompositionPlate()
        {
            window = new Window();
            window.Title = "会话看板浮窗玻璃";
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.Topmost = true;
            window.Focusable = false;
            window.Background = Brushes.Transparent;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -32000;
            window.Top = -32000;
            window.Width = 1;
            window.Height = 1;
            hwnd = new WindowInteropHelper(window).EnsureHandle();
            if (!Native.PrepareGlassPlate(hwnd))
            {
                window.Close();
                throw new NotSupportedException("系统不支持宿主背景模糊（Windows 11 起才有）");
            }

            compositor = Composition.Compositor;
            target = Composition.Attach(hwnd, false);
            root = compositor.CreateContainerVisual();
            target.Root = root;
            backdrop = compositor.CreateHostBackdropBrush();
        }

        public Window Window
        {
            get { return window; }
        }

        public IntPtr Handle
        {
            get { return hwnd; }
        }

        Pane NewPane()
        {
            Pane pane = new Pane();
            pane.Visual = compositor.CreateSpriteVisual();
            pane.Visual.Brush = backdrop;
            pane.Shape = compositor.CreateRoundedRectangleGeometry();
            pane.Visual.Clip = compositor.CreateGeometricClip(pane.Shape);
            root.Children.InsertAtTop(pane.Visual);
            return pane;
        }

        public void Update(IList<GlassShape> shapes, double scale)
        {
            while (panes.Count < shapes.Count) panes.Add(NewPane());
            Native.NativeRect[] rects = new Native.NativeRect[shapes.Count];
            StringBuilder signature = new StringBuilder();
            for (int i = 0; i < panes.Count; i++)
            {
                Pane pane = panes[i];
                if (i >= shapes.Count)
                {
                    if (pane.Shown)
                    {
                        pane.Shown = false;
                        pane.Visual.IsVisible = false;
                    }
                    continue;
                }
                GlassShape s = shapes[i];
                float x = (float)(s.Bounds.X * scale);
                float y = (float)(s.Bounds.Y * scale);
                float w = (float)(s.Bounds.Width * scale);
                float h = (float)(s.Bounds.Height * scale);
                float r = (float)Math.Min(s.Radius * scale, Math.Min(w, h) / 2);
                float opacity = (float)Math.Max(0, Math.Min(1, s.Opacity));
                Vector3 offset = new Vector3(x, y, 0);
                Vector2 size = new Vector2(w, h);
                if (!pane.Shown)
                {
                    pane.Shown = true;
                    pane.Visual.IsVisible = true;
                }
                if (offset != pane.Offset)
                {
                    pane.Offset = offset;
                    pane.Visual.Offset = offset;
                }
                if (size != pane.Size)
                {
                    pane.Size = size;
                    pane.Visual.Size = size;
                    pane.Shape.Size = size;
                }
                if (r != pane.Radius)
                {
                    pane.Radius = r;
                    pane.Shape.CornerRadius = new Vector2(r, r);
                }
                if (opacity != pane.Opacity)
                {
                    pane.Opacity = opacity;
                    pane.Visual.Opacity = opacity;
                }

                // 窗口区域只要盖住玻璃块（多留 1 像素），区域外的点击直接穿到后面的窗口。
                Native.NativeRect rect = new Native.NativeRect();
                rect.Left = (int)Math.Floor(x) - 1;
                rect.Top = (int)Math.Floor(y) - 1;
                rect.Right = (int)Math.Ceiling(x + w) + 1;
                rect.Bottom = (int)Math.Ceiling(y + h) + 1;
                rects[i] = rect;
                signature.Append(rect.Left).Append(',').Append(rect.Top).Append(',').Append(rect.Right).Append(',').Append(rect.Bottom).Append(';');
            }
            string next = signature.ToString();
            if (next == region) return;
            region = next;
            Native.SetRegion(hwnd, rects);
        }
    }
}
