using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SessionBoard
{
    /// <summary>一张像素画：一格一个颜色（ARGB），空着的格子是 0，没有半透明的。</summary>
    sealed class Sprite
    {
        public readonly int Width;
        public readonly int Height;
        readonly int[] cells;
        Geometry edge;

        public Sprite(int width, int height, int[] cells)
        {
            Width = width;
            Height = height;
            this.cells = cells;
        }

        bool Filled(int x, int y)
        {
            return x >= 0 && y >= 0 && x < Width && y < Height && cells[y * Width + x] != 0;
        }

        /// <summary>
        /// 放大到一格 cell 个像素。不是整数倍时，每个像素取它盖住的几格按面积的平均：
        /// 格子看上去一样宽，不会一格宽一格窄，也不会糊成一片。
        /// </summary>
        public BitmapSource Scaled(double cell)
        {
            int w = (int)Math.Ceiling(Width * cell - 0.001);
            int h = (int)Math.Ceiling(Height * cell - 0.001);
            int[] pixels = new int[w * h];
            for (int y = 0; y < h; y++)
            {
                double top = y / cell, bottom = Math.Min(Height, (y + 1) / cell);
                for (int x = 0; x < w; x++)
                {
                    double left = x / cell, right = Math.Min(Width, (x + 1) / cell);
                    double a = 0, r = 0, g = 0, b = 0;
                    for (int row = (int)top; row < bottom; row++)
                    {
                        for (int column = (int)left; column < right; column++)
                        {
                            int color = cells[row * Width + column];
                            if (color == 0) continue;
                            double share = (Math.Min(right, column + 1) - Math.Max(left, column)) * (Math.Min(bottom, row + 1) - Math.Max(top, row)) * cell * cell;
                            a += share;
                            r += share * (color >> 16 & 255);
                            g += share * (color >> 8 & 255);
                            b += share * (color & 255);
                        }
                    }
                    pixels[y * w + x] = (int)(a * 255 + 0.5) << 24 | (int)(r + 0.5) << 16 | (int)(g + 0.5) << 8 | (int)(b + 0.5);
                }
            }
            BitmapSource image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
            image.Freeze();
            return image;
        }

        /// <summary>沿着格子的边描一圈，一格是 1。白边和色边是沿着它画的粗线，拐角自然是圆的。</summary>
        public Geometry Edge
        {
            get { return edge ?? (edge = Trace()); }
        }

        Geometry Trace()
        {
            // 每一段边都让实的一格在它右手边，首尾相接就围成圈。点按 y * stride + x 编号。
            int stride = Width + 1;
            Dictionary<int, Stack<int>> next = new Dictionary<int, Stack<int>>();
            Action<int, int, int, int> add = (x0, y0, x1, y1) =>
            {
                int from = y0 * stride + x0;
                if (!next.ContainsKey(from)) next[from] = new Stack<int>();
                next[from].Push(y1 * stride + x1);
            };
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    if (!Filled(x, y)) continue;
                    if (!Filled(x, y - 1)) add(x, y, x + 1, y);
                    if (!Filled(x + 1, y)) add(x + 1, y, x + 1, y + 1);
                    if (!Filled(x, y + 1)) add(x + 1, y + 1, x, y + 1);
                    if (!Filled(x - 1, y)) add(x, y + 1, x, y);
                }
            }
            StreamGeometry shape = new StreamGeometry();
            shape.FillRule = FillRule.Nonzero;
            using (StreamGeometryContext to = shape.Open())
            {
                while (next.Count > 0)
                {
                    int start = next.Keys.First();
                    int at = start;
                    List<Point> points = new List<Point>();
                    do
                    {
                        Stack<int> ways = next[at];
                        int go = ways.Pop();
                        if (ways.Count == 0) next.Remove(at);
                        at = go;
                        points.Add(new Point(at % stride, at / stride));
                    }
                    while (at != start);
                    to.BeginFigure(points[points.Count - 1], true, true);
                    to.PolyLineTo(points, true, true);
                }
            }
            shape.Freeze();
            return shape;
        }
    }

    /// <summary>解开的一张图，颜色是预乘过透明度的 ARGB。</summary>
    struct Picture
    {
        public int Width;
        public int[] Pixels;
    }

    /// <summary>要印到卡上的一样东西，和它的左上角离卡的左上角几个像素。</summary>
    struct Print
    {
        public int Left;
        public int Top;
        public int Width;
        public int Height;
        public int[] Pixels;
    }

    /// <summary>画卡和贴纸。图和名字用的字体都嵌在程序里，用到时才解开；图用完就放掉，字体留着。</summary>
    static class CardArt
    {
        /// <summary>一张卡的大小（DIP）。</summary>
        public const double Width = 200;
        public const double Height = 280;
        /// <summary>stickers.png 里一张贴纸占的格子数，和一行有几张。</summary>
        const int SheetCell = 40;
        const int SheetColumns = 8;

        /// <summary>贴纸外面那圈等级色，从白到金；彩的是八种颜色转一圈，从正上方开始顺时针。</summary>
        static readonly Color[] tierColors = { Theme.Hex("#AEBCCB"), Theme.Hex("#2FAE5F"), Theme.Hex("#2F86F0"), Theme.Hex("#8B4FF0"), Theme.Hex("#EE3B32"), Theme.Hex("#F5B100") };
        public static readonly Color[] Rainbow = { Theme.Hex("#FF5A5F"), Theme.Hex("#FF9540"), Theme.Hex("#FFD43B"), Theme.Hex("#5FD068"), Theme.Hex("#2CC5D8"), Theme.Hex("#4C8DFF"), Theme.Hex("#9A6BFF"), Theme.Hex("#FF6BC4") };
        static readonly Brush ink = Theme.Solid(Theme.Hex("#0F2233"));
        static GlyphTypeface letters;

        static Stream Resource(string name)
        {
            return typeof(CardArt).Assembly.GetManifestResourceStream(name);
        }

        static BitmapSource Decode(string name)
        {
            using (Stream stream = Resource(name)) return new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        }

        public static Picture Read(string name)
        {
            BitmapSource image = Decode(name);
            return new Picture { Width = image.PixelWidth, Pixels = PixelsOf(image) };
        }

        static int[] PixelsOf(BitmapSource image)
        {
            int[] pixels = new int[image.PixelWidth * image.PixelHeight];
            new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0).CopyPixels(pixels, image.PixelWidth * 4, 0);
            return pixels;
        }

        /// <summary>这几张贴纸的像素画。图靠在自己那一格的左上角，右边和下面空着的裁掉。</summary>
        public static Sprite[] Sprites(IEnumerable<Sticker> stickers)
        {
            BitmapSource sheet = Decode("stickers.png");
            return stickers.Select(sticker =>
            {
                int[] all = new int[SheetCell * SheetCell];
                sheet.CopyPixels(new Int32Rect(sticker.Index % SheetColumns * SheetCell, sticker.Index / SheetColumns * SheetCell, SheetCell, SheetCell), all, SheetCell * 4, 0);
                int width = 1 + Enumerable.Range(0, all.Length).Where(i => all[i] != 0).Max(i => i % SheetCell);
                int height = 1 + Enumerable.Range(0, all.Length).Where(i => all[i] != 0).Max(i => i / SheetCell);
                return new Sprite(width, height, Enumerable.Range(0, width * height).Select(i => all[i / width * SheetCell + i % width]).ToArray());
            }).ToArray();
        }

        /// <summary>按屏幕的缩放比例画成一张图。坐标是 DIP，里面的图不插值。</summary>
        public static BitmapSource Paint(double width, double height, double scale, Action<DrawingContext> draw)
        {
            // 画成图的时候，“不插值”设在 DrawingGroup 上才管用，设在 Visual 上不起作用。
            DrawingGroup group = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
            using (DrawingContext dc = group.Open()) draw(dc);
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen()) dc.DrawDrawing(group);
            RenderTargetBitmap image = new RenderTargetBitmap((int)Math.Round(width * scale), (int)Math.Round(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            image.Render(visual);
            image.Freeze();
            return image;
        }

        /// <summary>
        /// 一张贴纸：图，外面一圈白边，再外面可以有一圈等级色，底下有一点影子。center 是图的中心，cell 是一格多大，
        /// rim、ring 是两圈边多宽（都是 DIP）；图的左上角对齐到整像素。
        /// </summary>
        public static void DrawSticker(DrawingContext dc, Sprite sprite, int tier, Point center, double cell, double rim, double ring, double scale)
        {
            double left = Math.Round((center.X - sprite.Width * cell / 2) * scale) / scale;
            double top = Math.Round((center.Y - sprite.Height * cell / 2) * scale) / scale;
            dc.PushTransform(new MatrixTransform(cell, 0, 0, cell, left, top));
            Action<Brush, double> outline = (brush, width) =>
                dc.DrawGeometry(brush, new Pen(brush, 2 * width / cell) { LineJoin = PenLineJoin.Round }, sprite.Edge);
            // 影子：往下错开一点的三圈，一圈比一圈宽，叠出来边上是淡的。
            dc.PushTransform(new TranslateTransform(0, 0.4));
            Brush shade = Theme.Solid(Color.FromArgb(18, 0, 0, 0));
            for (int i = 1; i <= 3; i++) outline(shade, rim + ring + i * 0.3 * Math.Min(cell, 3));
            dc.Pop();
            if (ring > 0 && tier < tierColors.Length) outline(Theme.Solid(tierColors[tier]), rim + ring);
            else if (ring > 0)
            {
                // 后一种颜色盖住从它开始到最后的整块，相邻两种之间就不会有缝。
                for (int i = 0; i < Rainbow.Length; i++)
                {
                    dc.PushClip(Sector(new Point(sprite.Width / 2.0, sprite.Height / 2.0), i));
                    outline(Theme.Solid(Rainbow[i]), rim + ring);
                    dc.Pop();
                }
            }
            outline(Brushes.White, rim);
            dc.Pop();
            BitmapSource image = sprite.Scaled(cell * scale);
            dc.DrawImage(image, new Rect(left, top, image.PixelWidth / scale, image.PixelHeight / scale));
        }

        /// <summary>
        /// 单独一张贴纸的图，贴纸在正中。flat 不是 null 时只画它连白边在内的形状，整块涂成 flat。
        /// 边长取偶数个像素，中心才落在两个像素之间，图不会糊。
        /// </summary>
        public static BitmapSource Cut(Sprite sprite, int tier, Brush flat, double cell, double rim, double ring, double scale)
        {
            // 影子往外最多 0.9 格，再往下错开 0.4 格。
            double around = rim + ring + 1.3 * cell + 0.5;
            double width = 2 * Math.Ceiling((sprite.Width * cell / 2 + around) * scale) / scale;
            double height = 2 * Math.Ceiling((sprite.Height * cell / 2 + around) * scale) / scale;
            return Paint(width, height, scale, dc =>
            {
                if (flat == null)
                {
                    DrawSticker(dc, sprite, tier, new Point(width / 2, height / 2), cell, rim, ring, scale);
                    return;
                }
                dc.PushTransform(new MatrixTransform(cell, 0, 0, cell, (width - sprite.Width * cell) / 2, (height - sprite.Height * cell) / 2));
                dc.DrawGeometry(flat, new Pen(flat, 2 * rim / cell) { LineJoin = PenLineJoin.Round }, sprite.Edge);
                dc.Pop();
            });
        }

        /// <summary>把 Cut 出来的图画在 center，一个像素对一个像素。</summary>
        public static void DrawCentered(DrawingContext dc, BitmapSource image, Point center, double scale)
        {
            double left = Math.Round(center.X * scale) - image.PixelWidth / 2;
            double top = Math.Round(center.Y * scale) - image.PixelHeight / 2;
            dc.DrawImage(image, new Rect(left / scale, top / scale, image.PixelWidth / scale, image.PixelHeight / scale));
        }

        /// <summary>以 center 为中心，从第 from 种颜色的开头顺时针转到正上方的那一块。</summary>
        static Geometry Sector(Point center, int from)
        {
            StreamGeometry shape = new StreamGeometry();
            using (StreamGeometryContext to = shape.Open())
            {
                to.BeginFigure(center, true, true);
                for (int i = from; i <= Rainbow.Length; i++)
                {
                    double angle = (i / (double)Rainbow.Length - 0.25) * 2 * Math.PI;
                    to.LineTo(center + new Vector(Math.Cos(angle), Math.Sin(angle)) * 200, false, false);
                }
            }
            shape.Freeze();
            return shape;
        }

        /// <summary>贴纸在卡上一格画多大：放得下的最大一档，正好是整数个像素。</summary>
        public static double CellOnCard(Sprite sprite, double scale)
        {
            double most = Math.Min(5.5, Math.Min(172 / (sprite.Width + 3.6), 164 / (sprite.Height + 3.6)));
            return Math.Floor(most * scale) / scale;
        }

        /// <summary>贴纸在卡上的中心（DIP，从卡的左上角算）。</summary>
        public static readonly Point OnCard = new Point(100, 136);
        /// <summary>白边有几格宽。</summary>
        public const double Rim = 1.6;

        /// <summary>卡上印的字：名字、章里那个字、那句话。</summary>
        public static Print[] Prints(Sticker sticker, double scale)
        {
            return new[]
            {
                Printed(new Rect(20, 14, 134, 40), scale, dc => DrawLetters(dc, sticker.Name, 26, new Point(24, 34), 0)),
                Printed(new Rect(148, 16, 36, 36), scale, dc => DrawLetters(dc, Sticker.Tiers[sticker.Tier], 26, new Point(166, 34), 0.5)),
                Printed(new Rect(8, 226, 184, 32), scale, dc =>
                {
                    FormattedText line = new FormattedText(sticker.Line, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface(Ui.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), sticker.Line.Length > 11 ? 13.5 : 14, ink, null, TextFormattingMode.Display, scale);
                    // 句号只占左下角，按整个字宽居中看着偏左，往右补一点。
                    double x = 100 - line.Width / 2 + (sticker.Line.EndsWith("。") ? 3 : 0);
                    dc.DrawText(line, new Point(Math.Round(x * scale) / scale, Math.Round((242 - line.Height / 2) * scale) / scale));
                }),
            };
        }

        /// <summary>只把 at 这一块画成图，坐标还是从卡的左上角算。</summary>
        static Print Printed(Rect at, double scale, Action<DrawingContext> draw)
        {
            int left = (int)Math.Round(at.X * scale), top = (int)Math.Round(at.Y * scale);
            return Placed(left, top, Paint(at.Width, at.Height, scale, dc =>
            {
                dc.PushTransform(new TranslateTransform(-left / scale, -top / scale));
                draw(dc);
                dc.Pop();
            }));
        }

        static Print Placed(int left, int top, BitmapSource image)
        {
            return new Print { Left = left, Top = top, Width = image.PixelWidth, Height = image.PixelHeight, Pixels = PixelsOf(image) };
        }

        /// <summary>卡上的贴纸，白边外面没有等级色：卡本身就是那个颜色。</summary>
        public static Print Art(Sticker sticker, Sprite sprite, double scale)
        {
            double cell = CellOnCard(sprite, scale);
            BitmapSource image = Cut(sprite, sticker.Tier, null, cell, Rim * cell, 0, scale);
            return Placed((int)Math.Round(OnCard.X * scale) - image.PixelWidth / 2, (int)Math.Round(OnCard.Y * scale) - image.PixelHeight / 2, image);
        }

        /// <summary>一个字画在 size 见方的格子正中，字号 height：哪些格子上有墨。</summary>
        public static bool[] Letter(string text, int height, int size)
        {
            Open();
            Geometry shape = letters.GetGlyphOutline(letters.CharacterToGlyphMap[text[0]], height, height);
            Rect all = shape.Bounds;
            int[] pixels = PixelsOf(Paint(size, size, 1, dc =>
            {
                dc.PushTransform(new TranslateTransform((size - all.Width) / 2 - all.X, (size - all.Height) / 2 - all.Y));
                dc.DrawGeometry(ink, null, shape);
                dc.Pop();
            }));
            return Array.ConvertAll(pixels, color => (color >> 24 & 255) > 110);
        }

        /// <summary>用卡上的那种字写一行，竖着以 at 居中，横着从 at 开始（align 是 0）或者以它居中（0.5）。</summary>
        static void DrawLetters(DrawingContext dc, string text, double size, Point at, double align)
        {
            Open();
            ushort[] glyphs = text.Select(c => letters.CharacterToGlyphMap[c]).ToArray();
            double x = at.X - align * glyphs.Sum(glyph => letters.AdvanceWidths[glyph]) * size;
            double baseline = at.Y - letters.Height * size / 2 + letters.Baseline * size;
            foreach (ushort glyph in glyphs)
            {
                dc.PushTransform(new TranslateTransform(x, baseline));
                dc.DrawGeometry(ink, null, letters.GetGlyphOutline(glyph, size, size));
                dc.Pop();
                x += letters.AdvanceWidths[glyph] * size;
            }
        }

        /// <summary>
        /// 把卡上用的字体打开。要二十来毫秒，动画开始前先叫一次，免得放到一半卡一下。
        /// WPF 只认得文件和“包”里的字体：把嵌着的字体放进一个内存里的包，按包里的地址打开它。
        /// </summary>
        public static void Open()
        {
            if (letters != null) return;
            Package package = Package.Open(new MemoryStream(), FileMode.Create, FileAccess.ReadWrite);
            Uri part = new Uri("/names.ttf", UriKind.Relative);
            using (Stream from = Resource("names.ttf"))
            using (Stream to = package.CreatePart(part, "application/x-font-ttf").GetStream()) from.CopyTo(to);
            Uri id = new Uri("session-board:cards");
            PackageStore.AddPackage(id, package);
            letters = new GlyphTypeface(PackUriHelper.Create(id, part));
        }
    }
}
