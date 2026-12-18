using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace SessionBoard
{
    /// <summary>玻璃的通透程度，对应 Tone UI 的清透、标准、雾面三档。</summary>
    enum Clarity { Clear, Regular, Frosted }

    /// <summary>CSS 的一层外投影：不透明度、模糊半径、往下偏多少、往里收多少（负扩散）。</summary>
    struct ShadowSpec
    {
        public double Opacity, Blur, Depth, Spread;

        public ShadowSpec(double opacity, double blur, double depth, double spread)
        {
            Opacity = opacity;
            Blur = blur;
            Depth = depth;
            Spread = spread;
        }
    }

    /// <summary>
    /// 一种玻璃面的画法，照搬 Tone UI 的浮层玻璃：半透明底色、从上往下的白色渐变、1px 描边、
    /// 内侧一圈淡白环和顶边一道高光、135° 方向的亮边（左上最亮、右下回光）、跟着指针的高光，以及形状外面的投影。
    /// </summary>
    sealed class GlassSkin
    {
        public Brush Background, Fill, Border, InnerRing, TopLine;
        public Color Spec, SpecMid, SpecBottom, Glint, PressGlow;
        public double GlintRadius;
        public Color ShadowColor;
        public ShadowSpec[] Shadows;
        /// <summary>底下垫模糊层。压在别的玻璃或实色面上的小块（工具条里的水滴）不垫。</summary>
        public bool Backdrop;

        public GlassSkin With(ShadowSpec[] shadows)
        {
            GlassSkin s = (GlassSkin)MemberwiseClone();
            s.Shadows = shadows;
            return s;
        }
    }

    /// <summary>一套配色和通透档位下的全部玻璃：浮层、压在浮层或实色面上的水滴胶囊，以及完整窗口顶上的玻璃条。</summary>
    sealed class GlassLook
    {
        public Clarity Clarity;
        /// <summary>底下真有背景模糊（系统模糊层，或离屏渲染里模拟的）；没有时玻璃底色换成不透明的。</summary>
        public bool Blurred;
        public GlassSkin Floating, Small, Pill;
        /// <summary>完整窗口标题栏的玻璃条：底色、背后内容的模糊半径、滚动后出现的底边线。</summary>
        public Brush BarTint, BarLine;
        public double BarBlur;
    }

    /// <summary>
    /// 一套配色：中性灰白的实色底，卡片靠一圈细描边和很浅的投影分出层次，颜色只用在状态上。
    /// 浮层（浮窗、菜单、顶上的玻璃条）用 GlassLook 的玻璃。
    /// </summary>
    sealed class Palette
    {
        public bool Dark;

        public Brush Text, Text2, Text3;
        /// <summary>完整窗口：窗口底色、每组会话的托盘、托盘里一行一张的卡片和它的描边。</summary>
        public Brush Window, Lane, Card, CardRing;
        /// <summary>数量标签、浮窗卡片上操作按钮的底。</summary>
        public Brush Chip;
        public Brush Separator;
        /// <summary>卡片行悬停、按下时叠上去的颜色。</summary>
        public Color RowHover, RowPress;
        /// <summary>工具按钮悬停、按下时的底。</summary>
        public Color ToolHover, ToolPress;
        public Brush SegTrack;
        public Brush Clay, Star;
        public Color Focus, CloseHover;

        public Color Waiting, Failed, Done, Idle, Running, RunningTrack;
        public Color WaitingText, FailedText, DoneText;
        /// <summary>数据过期提示条的底色和描边。</summary>
        public Brush WarnBg, WarnRing;
        /// <summary>铃铛上的待处理数：深底白字（深色界面里反过来）。</summary>
        public Brush Badge, BadgeText;

        public Color ThumbScroll, ThumbHover, ThumbDrag;
        public Brush ScrollLane;

        public Color Shadow;
        /// <summary>完整窗口里卡片底下那道很浅的投影。</summary>
        public double CardShadowOpacity;

        public Color MenuHover;

        public Color StatusColor(Group g)
        {
            switch (g)
            {
                case Group.Waiting: return Waiting;
                case Group.Failed: return Failed;
                case Group.Done: return Done;
                case Group.Running: return Running;
                default: return Idle;
            }
        }
    }

    static class Theme
    {
        static bool? forced;

        public static Palette Current { get; private set; }

        /// <summary>系统设置里的“透明效果”开着；关掉后浮窗不垫模糊层，玻璃换成不透明的。</summary>
        public static bool Transparency { get; private set; }

        /// <summary>深浅色或透明效果开关变了。</summary>
        public static event EventHandler Changed;

        /// <summary>系统设置里关闭了动画效果时为 true；弹簧动画直接跳到终点，转圈放慢。</summary>
        public static bool ReducedMotion
        {
            get { return !SystemParameters.ClientAreaAnimation; }
        }

        public static void Init(bool? forceDark)
        {
            forced = forceDark;
            Current = For(forced ?? SystemDark());
            Transparency = SystemTransparency();
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        }

        static void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            Application app = Application.Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke(new Action(delegate
            {
                bool dark = forced ?? SystemDark();
                bool transparency = SystemTransparency();
                if (dark == Current.Dark && transparency == Transparency) return;
                if (dark != Current.Dark) Current = For(dark);
                Transparency = transparency;
                EventHandler handler = Changed;
                if (handler != null) handler(null, EventArgs.Empty);
            }));
        }

        public static bool SystemDark()
        {
            return PersonalizeFlag("AppsUseLightTheme", 1) == 0;
        }

        static bool SystemTransparency()
        {
            return PersonalizeFlag("EnableTransparency", 1) != 0;
        }

        static int PersonalizeFlag(string name, int fallback)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key == null ? null : key.GetValue(name);
                    if (value is int) return (int)value;
                }
            }
            catch (Exception) { }
            return fallback;
        }

        public static Color Hex(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        public static Color Rgba(byte r, byte g, byte b, double a)
        {
            return Color.FromArgb((byte)Math.Round(a * 255), r, g, b);
        }

        public static SolidColorBrush Solid(Color c)
        {
            SolidColorBrush brush = new SolidColorBrush(c);
            brush.Freeze();
            return brush;
        }

        public static Color Clear(Color c)
        {
            return Color.FromArgb(0, c.R, c.G, c.B);
        }

        public static Palette For(bool dark)
        {
            return dark ? DarkPalette() : LightPalette();
        }

        /// <summary>
        /// 玻璃配方，数值照搬 Tone UI（.tone-glass-floating、.tone-glass-pill-active、.tone-glass-bar 和三档通透度）。
        /// 浮窗的投影按浮窗窗口留的边缩小了一些：原样的对话框投影往下拖得太长，会被窗口边裁出一道直线。
        /// blurred 为 false 时底下没有背景模糊，底色换成不透明的（Tone 的实色回退）。
        /// </summary>
        public static GlassLook Glass(Palette p, Clarity clarity, bool blurred)
        {
            GlassLook g = new GlassLook();
            g.Clarity = clarity;
            g.Blurred = blurred;
            int k = (int)clarity;
            GlassSkin f = new GlassSkin();
            GlassSkin pill = new GlassSkin();
            if (!p.Dark)
            {
                double[] alpha = { 0.34, 0.88, 0.91 };
                f.Background = Solid(blurred ? Rgba(255, 255, 255, alpha[k]) : Hex("#FFFFFF"));
                f.Fill = Vertical(Rgba(255, 255, 255, 0.42), 0, Rgba(255, 255, 255, 0.08), 0.44, Rgba(255, 255, 255, 0), 0.76, Rgba(255, 255, 255, 0.18), 1);
                f.Border = Solid(Rgba(9, 9, 11, 0.08));
                f.InnerRing = Solid(Rgba(255, 255, 255, 0.28));
                f.TopLine = Solid(Rgba(255, 255, 255, 0.72));
                f.Spec = Rgba(255, 255, 255, 0.92);
                f.SpecMid = Rgba(255, 255, 255, 0.22);
                f.SpecBottom = Rgba(255, 255, 255, 0.62);
                f.Glint = Rgba(255, 255, 255, 0.56);
                f.PressGlow = Rgba(255, 255, 255, 0.72);
                f.ShadowColor = Color.FromRgb(9, 9, 11);
                f.Shadows = new[] { new ShadowSpec(0.12, 30, 12, 8), new ShadowSpec(0.05, 9, 3, 2) };

                pill.Background = Solid(Rgba(255, 255, 255, 0.72));
                pill.Fill = Vertical(Rgba(255, 255, 255, 0.82), 0, Rgba(255, 255, 255, 0.18), 0.46, Rgba(255, 255, 255, 0.06), 0.76, Rgba(255, 255, 255, 0.34), 1);
                pill.Border = Solid(Rgba(9, 9, 11, 0.075));
                pill.TopLine = Solid(Rgba(255, 255, 255, 0.96));
                pill.Shadows = new[] { new ShadowSpec(0.06, 3.5, 1, 0), new ShadowSpec(0.03, 1.5, 1, 0) };

                g.BarTint = Solid(Rgba(251, 251, 251, new[] { 0.34, 0.84, 0.76 }[k]));
                g.BarLine = Solid(Rgba(9, 9, 11, 0.07));
            }
            else
            {
                Color[] tint = { Rgba(22, 22, 25, 0.36), Rgba(24, 24, 27, 0.9), Rgba(24, 24, 27, 0.93) };
                f.Background = Solid(blurred ? tint[k] : Hex("#1C1C1F"));
                f.Fill = Vertical(Rgba(255, 255, 255, 0.035), 0, Rgba(255, 255, 255, 0.008), 0.38, Rgba(255, 255, 255, 0), 1);
                f.Border = Solid(Rgba(0, 0, 0, 0.28));
                f.InnerRing = Solid(Rgba(255, 255, 255, 0.05));
                f.TopLine = Solid(Rgba(255, 255, 255, 0.10));
                f.Spec = Rgba(255, 255, 255, 0.24);
                f.SpecMid = Rgba(255, 255, 255, 0.06);
                f.SpecBottom = Rgba(255, 255, 255, 0.10);
                f.Glint = Rgba(255, 255, 255, 0.12);
                f.PressGlow = Rgba(255, 255, 255, 0.16);
                f.ShadowColor = Colors.Black;
                f.Shadows = new[] { new ShadowSpec(0.48, 32, 12, 8), new ShadowSpec(0.28, 13, 4, 2) };

                pill.Background = Solid(Rgba(255, 255, 255, 0.10));
                pill.Fill = Vertical(Rgba(255, 255, 255, 0.055), 0, Rgba(255, 255, 255, 0.014), 0.46, Rgba(0, 0, 0, 0.12), 1);
                pill.Border = Solid(Rgba(255, 255, 255, 0.14));
                pill.TopLine = Solid(Rgba(255, 255, 255, 0.20));
                pill.Shadows = new[] { new ShadowSpec(0.52, 14, 4, 5), new ShadowSpec(0.32, 3.5, 1, 0) };

                g.BarTint = Solid(Rgba(21, 21, 22, new[] { 0.38, 0.82, 0.76 }[k]));
                g.BarLine = Solid(Rgba(255, 255, 255, 0.08));
            }
            g.BarBlur = new[] { 10.0, 18, 24 }[k];

            pill.Spec = f.Spec;
            pill.SpecMid = f.SpecMid;
            pill.SpecBottom = f.SpecBottom;
            pill.Glint = f.Glint;
            pill.PressGlow = f.PressGlow;
            pill.GlintRadius = 110;
            pill.ShadowColor = f.ShadowColor;
            f.GlintRadius = 170;
            // 系统模糊层的强度是固定的（和雾面差不多），三档都整块垫满；清透靠更薄的底色让背后的颜色透出来。
            // 不垫满的话清透档会透出一层没模糊的桌面，背后的字像重影一样压在卡片的字上。
            f.Backdrop = true;

            g.Floating = f;
            g.Small = f.With(p.Dark
                ? new[] { new ShadowSpec(0.45, 8, 2, 0) }
                : new[] { new ShadowSpec(0.12, 7, 2, 0) });
            g.Pill = pill;
            return g;
        }

        static LinearGradientBrush Vertical(params object[] stops)
        {
            LinearGradientBrush b = new LinearGradientBrush();
            b.StartPoint = new Point(0, 0);
            b.EndPoint = new Point(0, 1);
            for (int i = 0; i < stops.Length; i += 2) b.GradientStops.Add(new GradientStop((Color)stops[i], Convert.ToDouble(stops[i + 1])));
            b.Freeze();
            return b;
        }

        static Palette LightPalette()
        {
            Palette p = new Palette();
            p.Dark = false;
            p.Text = Solid(Hex("#1C1C1F"));
            p.Text2 = Solid(Hex("#5B5B63"));
            p.Text3 = Solid(Hex("#8B8B93"));
            p.Window = Solid(Hex("#FBFBFB"));
            p.Lane = Solid(Hex("#F2F2F3"));
            p.Card = Solid(Hex("#FFFFFF"));
            p.CardRing = Solid(Hex("#E6E6E9"));
            p.Chip = Solid(Rgba(0, 0, 0, 0.05));
            p.Separator = Solid(Rgba(0, 0, 0, 0.10));
            p.RowHover = Rgba(0, 0, 0, 0.022);
            p.RowPress = Rgba(0, 0, 0, 0.05);
            p.ToolHover = Rgba(0, 0, 0, 0.05);
            p.ToolPress = Rgba(0, 0, 0, 0.08);
            p.SegTrack = Solid(Hex("#EEEEF0"));
            p.Clay = Solid(Hex("#D97757"));
            p.Star = Solid(Hex("#F0A020"));
            p.Focus = Hex("#2F6FEB");
            p.CloseHover = Hex("#C42B1C");

            p.Waiting = Hex("#E5602A");
            p.Failed = Hex("#E5484D");
            p.Done = Hex("#12A08A");
            p.Idle = Hex("#B4B4BB");
            p.Running = Hex("#2F6FEB");
            p.RunningTrack = Rgba(47, 111, 235, 0.16);
            p.WaitingText = Hex("#C9501E");
            p.FailedText = Hex("#C93A3F");
            p.DoneText = Hex("#0E8A76");
            p.WarnBg = Solid(Rgba(229, 96, 42, 0.06));
            p.WarnRing = Solid(Rgba(229, 96, 42, 0.18));
            p.Badge = Solid(Hex("#1C1C1F"));
            p.BadgeText = Solid(Hex("#FFFFFF"));

            p.ThumbScroll = Rgba(0, 0, 0, 0.22);
            p.ThumbHover = Rgba(0, 0, 0, 0.38);
            p.ThumbDrag = Rgba(47, 111, 235, 0.85);
            p.ScrollLane = Solid(Rgba(0, 0, 0, 0.03));

            p.Shadow = Hex("#000000");
            p.CardShadowOpacity = 0.06;

            p.MenuHover = Rgba(0, 0, 0, 0.05);
            return p;
        }

        static Palette DarkPalette()
        {
            Palette p = new Palette();
            p.Dark = true;
            p.Text = Solid(Hex("#EDEDEF"));
            p.Text2 = Solid(Hex("#A1A1AA"));
            p.Text3 = Solid(Hex("#7C7C85"));
            p.Window = Solid(Hex("#151516"));
            p.Lane = Solid(Hex("#1C1C1E"));
            p.Card = Solid(Hex("#232326"));
            p.CardRing = Solid(Rgba(255, 255, 255, 0.07));
            p.Chip = Solid(Rgba(255, 255, 255, 0.08));
            p.Separator = Solid(Rgba(255, 255, 255, 0.12));
            p.RowHover = Rgba(255, 255, 255, 0.025);
            p.RowPress = Rgba(255, 255, 255, 0.05);
            p.ToolHover = Rgba(255, 255, 255, 0.08);
            p.ToolPress = Rgba(255, 255, 255, 0.12);
            p.SegTrack = Solid(Hex("#1F1F22"));
            p.Clay = Solid(Hex("#D97757"));
            p.Star = Solid(Hex("#F5B83D"));
            p.Focus = Hex("#5B93FF");
            p.CloseHover = Hex("#C42B1C");

            p.Waiting = Hex("#F2804A");
            p.Failed = Hex("#F2555A");
            p.Done = Hex("#2EC4A5");
            p.Idle = Hex("#6B6B73");
            p.Running = Hex("#5B93FF");
            p.RunningTrack = Rgba(91, 147, 255, 0.20);
            p.WaitingText = Hex("#F59A6E");
            p.FailedText = Hex("#F57A7E");
            p.DoneText = Hex("#4FD1B5");
            p.WarnBg = Solid(Rgba(242, 128, 74, 0.08));
            p.WarnRing = Solid(Rgba(242, 128, 74, 0.22));
            p.Badge = Solid(Hex("#EDEDEF"));
            p.BadgeText = Solid(Hex("#151516"));

            p.ThumbScroll = Rgba(255, 255, 255, 0.22);
            p.ThumbHover = Rgba(255, 255, 255, 0.38);
            p.ThumbDrag = Rgba(91, 147, 255, 0.85);
            p.ScrollLane = Solid(Rgba(255, 255, 255, 0.04));

            p.Shadow = Hex("#000000");
            p.CardShadowOpacity = 0.30;

            p.MenuHover = Rgba(255, 255, 255, 0.07);
            return p;
        }
    }
}
