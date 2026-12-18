using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WinComp = Windows.UI.Composition;

namespace SessionBoard
{
    /// <summary>
    /// 一块玻璃，按 Tone UI 的浮层玻璃一层层画：形状外面的投影，半透明底色，从上往下的白色渐变，
    /// 跟着指针的高光，内容，最上面是 1px 描边、内侧淡白环、顶边高光和 135° 方向的亮边。
    /// 背景模糊不在这里：浮窗底下的模糊层按这些块的位置、圆角画出背后桌面的模糊（见 IGlassPlate）。
    /// 圆角可以随时改，浮窗工具条变形时用。
    /// </summary>
    sealed class Glass : Grid
    {
        readonly GlassSkin skin;
        readonly Grid shadowHost;
        readonly Border[] casters;
        readonly Border tint;
        readonly Border fill;
        readonly Border glint;
        readonly Border press;
        readonly RadialGradientBrush glintBrush;
        readonly RadialGradientBrush pressBrush;
        readonly Border line;
        readonly Border ring;
        readonly Border top;
        readonly Border rim;
        readonly LinearGradientBrush rimBrush;
        public readonly Border Content;
        double radius;
        bool clipContent;

        public Glass(GlassSkin skin, double radius)
        {
            this.skin = skin;

            // 投影只画在形状外面：玻璃是半透明的，底下压着投影源的话会透出一块灰。
            shadowHost = new Grid();
            shadowHost.IsHitTestVisible = false;
            casters = new Border[skin.Shadows.Length];
            for (int i = 0; i < casters.Length; i++)
            {
                ShadowSpec s = skin.Shadows[i];
                Border caster = new Border();
                caster.Background = Brushes.Black;
                // 往里收的这一截就是 CSS 的负扩散，再多收 1px，裁掉形状后边缘不会留下一圈黑边。
                caster.Margin = new Thickness(s.Spread + 1);
                // 玻璃自己不对齐整像素时（变形中的胶囊），投影照常对齐，和其他玻璃一样。
                caster.UseLayoutRounding = true;
                caster.Effect = Ui.Shadow(skin.ShadowColor, s.Opacity, s.Blur, s.Depth);
                casters[i] = caster;
                shadowHost.Children.Add(caster);
            }
            Children.Add(shadowHost);

            tint = new Border();
            tint.Background = skin.Background;
            Children.Add(tint);
            fill = new Border();
            fill.Background = skin.Fill;
            fill.IsHitTestVisible = false;
            Children.Add(fill);

            glintBrush = Spot(skin.Glint, skin.GlintRadius);
            glint = Layer(glintBrush);
            pressBrush = Spot(skin.PressGlow, skin.GlintRadius + 10);
            press = Layer(pressBrush);

            Content = new Border();
            Children.Add(Content);

            // 边上这几层不对齐整像素：1px 的线按小数位置画，跟着玻璃本身的位置走，不会和描边错开半个像素。
            Grid decor = new Grid();
            decor.UseLayoutRounding = false;
            decor.IsHitTestVisible = false;
            Children.Add(decor);
            line = Edge(decor, 0, skin.Border, new Thickness(1));
            ring = Edge(decor, 1, skin.InnerRing, new Thickness(1));
            top = Edge(decor, 1, skin.TopLine, new Thickness(0, 1, 0, 0));
            rimBrush = new LinearGradientBrush();
            rimBrush.MappingMode = BrushMappingMode.Absolute;
            rimBrush.GradientStops.Add(new GradientStop(skin.Spec, 0));
            rimBrush.GradientStops.Add(new GradientStop(skin.SpecMid, 0.34));
            rimBrush.GradientStops.Add(new GradientStop(Theme.Clear(skin.SpecMid), 0.54));
            rimBrush.GradientStops.Add(new GradientStop(skin.SpecBottom, 1));
            rim = Edge(decor, 1, rimBrush, new Thickness(1));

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

        Border Layer(Brush background)
        {
            Border b = new Border();
            b.Background = background;
            b.Opacity = 0;
            b.IsHitTestVisible = false;
            Children.Add(b);
            return b;
        }

        static Border Edge(Grid decor, double inset, Brush brush, Thickness thickness)
        {
            Border b = new Border();
            b.Margin = new Thickness(inset);
            b.BorderBrush = brush;
            b.BorderThickness = thickness;
            if (brush == null) b.Visibility = Visibility.Collapsed;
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
            set { shadowHost.Opacity = Math.Max(0, Math.Min(1, value)); }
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
            CornerRadius outer = new CornerRadius(r);
            CornerRadius inner = new CornerRadius(Math.Max(0, r - 1));
            foreach (Border b in casters) b.CornerRadius = new CornerRadius(Math.Max(0, r - b.Margin.Left));
            tint.CornerRadius = outer;
            fill.CornerRadius = outer;
            glint.CornerRadius = outer;
            press.CornerRadius = outer;
            line.CornerRadius = outer;
            ring.CornerRadius = inner;
            top.CornerRadius = inner;
            rim.CornerRadius = inner;
            Reshape();
        }

        void Reshape()
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double r = Math.Min(radius, Math.Min(w, h) / 2);
            shadowHost.Clip = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(-80, -80, w + 160, h + 160)),
                new RectangleGeometry(new Rect(0, 0, w, h), r, r));
            Content.Clip = clipContent ? new RectangleGeometry(new Rect(0, 0, w, h), r, r) : null;
            // CSS 的 135° 渐变：渐变线过中心、指向右下，长度让两个角正好落在 0% 和 100% 上。
            double iw = Math.Max(0, w - 2);
            double ih = Math.Max(0, h - 2);
            double half = (iw + ih) / 4;
            rimBrush.StartPoint = new Point(iw / 2 - half, ih / 2 - half);
            rimBrush.EndPoint = new Point(iw / 2 + half, ih / 2 + half);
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
