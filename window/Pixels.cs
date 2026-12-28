using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SessionBoard
{
    /// <summary>
    /// 画特效的小画布：一格一个颜色，往数组里填好，再整张放大贴到窗口上。不用模糊，也不用发光，在处理器上也画得动。
    /// 颜色都是预乘过透明度的 ARGB，0 是空的。
    /// </summary>
    sealed class Pixels
    {
        /// <summary>4×4 的网点。盖住多少大于这一格的值就填，看着就是半透明。</summary>
        public static readonly double[] Dots = { 0.5 / 16, 8.5 / 16, 2.5 / 16, 10.5 / 16, 12.5 / 16, 4.5 / 16, 14.5 / 16, 6.5 / 16, 3.5 / 16, 11.5 / 16, 1.5 / 16, 9.5 / 16, 15.5 / 16, 7.5 / 16, 13.5 / 16, 5.5 / 16 };

        public readonly int Width;
        public readonly int Height;
        public readonly int[] Cells;
        /// <summary>正在画的多边形的角，和它每一行盖住的格子：从 left 到 right 之前。</summary>
        readonly double[] cornerX = new double[32];
        readonly double[] cornerY = new double[32];
        int corners;
        readonly int[] left;
        readonly int[] right;
        /// <summary>这一帧画过的那一块：从第几列、第几行，到第几列、第几行之前。</summary>
        int fromX;
        int fromY;
        int toX;
        int toY;

        public Pixels(int width, int height)
        {
            Width = width;
            Height = height;
            Cells = new int[width * height];
            left = new int[height];
            right = new int[height];
            fromX = width;
            fromY = height;
        }

        /// <summary>这一帧画过东西没有。没画过的不用贴，也不用擦。</summary>
        public bool Used
        {
            get { return toX > fromX; }
        }

        /// <summary>画过的都在这一块里。</summary>
        public Int32Rect Drawn
        {
            get { return new Int32Rect(fromX, fromY, toX - fromX, toY - fromY); }
        }

        public void Wipe()
        {
            if (!Used) return;
            Array.Clear(Cells, fromY * Width, (toY - fromY) * Width);
            fromX = Width;
            fromY = Height;
            toX = toY = 0;
        }

        /// <summary>整张填满。</summary>
        public void Fill(int color)
        {
            Touch(0, 0, Width, Height);
            for (int i = 0; i < Cells.Length; i++) Cells[i] = color;
        }

        /// <summary>从 (a, top) 到 (b, bottom) 之前要画东西了。直接写 Cells 的地方自己说一声。</summary>
        public void Touch(int a, int top, int b, int bottom)
        {
            if (a < fromX) fromX = a;
            if (top < fromY) fromY = top;
            if (b > toX) toX = b;
            if (bottom > toY) toY = bottom;
        }

        /// <summary>四舍五入，正好一半时往大的方向。Math.Round 遇到一半会往偶数靠，东西匀速移动时看着一顿一顿的。</summary>
        public static int Round(double x)
        {
            return (int)(x + 65536.5) - 65536;
        }

        public void Dot(int x, int y, int color)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            Touch(x, y, x + 1, y + 1);
            Cells[y * Width + x] = color;
        }

        /// <summary>第 y 行从 a 到 b 之前。</summary>
        public void Row(int a, int b, int y, int color)
        {
            if (y < 0 || y >= Height) return;
            if (a < 0) a = 0;
            if (b > Width) b = Width;
            if (b <= a) return;
            Touch(a, y, b, y + 1);
            for (int i = y * Width + a, end = y * Width + b; i < end; i++) Cells[i] = color;
        }

        /// <summary>从 (a, top) 到 (b, bottom) 之前擦干净。没画过的地方本来就是空的，不用管。</summary>
        public void Erase(int a, int top, int b, int bottom)
        {
            int from = Math.Max(a, fromX), count = Math.Min(b, toX) - from;
            for (int y = Math.Max(top, fromY); count > 0 && y < Math.Min(bottom, toY); y++) Array.Clear(Cells, y * Width + from, count);
        }

        /// <summary>同 Row，cover 小于 1 时按网点抽掉一部分。</summary>
        void Row(int a, int b, int y, int color, double cover)
        {
            if (cover >= 1)
            {
                Row(a, b, y, color);
                return;
            }
            if (a < 0) a = 0;
            if (b > Width) b = Width;
            if (y < 0 || y >= Height || b <= a) return;
            Touch(a, y, b, y + 1);
            int line = (y & 3) << 2;
            for (int x = a; x < b; x++)
            {
                if (cover > Dots[line | x & 3]) Cells[y * Width + x] = color;
            }
        }

        public void Box(double x, double y, int width, int height, int color)
        {
            int a = Round(x);
            int top = Round(y);
            for (int j = 0; j < height; j++) Row(a, a + width, top + j, color);
        }

        public void Disc(double x, double y, double r, int color)
        {
            if (r < 0.6)
            {
                Dot(Round(x), Round(y), color);
                return;
            }
            for (int j = (int)Math.Ceiling(y - r); j <= y + r; j++)
            {
                double k = Math.Sqrt(Math.Max(0, r * r - (j - y) * (j - y)));
                Row(Round(x - k), Round(x + k) + 1, j, color);
            }
        }

        /// <summary>外沿半径 r、宽 width 的圆环。</summary>
        public void Ring(double x, double y, double r, double width, int color, double cover = 1)
        {
            double inner = Math.Max(0, r - width);
            for (int j = Math.Max(0, (int)Math.Ceiling(y - r)); j <= y + r && j < Height; j++)
            {
                double d = (j - y) * (j - y);
                double a = Math.Sqrt(Math.Max(0, r * r - d));
                double k = inner * inner - d;
                if (k <= 0)
                {
                    Row(Round(x - a), Round(x + a) + 1, j, color, cover);
                    continue;
                }
                double n = Math.Sqrt(k);
                Row(Round(x - a), Round(x - n), j, color, cover);
                Row(Round(x + n) + 1, Round(x + a) + 1, j, color, cover);
            }
        }

        public void Line(double fromX, double fromY, double toX, double toY, int color, int width = 1)
        {
            int x = Round(fromX), y = Round(fromY), endX = Round(toX), endY = Round(toY);
            int dx = Math.Abs(endX - x), dy = -Math.Abs(endY - y);
            int sx = x < endX ? 1 : -1, sy = y < endY ? 1 : -1;
            int e = dx + dy;
            while (true)
            {
                if (width > 1) Box(x, y, width, width, color);
                else Dot(x, y, color);
                if (x == endX && y == endY) return;
                int k = 2 * e;
                if (k >= dy)
                {
                    e += dy;
                    x += sx;
                }
                if (k <= dx)
                {
                    e += dx;
                    y += sy;
                }
            }
        }

        /// <summary>凸多边形，一个角一个角地给，给完用 Fill 或者 Spans 收尾。</summary>
        public void Corner(double x, double y)
        {
            cornerX[corners] = x;
            cornerY[corners++] = y;
        }

        /// <summary>
        /// 算出刚才那些角围住的格子：从 first 行到 last 行，每行从 Left(y) 到 Right(y) 之前。没有一行在画布里时 last 小于 first。
        /// 拿去自己填的，这些格子都算画过了。
        /// </summary>
        public void Spans(out int first, out int last)
        {
            double top = double.MaxValue, low = double.MinValue;
            for (int i = 0; i < corners; i++)
            {
                top = Math.Min(top, cornerY[i]);
                low = Math.Max(low, cornerY[i]);
            }
            first = Math.Max(0, Round(top));
            last = Math.Min(Height - 1, Round(low));
            for (int y = first; y <= last; y++)
            {
                double a = double.MaxValue, b = double.MinValue;
                double m = Math.Max(top, Math.Min(low, y));
                for (int i = 0; i < corners; i++)
                {
                    int next = i + 1 == corners ? 0 : i + 1;
                    double px = cornerX[i], py = cornerY[i], qx = cornerX[next], qy = cornerY[next];
                    if (py > m && qy > m || py < m && qy < m) continue;
                    if (py == qy)
                    {
                        a = Math.Min(a, Math.Min(px, qx));
                        b = Math.Max(b, Math.Max(px, qx));
                        continue;
                    }
                    double x = px + (qx - px) * (m - py) / (qy - py);
                    a = Math.Min(a, x);
                    b = Math.Max(b, x);
                }
                left[y] = Math.Max(0, Round(Math.Max(-9999, Math.Min(9999, a))));
                right[y] = Math.Min(Width, Round(Math.Max(-9999, Math.Min(9999, b))) + 1);
                if (right[y] > left[y]) Touch(left[y], y, right[y], y + 1);
            }
            corners = 0;
        }

        public int Left(int y)
        {
            return left[y];
        }

        public int Right(int y)
        {
            return right[y];
        }

        public void Fill(int color, double cover)
        {
            int first, last;
            Spans(out first, out last);
            for (int y = first; y <= last; y++) Row(left[y], right[y], y, color, cover);
        }

        /// <summary>以 (x, y) 为中心画一张 PixelArt，zoom 是一格画成几格见方。</summary>
        public void Draw(PixelArt art, double x, double y, bool flip = false, int zoom = 1)
        {
            int a = Round(x - art.Width * zoom / 2.0);
            int top = Round(y - art.Height * zoom / 2.0);
            for (int j = 0; j < art.Height; j++)
            {
                for (int i = 0; i < art.Width; i++)
                {
                    int color = art.Cells[j * art.Width + (flip ? art.Width - 1 - i : i)];
                    if (color == 0) continue;
                    if (zoom > 1) Box(a + i * zoom, top + j * zoom, zoom, zoom, color);
                    else Dot(a + i, top + j, color);
                }
            }
        }
    }

    /// <summary>写在代码里的小图：一个字符一格，字符对应的颜色写成 "#7A3F00" 这样，没写到的字符是空的。</summary>
    sealed class PixelArt
    {
        public readonly int Width;
        public readonly int Height;
        public readonly int[] Cells;

        /// <summary>colors 是一个字符、一个颜色，接着下一个字符……</summary>
        public PixelArt(string[] rows, params object[] colors)
        {
            Width = rows[0].Length;
            Height = rows.Length;
            Cells = new int[Width * Height];
            for (int i = 0; i < Cells.Length; i++)
            {
                int at = Array.IndexOf(colors, rows[i / Width][i % Width]);
                if (at >= 0) Cells[i] = Shade.Rgb((int)colors[at + 1]);
            }
        }
    }

    /// <summary>一档的几种颜色，从亮到暗；Night 是升到这一档时四周压下来的夜色。</summary>
    sealed class Shade
    {
        public readonly int Lite;
        public readonly int Main;
        public readonly int Deep;
        public readonly int Pale;
        public readonly int Night;

        Shade(int lite, int main, int deep, int pale, int night)
        {
            Lite = Rgb(lite);
            Main = Rgb(main);
            Deep = Rgb(deep);
            Pale = Rgb(pale);
            Night = Rgb(night);
        }

        public static readonly int White = Rgb(0xFFFFFF);
        /// <summary>描边的黑，和卡上小人的线条是同一种。</summary>
        public static readonly int Ink = Rgb(0x1A0505);
        public static readonly int Gold = Rgb(0xFFC629);

        /// <summary>白、绿、蓝、紫、红、金、彩。</summary>
        public static readonly Shade[] Tiers =
        {
            new Shade(0xFFFFFF, 0xD3DDE6, 0x8FA1B1, 0xF3F7FA, 0x161C26),
            new Shade(0xA5EFB5, 0x3FC06F, 0x17804A, 0xEEFBF0, 0x05231A),
            new Shade(0xA3D4FF, 0x3A93F8, 0x1557C0, 0xEAF4FF, 0x07183A),
            new Shade(0xD9BCFF, 0x9A5CF6, 0x5F25BD, 0xF4EDFF, 0x190A38),
            new Shade(0xFFB1A3, 0xF2483D, 0xA8141C, 0xFFEEEA, 0x2C060C),
            new Shade(0xFFF3A8, 0xFFC629, 0xB86E00, 0xFFF8DE, 0x2A1602),
            new Shade(0xFFFFFF, 0xFF6BC4, 0x4C8DFF, 0xFFFFFF, 0x0D0A30),
        };

        /// <summary>彩的那一档转着圈用的八种颜色。</summary>
        public static readonly int[] Candy = Array.ConvertAll(CardArt.Rainbow, color => Rgb(color.R << 16 | color.G << 8 | color.B));

        public static int Rgb(int hex)
        {
            return unchecked((int)0xFF000000) | hex;
        }

        /// <summary>半透明的颜色，alpha 从 0 到 1。</summary>
        public static int Clear(int color, double alpha)
        {
            int a = Pixels.Round(255 * Math.Max(0, Math.Min(1, alpha)));
            return a << 24 | (color >> 16 & 255) * a / 255 << 16 | (color >> 8 & 255) * a / 255 << 8 | (color & 255) * a / 255;
        }

        /// <summary>两种不透明的颜色之间，t 是 0 时是 a。</summary>
        public static int Mix(int a, int b, double t)
        {
            int k = Pixels.Round(256 * t);
            return Rgb(Blend(a >> 16 & 255, b >> 16 & 255, k) << 16 | Blend(a >> 8 & 255, b >> 8 & 255, k) << 8 | Blend(a & 255, b & 255, k));
        }

        static int Blend(int a, int b, int k)
        {
            return a + (b - a) * k / 256;
        }
    }

    /// <summary>
    /// 每一帧都在变的一张图，只把画过的那一块贴到窗口上：窗口在处理器上合成，贴上去的地方空着也要一个像素一个像素地过。
    /// 用 Clip 裁的话 WPF 会另垫一整层，慢一倍，所以拿图当画刷，去填一个矩形。
    /// </summary>
    abstract class LiveImage : FrameworkElement
    {
        readonly TranslateTransform place = new TranslateTransform();
        readonly RectangleGeometry part = new RectangleGeometry();
        double cell;

        protected LiveImage()
        {
            IsHitTestVisible = false;
            Visibility = Visibility.Hidden;
            RenderTransform = place;
            // 不插值：格子的边是齐的，在处理器上也比插值快五倍。
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        }

        /// <summary>没备好时是 null。</summary>
        protected WriteableBitmap Image { get; private set; }

        /// <summary>备好一张 width×height 格的图，一格 cell DIP。</summary>
        protected void Create(int width, int height, double cell)
        {
            this.cell = cell;
            Image = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
            InvalidateVisual();
        }

        /// <summary>图的左上角摆在 (left, top)（DIP），只露出 drawn 这一块（格）。</summary>
        protected void Place(double left, double top, Int32Rect drawn)
        {
            Visibility = Visibility.Visible;
            place.X = left;
            place.Y = top;
            part.Rect = new Rect(drawn.X * cell, drawn.Y * cell, drawn.Width * cell, drawn.Height * cell);
        }

        public void Hide()
        {
            Visibility = Visibility.Hidden;
        }

        /// <summary>用完了，把图放掉。</summary>
        public virtual void Release()
        {
            Hide();
            Image = null;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (Image == null) return;
            Rect whole = new Rect(0, 0, Image.PixelWidth, Image.PixelHeight);
            ImageBrush brush = new ImageBrush(Image) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = whole, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, whole.Width * cell, whole.Height * cell) };
            dc.DrawGeometry(brush, null, part);
        }
    }

    /// <summary>把一张小画布贴到窗口上，一格 2 DIP。</summary>
    sealed class PixelLayer : LiveImage
    {
        public const double Cell = 2;

        /// <summary>贴上这一帧，左上角放在 (left, top)（DIP）。空的整层收起来，一点不画。</summary>
        public void Show(Pixels pixels, double left, double top)
        {
            if (!pixels.Used)
            {
                Hide();
                return;
            }
            if (Image == null) Create(pixels.Width, pixels.Height, Cell);
            // 四周多带一格空的：缩放比例不是整数时，边上的像素有一半在外面，那里不能留着以前的画。
            Int32Rect drawn = pixels.Drawn;
            int x = Math.Max(0, drawn.X - 1), y = Math.Max(0, drawn.Y - 1);
            drawn = new Int32Rect(x, y, Math.Min(pixels.Width, drawn.X + drawn.Width + 1) - x, Math.Min(pixels.Height, drawn.Y + drawn.Height + 1) - y);
            Image.WritePixels(drawn, pixels.Cells, pixels.Width * 4, y * pixels.Width + x);
            Place(left, top, drawn);
        }
    }
}
