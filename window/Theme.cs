using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace SessionBoard
{
    /// <summary>
    /// 一套配色，数值来自 Clean 风格设计稿：中性灰白的实色底，卡片靠一圈细描边和很浅的投影分出层次，
    /// 颜色只用在状态上。
    /// </summary>
    sealed class Palette
    {
        public bool Dark;

        public Brush Text, Text2, Text3;
        /// <summary>完整窗口：窗口底色、每组会话的托盘、托盘里一行一张的卡片和它的描边。</summary>
        public Brush Window, Lane, Card, CardRing;
        /// <summary>浮窗的工具条和卡片：底色和描边。</summary>
        public Brush Surface, SurfaceRing;
        /// <summary>数量标签、浮窗卡片上操作按钮的底。</summary>
        public Brush Chip;
        public Brush Separator;
        /// <summary>卡片行悬停、按下时叠上去的颜色。</summary>
        public Color RowHover, RowPress;
        /// <summary>工具按钮悬停、按下时的底。</summary>
        public Color ToolHover, ToolPress;
        public Brush SegTrack, SegThumb, SegThumbRing;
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

        /// <summary>
        /// 浮窗工具条和卡片的投影：浓淡、模糊半径、往下偏多少，以及投影源比形状往里收多少。
        /// 往里收的这一截对应 CSS 的负扩散：投影集中在下沿，上沿和两侧几乎看不到。
        /// </summary>
        public Color Shadow;
        public double FloatShadowOpacity, FloatShadowBlur, FloatShadowDepth, FloatShadowInset;
        /// <summary>完整窗口里卡片底下那道很浅的投影。</summary>
        public double CardShadowOpacity;

        public Brush MenuBackground, MenuBorder;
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
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        }

        static void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            Application app = Application.Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke(new Action(delegate
            {
                bool dark = forced ?? SystemDark();
                if (dark == Current.Dark) return;
                Current = For(dark);
                EventHandler handler = Changed;
                if (handler != null) handler(null, EventArgs.Empty);
            }));
        }

        public static bool SystemDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                    if (value is int) return (int)value == 0;
                }
            }
            catch (Exception) { }
            return false;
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
            p.Surface = Solid(Hex("#FFFFFF"));
            p.SurfaceRing = Solid(Rgba(0, 0, 0, 0.08));
            p.Chip = Solid(Rgba(0, 0, 0, 0.05));
            p.Separator = Solid(Rgba(0, 0, 0, 0.10));
            p.RowHover = Rgba(0, 0, 0, 0.022);
            p.RowPress = Rgba(0, 0, 0, 0.05);
            p.ToolHover = Rgba(0, 0, 0, 0.05);
            p.ToolPress = Rgba(0, 0, 0, 0.08);
            p.SegTrack = Solid(Hex("#EEEEF0"));
            p.SegThumb = Solid(Hex("#FFFFFF"));
            p.SegThumbRing = Solid(Rgba(0, 0, 0, 0.05));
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
            p.FloatShadowOpacity = 0.16;
            p.FloatShadowBlur = 18;
            p.FloatShadowDepth = 5;
            p.FloatShadowInset = 5;
            p.CardShadowOpacity = 0.06;

            p.MenuBackground = Solid(Hex("#FFFFFF"));
            p.MenuBorder = Solid(Rgba(0, 0, 0, 0.08));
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
            p.Surface = Solid(Hex("#1A1A1C"));
            p.SurfaceRing = Solid(Rgba(255, 255, 255, 0.10));
            p.Chip = Solid(Rgba(255, 255, 255, 0.08));
            p.Separator = Solid(Rgba(255, 255, 255, 0.12));
            p.RowHover = Rgba(255, 255, 255, 0.025);
            p.RowPress = Rgba(255, 255, 255, 0.05);
            p.ToolHover = Rgba(255, 255, 255, 0.08);
            p.ToolPress = Rgba(255, 255, 255, 0.12);
            p.SegTrack = Solid(Hex("#1F1F22"));
            p.SegThumb = Solid(Hex("#323236"));
            p.SegThumbRing = Solid(Rgba(255, 255, 255, 0.06));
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
            p.FloatShadowOpacity = 0.55;
            p.FloatShadowBlur = 22;
            p.FloatShadowDepth = 7;
            p.FloatShadowInset = 6;
            p.CardShadowOpacity = 0.30;

            p.MenuBackground = Solid(Hex("#232326"));
            p.MenuBorder = Solid(Rgba(255, 255, 255, 0.08));
            p.MenuHover = Rgba(255, 255, 255, 0.07);
            return p;
        }
    }
}
