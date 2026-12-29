using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SessionBoard
{
    /// <summary>两边窗口共用的小部件：文字、图标、状态符号、悬停效果、菜单和提示框。</summary>
    static class Ui
    {
        public static readonly FontFamily Font = new FontFamily("Segoe UI, Microsoft YaHei UI");
        /// <summary>仪表上的数字：系统自带的 DIN 字体，和汽车表盘上的一样。</summary>
        public static readonly FontFamily Figures = new FontFamily("Bahnschrift, Segoe UI");

        /// <summary>
        /// 火花：从中心出发的 11 道光，角度和长短都略有出入，像 Claude 的标志那样是手画出来的。
        /// 画的尺寸用奇数（15、17），中心落在像素正中，小到 15px 每一道仍然分得开。
        /// </summary>
        public const string SparkPath = "M12 12L12.73 1.63M12 12L17.53 4.40M12 12L21.68 7.69M12 12L21.53 13.17M12 12L19.70 18.69M12 12L14.75 20.99M12 12L9.80 22.37M12 12L4.95 18.81M12 12L1.76 13.81M12 12L3.22 8.63M12 12L6.44 3.45";
        public const string StarSmall = "M8 1.2l2.1 4.3 4.7.7-3.4 3.3.8 4.7L8 12l-4.2 2.2.8-4.7L1.2 6.2l4.7-.7z";
        public const string StarTool = "M8 1.8l1.9 3.9 4.3.6-3.1 3 .7 4.3L8 11.6l-3.8 2 .7-4.3-3.1-3 4.3-.6z";
        public const string Cross = "M6 6l12 12M18 6L6 18";

        // 各工具的标记，按 24×24 的 viewBox 画；Claude 的就是火花。
        const string CodexMark = "M22.2819 9.8211a5.9847 5.9847 0 0 0-.5157-4.9108 6.0462 6.0462 0 0 0-6.5098-2.9A6.0651 6.0651 0 0 0 4.9807 4.1818a5.9847 5.9847 0 0 0-3.9977 2.9 6.0462 6.0462 0 0 0 .7427 7.0966 5.98 5.98 0 0 0 .511 4.9107 6.051 6.051 0 0 0 6.5146 2.9001A5.9847 5.9847 0 0 0 13.2599 24a6.0557 6.0557 0 0 0 5.7718-4.2058 5.9894 5.9894 0 0 0 3.9977-2.9001 6.0557 6.0557 0 0 0-.7475-7.0729zm-9.022 12.6081a4.4755 4.4755 0 0 1-2.8764-1.0408l.1419-.0804 4.7783-2.7582a.7948.7948 0 0 0 .3927-.6813v-6.7369l2.02 1.1686a.071.071 0 0 1 .038.052v5.5826a4.504 4.504 0 0 1-4.4945 4.4944zm-9.6607-4.1254a4.4708 4.4708 0 0 1-.5346-3.0137l.142.0852 4.783 2.7582a.7712.7712 0 0 0 .7806 0l5.8428-3.3685v2.3324a.0804.0804 0 0 1-.0332.0615L9.74 19.9502a4.4992 4.4992 0 0 1-6.1408-1.6464zM2.3408 7.8956a4.485 4.485 0 0 1 2.3655-1.9728V11.6a.7664.7664 0 0 0 .3879.6765l5.8144 3.3543-2.0201 1.1685a.0757.0757 0 0 1-.071 0l-4.8303-2.7865A4.504 4.504 0 0 1 2.3408 7.872zm16.5963 3.8558L13.1038 8.364 15.1192 7.2a.0757.0757 0 0 1 .071 0l4.8303 2.7913a4.4944 4.4944 0 0 1-.6765 8.1042v-5.6772a.79.79 0 0 0-.407-.667zm2.0107-3.0231l-.142-.0852-4.7735-2.7818a.7759.7759 0 0 0-.7854 0L9.409 9.2297V6.8974a.0662.0662 0 0 1 .0284-.0615l4.8303-2.7866a4.4992 4.4992 0 0 1 6.6802 4.66zM8.3065 12.863l-2.02-1.1638a.0804.0804 0 0 1-.038-.0567V6.0742a4.4992 4.4992 0 0 1 7.3757-3.4537l-.142.0805L8.704 5.459a.7948.7948 0 0 0-.3927.6813zm1.0976-2.3654l2.602-1.4998 2.6069 1.4998v2.9994l-2.5974 1.4997-2.6067-1.4997Z";
        const string AntigravityMark = "M3.4 20.4C7.6 20.4 7.7 4.4 12 4.4S16.4 20.4 20.6 20.4";
        const string OpenCodeMark = "M4.5 2.5h15v19h-15zM8.4 6.4v11.2h7.2V6.4z";
        const string T3Mark = "M2 6.2h10v3H8.7v9.6H5.3V9.2H2zM13.2 6.2h8.8v2.4l-3 3.3c2.1.4 3.4 1.7 3.4 3.5 0 2.2-1.9 3.7-4.7 3.7-1.7 0-3.3-.5-4.4-1.3l1.2-2.5c.9.6 2 1 3.1 1 1.1 0 1.7-.4 1.7-1.1s-.6-1.1-1.8-1.1h-1.6v-2l2.4-2.8h-5.1z";

        // 状态符号按 16×16 的 viewBox 画。
        const string MarkFailed = "M5.8 5.8l4.4 4.4M10.2 5.8l-4.4 4.4";
        const string MarkCheck = "M3.3 8.5l3 3 6.4-6.6";

        static ControlTemplate bareButton;
        static readonly ConditionalWeakTable<Palette, MenuLook> menuLooks = new ConditionalWeakTable<Palette, MenuLook>();

        /// <summary>一套配色下右键菜单的外观，建一次反复用；换了深浅色，旧的跟着旧配色一起回收。</summary>
        sealed class MenuLook
        {
            public ControlTemplate Menu;
            public Style Item;
            /// <summary>一行里有好几样能点的：指针移上去时整行不变色。</summary>
            public ControlTemplate Plain;
            public ControlTemplate Divider;
            public Brush Check;
        }

        public static TextBlock Text(string text, double size, Brush color, FontWeight weight)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = size;
            t.Foreground = color;
            t.FontWeight = weight;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.TextWrapping = TextWrapping.NoWrap;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        public static TextBlock Numeric(string text, double size, Brush color)
        {
            TextBlock t = Text(text, size, color, FontWeights.Normal);
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            t.TextTrimming = TextTrimming.None;
            return t;
        }

        /// <summary>仪表盘上的数字。每个数字一样宽，读数一直在变也不左右跳。</summary>
        public static TextBlock Figure(string text, double size, Brush color)
        {
            TextBlock t = Text(text, size, color, FontWeights.SemiBold);
            t.FontFamily = Figures;
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            t.TextTrimming = TextTrimming.None;
            return t;
        }

        /// <summary>把 figure 换成一个 token 数：“2.87 亿”的数字照旧，“亿”换成正文的字体，小一号、浅一点。</summary>
        public static void ShowTokens(TextBlock figure, long tokens, double unitSize, Brush unitInk)
        {
            string digits, scale;
            TokenText.Split(tokens, out digits, out scale);
            figure.Inlines.Clear();
            figure.Inlines.Add(new Run(digits));
            if (scale.Length > 0) figure.Inlines.Add(new Run(" " + scale) { FontFamily = Font, FontSize = unitSize, FontWeight = FontWeights.Normal, Foreground = unitInk });
        }

        /// <summary>
        /// 在 OnRender 里写一个短标签，竖着以 anchor 居中，横着从 anchor 开始（align 是 0）或者以它居中（0.5）；起点落在整像素上。
        /// </summary>
        public static void DrawLabel(DrawingContext dc, Visual owner, string text, Typeface face, double size, Brush ink, Point anchor, double align)
        {
            double dpi = VisualTreeHelper.GetDpi(owner).PixelsPerDip;
            FormattedText label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, ink, null, TextFormattingMode.Display, dpi);
            dc.DrawText(label, new Point(Math.Round((anchor.X - label.Width * align) * dpi) / dpi, Math.Round((anchor.Y - label.Height / 2) * dpi) / dpi));
        }

        /// <summary>固定行高：中文和英文的字体行高不同，不固定的话换一段内容，这一行就上下跳一两个像素。</summary>
        public static void LineHeight(TextBlock text, double height)
        {
            text.LineHeight = height;
            text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        }

        public static GlyphPart Line(Geometry geometry, Brush stroke, double width)
        {
            GlyphPart part = new GlyphPart(geometry, width);
            part.Stroke = stroke;
            return part;
        }

        public static GlyphPart Line(string data, Brush stroke, double width)
        {
            return Line(Geometry.Parse(data), stroke, width);
        }

        public static GlyphPart Fill(Geometry geometry, Brush fill)
        {
            GlyphPart part = new GlyphPart(geometry, 0);
            part.Fill = fill;
            return part;
        }

        public static Geometry RoundRect(double x, double y, double w, double h, double r)
        {
            return new RectangleGeometry(new Rect(x, y, w, h), r, r);
        }

        /// <summary>把按 SVG viewBox 画的图形缩放到指定像素尺寸，线宽一起缩放，并对齐到屏幕像素（见 GlyphView）。</summary>
        public static FrameworkElement Glyph(double box, double size, params GlyphPart[] parts)
        {
            return new GlyphView(size / box, size, parts);
        }

        public static FrameworkElement Spark(Brush color, double size)
        {
            // 小于 15px 时线细一点，11 道光才分得开。
            FrameworkElement glyph = Glyph(24, size, Line(SparkPath, color, size < 15 ? 1.7 : 2.1));
            glyph.UseLayoutRounding = true;
            return glyph;
        }

        /// <summary>工具的标记。会话行里的都用字的颜色，不用各家自己的：界面上只有在等你的会话是重点色。</summary>
        public static FrameworkElement Mark(Tool tool, Brush color, double size)
        {
            if (tool == Tool.Claude) return Spark(color, size);
            FrameworkElement glyph = Glyph(24, size, tool == Tool.Antigravity ? Line(AntigravityMark, color, 3.8)
                : Fill(Geometry.Parse(tool == Tool.Codex ? CodexMark : tool == Tool.OpenCode ? OpenCodeMark : T3Mark), color));
            glyph.UseLayoutRounding = true;
            return glyph;
        }

        public static FrameworkElement SmallStar(Brush color)
        {
            return Glyph(16, 10, Fill(Geometry.Parse(StarSmall), color));
        }

        /// <summary>
        /// 会话状态的符号：在等你的是压在重点色上的工具标记，出错是实心的红圈，做完了是一个对勾，
        /// 运行中是转圈。停下的不画。
        /// </summary>
        public static FrameworkElement Status(Row row, bool wasRunning, Palette p, bool island)
        {
            switch (row.Group)
            {
                case Group.Waiting: return Mark(row.Tool, Theme.Solid(p.Ink), 17);
                case Group.Failed:
                    return Glyph(16, 17,
                        Fill(new EllipseGeometry(new Point(8, 8), 7, 7), Theme.Solid(p.Failed)),
                        Line(MarkFailed, Theme.Solid(p.BadgeInk), 1.7));
                case Group.Done: return Check(Theme.Solid(p.Done));
                case Group.Running: return wasRunning ? StaleClock(p.Text2) : new Spinner(p.Spin, p.SpinTrack, island);
                default: return null;
            }
        }

        public static FrameworkElement Check(Brush color)
        {
            return Glyph(16, 17, Line(MarkCheck, color, 1.9));
        }

        /// <summary>数据停了：一个空心的钟。</summary>
        public static FrameworkElement StaleClock(Brush color)
        {
            return Glyph(16, 17,
                Line(new EllipseGeometry(new Point(8, 8), 6.4, 6.4), color, 1.4),
                Line("M8 4.8V8l2.2 1.4", color, 1.4));
        }

        /// <summary>只显示内容的按钮：保留按下、松开才触发的点击语义，不带系统外观。</summary>
        public static Button Bare(UIElement content)
        {
            if (bareButton == null)
            {
                bareButton = new ControlTemplate(typeof(Button));
                bareButton.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
                bareButton.Seal();
            }
            Button b = new Button();
            b.Template = bareButton;
            b.Content = content;
            b.Focusable = false;
            b.Cursor = Cursors.Hand;
            // 读屏软件念的名字：只有图标的按钮用它的提示文字，写着字的另外指定。
            b.SetBinding(AutomationProperties.NameProperty, new Binding("ToolTip") { RelativeSource = RelativeSource.Self });
            return b;
        }

        // 淡入淡出也走帧时钟（Tween），不用 WPF 的属性动画：WPF 的动画一启动，它就改按自己的节拍出帧，
        // 同时在动的弹簧隔一帧才显示一次。每个画刷、每个元素各有一个 Tween，新的淡入淡出从现在的值接着走。

        sealed class ColorFade
        {
            public Color From;
            public Color To;
            public Tween Tween;
        }

        sealed class OpacityFade
        {
            public double From;
            public double To;
            /// <summary>全程里真正在淡的那一段占多少，前面是等着的。</summary>
            public double Share;
            public Action Done;
            public Tween Tween;
        }

        static readonly ConditionalWeakTable<SolidColorBrush, ColorFade> colorFades
            = new ConditionalWeakTable<SolidColorBrush, ColorFade>();
        static readonly ConditionalWeakTable<UIElement, OpacityFade> opacityFades
            = new ConditionalWeakTable<UIElement, OpacityFade>();

        /// <summary>先快后慢（三次方缓出）。</summary>
        public static double EaseOut(double t)
        {
            double r = 1 - t;
            return 1 - r * r * r;
        }

        /// <summary>两种颜色之间、离 a 有 t（0 到 1）那么远的颜色。</summary>
        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb(
                (byte)Math.Round(a.A + (b.A - a.A) * t),
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static void FadeColor(SolidColorBrush brush, Color to, double ms)
        {
            ColorFade fade = colorFades.GetValue(brush, b =>
            {
                ColorFade f = new ColorFade();
                f.Tween = new Tween(t => b.Color = Mix(f.From, f.To, EaseOut(t)));
                return f;
            });
            // 已经是这个颜色，或者正在变成它：不用从头再来一遍。
            if (ms > 0 && (fade.Tween.IsRunning ? fade.To : brush.Color) == to) return;
            fade.From = brush.Color;
            fade.To = to;
            fade.Tween.Play(ms);
        }

        public static void FadeOpacity(UIElement el, double to, double ms)
        {
            FadeOpacity(el, to, ms, 0, null);
        }

        /// <summary>晚 delay 毫秒开始的淡入淡出；done 在淡完时调用（被新的淡入淡出接替时不调用）。</summary>
        public static void FadeOpacity(UIElement el, double to, double ms, double delay, Action done)
        {
            OpacityFade fade = opacityFades.GetValue(el, e =>
            {
                OpacityFade f = new OpacityFade();
                f.Tween = new Tween(t => e.Opacity = f.From + (f.To - f.From) * EaseOut(Math.Max(0, 1 - (1 - t) / f.Share)));
                f.Tween.Done += delegate { if (f.Done != null) f.Done(); };
                return f;
            });
            fade.Done = done;
            bool there = el.Opacity == to;
            if (there && !fade.Tween.IsRunning)
            {
                // 界面没有变，不用通知。
                if (done != null) done();
                return;
            }
            if (ms > 0 && fade.Tween.IsRunning && fade.To == to) return;
            fade.From = el.Opacity;
            fade.To = to;
            fade.Share = ms > 0 ? ms / (delay + ms) : 1;
            // 已经是这个值：直接算淡完。
            fade.Tween.Play(there ? 0 : delay + ms);
        }

        /// <summary>直接改不透明度：正在淡入淡出的就地停下。</summary>
        public static void SetOpacity(UIElement el, double value)
        {
            OpacityFade fade;
            if (opacityFades.TryGetValue(el, out fade)) fade.Tween.Stop();
            el.Opacity = value;
        }

        /// <summary>淡入或淡出。淡完的隐藏起来，位置还留着：看不见的不接鼠标，里面的动画也不空转。</summary>
        public static void Show(UIElement el, bool on, bool animate)
        {
            if (on) el.Visibility = Visibility.Visible;
            double to = on ? 1 : 0;
            if (animate && !Spring.Instant)
            {
                FadeOpacity(el, to, 220, 0, on ? null : (Action)delegate { if (el.Opacity < 0.01) el.Visibility = Visibility.Hidden; });
                return;
            }
            SetOpacity(el, to);
            if (!on) el.Visibility = Visibility.Hidden;
        }

        /// <summary>悬停时叠上一层颜色，按下时更深。trigger 是接收鼠标的元素，surface 是变色的那层。</summary>
        public static void Hover(UIElement trigger, Border surface, Color hover, Color press)
        {
            SolidColorBrush fill = new SolidColorBrush(Theme.Clear(hover));
            surface.Background = fill;
            trigger.MouseEnter += delegate { FadeColor(fill, hover, 140); };
            trigger.MouseLeave += delegate { FadeColor(fill, Theme.Clear(hover), 180); };
            trigger.PreviewMouseLeftButtonDown += delegate { FadeColor(fill, press, 60); };
            trigger.PreviewMouseLeftButtonUp += delegate
            {
                FadeColor(fill, trigger.IsMouseOver ? hover : Theme.Clear(hover), 140);
            };
        }

        /// <summary>按下时缩到 0.97，松开弹回；反馈出现在按下的那一刻。</summary>
        public static void Pressable(UIElement el)
        {
            ScaleTransform scale = new ScaleTransform(1, 1);
            el.RenderTransform = scale;
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            Spring spring = new Spring(1, 0.18, 1.0, v => { scale.ScaleX = v; scale.ScaleY = v; });
            el.PreviewMouseLeftButtonDown += delegate { spring.To(0.97); };
            el.PreviewMouseLeftButtonUp += delegate { spring.To(1); };
            el.MouseLeave += delegate { spring.To(1); };
        }

        public static DropShadowEffect Shadow(Color color, double opacity, double blur, double depth)
        {
            DropShadowEffect fx = new DropShadowEffect();
            fx.Color = color;
            fx.Opacity = opacity;
            fx.BlurRadius = blur;
            fx.ShadowDepth = depth;
            fx.Direction = 270;
            fx.RenderingBias = RenderingBias.Performance;
            return fx;
        }

        /// <summary>
        /// 右键菜单，和浮窗是同一种玻璃；弹出菜单底下没有背景模糊，所以底色不透明。
        /// </summary>
        public static ContextMenu Menu(Palette p)
        {
            MenuLook look = Look(p);
            ContextMenu menu = new ContextMenu();
            menu.Template = look.Menu;
            menu.HasDropShadow = false;
            menu.Foreground = p.Text;
            menu.FontFamily = Font;
            menu.FontSize = 13;
            menu.HorizontalOffset = PopupShift;
            menu.VerticalOffset = -PopupMargin.Top;
            TextOptions.SetTextFormattingMode(menu, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(menu, TextRenderingMode.Grayscale);
            menu.Resources.Add(typeof(MenuItem), look.Item);
            return menu;
        }

        /// <summary>弹出来的玻璃四周留给投影的边。</summary>
        public static readonly Thickness PopupMargin = new Thickness(14, 6, 14, 26);

        /// <summary>
        /// 弹出来的玻璃横着往回挪多少，让看得见的那个角落在指针处。平时它在指针右边，往左挪；
        /// 系统设成惯用右手（平板电脑设置）时 WPF 把它放在指针左边，往右挪。
        /// </summary>
        static double PopupShift
        {
            get { return SystemParameters.MenuDropAlignment ? PopupMargin.Right : -PopupMargin.Left; }
        }

        /// <summary>弹出来的一块玻璃，里面放 content：右键菜单和提示框用。</summary>
        static ControlTemplate GlassPopup(Palette p, Type control, double radius, Thickness padding, FrameworkElementFactory content)
        {
            GlassSkin skin = Theme.Glass(p, Clarity.Regular, false).Floating;
            FrameworkElementFactory frame = new FrameworkElementFactory(typeof(Grid));
            frame.SetValue(FrameworkElement.MarginProperty, PopupMargin);
            foreach (ShadowSpec spec in skin.Shadows)
            {
                FrameworkElementFactory caster = new FrameworkElementFactory(typeof(Border));
                caster.SetValue(Border.BackgroundProperty, Brushes.Black);
                caster.SetValue(Border.CornerRadiusProperty, new CornerRadius(Math.Max(0, radius - spec.Spread)));
                caster.SetValue(FrameworkElement.MarginProperty, new Thickness(spec.Spread));
                DropShadowEffect shadow = Shadow(skin.ShadowColor, spec.Opacity, spec.Blur, spec.Depth);
                shadow.Freeze();
                caster.SetValue(UIElement.EffectProperty, shadow);
                frame.AppendChild(caster);
            }
            frame.AppendChild(PopupLayer(radius, skin.Background, null));
            frame.AppendChild(PopupLayer(radius, skin.Fill, null));
            FrameworkElementFactory body = PopupLayer(radius, null, skin.Ring);
            body.SetValue(Border.PaddingProperty, padding);
            body.AppendChild(content);
            frame.AppendChild(body);
            ControlTemplate template = new ControlTemplate(control);
            template.VisualTree = frame;
            template.Seal();
            return template;
        }

        static FrameworkElementFactory PopupLayer(double radius, Brush background, Brush border)
        {
            FrameworkElementFactory b = new FrameworkElementFactory(typeof(Border));
            b.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            if (background != null) b.SetValue(Border.BackgroundProperty, background);
            if (border != null)
            {
                b.SetValue(Border.BorderBrushProperty, border);
                b.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            }
            return b;
        }

        /// <summary>提示框的外观，和右键菜单是同一种玻璃。放进窗口内容的 Resources，里面的提示都用它。</summary>
        public static Style Tips(Palette p)
        {
            Style style = new Style(typeof(ToolTip));
            style.Setters.Add(new Setter(Control.TemplateProperty,
                GlassPopup(p, typeof(ToolTip), 8, new Thickness(10, 5, 10, 6), new FrameworkElementFactory(typeof(ContentPresenter)))));
            style.Setters.Add(new Setter(Control.ForegroundProperty, p.Text));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, Font));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            style.Setters.Add(new Setter(TextOptions.TextFormattingModeProperty, TextFormattingMode.Display));
            style.Setters.Add(new Setter(TextOptions.TextRenderingModeProperty, TextRenderingMode.Grayscale));
            style.Setters.Add(new Setter(ToolTip.HasDropShadowProperty, false));
            style.Setters.Add(new Setter(ToolTip.HorizontalOffsetProperty, PopupShift));
            style.Setters.Add(new Setter(ToolTip.VerticalOffsetProperty, -PopupMargin.Top));
            style.Seal();
            return style;
        }

        static MenuLook Look(Palette p)
        {
            MenuLook look;
            if (menuLooks.TryGetValue(p, out look)) return look;
            FrameworkElementFactory items = new FrameworkElementFactory(typeof(StackPanel));
            items.SetValue(Panel.IsItemsHostProperty, true);
            items.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle);
            ControlTemplate menu = GlassPopup(p, typeof(ContextMenu), 12, new Thickness(4), items);

            ControlTemplate plain = new ControlTemplate(typeof(MenuItem));
            plain.VisualTree = MenuRow();
            plain.Seal();
            ControlTemplate item = new ControlTemplate(typeof(MenuItem));
            item.VisualTree = MenuRow();
            Trigger lit = new Trigger();
            lit.Property = MenuItem.IsHighlightedProperty;
            lit.Value = true;
            lit.Setters.Add(new Setter(Border.BackgroundProperty, Theme.Solid(p.MenuHover), "Bd"));
            item.Triggers.Add(lit);
            item.Seal();
            Style style = new Style(typeof(MenuItem));
            style.Setters.Add(new Setter(Control.TemplateProperty, item));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
            style.Seal();

            FrameworkElementFactory line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(FrameworkElement.HeightProperty, 1.0);
            line.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 4, 10, 4));
            line.SetValue(Border.BackgroundProperty, p.Separator);
            ControlTemplate divider = new ControlTemplate(typeof(Separator));
            divider.VisualTree = line;
            divider.Seal();

            look = new MenuLook();
            look.Menu = menu;
            look.Item = style;
            look.Plain = plain;
            look.Divider = divider;
            look.Check = p.Text;
            menuLooks.Add(p, look);
            return look;
        }

        static FrameworkElementFactory MenuRow()
        {
            FrameworkElementFactory row = new FrameworkElementFactory(typeof(Border), "Bd");
            row.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            row.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            row.SetValue(Border.PaddingProperty, new Thickness(10, 6, 12, 6));
            row.SetValue(FrameworkElement.MinWidthProperty, 150.0);
            FrameworkElementFactory header = new FrameworkElementFactory(typeof(ContentPresenter));
            header.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(HeaderedItemsControl.HeaderProperty));
            header.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            row.AppendChild(header);
            return row;
        }

        public static MenuItem MenuEntry(string header, Action action)
        {
            MenuItem item = new MenuItem();
            item.Header = header;
            item.Click += delegate { action(); };
            return item;
        }

        /// <summary>几个里选一个的菜单项：选中的那个右边带对勾。</summary>
        public static MenuItem MenuChoice(Palette p, string header, bool chosen, Action action)
        {
            DockPanel row = new DockPanel();
            FrameworkElement check = Glyph(24, 12, Line("M5 12.5l4.5 4.5L19 7.5", Look(p).Check, 2.4));
            check.Margin = new Thickness(16, 0, 0, 0);
            check.Visibility = chosen ? Visibility.Visible : Visibility.Hidden;
            DockPanel.SetDock(check, Dock.Right);
            row.Children.Add(check);
            row.Children.Add(new TextBlock { Text = header });
            MenuItem item = new MenuItem();
            item.Header = row;
            item.Click += delegate { action(); };
            return item;
        }

        /// <summary>显示哪些工具：左边是它的标记，勾了的右边带对勾、没勾的变浅。点一下就勾上或去掉，菜单不收起。</summary>
        public static MenuItem MenuTool(Palette p, Tool tool, bool on, Action<bool> choose)
        {
            SolidColorBrush ink = new SolidColorBrush();
            DockPanel row = new DockPanel();
            row.MinWidth = 159;
            row.MinHeight = 20;
            row.Margin = new Thickness(-3, 0, 0, 0);
            FrameworkElement check = Glyph(24, 12, Line("M5 12.5l4.5 4.5L19 7.5", ink, 2.4));
            DockPanel.SetDock(check, Dock.Right);
            row.Children.Add(check);
            FrameworkElement mark = Mark(tool, ink, 15);
            mark.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(mark);
            row.Children.Add(Text(Tools.Name(tool), 13, ink, FontWeights.Normal));
            MenuItem item = new MenuItem();
            item.Header = row;
            item.StaysOpenOnClick = true;
            AutomationProperties.SetName(item, Tools.Name(tool));
            Action paint = delegate
            {
                ink.Color = ((SolidColorBrush)(on ? p.Text : p.Text3)).Color;
                check.Visibility = on ? Visibility.Visible : Visibility.Hidden;
                AutomationProperties.SetItemStatus(item, on ? "显示" : "不显示");
            };
            paint();
            item.Click += delegate
            {
                on = !on;
                paint();
                choose(on);
            };
            return item;
        }

        /// <summary>选重点色：每个工具一个圆点，画着它的颜色和标记，正在用的外面套一圈。点了换上，menu 收起。</summary>
        public static MenuItem MenuBrands(Palette p, ContextMenu menu, Action<Tool> choose)
        {
            const double dot = 23, ring = 29;
            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            // 圈比圆点大出来的那一截不算，圆点的边和上下几行的字对齐。
            row.Margin = new Thickness((dot - ring) / 2, 0, (dot - ring) / 2, 0);
            foreach (Tool tool in Tools.All)
            {
                Tool target = tool;
                Palette look = Theme.For(p.Dark, tool);
                Border fill = new Border();
                fill.Width = dot;
                fill.Height = dot;
                fill.CornerRadius = new CornerRadius(dot / 2);
                fill.Background = look.Lamp;
                fill.BorderBrush = look.LampRing;
                fill.BorderThickness = new Thickness(1);
                fill.Child = Mark(tool, Theme.Solid(look.Ink), 13);
                Border around = new Border();
                around.Width = ring;
                around.Height = ring;
                around.CornerRadius = new CornerRadius(ring / 2);
                around.Background = Brushes.Transparent;
                around.BorderBrush = tool == p.Brand ? p.Text : null;
                around.BorderThickness = new Thickness(1.5);
                around.Child = fill;
                Button b = Bare(around);
                b.ToolTip = Tools.Name(tool);
                AutomationProperties.SetItemStatus(b, tool == p.Brand ? "正在用" : "");
                if (row.Children.Count > 0) b.Margin = new Thickness(5, 0, 0, 0);
                Pressable(b);
                b.Click += delegate
                {
                    menu.IsOpen = false;
                    choose(target);
                };
                row.Children.Add(b);
            }
            MenuItem item = new MenuItem();
            item.Template = Look(p).Plain;
            item.Header = row;
            item.Resources.Add(typeof(ToolTip), Tips(p));
            item.Cursor = Cursors.Arrow;
            // 点在两个圆点中间时不收起。
            item.StaysOpenOnClick = true;
            return item;
        }

        /// <summary>细目的字离它的边多远（左右）。</summary>
        public const double DetailInset = 15;

        /// <summary>指针停在 owner 上时弹出来的一块细目，比平常的提示大，圆角也大。place 决定摆在哪里，见 PlaceAt。</summary>
        public static void Detail(FrameworkElement owner, Palette p, UIElement content, CustomPopupPlacementCallback place)
        {
            ToolTip tip = new ToolTip();
            tip.Template = GlassPopup(p, typeof(ToolTip), 16, new Thickness(DetailInset - 1, 10, DetailInset - 1, 11), new FrameworkElementFactory(typeof(ContentPresenter)));
            tip.Content = content;
            tip.Placement = PlacementMode.Custom;
            tip.HorizontalOffset = 0;
            tip.VerticalOffset = 0;
            tip.CustomPopupPlacementCallback = place;
            owner.ToolTip = tip;
            ToolTipService.SetInitialShowDelay(owner, 250);
            ToolTipService.SetShowDuration(owner, 60000);
        }

        /// <summary>
        /// 弹出来的玻璃摆在 anchor 的上边（above）或下边，离它 gap，那边放不下就换另一边；看得见的左边离 column 的左边 x。
        /// owner 是它挂着的元素。位置自己算：别的摆法在系统设成惯用右手时会变成右边对齐。
        /// </summary>
        public static CustomPopupPlacementCallback PlaceAt(FrameworkElement owner, FrameworkElement column, double x, FrameworkElement anchor, bool above, double gap)
        {
            return (popup, target, offset) =>
            {
                // 给的大小和要还回去的位置都是物理像素。
                double scale = VisualTreeHelper.GetDpi(owner).DpiScaleX;
                double left = (column.TranslatePoint(new Point(x, 0), owner).X - PopupMargin.Left) * scale;
                double top = anchor.TranslatePoint(new Point(), owner).Y;
                double over = (top - gap + PopupMargin.Bottom) * scale - popup.Height;
                double under = (top + anchor.ActualHeight + gap - PopupMargin.Top) * scale;
                return new[] { above ? over : under, above ? under : over }
                    .Select(y => new CustomPopupPlacement(new Point(left, y), PopupPrimaryAxis.Horizontal)).ToArray();
            };
        }

        public static Separator MenuDivider(Palette p)
        {
            Separator line = new Separator();
            line.Template = Look(p).Divider;
            line.Focusable = false;
            return line;
        }
    }

    /// <summary>
    /// 运行中的转圈（20×20 的 viewBox 缩放到占位大小）。所在窗口有合成层时，这里只占位置，
    /// 转圈由合成层画、系统合成器旋转，进程每帧不用做事；没有合成层时（离屏渲染、系统不支持）自己画，
    /// 用 WPF 动画旋转，而且只在看得见时转。
    /// </summary>
    sealed class Spinner : Viewbox
    {
        public readonly Color Arc;
        public readonly Color Track;
        readonly bool island;
        readonly Canvas drawing;
        ISpinLayer layer;
        bool spinning;

        public Spinner(Color arc, Color track, bool island)
        {
            Arc = arc;
            Track = track;
            this.island = island;
            Width = 17;
            Height = 17;
            VerticalAlignment = VerticalAlignment.Center;
            drawing = new Canvas();
            drawing.Width = 20;
            drawing.Height = 20;
            System.Windows.Shapes.Path ring = new System.Windows.Shapes.Path();
            ring.Data = new EllipseGeometry(new Point(10, 10), 7.6, 7.6);
            ring.Stroke = Theme.Solid(Track);
            ring.StrokeThickness = 2.4;
            drawing.Children.Add(ring);
            // 转圈一直在旋转，不用按像素对齐，直接用 Path 画。
            System.Windows.Shapes.Path sweep = new System.Windows.Shapes.Path();
            sweep.Data = Geometry.Parse("M10 2.4a7.6 7.6 0 0 1 7.6 7.6");
            sweep.Stroke = Theme.Solid(Arc);
            sweep.StrokeThickness = 2.4;
            sweep.StrokeStartLineCap = PenLineCap.Round;
            sweep.StrokeEndLineCap = PenLineCap.Round;
            drawing.Children.Add(sweep);
            drawing.RenderTransform = WpfSpin.Transform(island);
            Child = drawing;
            IsVisibleChanged += delegate { Refresh(); };
            Loaded += delegate { Refresh(); };
            Unloaded += delegate { Refresh(); };
        }

        /// <summary>按现在是否看得见、所在窗口有没有合成层，决定由谁来画、要不要转。</summary>
        public void Refresh()
        {
            bool active = IsVisible;
            ISpinLayer next = active ? SpinLayers.For(this) : null;
            if (next != layer)
            {
                if (layer != null) layer.Remove(this);
                layer = next;
                if (layer != null) layer.Add(this);
            }
            drawing.Visibility = layer != null ? Visibility.Hidden : Visibility.Visible;
            SpinLayers.Track(this, active);
            bool spin = active && layer == null;
            if (spin == spinning) return;
            spinning = spin;
            WpfSpin.Use(island, spin);
        }
    }

    /// <summary>
    /// 没有合成层时转圈用的旋转：同一种转圈共用一个旋转变换，列表重建时不会从头转起。
    /// 只在有看得见的转圈时跟着帧时钟转，否则停在当前角度，WPF 就不用每帧重画。
    /// 浮窗是分层窗口，画一帧比普通窗口费得多，所以它的转圈一秒只转 30 步。
    /// </summary>
    static class WpfSpin
    {
        sealed class Turner : IAnimated
        {
            public readonly RotateTransform Spin = new RotateTransform(0, 10, 10);
            public bool Slow;
            public int Users;
            double pending;

            public bool InPlace { get { return true; } }

            public void Step(double dt)
            {
                pending += dt;
                if (Slow && pending < 1.0 / 31) return;
                Spin.Angle = (Spin.Angle + 360 * pending / (Theme.ReducedMotion ? 2.4 : 0.9)) % 360;
                pending = 0;
            }
        }

        static readonly Turner fast = new Turner();
        static readonly Turner slow = new Turner { Slow = true };

        public static RotateTransform Transform(bool island)
        {
            return (island ? slow : fast).Spin;
        }

        public static void Use(bool island, bool on)
        {
            Turner turner = island ? slow : fast;
            turner.Users += on ? 1 : -1;
            if (on && turner.Users == 1) Frames.Run(turner);
            else if (!on && turner.Users == 0) Frames.Stop(turner);
        }
    }

    /// <summary>
    /// 所有动画共用的帧时钟：弹簧每帧在这里统一推进一次，推进完通知一次 Changed。
    /// 节拍来自系统合成器（DWM）的垂直同步：一个后台线程等每一次屏幕刷新，再让界面线程推进一帧，
    /// 改完属性 WPF 当场重画，下一次合成就带上这一帧。
    /// 不用 WPF 自己的帧回调（CompositionTarget.Rendering）：它从空闲起步的头几帧节拍不稳，
    /// 两三毫秒里连着回调两次、接着又隔二十多毫秒，屏幕上就是重复一帧、再跳一帧，每次动画一开头都卡一下。
    /// 没有动画在跑时后台线程停着等，进程不被唤醒。
    /// </summary>
    static class Frames
    {
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmFlush();

        static readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        static readonly List<IAnimated> running = new List<IAnimated>();
        static readonly System.Threading.AutoResetEvent wake = new System.Threading.AutoResetEvent(false);
        static readonly Action<double> onTick = Tick;
        static Dispatcher ui;
        static System.Threading.Thread pump;
        /// <summary>界面线程要不要节拍；后台线程每次刷新后看它。</summary>
        static volatile bool ticking;
        /// <summary>已经交给界面线程、还没处理的节拍数（0 或 1）：界面线程忙不过来时不排队，下一拍按实际过去的帧数补上。</summary>
        static int queued;
        /// <summary>上一拍的屏幕刷新时刻（毫秒）；帧时钟刚启动时是 NaN。</summary>
        static double lastAt = double.NaN;
        /// <summary>最近几次屏幕刷新的间隔（毫秒），中位数就是屏幕一帧的长度，换了刷新率的屏幕很快跟上。第一次量到间隔时整个填满。</summary>
        static readonly double[] recent = new double[11];
        static readonly double[] sorted = new double[11];
        static int recentAt = -1;

        /// <summary>
        /// 动画改了界面之后触发：这一帧的动画都推进完通知一次，弹簧直接到位时立即一次。什么都没变时不触发。
        /// 转圈的合成层和浮窗的模糊层靠它跟上界面的位置和透明度，所以只在原地动的动画（IAnimated.InPlace）不通知。
        /// </summary>
        public static event Action Changed;

        public static void Notify()
        {
            Action handler = Changed;
            if (handler != null) handler();
        }

        /// <summary>有动画在跑，只在原地动的也算。</summary>
        public static bool Running
        {
            get { return running.Count > 0; }
        }

        /// <summary>从下一帧起每帧推进它，直到 Stop。</summary>
        internal static void Run(IAnimated item)
        {
            running.Add(item);
            Start();
        }

        internal static void Stop(IAnimated item)
        {
            running.Remove(item);
        }

        static void Start()
        {
            if (ticking) return;
            ticking = true;
            lastAt = double.NaN;
            if (pump == null)
            {
                ui = Dispatcher.CurrentDispatcher;
                pump = new System.Threading.Thread(Pump);
                pump.IsBackground = true;
                pump.Name = "帧时钟";
                pump.Start();
            }
            wake.Set();
        }

        /// <summary>后台线程：有动画时等每一次屏幕刷新，把刷新的时刻交给界面线程。</summary>
        static void Pump()
        {
            while (true)
            {
                if (!ticking) wake.WaitOne();
                double before = watch.Elapsed.TotalMilliseconds;
                int hr = DwmFlush();
                double at = watch.Elapsed.TotalMilliseconds;
                // 合成器不可用（远程会话、系统关掉了合成）时 DwmFlush 立刻返回：按 60Hz 自己等。
                if (hr != 0 || at - before < 1)
                {
                    System.Threading.Thread.Sleep(Math.Max(1, (int)(1000.0 / 60 - (at - before))));
                    at = watch.Elapsed.TotalMilliseconds;
                }
                if (!ticking) continue;
                if (System.Threading.Interlocked.Exchange(ref queued, 1) == 0)
                {
                    // 比 WPF 的重画优先：这一拍改完属性，紧接着的重画就带上它。
                    ui.BeginInvoke(DispatcherPriority.Normal, onTick, at);
                }
            }
        }

        static void Tick(double at)
        {
            // 这一拍做完才接下一拍：做得比屏幕刷新还慢的时候，先接就会一拍接一拍地占着界面线程，重画和点击都轮不上。
            try
            {
                if (!ticking) return;
                double dt = Step(at) / 1000;
                if (running.Count == 0)
                {
                    ticking = false;
                    return;
                }
                // 推进中动画可能停下、也可能接着启动别的动画：按这一帧开始时的名单推进，新启动的下一帧再动。
                bool moved = false;
                foreach (IAnimated item in running.ToArray())
                {
                    item.Step(dt);
                    moved |= !item.InPlace;
                }
                if (moved) Notify();
            }
            finally
            {
                queued = 0;
            }
        }

        /// <summary>
        /// 这一拍动画推进多少毫秒：两拍之间过了几次屏幕刷新就推进几帧。界面线程卡住漏掉的拍子按实际帧数补上，
        /// 动画不会变慢；卡了很久的最多补三帧，不往前蹿。
        /// </summary>
        static double Step(double at)
        {
            double gap = at - lastAt;
            lastAt = at;
            if (double.IsNaN(gap)) return Frame();
            Measure(gap);
            double frame = Frame();
            return Math.Min(Math.Max(1, Math.Round(gap / frame)), 3) * frame;
        }

        static void Measure(double ms)
        {
            if (ms <= 2 || ms > 100) return;
            if (recentAt < 0)
            {
                for (int i = 0; i < recent.Length; i++) recent[i] = ms;
                recentAt = 0;
                return;
            }
            recent[recentAt] = ms;
            recentAt = (recentAt + 1) % recent.Length;
        }

        /// <summary>屏幕一帧的长度（毫秒）。还没量到时按 60Hz。</summary>
        static double Frame()
        {
            if (recentAt < 0) return 1000.0 / 60;
            Array.Copy(recent, sorted, recent.Length);
            Array.Sort(sorted);
            return sorted[sorted.Length / 2];
        }
    }

    /// <summary>帧时钟每帧推进一次的东西。</summary>
    interface IAnimated
    {
        /// <summary>dt 是距上一帧的秒数。已经停下的不用理会。</summary>
        void Step(double dt);

        /// <summary>只在原地动，不挪位置也不改透明度，比如表的指针。</summary>
        bool InPlace { get; }
    }

    /// <summary>
    /// 定时长的动画：每帧把进度（0 到 1，按时间匀速）交给 apply，缓动由 apply 自己算。
    /// 再 Play 一次就从头计时；离屏渲染没有帧循环，直接到终点。
    /// </summary>
    sealed class Tween : IAnimated
    {
        readonly Action<double> apply;
        double duration;
        double elapsed;
        bool running;

        public bool InPlace { get; set; }

        /// <summary>走完时调用；中途 Stop 或重新 Play 的不调用。</summary>
        public event Action Done;

        public Tween(Action<double> apply)
        {
            this.apply = apply;
        }

        public bool IsRunning { get { return running; } }

        public void Play(double ms)
        {
            elapsed = 0;
            duration = ms;
            if (Spring.Instant || ms <= 0)
            {
                Stop();
                apply(1);
                if (!InPlace) Frames.Notify();
                RaiseDone();
                return;
            }
            if (running) return;
            running = true;
            Frames.Run(this);
        }

        /// <summary>停在现在的值。</summary>
        public void Stop()
        {
            if (!running) return;
            running = false;
            Frames.Stop(this);
        }

        public void Step(double dt)
        {
            if (!running) return;
            elapsed += dt * 1000;
            double t = Math.Min(1, elapsed / duration);
            if (t >= 1) Stop();
            apply(t);
            if (t >= 1) RaiseDone();
        }

        void RaiseDone()
        {
            Action handler = Done;
            if (handler != null) handler();
        }
    }

    /// <summary>图标的一笔：线（Stroke，线宽按 viewBox 单位）或面（Fill），也可以两样都有。换颜色后所在的图标会重画。</summary>
    sealed class GlyphPart
    {
        public readonly Geometry Shape;
        public readonly double Width;
        public PenLineCap Cap = PenLineCap.Round;
        Brush stroke;
        Brush fill;

        public event Action Changed;

        public GlyphPart(Geometry shape, double width)
        {
            Shape = shape;
            Width = width;
        }

        public Brush Stroke
        {
            get { return stroke; }
            set { Paint(ref stroke, value); }
        }

        public Brush Fill
        {
            get { return fill; }
            set { Paint(ref fill, value); }
        }

        void Paint(ref Brush ink, Brush next)
        {
            if (ink == next) return;
            ink = next;
            if (Changed != null) Changed();
        }
    }

    /// <summary>
    /// 小图标按屏幕像素对齐着画。按 24 格画的图标缩到 16px，线宽只剩 1.1 像素多，位置又落在半个像素上，
    /// 抗锯齿把一条线摊成两行浅灰，100% 缩放的屏幕上尤其发虚。这里把线宽取整到整像素，
    /// 横线和竖线的两条边各放一条对齐线，让它们贴着像素边画；斜线和圆弧照常抗锯齿。
    /// </summary>
    sealed class GlyphView : FrameworkElement
    {
        /// <summary>短于这个长度（设备像素）的横竖小段不对齐：圆角拐弯处的碎段对齐了反而变形。</summary>
        const double MinGuideLength = 2.5;

        readonly double scale;
        readonly GlyphPart[] parts;

        public GlyphView(double scale, double size, GlyphPart[] parts)
        {
            this.scale = scale;
            this.parts = parts;
            Width = size;
            Height = size;
            VerticalAlignment = VerticalAlignment.Center;
            HorizontalAlignment = HorizontalAlignment.Center;
            foreach (GlyphPart part in parts) part.Changed += InvalidateVisual;
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double device = VisualTreeHelper.GetDpi(this).DpiScaleX;
            List<double> xs = new List<double>();
            List<double> ys = new List<double>();
            Geometry[] shapes = new Geometry[parts.Length];
            Pen[] pens = new Pen[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                GlyphPart part = parts[i];
                Geometry shape = part.Shape.Clone();
                shape.Transform = new ScaleTransform(scale, scale);
                shapes[i] = shape;
                double half = 0;
                if (part.Stroke != null && part.Width > 0)
                {
                    double thickness = Math.Max(1, Math.Round(part.Width * scale * device)) / device;
                    Pen pen = new Pen(part.Stroke, thickness);
                    pen.StartLineCap = part.Cap;
                    pen.EndLineCap = part.Cap;
                    pen.LineJoin = PenLineJoin.Round;
                    pens[i] = pen;
                    half = thickness / 2;
                }
                foreach (PathFigure figure in shape.GetFlattenedPathGeometry(0.05, ToleranceType.Absolute).Figures)
                {
                    Point from = figure.StartPoint;
                    foreach (PathSegment segment in figure.Segments)
                    {
                        PolyLineSegment poly = segment as PolyLineSegment;
                        LineSegment line = segment as LineSegment;
                        IList<Point> points = poly != null ? (IList<Point>)poly.Points : line != null ? new[] { line.Point } : new Point[0];
                        foreach (Point to in points)
                        {
                            if (Math.Abs(to.Y - from.Y) < 0.01 && Math.Abs(to.X - from.X) * device >= MinGuideLength)
                            {
                                ys.Add(from.Y - half);
                                ys.Add(from.Y + half);
                            }
                            else if (Math.Abs(to.X - from.X) < 0.01 && Math.Abs(to.Y - from.Y) * device >= MinGuideLength)
                            {
                                xs.Add(from.X - half);
                                xs.Add(from.X + half);
                            }
                            from = to;
                        }
                    }
                }
            }
            dc.PushGuidelineSet(new GuidelineSet(xs.ToArray(), ys.ToArray()));
            for (int i = 0; i < parts.Length; i++) dc.DrawGeometry(parts[i].Fill, pens[i], shapes[i]);
            dc.Pop();
        }
    }

    /// <summary>
    /// 弹簧动画（阻尼比 + 响应时间），每帧从当前值出发，随时可以改目标，
    /// 不会因为中途打断而跳一下。
    /// </summary>
    sealed class Spring : IAnimated
    {
        /// <summary>离屏渲染时没有帧循环，所有弹簧直接到终点。</summary>
        public static bool Instant;

        readonly double stiffness;
        readonly double friction;
        readonly double epsilon;
        readonly Action<double> apply;
        double value;
        double velocity;
        double target;
        bool running;

        public bool InPlace { get; set; }

        public event Action Settled;

        public Spring(double initial, double response, double dampingRatio, Action<double> apply)
            : this(initial, response, dampingRatio, 0.004, apply)
        {
        }

        public Spring(double initial, double response, double dampingRatio, double epsilon, Action<double> apply)
        {
            stiffness = Math.Pow(2 * Math.PI / response, 2);
            friction = 4 * Math.PI * dampingRatio / response;
            this.epsilon = epsilon;
            this.apply = apply;
            value = initial;
            target = initial;
            apply(initial);
        }

        public double Value { get { return value; } }
        public double Target { get { return target; } }
        public double Velocity { get { return velocity; } }
        public bool IsRunning { get { return running; } }

        public void To(double next)
        {
            target = next;
            if (Instant || Theme.ReducedMotion)
            {
                Snap(next);
                return;
            }
            if (running) return;
            if (Math.Abs(value - target) < epsilon && Math.Abs(velocity) < epsilon) return;
            running = true;
            Frames.Run(this);
        }

        /// <summary>
        /// 从 from 出发、带着初速度 velocity（单位每秒）去 next，松手的速度接着动下去，没有接缝。
        /// 不立即通知，下一帧开始动；减少动态效果时直接到位。
        /// </summary>
        public void Throw(double from, double next, double velocity)
        {
            if (Instant || Theme.ReducedMotion)
            {
                Snap(next);
                return;
            }
            value = from;
            this.velocity = velocity;
            To(next);
        }

        /// <summary>停在当前值，不通知：手又抓住了正在动的东西时用。</summary>
        public void Halt()
        {
            target = value;
            velocity = 0;
            Stop();
        }

        /// <summary>立即到位。值变了才通知：没变的话，界面也没有变。</summary>
        public void Snap(double v)
        {
            bool changed = running || value != v;
            value = v;
            target = v;
            velocity = 0;
            Stop();
            apply(v);
            if (changed && !InPlace) Frames.Notify();
            RaiseSettled();
        }

        /// <summary>只改内部值，不触发界面更新：外部已经把属性改到这个值时用。</summary>
        public void Sync(double v)
        {
            if (running) return;
            value = v;
            target = v;
            velocity = 0;
        }

        void Stop()
        {
            if (!running) return;
            running = false;
            Frames.Stop(this);
        }

        /// <summary>帧时钟每帧调用一次，dt 是距上一帧的秒数。</summary>
        public void Step(double dt)
        {
            // 同一帧里先推进的弹簧可能已经让它停下了。
            if (!running) return;
            int steps = (int)Math.Ceiling(dt / (1.0 / 240));
            double h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                double accel = -stiffness * (value - target) - friction * velocity;
                velocity += accel * h;
                value += velocity * h;
            }
            if (Math.Abs(value - target) < epsilon && Math.Abs(velocity) < epsilon * 10)
            {
                value = target;
                velocity = 0;
                Stop();
                apply(value);
                RaiseSettled();
                return;
            }
            apply(value);
        }

        void RaiseSettled()
        {
            Action handler = Settled;
            if (handler != null) handler();
        }
    }

    /// <summary>
    /// 一行里“可截断的文字 + 紧跟其后的小元素”（标题后面的星标）：
    /// 先量后面的元素，剩下的宽度给文字，文字太长时截断文字而不是挤掉后面的元素。
    /// </summary>
    sealed class TrailPanel : Panel
    {
        const double Gap = 5;

        protected override Size MeasureOverride(Size available)
        {
            if (Children.Count == 0) return new Size();
            UIElement first = Children[0];
            UIElement trail = Children.Count > 1 ? Children[1] : null;
            double trailWidth = 0;
            double height = 0;
            if (trail != null && trail.Visibility != Visibility.Collapsed)
            {
                trail.Measure(new Size(double.PositiveInfinity, available.Height));
                trailWidth = trail.DesiredSize.Width + Gap;
                height = trail.DesiredSize.Height;
            }
            double room = double.IsInfinity(available.Width) ? double.PositiveInfinity : Math.Max(0, available.Width - trailWidth);
            first.Measure(new Size(room, available.Height));
            return new Size(first.DesiredSize.Width + trailWidth, Math.Max(height, first.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size final)
        {
            if (Children.Count == 0) return final;
            UIElement first = Children[0];
            UIElement trail = Children.Count > 1 ? Children[1] : null;
            double trailWidth = trail != null && trail.Visibility != Visibility.Collapsed ? trail.DesiredSize.Width + Gap : 0;
            double width = Math.Min(first.DesiredSize.Width, Math.Max(0, final.Width - trailWidth));
            first.Arrange(new Rect(0, 0, width, final.Height));
            if (trailWidth > 0)
            {
                Size t = trail.DesiredSize;
                trail.Arrange(new Rect(width + Gap, (final.Height - t.Height) / 2, t.Width, t.Height));
            }
            return final;
        }
    }

    /// <summary>
    /// 覆盖式滚动条：静止时隐藏；滚动时出现 4px 细条；指针移到右侧 12px 内加宽到 8px；
    /// 拖动时变成强调色。停止滚动 1 秒后淡出。滚轮滚动用弹簧过渡。
    /// </summary>
    sealed class OverlayScrollBar : Grid
    {
        const double Inset = 3;
        const double MinThumb = 32;
        const double WheelStep = 72;

        readonly ScrollViewer viewer;
        readonly Palette palette;
        readonly Border lane;
        readonly Border thumb;
        readonly SolidColorBrush thumbFill;
        readonly TranslateTransform shift = new TranslateTransform();
        readonly DispatcherTimer idle;
        readonly Spring smooth;
        readonly Tween widen;
        double widthFrom;
        double widthTo;
        bool hover;
        bool dragging;
        double dragStartY;
        double dragStartOffset;

        public OverlayScrollBar(ScrollViewer viewer, Palette palette)
        {
            this.viewer = viewer;
            this.palette = palette;
            Width = 12;
            HorizontalAlignment = HorizontalAlignment.Right;
            Background = Brushes.Transparent;
            Opacity = 0;

            lane = new Border();
            lane.Background = palette.ScrollLane;
            lane.Opacity = 0;
            Children.Add(lane);

            thumbFill = new SolidColorBrush(palette.ThumbScroll);
            thumb = new Border();
            thumb.Width = 4;
            thumb.HorizontalAlignment = HorizontalAlignment.Right;
            thumb.VerticalAlignment = VerticalAlignment.Top;
            thumb.Margin = new Thickness(0, 0, 2, 0);
            thumb.CornerRadius = new CornerRadius(4);
            thumb.Background = thumbFill;
            thumb.RenderTransform = shift;
            Children.Add(thumb);

            idle = new DispatcherTimer();
            idle.Interval = TimeSpan.FromSeconds(1);
            idle.Tick += delegate
            {
                idle.Stop();
                if (!hover && !dragging) Ui.FadeOpacity(this, 0, 300);
            };

            smooth = new Spring(0, 0.22, 1.0, 0.2, v => viewer.ScrollToVerticalOffset(v));
            widen = new Tween(t => thumb.Width = widthFrom + (widthTo - widthFrom) * Ui.EaseOut(t));

            viewer.ScrollChanged += (s, e) =>
            {
                Place();
                if (e.VerticalChange != 0) Reveal();
            };
            viewer.PreviewMouseWheel += OnWheel;
            SizeChanged += delegate { Place(); };
            MouseEnter += delegate { hover = true; Reveal(); Restyle(); };
            MouseLeave += delegate { hover = false; Restyle(); ScheduleHide(); };
            MouseLeftButtonDown += OnDown;
            MouseMove += OnMove;
            MouseLeftButtonUp += OnUp;
            LostMouseCapture += delegate { if (dragging) { dragging = false; Restyle(); ScheduleHide(); } };
            MouseWheel += OnWheel;
        }

        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (viewer.ScrollableHeight <= 0) return;
            e.Handled = true;
            smooth.Sync(viewer.VerticalOffset);
            double from = smooth.IsRunning ? smooth.Target : viewer.VerticalOffset;
            double next = Math.Max(0, Math.Min(viewer.ScrollableHeight, from - e.Delta / 120.0 * WheelStep));
            smooth.To(next);
        }

        void Place()
        {
            double extent = viewer.ExtentHeight;
            double viewport = viewer.ViewportHeight;
            if (extent <= viewport + 0.5 || ActualHeight <= 0)
            {
                Visibility = Visibility.Collapsed;
                return;
            }
            Visibility = Visibility.Visible;
            double track = Math.Max(0, ActualHeight - Inset * 2);
            double length = Math.Min(track, Math.Max(MinThumb, track * viewport / extent));
            double scrollable = extent - viewport;
            double ratio = scrollable > 0 ? viewer.VerticalOffset / scrollable : 0;
            thumb.Height = length;
            shift.Y = Inset + (track - length) * Math.Max(0, Math.Min(1, ratio));
        }

        void Reveal()
        {
            Ui.FadeOpacity(this, 1, 150);
            ScheduleHide();
        }

        void ScheduleHide()
        {
            idle.Stop();
            idle.Start();
        }

        void Restyle()
        {
            bool wide = hover || dragging;
            widthFrom = thumb.Width;
            widthTo = wide ? 8 : 4;
            if (widthTo != widthFrom) widen.Play(150);
            Ui.FadeColor(thumbFill, dragging ? palette.ThumbDrag : hover ? palette.ThumbHover : palette.ThumbScroll, 120);
            Ui.FadeOpacity(lane, wide ? 1 : 0, 150);
        }

        void OnDown(object sender, MouseButtonEventArgs e)
        {
            double y = e.GetPosition(this).Y;
            e.Handled = true;
            if (y >= shift.Y && y <= shift.Y + thumb.Height)
            {
                dragging = true;
                dragStartY = y;
                dragStartOffset = viewer.VerticalOffset;
                CaptureMouse();
                Restyle();
                return;
            }
            double page = viewer.ViewportHeight * 0.9;
            double next = y < shift.Y ? viewer.VerticalOffset - page : viewer.VerticalOffset + page;
            smooth.Sync(viewer.VerticalOffset);
            smooth.To(Math.Max(0, Math.Min(viewer.ScrollableHeight, next)));
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            double track = Math.Max(1, ActualHeight - Inset * 2 - thumb.Height);
            double dy = e.GetPosition(this).Y - dragStartY;
            viewer.ScrollToVerticalOffset(dragStartOffset + dy * viewer.ScrollableHeight / track);
        }

        void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            ReleaseMouseCapture();
            Restyle();
            ScheduleHide();
        }
    }
}
