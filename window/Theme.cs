using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace SessionBoard
{
    /// <summary>玻璃的通透程度：清透、标准、雾面。</summary>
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
    /// 一种玻璃面的画法：半透明底色、上沿往下淡出的一层柔光、一圈细环、跟着指针的高光，以及形状外面的投影。
    /// 细环上亮下暗，最暗处在纯黑的桌面上也看得见。Lamp 是点亮时盖上去的重点色，LampRing、LampGlint 是那时的细环和高光。
    /// </summary>
    sealed class GlassSkin
    {
        public Brush Background, Fill, Ring, Lamp, LampRing;
        public Color Glint, PressGlow, LampGlint;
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
        public GlassSkin Floating, Small, Pill;
        /// <summary>完整窗口标题栏的玻璃条：底色、背后内容的模糊半径、滚动后出现的底边线。</summary>
        public Brush BarTint, BarLine;
        public double BarBlur;
    }

    /// <summary>
    /// 一套配色。底和字是偏暖的中性色，和 Claude 桌面端一致。整个界面只有一处大面积的颜色：
    /// 在等你的会话用重点色点亮（Lamp），上面的字用配它的墨色（Ink）。重点色是哪个工具的由用户选（Brand）。
    /// 出错、完成只在符号上用一点颜色，运行中和停下的都是中性色。
    /// </summary>
    sealed class Palette
    {
        public bool Dark;
        /// <summary>重点色用哪个工具的；左上角和空闲时的标记也是它的。</summary>
        public Tool Brand;

        public Brush Text, Text2, Text3;
        public Brush Window;
        /// <summary>重点色，标记和角标用。</summary>
        public Brush Accent;
        /// <summary>点亮的底：上浅下深一点点的重点色。</summary>
        public Brush Lamp, LampRing;
        /// <summary>重点色上的字：标题和内容用 Ink，时间和项目用 Ink2。</summary>
        public Color Ink, Ink2;
        /// <summary>浮窗卡片上操作按钮的底，和它压在重点色上时的底。</summary>
        public Color Chip, ChipOnLamp;
        public Brush Separator;
        /// <summary>一行悬停、按下时叠上去的颜色。</summary>
        public Color RowHover, RowPress, LampHover, LampPress;
        /// <summary>点亮的玻璃上跟着指针的高光。</summary>
        public Color LampGlint;
        /// <summary>工具按钮悬停、按下时的底。</summary>
        public Color ToolHover, ToolPress;
        public Brush Star;
        public Color CloseHover;

        public Color Failed, Done;
        /// <summary>转圈的弧和底下那一圈；压在重点色上时用另一对。</summary>
        public Color Spin, SpinTrack, SpinOnLamp, SpinTrackOnLamp;
        /// <summary>转速表：盘面、盘边的一圈、表心的盖子，和指针、红区的红。</summary>
        public Brush Dial, DialRing, DialCap, Redline;
        /// <summary>灯条上没亮的格。</summary>
        public Brush Unlit;
        /// <summary>每日用量图：没有用量的一格，和从少到多五档。用得最多的几天是红的，和转速表的红区一个意思。</summary>
        public Brush[] Heat;
        /// <summary>出错、完成角标上的数字。</summary>
        public Color BadgeInk;

        public Color ThumbScroll, ThumbHover, ThumbDrag;
        public Brush ScrollLane;
        public Color MenuHover;
    }

    static class Theme
    {
        static bool? forced;

        public static Palette Current { get; private set; }

        /// <summary>系统设置里的“透明效果”开着；关掉后浮窗不垫模糊层，玻璃换成不透明的。</summary>
        public static bool Transparency { get; private set; }

        /// <summary>深浅色、透明效果开关或者重点色变了。</summary>
        public static event EventHandler Changed;

        /// <summary>重点色用哪个工具的。</summary>
        public static Tool Brand
        {
            get { return Current.Brand; }
            set
            {
                if (value == Current.Brand) return;
                Current = For(Current.Dark, value);
                Raise();
            }
        }

        /// <summary>系统设置里关闭了动画效果时为 true；弹簧动画直接跳到终点，转圈放慢。</summary>
        public static bool ReducedMotion
        {
            get { return !SystemParameters.ClientAreaAnimation; }
        }

        public static void Init(bool? forceDark)
        {
            forced = forceDark;
            Current = For(forced ?? SystemDark(), Tool.Claude);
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
                if (dark != Current.Dark) Current = For(dark, Brand);
                Transparency = transparency;
                Raise();
            }));
        }

        static void Raise()
        {
            EventHandler handler = Changed;
            if (handler != null) handler(null, EventArgs.Empty);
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

        /// <summary>偏暖的白、偏暖的黑，叠在底色上分层次用。</summary>
        static Color Light(double a)
        {
            return Rgba(255, 250, 240, a);
        }

        static Color Shade(double a)
        {
            return Rgba(38, 30, 20, a);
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

        /// <summary>
        /// 一套配色。重点色照各家自己的来：Claude 是陶土色，Antigravity 是标志上最多的蓝，OpenCode 是它品牌说明里的灰。
        /// Codex 和 T3 Code 的标志只有黑白，深色界面上用白的，浅色界面上白的看不见，用黑的。
        /// </summary>
        public static Palette For(bool dark, Tool brand)
        {
            Palette p = dark ? DarkPalette() : LightPalette();
            p.Dark = dark;
            p.Brand = brand;
            switch (brand)
            {
                case Tool.Claude: SetAccent(p, "#E28A6E", "#D97757", "#1D120D", "#44210F"); break;
                case Tool.Antigravity: SetAccent(p, "#5C9EFF", "#3186FF", "#05122B", "#08214A"); break;
                case Tool.OpenCode:
                    if (dark) SetAccent(p, "#C2C2C2", "#AEAEAE", "#141414", "#383838");
                    else SetAccent(p, "#6A6A6A", "#626262", "#FFFFFF", "#EDEDED");
                    break;
                default:
                    if (dark) SetAccent(p, "#FFFFFF", "#ECECEC", "#0D0D0D", "#4D4D4D");
                    else SetAccent(p, "#3A3A3A", "#171717", "#FFFFFF", "#C8C8C8");
                    break;
            }
            p.CloseHover = Hex("#C42B1C");
            return p;
        }

        /// <summary>
        /// 定下重点色：点亮的底从 top 到 main，上面的字是 ink 和 ink2，叠在底上的几层也从这几个颜色来。
        /// 悬停和跟着指针的高光让底变亮，底是白的就变暗。
        /// </summary>
        static void SetAccent(Palette p, string top, string main, string ink, string ink2)
        {
            p.Accent = Solid(Hex(main));
            p.Lamp = Vertical(Hex(top), 0, Hex(main), 1);
            p.Ink = Hex(ink);
            p.Ink2 = Hex(ink2);
            bool white = Hex(top) == Colors.White, black = p.Ink == Colors.White;
            p.LampRing = white ? Vertical(Fade(p.Ink, 0.06), 0, Fade(p.Ink, 0.16), 1) : Vertical(Rgba(255, 255, 255, black ? 0.26 : 0.34), 0, Rgba(255, 255, 255, 0.10), 1);
            p.LampHover = white ? Fade(p.Ink, 0.05) : Rgba(255, 255, 255, 0.12);
            p.LampPress = Fade(p.Ink, black ? 0.2 : 0.10);
            p.LampGlint = white ? Fade(p.Ink, 0.06) : Rgba(255, 255, 255, 0.2);
            p.ChipOnLamp = Fade(p.Ink, 0.14);
            p.SpinOnLamp = p.Ink;
            p.SpinTrackOnLamp = Fade(p.Ink, 0.24);
        }

        static Color Fade(Color c, double a)
        {
            return Rgba(c.R, c.G, c.B, a);
        }

        /// <summary>
        /// 玻璃配方。三档只差底色的浓淡：系统模糊层的强度是固定的，都整块垫满，清透靠更薄的底色让背后的颜色透出来；
        /// 不垫满的话会透出一层没模糊的桌面，背后的字像重影一样压在卡片的字上。
        /// blurred 为 false 时底下没有背景模糊，底色换成不透明的。
        /// </summary>
        public static GlassLook Glass(Palette p, Clarity clarity, bool blurred)
        {
            GlassLook g = new GlassLook();
            int k = (int)clarity;
            GlassSkin f = new GlassSkin();
            GlassSkin pill = new GlassSkin();
            if (!p.Dark)
            {
                f.Background = Solid(blurred ? Rgba(255, 255, 255, new[] { 0.42, 0.82, 0.93 }[k]) : Hex("#FFFFFF"));
                f.Fill = Vertical(Rgba(255, 255, 255, 0.5), 0, Rgba(255, 255, 255, 0), 0.6);
                f.Ring = Solid(Shade(0.09));
                f.Glint = Rgba(255, 255, 255, 0.56);
                f.PressGlow = Rgba(255, 255, 255, 0.72);
                f.ShadowColor = Hex("#1A130B");
                f.Shadows = new[] { new ShadowSpec(0.16, 28, 10, 8), new ShadowSpec(0.07, 9, 3, 2) };

                pill.Background = Solid(Hex("#FFFFFF"));
                pill.Ring = Solid(Shade(0.08));
                pill.Shadows = new[] { new ShadowSpec(0.08, 4, 1, 0) };

                g.BarTint = Solid(Rgba(250, 249, 247, new[] { 0.5, 0.8, 0.88 }[k]));
                g.BarLine = Solid(Shade(0.07));
            }
            else
            {
                f.Background = Solid(blurred ? Rgba(33, 32, 30, new[] { 0.46, 0.82, 0.93 }[k]) : Hex("#2B2A28"));
                f.Fill = Vertical(Light(0.06), 0, Light(0), 0.6);
                f.Ring = Vertical(Light(0.22), 0, Light(0.11), 0.5, Light(0.09), 1);
                f.Glint = Light(0.10);
                f.PressGlow = Light(0.14);
                f.ShadowColor = Colors.Black;
                f.Shadows = new[] { new ShadowSpec(0.44, 28, 10, 8), new ShadowSpec(0.28, 10, 3, 2) };

                pill.Background = Solid(Light(0.12));
                pill.Ring = Vertical(Light(0.14), 0, Light(0.04), 1);
                pill.Shadows = new ShadowSpec[0];

                g.BarTint = Solid(Rgba(31, 30, 29, new[] { 0.5, 0.8, 0.88 }[k]));
                g.BarLine = Solid(Light(0.08));
            }
            g.BarBlur = new[] { 10.0, 18, 24 }[k];

            f.Lamp = p.Lamp;
            f.LampRing = p.LampRing;
            f.LampGlint = p.LampGlint;
            f.GlintRadius = 170;
            f.Backdrop = true;
            pill.Glint = f.Glint;
            pill.PressGlow = f.PressGlow;
            pill.GlintRadius = 110;
            pill.ShadowColor = f.ShadowColor;

            g.Floating = f;
            g.Small = f.With(new[] { new ShadowSpec(p.Dark ? 0.42 : 0.14, 7, 2, 0) });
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
            p.Text = Solid(Hex("#1C1B19"));
            p.Text2 = Solid(Hex("#57554F"));
            p.Text3 = Solid(Hex("#75726B"));
            p.Window = Solid(Hex("#FAF9F7"));
            p.Chip = Shade(0.07);
            p.Separator = Solid(Shade(0.12));
            p.RowHover = Shade(0.04);
            p.RowPress = Shade(0.08);
            p.ToolHover = Shade(0.06);
            p.ToolPress = Shade(0.10);
            p.Star = Solid(Hex("#C27F16"));

            p.Failed = Hex("#CC3842");
            p.Done = Hex("#1A8259");
            p.Spin = Hex("#6B6862");
            p.SpinTrack = Shade(0.14);
            p.Dial = Solid(Rgba(255, 255, 255, 0.9));
            p.DialRing = Vertical(Shade(0.12), 0, Shade(0.2), 1);
            p.DialCap = Solid(Hex("#2A2825"));
            p.Redline = Solid(Hex("#DC3226"));
            p.Unlit = Solid(Shade(0.09));
            p.Heat = new Brush[] { Solid(Shade(0.055)), Solid(Shade(0.15)), Solid(Shade(0.3)), Solid(Shade(0.52)), Solid(Shade(0.8)), p.Redline };
            p.BadgeInk = Hex("#FFFFFF");

            p.ThumbScroll = Shade(0.22);
            p.ThumbHover = Shade(0.38);
            p.ThumbDrag = Shade(0.52);
            p.ScrollLane = Solid(Shade(0.04));
            p.MenuHover = Shade(0.06);
            return p;
        }

        static Palette DarkPalette()
        {
            Palette p = new Palette();
            p.Text = Solid(Hex("#F5F4EF"));
            p.Text2 = Solid(Hex("#B8B5AC"));
            p.Text3 = Solid(Hex("#8F8C83"));
            p.Window = Solid(Hex("#1F1E1D"));
            p.Chip = Light(0.11);
            p.Separator = Solid(Light(0.13));
            p.RowHover = Light(0.05);
            p.RowPress = Light(0.09);
            p.ToolHover = Light(0.08);
            p.ToolPress = Light(0.13);
            p.Star = Solid(Hex("#EDBB57"));

            p.Failed = Hex("#F0626B");
            p.Done = Hex("#62C392");
            p.Spin = Hex("#D8D5CC");
            p.SpinTrack = Light(0.17);
            p.Dial = Solid(Rgba(0, 0, 0, 0.36));
            p.DialRing = Vertical(Light(0.28), 0, Light(0.09), 1);
            p.DialCap = Solid(Hex("#2E2C2A"));
            p.Redline = Solid(Hex("#FF5B4A"));
            p.Unlit = Solid(Light(0.12));
            p.Heat = new Brush[] { Solid(Light(0.055)), Solid(Light(0.15)), Solid(Light(0.31)), Solid(Light(0.53)), Solid(Light(0.82)), p.Redline };
            p.BadgeInk = Hex("#1F1E1D");

            p.ThumbScroll = Light(0.22);
            p.ThumbHover = Light(0.38);
            p.ThumbDrag = Light(0.52);
            p.ScrollLane = Solid(Light(0.04));
            p.MenuHover = Light(0.08);
            return p;
        }
    }
}
