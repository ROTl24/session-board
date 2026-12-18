using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SessionBoard
{
    /// <summary>Windows 原生调用：深色标题栏、圆角、窗口位置、显示器和缩放比例、原子替换文件。</summary>
    static class Native
    {
        const int DwmwaUseImmersiveDarkMode = 20;
        const int DwmwaWindowCornerPreference = 33;
        const int DwmwcpRound = 2;
        const int MovefileReplaceExisting = 0x1;
        const int MovefileWriteThrough = 0x8;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hwnd);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string existing, string replacement, int flags);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

        const int GwlStyle = -16;
        const int GwlExStyle = -20;
        const long WsSysMenu = 0x00080000;
        const long WsMaximizeBox = 0x00010000;
        const long WsExToolWindow = 0x00000080;

        /// <summary>
        /// 玻璃铺满整个窗口时，只要窗口带系统菜单样式，系统就会在右上角叠画自己的
        /// 最小化/最大化/关闭按钮，和窗口自绘的按钮重影。去掉系统菜单样式系统就不画了；
        /// Alt+F4 和任务栏的关闭照常可用。同时去掉最大化：看板只需要调大小，
        /// 双击标题栏也不会铺满屏幕。
        /// </summary>
        public static void UseOwnCaptionButtons(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            long style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
            SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(style & ~(WsSysMenu | WsMaximizeBox)));
        }

        /// <summary>浮窗不出现在 Alt+Tab 里。</summary>
        public static void MakeToolWindow(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            long style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style | WsExToolWindow));
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativePoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        static extern bool GetCursorPos(out NativePoint point);

        const uint SwpNoZOrder = 0x4;

        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromRect(ref NativeRect rect, uint flags);

        [DllImport("shcore.dll")]
        static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        static extern uint GetDpiForSystem();

        const uint MonitorDefaultToNull = 0;
        const uint MonitorDefaultToPrimary = 1;
        const uint MonitorDefaultToNearest = 2;
        const int MdtEffectiveDpi = 0;

        /// <summary>主显示器的工作区，物理像素。</summary>
        public static NativeRect PrimaryWorkArea()
        {
            return WorkAreaOf(MonitorFromPoint(new NativePoint(), MonitorDefaultToPrimary));
        }

        /// <summary>这个点所在（或离它最近的）显示器。</summary>
        public static IntPtr MonitorAt(Point point)
        {
            return MonitorFromPoint(ToNative(point), MonitorDefaultToNearest);
        }

        /// <summary>窗口所在（或离它最近的）显示器。</summary>
        public static IntPtr MonitorOf(IntPtr hwnd)
        {
            return MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        }

        /// <summary>这个点所在（或离它最近的）显示器的缩放比例，1 是 100%。</summary>
        public static double ScaleAt(Point point)
        {
            return ScaleOf(MonitorFromPoint(ToNative(point), MonitorDefaultToNearest));
        }

        /// <summary>主显示器的缩放比例。</summary>
        public static double PrimaryScale()
        {
            return ScaleOf(MonitorFromPoint(new NativePoint(), MonitorDefaultToPrimary));
        }

        static double ScaleOf(IntPtr monitor)
        {
            uint x, y;
            try
            {
                if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, MdtEffectiveDpi, out x, out y) == 0 && x > 0) return x / 96.0;
            }
            catch (Exception) { }
            return SystemScale();
        }

        /// <summary>
        /// 系统缩放比例（登录时主显示器的）。以前的版本只认这一个比例，存下的窗口位置是物理像素除以它，
        /// 换算回物理像素也用它。
        /// </summary>
        public static double SystemScale()
        {
            try
            {
                uint dpi = GetDpiForSystem();
                if (dpi > 0) return dpi / 96.0;
            }
            catch (Exception) { }
            return 1;
        }

        /// <summary>这块区域（物理像素）有没有落在某块显示器上。</summary>
        public static bool OnAnyScreen(NativeRect rect)
        {
            return MonitorFromRect(ref rect, MonitorDefaultToNull) != IntPtr.Zero;
        }

        /// <summary>窗口所在显示器的整块区域（含任务栏），物理像素。</summary>
        public static NativeRect MonitorArea(IntPtr hwnd)
        {
            MonitorInfo info = new MonitorInfo();
            info.Size = Marshal.SizeOf(typeof(MonitorInfo));
            if (GetMonitorInfo(MonitorFromWindow(hwnd, MonitorDefaultToNearest), ref info)) return info.Monitor;
            NativeRect r;
            GetWindowRect(hwnd, out r);
            return r;
        }

        static NativePoint ToNative(Point point)
        {
            return new NativePoint { X = (int)Math.Round(point.X), Y = (int)Math.Round(point.Y) };
        }

        public static NativeRect ReadRect(IntPtr pointer)
        {
            return (NativeRect)Marshal.PtrToStructure(pointer, typeof(NativeRect));
        }

        public static void WriteRect(IntPtr pointer, NativeRect rect)
        {
            Marshal.StructureToPtr(rect, pointer, false);
        }

        public static NativeRect WindowRect(IntPtr hwnd)
        {
            NativeRect r;
            GetWindowRect(hwnd, out r);
            return r;
        }

        /// <summary>只挪窗口（物理像素），不改大小和叠放次序，不激活。</summary>
        public static void MoveWindow(IntPtr hwnd, int x, int y)
        {
            SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
        }

        /// <summary>窗口所在（或离它最近的）显示器的工作区，物理像素，不含任务栏。</summary>
        public static NativeRect WorkArea(IntPtr hwnd)
        {
            return WorkAreaOf(MonitorFromWindow(hwnd, MonitorDefaultToNearest));
        }

        /// <summary>这个点所在（或离它最近的）显示器的工作区，物理像素。</summary>
        public static NativeRect WorkAreaAt(Point point)
        {
            return WorkAreaOf(MonitorFromPoint(ToNative(point), MonitorDefaultToNearest));
        }

        /// <summary>
        /// 工作区 work 的这条边外面紧挨着的是不是另一块显示器。along 是边上的位置：顶边给横坐标，左右边给纵坐标。
        /// 是的话不能吸在这条边上，藏到屏幕外的那截会出现在那块显示器上。
        /// </summary>
        public static bool BordersOtherScreen(NativeRect work, DockEdge edge, double along)
        {
            int a = (int)Math.Round(along);
            NativePoint inside, outside;
            switch (edge)
            {
                case DockEdge.Top:
                    inside = new NativePoint { X = a, Y = work.Top };
                    outside = new NativePoint { X = a, Y = work.Top - 1 };
                    break;
                case DockEdge.Left:
                    inside = new NativePoint { X = work.Left, Y = a };
                    outside = new NativePoint { X = work.Left - 1, Y = a };
                    break;
                case DockEdge.Right:
                    inside = new NativePoint { X = work.Right - 1, Y = a };
                    outside = new NativePoint { X = work.Right, Y = a };
                    break;
                default:
                    return false;
            }
            IntPtr beyond = MonitorFromPoint(outside, MonitorDefaultToNull);
            return beyond != IntPtr.Zero && beyond != MonitorFromPoint(inside, MonitorDefaultToNearest);
        }

        static NativeRect WorkAreaOf(IntPtr monitor)
        {
            MonitorInfo info = new MonitorInfo();
            info.Size = Marshal.SizeOf(typeof(MonitorInfo));
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info)) return info.Work;
            Rect area = SystemParameters.WorkArea;
            return new NativeRect { Left = (int)area.Left, Top = (int)area.Top, Right = (int)area.Right, Bottom = (int)area.Bottom };
        }

        public static Point CursorPosition()
        {
            NativePoint p;
            GetCursorPos(out p);
            return new Point(p.X, p.Y);
        }

        public static Point WindowPosition(IntPtr hwnd)
        {
            NativeRect r;
            GetWindowRect(hwnd, out r);
            return new Point(r.Left, r.Top);
        }

        /// <summary>窗口用系统的圆角（Windows 11 起才有；更早的系统上没有效果）。</summary>
        public static void RoundCorners(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int corner = DwmwcpRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));
        }

        public static void SetDark(Window window, bool dark)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int value = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
        }

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int processId);

        const uint SwpNoSize = 0x1;
        const uint SwpNoMove = 0x2;
        const uint SwpNoActivate = 0x10;

        /// <summary>
        /// 系统不允许后台进程抢焦点，SetForegroundWindow 可能无效；
        /// 先临时置顶再取消，窗口至少会出现在其他窗口上面。
        /// </summary>
        public static void BringToFront(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            const uint flags = SwpNoMove | SwpNoSize | SwpNoActivate;
            SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, flags);
            if (!window.Topmost) SetWindowPos(hwnd, new IntPtr(-2), 0, 0, 0, 0, flags);
            SetForegroundWindow(hwnd);
        }

        /// <summary>启动器自己有前台权限时，把它让给接下来启动的窗口进程。</summary>
        public static void AllowAnyForeground()
        {
            AllowSetForegroundWindow(-1);
        }

        /// <summary>用临时文件整体替换目标文件，读的一方不会读到写了一半的内容。</summary>
        public static void ReplaceFile(string temp, string target)
        {
            if (!MoveFileEx(temp, target, MovefileReplaceExisting | MovefileWriteThrough))
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
        }
    }
}
