using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SessionBoard
{
    /// <summary>
    /// 一张要投影到 Surface 上的图，颜色是预乘过透明度的 ARGB。四周多留一圈空的，取边上的颜色时不用看越没越界。
    /// </summary>
    sealed class Sheet
    {
        public readonly int Width;
        public readonly int Height;
        /// <summary>一行有几个，比 Width 多两个。</summary>
        public readonly int Stride;
        public readonly int[] Cells;
        /// <summary>一格是几 DIP。</summary>
        public readonly double Cell;
        /// <summary>改过几次内容，Surface 靠它知道要不要重画。</summary>
        public int Edition;
        /// <summary>转动、放大时不动的那一点，从左上角算（格）。</summary>
        public Point Pivot;

        public Sheet(int width, int height, double cell)
        {
            Width = width;
            Height = height;
            Stride = width + 2;
            Cells = new int[Stride * (height + 2)];
            Cell = cell;
            Pivot = new Point(width / 2.0, height / 2.0);
        }

        /// <summary>从一张大图里裁出来的一块。</summary>
        public static Sheet Cut(Picture from, Int32Rect at, double cell, Point pivot)
        {
            Sheet sheet = new Sheet(at.Width, at.Height, cell) { Pivot = pivot };
            for (int y = 0; y < at.Height; y++) Array.Copy(from.Pixels, (at.Y + y) * from.Width + at.X, sheet.Cells, sheet.At(0, y), at.Width);
            return sheet;
        }

        /// <summary>第 x 列第 y 行在 Cells 里排第几。</summary>
        public int At(int x, int y)
        {
            return (y + 1) * Stride + x + 1;
        }

        /// <summary>把一种颜色盖到另一种上面。</summary>
        public static int Over(int below, int color)
        {
            int clear = 255 - (color >> 24 & 255);
            if (clear == 0) return color;
            if (color == 0) return below;
            // 每个颜色乘上还透过多少，两个两个一起算。
            uint k = (uint)(clear + (clear >> 7)), b = (uint)below;
            return color + (int)(((b & 0xFF00FF) * k >> 8 & 0xFF00FF) | ((b >> 8 & 0xFF00FF) * k & 0xFF00FF00));
        }

        /// <summary>两种颜色之间，t 是 0 时是 a，256 时是 b。</summary>
        public static int Between(int a, int b, int t)
        {
            uint u = (uint)a, v = (uint)b, k = (uint)t, l = 256 - k;
            return (int)(((u & 0xFF00FF) * l + (v & 0xFF00FF) * k >> 8 & 0xFF00FF) | ((u >> 8 & 0xFF00FF) * l + (v >> 8 & 0xFF00FF) * k & 0xFF00FF00));
        }
    }

    /// <summary>
    /// 一块自己算的画面：把图按各自的位置、角度投影上去，一个像素一个像素地取颜色。
    /// WPF 在处理器上画图，带透视的画不了，斜着放大的不是慢就是毛边。
    /// </summary>
    sealed class Surface : LiveImage
    {
        /// <summary>眼睛离卡多远（DIP）：越小，歪着的时候近大远小越明显。</summary>
        const double Distance = 550;

        /// <summary>要画的一张图，和它摆成什么样。</summary>
        public struct Layer
        {
            public Sheet Sheet;
            public Smash.Pose Pose;
            readonly int edition;

            public Layer(Sheet sheet, Smash.Pose pose)
            {
                Sheet = sheet;
                Pose = pose;
                edition = sheet.Edition;
            }
        }

        /// <summary>一张图投影过来以后，画面上的一点对应图上的哪一点。</summary>
        struct Lens
        {
            public Sheet Sheet;
            /// <summary>图的 Pivot 落在画面的哪里（像素）。</summary>
            public double X, Y;
            public double UX, UY, VX, VY, WX, WY;
            /// <summary>一格有几个像素，不到一个的按一个算；按 1/256 存。</summary>
            public int Sharp;
            public int Fade;
            public int Left, Right, Top, Bottom;
        }

        double scale;
        int[] row;
        /// <summary>画面上现在是什么：和要画的一模一样就不动它，窗口也不用重新合成这一块。</summary>
        Vector shownAt;
        Layer[] shown;

        /// <summary>画面正中往左右各有多宽，没备好时是 0。</summary>
        public double Room { get; private set; }

        /// <summary>备好一块画面，正中往左右各 halfWidth、往上下各 halfHeight（DIP），要装得下转到最大的时候。</summary>
        public void Prepare(double halfWidth, double halfHeight, double scale)
        {
            this.scale = scale;
            Room = halfWidth;
            // 宽高都是双数，正中落在两个像素之间：图也是这样摆的，停着的时候一个像素对一个像素。
            Create(2 * (int)Math.Ceiling(halfWidth * scale), 2 * (int)Math.Ceiling(halfHeight * scale), 1 / scale);
            row = new int[Image.PixelWidth];
            shown = null;
        }

        /// <summary>
        /// 一张张画上去，后面的盖住前面的；画面跟着最后一张走。center 是各张图的位置从哪里算（父元素里的第几个像素）。
        /// </summary>
        public void Show(Vector center, params Layer[] layers)
        {
            if (Visibility == Visibility.Visible && shown != null && center == shownAt && layers.SequenceEqual(shown)) return;
            shownAt = center;
            shown = layers;
            Vector middle = center + layers[layers.Length - 1].Pose.At * scale;
            middle = new Vector(Pixels.Round(middle.X), Pixels.Round(middle.Y));
            Lens[] lenses = Array.ConvertAll(layers, layer => Aim(layer, center + layer.Pose.At * scale - middle));
            int left = lenses.Min(lens => lens.Left), right = lenses.Max(lens => lens.Right), top = lenses.Min(lens => lens.Top), bottom = lenses.Max(lens => lens.Bottom);
            if (right <= left || bottom <= top)
            {
                Hide();
                return;
            }
            Int32Rect drawn = new Int32Rect(left, top, right - left, bottom - top);
            Place((middle.X - Image.PixelWidth / 2) / scale, (middle.Y - Image.PixelHeight / 2) / scale, drawn);
            Image.Lock();
            for (int y = top; y < bottom; y++)
            {
                Array.Clear(row, left, right - left);
                for (int i = 0; i < lenses.Length; i++) if (y >= lenses[i].Top && y < lenses[i].Bottom) Trace(ref lenses[i], y);
                Marshal.Copy(row, left, Image.BackBuffer + y * Image.BackBufferStride + 4 * left, right - left);
            }
            Image.AddDirtyRect(drawn);
            Image.Unlock();
        }

        public override void Release()
        {
            base.Release();
            Room = 0;
            row = null;
        }

        /// <summary>
        /// 先按 Pose 放大、在平面里转，再左右歪、上下歪，最后按远近缩小，和网页里 perspective rotateX rotateY rotate scale 一样。
        /// 画的时候是倒过来问的：画面上的这一点是图上的哪一点。at 是图的 Pivot 离画面正中几个像素。
        /// </summary>
        Lens Aim(Layer layer, Vector at)
        {
            Sheet sheet = layer.Sheet;
            Smash.Pose pose = layer.Pose;
            double turn = pose.Turn * Math.PI / 180, up = pose.TiltX * Math.PI / 180, aside = pose.TiltY * Math.PI / 180;
            double sx = pose.ScaleX * sheet.Cell * scale, sy = pose.ScaleY * sheet.Cell * scale, far = Distance * scale;
            double cosTurn = Math.Cos(turn), sinTurn = Math.Sin(turn), cosUp = Math.Cos(up), sinUp = Math.Sin(up), cosAside = Math.Cos(aside), sinAside = Math.Sin(aside);
            // 图上的 (x, y) 到了 (a x + b y, c x + d y)，远近的倍数是 1 + g x + h y。
            double a = sx * cosTurn * cosAside, b = -sy * sinTurn * cosAside;
            double c = sx * (sinTurn * cosUp + cosTurn * sinAside * sinUp), d = sy * (cosTurn * cosUp - sinTurn * sinAside * sinUp);
            double g = -sx * (sinTurn * sinUp - cosTurn * sinAside * cosUp) / far, h = -sy * (cosTurn * sinUp + sinTurn * sinAside * cosUp) / far;
            double area = a * d - b * c;
            Lens lens = new Lens
            {
                Sheet = sheet, X = Image.PixelWidth / 2 + at.X, Y = Image.PixelHeight / 2 + at.Y, UX = d / area, UY = -b / area, VX = -c / area, VY = a / area,
                Sharp = (int)(256 * Math.Max(1, Math.Min(200, Math.Sqrt(Math.Abs(area))))), Fade = Pixels.Round(256 * pose.Opacity),
            };
            lens.WX = g * lens.UX + h * lens.VX;
            lens.WY = g * lens.UY + h * lens.VY;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < 4; i++)
            {
                double x = (i % 2 == 0 ? 0 : sheet.Width) - sheet.Pivot.X, y = (i < 2 ? 0 : sheet.Height) - sheet.Pivot.Y, w = g * x + h * y + 1;
                double px = (a * x + b * y) / w + lens.X, py = (c * x + d * y) / w + lens.Y;
                minX = Math.Min(minX, px);
                maxX = Math.Max(maxX, px);
                minY = Math.Min(minY, py);
                maxY = Math.Max(maxY, py);
            }
            lens.Left = (int)Math.Max(0, Math.Floor(minX) - 1);
            lens.Right = (int)Math.Min(Image.PixelWidth, Math.Ceiling(maxX) + 1);
            lens.Top = (int)Math.Max(0, Math.Floor(minY) - 1);
            lens.Bottom = (int)Math.Min(Image.PixelHeight, Math.Ceiling(maxY) + 1);
            return lens;
        }

        /// <summary>
        /// 画第 y 行。一格放大成几个像素时，格子中间是一整片颜色，只在两格交界的一个像素里过渡，边是齐的，斜着也不毛。
        /// 远近每 16 个像素算准一次，中间按直线走，看不出差别，快得多。位置按 1/65536 格存成整数。
        /// </summary>
        void Trace(ref Lens lens, int y)
        {
            const int Run = 16;
            Sheet sheet = lens.Sheet;
            int[] cells = sheet.Cells, to = row;
            int stride = sheet.Stride, sharp = lens.Sharp, fade = lens.Fade;
            double py = y + 0.5 - lens.Y, u0 = lens.UY * py, v0 = lens.VY * py, w0 = 1 - lens.WY * py;
            // 图四周有一圈空的，格子的编号都加一；取的是四个格子的中心，再减半格。多出来的一点点是补取整时丢掉的。
            double x0 = (sheet.Pivot.X + 0.5) * 65536 + 2, y0 = (sheet.Pivot.Y + 0.5) * 65536 + 2;
            uint mostX = (uint)(sheet.Width + 1 << 16), mostY = (uint)(sheet.Height + 1 << 16);
            for (int x = lens.Left; x < lens.Right;)
            {
                int end = Math.Min(x + Run, lens.Right);
                double a = x + 0.5 - lens.X, b = end + 0.5 - lens.X, wa = 65536 / (w0 - lens.WX * a), wb = 65536 / (w0 - lens.WX * b);
                int u = (int)((lens.UX * a + u0) * wa + x0), v = (int)((lens.VX * a + v0) * wa + y0);
                int du = ((int)((lens.UX * b + u0) * wb + x0) - u) / (end - x), dv = ((int)((lens.VX * b + v0) * wb + y0) - v) / (end - x);
                for (; x < end; x++, u += du, v += dv)
                {
                    if ((uint)u >= mostX || (uint)v >= mostY) continue;
                    int at = (v >> 16) * stride + (u >> 16);
                    int right = (((u & 0xFFFF) - 32768) * sharp >> 16) + 128, down = (((v & 0xFFFF) - 32768) * sharp >> 16) + 128;
                    int color;
                    if (down >= 256) at += stride;
                    if (right >= 256) at++;
                    bool level = right <= 0 || right >= 256, plumb = down <= 0 || down >= 256;
                    if (level && plumb) color = cells[at];
                    else if (plumb) color = Sheet.Between(cells[at], cells[at + 1], right);
                    else if (level) color = Sheet.Between(cells[at], cells[at + stride], down);
                    else color = Sheet.Between(Sheet.Between(cells[at], cells[at + 1], right), Sheet.Between(cells[at + stride], cells[at + stride + 1], right), down);
                    if (color == 0) continue;
                    if (fade < 256) color = Sheet.Between(0, color, fade);
                    to[x] = Sheet.Over(to[x], color);
                }
            }
        }
    }

    /// <summary>卡本身：边框、底色和底下露出来的一截厚度。cards.png 里一格 4 DIP，上面一排是正面，下面一排是一扇空的窗。</summary>
    static class CardBody
    {
        public const int Columns = 50;
        public const int Rows = 70;
        /// <summary>厚度再加两格。</summary>
        public const int Tall = Rows + 2;

        static readonly int shell = Shade.Rgb(0x0F2233);
        static readonly int rainbowEdge = Shade.Rgb(0x7A3FD0);

        public static int[] Cells(Picture cards, int tone, bool back)
        {
            int[] body = new int[Columns * Tall];
            for (int i = 0; i < body.Length; i++)
            {
                int x = i % Columns, y = i / Columns;
                int color = y < Rows ? cards.Pixels[(back ? Rows + y : y) * cards.Width + tone * Columns + x] : 0;
                if (color == 0 && x >= 1 && x < Columns - 1 && y >= Rows - 4 && y < Rows + 1) color = tone == Sticker.Tiers.Length - 1 ? rainbowEdge : Shade.Tiers[tone].Deep;
                if (color == 0 && y >= 2 && cards.Pixels[(y - 2) * cards.Width + x] != 0) color = shell;
                body[i] = color;
            }
            return body;
        }

        /// <summary>卡的四角缺一块：从上往下第 y 行（一格 2 DIP）两头各空几格。</summary>
        public static int Cut(int y)
        {
            int v = Math.Min(y, 2 * Rows - 1 - y) / 2;
            return v < 1 ? 6 : v < 3 ? 2 : 0;
        }
    }

    /// <summary>卡的背面，一格 2 DIP：窗户、从里面透出来的光、她、小金锤、玻璃和裂纹。</summary>
    sealed class CardRear
    {
        /// <summary>smash.png 里她的一个样子有几格，头发那一张排第几；小金锤、大锤子和「新」字在哪。</summary>
        const int GirlWidth = 41;
        const int GirlHeight = 42;
        const int Tail = 8;
        static readonly Int32Rect gold = new Int32Rect(32, 42, 12, 11);
        static readonly Int32Rect mallet = new Int32Rect(0, 42, 32, 33);
        static readonly Int32Rect fresh = new Int32Rect(48, 42, 35, 47);
        /// <summary>窗户里看得见她的那一片：从第几格到第几格。</summary>
        const int WindowLeft = 8;
        const int WindowTop = 8;
        const int WindowRight = 92;
        const int WindowBottom = 118;

        readonly Picture cards;
        readonly Picture sprites = CardArt.Read("smash.png");
        readonly Pixels glass = new Pixels(2 * CardBody.Columns, 2 * CardBody.Rows);
        readonly Pixels inner = new Pixels(CardBody.Columns, CardBody.Rows);
        readonly Sheet sheet = new Sheet(2 * CardBody.Columns, 2 * CardBody.Tall, 2) { Pivot = new Point(CardBody.Columns, CardBody.Rows) };
        int[] room;
        int roomTone = -1;
        /// <summary>大锤子，从锤柄末端拿着。</summary>
        public readonly Sheet Mallet;
        /// <summary>「新」字，图里是按 1 DIP 两个像素存的。</summary>
        public readonly Sheet Fresh;

        public CardRear(Picture cards)
        {
            this.cards = cards;
            Mallet = Sheet.Cut(sprites, mallet, 2, new Point(15, 31));
            Fresh = Sheet.Cut(sprites, fresh, 0.5, new Point(18, 21));
        }

        public Sheet Show(Smash play)
        {
            play.PaintInner(inner);
            play.PaintGlass(glass);
            if (play.Tone != roomTone)
            {
                roomTone = play.Tone;
                room = CardBody.Cells(cards, roomTone, true);
            }
            for (int y = 0; y < sheet.Height; y++)
            {
                for (int x = 0, at = sheet.At(0, y); x < sheet.Width; x++, at++)
                {
                    int i = y / 2 * CardBody.Columns + x / 2, light = i < inner.Cells.Length ? inner.Cells[i] : 0;
                    sheet.Cells[at] = light != 0 ? light : room[i];
                }
            }
            Smash.Girl girl = play.Inside;
            if (!girl.Hidden)
            {
                int left = 10 + (girl.Shiver ? 1 : 0), top = 34 + 2 * girl.Duck;
                Turn(new Int32Rect(Tail * GirlWidth, 0, GirlWidth, GirlHeight), new Point(9, 11.5), new Point(left + 18, top + 23), girl.Tail, 1, false);
                for (int y = Math.Max(WindowTop, top); y < Math.Min(WindowBottom, top + 2 * GirlHeight); y++)
                {
                    for (int x = left; x < Math.Min(WindowRight, left + 2 * GirlWidth); x++)
                    {
                        int color = sprites.Pixels[(y - top) / 2 * sprites.Width + girl.Face * GirlWidth + (x - left) / 2];
                        if (color != 0) sheet.Cells[sheet.At(x, y)] = color;
                    }
                }
            }
            Smash.Tool tool = play.GoldHammer;
            if (tool.Size > 0) Turn(gold, new Point(8, 10.5), new Point(tool.At.X, tool.At.Y), tool.Turn, tool.Size, tool.Mirror);
            for (int i = 0; glass.Used && i < glass.Cells.Length; i++)
            {
                int at = sheet.At(i % glass.Width, i / glass.Width);
                if (sheet.Cells[at] != 0) sheet.Cells[at] = Sheet.Over(sheet.Cells[at], glass.Cells[i]);
            }
            if (play.Stark) Blacken();
            sheet.Edition++;
            return sheet;
        }

        /// <summary>把 smash.png 里的一块画进窗户：from 的 pivot 放到 at，转 turn 度，放大 size 倍。mirror 是左右翻过来。</summary>
        void Turn(Int32Rect from, Point pivot, Point at, double turn, double size, bool mirror)
        {
            double angle = turn * Math.PI / 180, c = Math.Cos(angle) / (2 * size), s = Math.Sin(angle) / (2 * size);
            for (int y = WindowTop; y < WindowBottom; y++)
            {
                for (int x = WindowLeft; x < WindowRight; x++)
                {
                    double dx = (x + 0.5 - at.X) * (mirror ? -1 : 1), dy = y + 0.5 - at.Y;
                    double u = pivot.X + dx * c + dy * s, v = pivot.Y - dx * s + dy * c;
                    if (u < 0 || v < 0 || u >= from.Width || v >= from.Height) continue;
                    int color = sprites.Pixels[(from.Y + (int)v) * sprites.Width + from.X + (int)u];
                    if (color != 0) sheet.Cells[sheet.At(x, y)] = color;
                }
            }
        }

        /// <summary>变成黑白的，灰的往两头推。</summary>
        void Blacken()
        {
            for (int i = 0; i < sheet.Cells.Length; i++)
            {
                int color = sheet.Cells[i];
                if (color == 0) continue;
                int gray = ((color >> 16 & 255) * 54 + (color >> 8 & 255) * 183 + (color & 255) * 19) / 256;
                gray = Math.Max(0, Math.Min(255, (gray - 128) * 7 + 128));
                sheet.Cells[i] = Shade.Rgb(gray << 16 | gray << 8 | gray);
            }
        }
    }

    /// <summary>一张贴纸的卡的正面，按屏幕的像素画：名字、章、贴纸和那句话，一样一样印上去。也管贴纸飞着的时候的样子。</summary>
    sealed class CardFront
    {
        public readonly Sticker Sticker;
        /// <summary>贴到浮窗上是卡上的几分之几大。</summary>
        public readonly double Shrink;
        /// <summary>贴纸从中心到最远的角有多远（DIP）。</summary>
        public readonly double Reach;
        readonly double scale;
        readonly int[] body;
        readonly Print[] prints;
        readonly Print art;
        readonly Sheet sheet;
        readonly Sheet flyer;
        /// <summary>现在印到哪一步了，没变就不用重新拼。</summary>
        string printed;

        public CardFront(Sticker sticker, Picture cards, double scale)
        {
            Sticker = sticker;
            this.scale = scale;
            Sprite sprite = CardArt.Sprites(new[] { sticker })[0];
            Shrink = 1 / CardArt.CellOnCard(sprite, scale);
            body = CardBody.Cells(cards, sticker.Tier, false);
            prints = CardArt.Prints(sticker, scale);
            art = CardArt.Art(sticker, sprite, scale);
            Reach = Math.Sqrt(art.Width * art.Width + art.Height * art.Height) / 2 / scale;
            sheet = new Sheet(Pixels.Round(CardArt.Width * scale), Pixels.Round((CardArt.Height + 8) * scale), 1 / scale);
            sheet.Pivot = new Point(Pixels.Round(CardArt.Width * scale / 2), Pixels.Round(CardArt.Height * scale / 2));
            flyer = Flat(Shade.White);
        }

        /// <summary>贴纸的形状，整个涂成一种颜色。</summary>
        Sheet Flat(int color)
        {
            Sheet flat = new Sheet(art.Width, art.Height, 1 / scale);
            for (int i = 0; i < art.Pixels.Length; i++) flat.Cells[flat.At(i % art.Width, i / art.Width)] = Sheet.Between(0, color, (art.Pixels[i] >> 24 & 255) * 256 / 255);
            return flat;
        }

        /// <summary>抓在手里时底下的影子。</summary>
        public Sheet Shadow()
        {
            return Flat(Shade.Clear(0x0A0814, 0.32));
        }

        /// <summary>飞着的贴纸：先是一片白，再从左到右刷上颜色，刷了 inked 这么多，边是斜的。刷上去的就不会再变白。</summary>
        public Sheet Fly(double inked)
        {
            double edge = inked * 1.4 - 0.2;
            for (int y = 0; inked > 0 && y < art.Height; y++)
            {
                int end = (int)Math.Min(art.Width, (edge + 0.2 * (1 - y / (double)art.Height)) * art.Width);
                if (end > 0) Array.Copy(art.Pixels, y * art.Width, flyer.Cells, flyer.At(0, y), end);
            }
            flyer.Edition++;
            return flyer;
        }

        public Sheet Show(Smash play)
        {
            double open = play.Printed, stamped = Curve.Clamp((open - 0.07) / 0.06);
            int letters = (int)Math.Max(0, Math.Min(5, (open - 0.2) / 0.055)), said = Pixels.Round(100 * Curve.Out((open - 0.38) / 0.16));
            string now = letters + "," + (open < 0.07 ? -1 : stamped) + "," + said + "," + (play.StickerOn ? play.Jelly : 9);
            if (now == printed) return sheet;
            printed = now;
            sheet.Edition++;
            Fill();
            Print name = prints[0], seal = prints[1], line = prints[2];
            Put(name, new Point(), 1, 1, 0, Pixels.Round((24 + 26 * letters) * scale));
            if (open >= 0.07) Put(seal, new Point(seal.Left + seal.Width / 2.0, seal.Top + seal.Height / 2.0), Curve.Mix(4.6, 1, stamped * stamped), Curve.Mix(4.6, 1, stamped * stamped), Curve.Mix(-26, 0, stamped), sheet.Width);
            Put(line, new Point(), 1, 1, 0, Pixels.Round((8 + 1.84 * said) * scale));
            if (play.StickerOn) Put(art, new Point(art.Left + art.Width / 2.0, art.Top + art.Height / 2.0), 1 + play.Jelly, 1 - 0.9 * play.Jelly, 0, sheet.Width);
            return sheet;
        }

        /// <summary>把卡本身放大到屏幕的像素，一格 4 DIP，不插值。</summary>
        void Fill()
        {
            double cell = 4 * scale;
            int before = -1;
            for (int y = 0; y < sheet.Height; y++)
            {
                int from = Math.Min(CardBody.Tall - 1, (int)((y + 0.5) / cell));
                if (from == before)
                {
                    Array.Copy(sheet.Cells, sheet.At(0, y - 1), sheet.Cells, sheet.At(0, y), sheet.Width);
                    continue;
                }
                before = from;
                for (int x = 0, at = sheet.At(0, y); x < sheet.Width; x++) sheet.Cells[at + x] = body[from * CardBody.Columns + Math.Min(CardBody.Columns - 1, (int)((x + 0.5) / cell))];
            }
        }

        /// <summary>印一样东西：绕着 center 放大、转 turn 度，只印到第 right 个像素之前。</summary>
        void Put(Print print, Point center, double across, double down, double turn, int right)
        {
            double angle = turn * Math.PI / 180, c = Math.Cos(angle), s = Math.Sin(angle);
            double reach = turn == 0 ? 0 : Math.Max(print.Width * across, print.Height * down);
            int left = (int)Math.Max(0, center.X + (print.Left - center.X) * across - reach), top = (int)Math.Max(0, center.Y + (print.Top - center.Y) * down - reach);
            int end = (int)Math.Min(right, center.X + (print.Left + print.Width - center.X) * across + reach + 1), bottom = (int)Math.Min(sheet.Height, center.Y + (print.Top + print.Height - center.Y) * down + reach + 1);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left, at = sheet.At(left, y); x < end; x++, at++)
                {
                    double dx = x + 0.5 - center.X, dy = y + 0.5 - center.Y;
                    double u = (dx * c + dy * s) / across + center.X - print.Left, v = (dy * c - dx * s) / down + center.Y - print.Top;
                    if (u < 0 || v < 0 || u >= print.Width || v >= print.Height) continue;
                    int color = print.Pixels[(int)v * print.Width + (int)u];
                    if (color != 0 && sheet.Cells[at] != 0) sheet.Cells[at] = Sheet.Over(sheet.Cells[at], color);
                }
            }
        }
    }
}
