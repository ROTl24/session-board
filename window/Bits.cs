using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace SessionBoard
{
    /// <summary>动画里常用的几条曲线，和随机数的两种用法。</summary>
    static class Curve
    {
        public static double Clamp(double x)
        {
            return x < 0 ? 0 : x > 1 ? 1 : x;
        }

        public static double Mix(double a, double b, double t)
        {
            return a + (b - a) * t;
        }

        /// <summary>先快后慢，从 0 到 1。</summary>
        public static double Out(double t)
        {
            t = 1 - Clamp(t);
            return 1 - t * t * t;
        }

        /// <summary>先冲过头再退回来，从 0 到 1；over 越大冲得越多。</summary>
        public static double Back(double t, double over = 1.9)
        {
            t = Clamp(t) - 1;
            return t * t * ((over + 1) * t + over) + 1;
        }

        public static double Between(this Random random, double from, double to)
        {
            return from + random.NextDouble() * (to - from);
        }

        public static T Pick<T>(this Random random, params T[] list)
        {
            return list[random.Next(list.Length)];
        }
    }

    /// <summary>砸窗时飞着的小东西有哪几种，按画的先后排，后面的盖住前面的。</summary>
    enum BitKind { Ring, Puff, Flame, Drop, Bubble, Leaf, Vine, Moth, Pane, Shard, Chip, Streak, Confetti, Coin, Fish, Rocket, Star, Chevron, Bolt, Tape, Glitch, Bang }

    /// <summary>飞着的一样东西。位置、大小按特效画布的格子算，时间按秒，角度按弧度。</summary>
    sealed class Bit
    {
        public double X;
        public double Y;
        public double SpeedX;
        public double SpeedY;
        /// <summary>往下掉得多快，和空气有多挡。</summary>
        public double Gravity;
        public double Drag;
        /// <summary>出来多久了，负的是还没到时候；到 Life 就没了。</summary>
        public double Time;
        public double Life = 1;
        /// <summary>画在工具条和卡的后面。</summary>
        public bool Low;
        public double Size;
        public int Color;
        /// <summary>背面或者暗处的颜色。</summary>
        public int Dark;
        /// <summary>平着转到哪、转多快；翻到哪、翻多快；一格一格换样子的（金币、彩纸）换到哪、换多快。</summary>
        public double Turn;
        public double TurnSpeed;
        public double Flip;
        public double FlipSpeed;
        public double Spin;
        public double SpinSpeed;
        /// <summary>圆环从多大到多大；闪电到哪里为止。</summary>
        public double From;
        public double To;
        public double EndX;
        public double EndY;
        /// <summary>碎玻璃迎面飞来，每秒变大多少；拖着的尾巴有多长（秒）；反光错开多少。</summary>
        public double Zoom;
        public double Tail;
        public double Slip;
        public Vector[] Shape;
        /// <summary>碰到工具条和卡的上沿弹过几下。</summary>
        public int Hits;
        /// <summary>藤从这一刻开始往回缩，0 是还长着。</summary>
        public double Quit;
        /// <summary>闪电这一下的折线和分叉，和什么时候画的。</summary>
        public Point[] Line;
        public Point[] Twig;
        public double Drawn;
        /// <summary>自己的走法，参数是这一步多少秒。</summary>
        public Action<double> Step;
    }

    /// <summary>飞着的小东西各自怎么画，和怎么把玻璃切成碎块。</summary>
    static class Bits
    {
        public static readonly int Sky = Shade.Rgb(0x8CC9EA);
        public static readonly int Glare = Shade.Rgb(0xB6DFF4);
        /// <summary>火从外到里。</summary>
        public static readonly int[] Fire = { Shade.Rgb(0x8A1420), Shade.Rgb(0xF2483D), Shade.Rgb(0xFF8A1F), Shade.Rgb(0xFFD43B), Shade.White };
        static readonly double[] fireSize = { 1, 0.72, 0.46, 0.22 };
        static readonly int glassEdge = Shade.Rgb(0x1F5C8C);
        static readonly int[] glitchInks = { Shade.Rgb(0xFF2BD6), Shade.Rgb(0x18F0FF), Shade.White, Shade.Ink, Shade.Rgb(0x9A5CF6) };

        static readonly PixelArt[] coins =
        {
            Coin("..###..", ".#yyy#.", "#yllyd#", "#ylyyd#", "#yyydd#", ".#ydd#.", "..###.."),
            Coin("..##...", ".#yy#..", ".#ld#..", ".#ld#..", ".#yd#..", ".#yd#..", "..##..."),
            Coin("...#...", "...y#..", "...l#..", "...l#..", "...y#..", "...y#..", "...#..."),
            Coin("...##..", "..#yy#.", "..#yd#.", "..#yd#.", "..#yd#.", "..#dd#.", "...##.."),
        };
        static readonly PixelArt fish = new PixelArt(new[]
        {
            "....###......", "..##ooo##..#.", ".#owwoooo##o#", "#okwooooooo#.", "#ooooooooyo#.", ".#oooooo##o#.", "..##ooo#..#..", "....###......",
        }, '#', 0x6B1E00, 'o', 0xFF8A2A, 'w', 0xFFFFFF, 'k', 0x1A0505, 'y', 0xFFD43B);
        static readonly PixelArt[] moths =
        {
            Moth("##.....##", "#g#...#g#", "#gg#k#gg#", ".##gkg##.", "...#k#...", "....k...."),
            Moth(".........", "...#k#...", ".##gkg##.", "#gg#k#gg#", "#g#...#g#", "##.....##"),
        };
        static readonly string[] chevrons = { "...##...", "..####..", ".##..##.", "##....##", "...##...", "..####..", ".##..##.", "##....##" };
        static readonly PixelArt bang = new PixelArt(new[] { "#####", "#rrr#", "#rrr#", "#rrr#", "#rrr#", ".#r#.", ".###.", "#rrr#", "#####" }, '#', 0xFFFFFF, 'r', 0xE8352F);
        static readonly PixelArt tape = new PixelArt(new[] { ".############.", "#cccwcccwcccc#", "#cwcccwcccwcc#", "#cccwcccwcccc#", ".############." }, '#', 0xA9803A, 'c', 0xF0D28A, 'w', 0xFFEEBB);

        static PixelArt Coin(params string[] rows)
        {
            return new PixelArt(rows, '#', 0x7A3F00, 'y', 0xFFC629, 'l', 0xFFFFFF, 'd', 0xE58E00);
        }

        static PixelArt Moth(params string[] rows)
        {
            return new PixelArt(rows, '#', 0x3B3F4A, 'g', 0xC9D0DA, 'k', 0x20222A);
        }

        /// <summary>
        /// 画同一种的这些。火、水、烟要分几遍：先画完每一团的外圈，再画里面，挨着的几团就连成一片。
        /// </summary>
        public static void Draw(Pixels p, BitKind kind, List<Bit> bits, bool low, Random random)
        {
            int passes = kind == BitKind.Flame ? 4 : kind == BitKind.Drop ? 3 : kind == BitKind.Puff ? 2 : 1;
            for (int pass = 0; pass < passes; pass++)
            {
                foreach (Bit b in bits)
                {
                    if (b.Low == low && b.Time >= 0) Draw(p, kind, b, pass, random);
                }
            }
        }

        static void Draw(Pixels p, BitKind kind, Bit b, int pass, Random random)
        {
            double k = b.Time / b.Life;
            switch (kind)
            {
                case BitKind.Ring:
                    double grown = Curve.Out(k);
                    p.Ring(b.X, b.Y, Curve.Mix(b.From, b.To, grown), b.Size * (1 - grown * 0.85), b.Color, grown < 0.5 ? 1 : 2 - grown * 2);
                    break;
                case BitKind.Puff:
                    double puff = b.Size * (0.6 + 0.4 * Curve.Out(k * 4)) * (1 - k * k);
                    int smoke = pass == 1 ? b.Color : b.Dark;
                    double below = pass == 1 ? 0 : 1;
                    p.Disc(b.X, b.Y + below, puff, smoke);
                    p.Disc(b.X + 0.8 * puff, b.Y + 0.25 * puff + below, puff * 0.7, smoke);
                    p.Disc(b.X - 0.75 * puff, b.Y + 0.3 * puff + below, puff * 0.6, smoke);
                    break;
                case BitKind.Flame:
                    double flame = b.Size * (1 - k);
                    double tongue = flame * fireSize[pass];
                    if (tongue > 0.5) p.Disc(b.X, b.Y + (flame - tongue) * 0.5, tongue, Fire[k > 0.6 ? Math.Max(0, pass - 1) : pass + 1]);
                    break;
                case BitKind.Drop:
                    double drop = b.Size * (1 - 0.6 * k);
                    if (pass == 0) p.Disc(b.X, b.Y, drop + 1, b.Dark);
                    else if (pass == 1) p.Disc(b.X, b.Y, drop, b.Color);
                    else if (drop > 1.6) p.Disc(b.X - drop * 0.35, b.Y - drop * 0.4, drop * 0.32, Shade.White);
                    break;
                case BitKind.Bubble:
                    double bubble = b.Size * Curve.Out(b.Time * 5);
                    // 最后破掉的一下。
                    if (b.Life - b.Time < 0.06) Star(p, b.X, b.Y, Pixels.Round(bubble + 2), b.Color);
                    else
                    {
                        p.Ring(b.X, b.Y, bubble, 1, b.Color);
                        p.Dot(Pixels.Round(b.X - bubble * 0.45), Pixels.Round(b.Y - bubble * 0.45), Shade.White);
                    }
                    break;
                case BitKind.Leaf:
                    Leaf(p, b.X, b.Y, b.Turn, Math.Cos(b.Spin), b.Size, b.Color, b.Dark);
                    break;
                case BitKind.Vine:
                    Vine(p, b);
                    break;
                case BitKind.Moth:
                    p.Draw(moths[(int)(b.Time * 20) & 1], b.X, b.Y, false, 2);
                    break;
                case BitKind.Pane:
                    Pane(p, b);
                    break;
                case BitKind.Shard:
                    Shard(p, b, 1 - k);
                    break;
                case BitKind.Chip:
                    int chip = (int)b.Size - (k > 0.7 && b.Size > 1 ? 1 : 0);
                    p.Box(b.X, b.Y, chip, chip, b.Color);
                    break;
                case BitKind.Streak:
                    double tail = b.Tail * (1 - k);
                    p.Line(b.X, b.Y, b.X - b.SpeedX * tail, b.Y - b.SpeedY * tail, b.Color, k < 0.35 ? (int)b.Size : 1);
                    break;
                case BitKind.Confetti:
                    switch ((int)b.Spin & 3)
                    {
                        case 0: p.Box(b.X, b.Y, 3, 3, b.Color); break;
                        case 1: p.Box(b.X, b.Y, 4, 1, b.Color); break;
                        case 2: p.Box(b.X, b.Y, 3, 2, b.Color); break;
                        default: p.Box(b.X, b.Y, 1, 3, b.Dark); break;
                    }
                    break;
                case BitKind.Coin:
                    p.Draw(coins[(int)b.Spin & 3], b.X, b.Y);
                    break;
                case BitKind.Fish:
                    Fish(p, b);
                    break;
                case BitKind.Rocket:
                    p.Box(b.X - 1, b.Y, 2, 4, Shade.White);
                    p.Box(b.X - 1, b.Y + 4, 2, 3, b.Color);
                    break;
                case BitKind.Star:
                    Star(p, b.X, b.Y, Pixels.Round(b.Size * Math.Sin(Curve.Clamp(k) * Math.PI)), b.Color);
                    break;
                case BitKind.Chevron:
                    int left = Pixels.Round(b.X - 4), top = Pixels.Round(b.Y - 4);
                    for (int i = 0; i < 64; i++)
                    {
                        if (chevrons[i >> 3][i & 7] == '#' && 1.6 - k * 1.6 > Pixels.Dots[(i >> 3 & 3) << 2 | i & 3]) p.Dot(left + (i & 7), top + (i >> 3), i < 32 ? b.Color : b.Dark);
                    }
                    break;
                case BitKind.Bolt:
                    Bolt(p, b, random);
                    break;
                case BitKind.Tape:
                    p.Draw(tape, b.X, b.Y, Math.Cos(b.Turn) < 0);
                    break;
                case BitKind.Glitch:
                    // 花屏：一条一条错开的颜色，每一帧都不一样。
                    for (int i = 0; i < 9; i++)
                    {
                        p.Box(Smash.CenterX - 50 + random.Between(-16, 16), Smash.CenterY - 70 + random.Between(0, 140), (int)random.Between(40, 104), random.Pick(1, 2, 2, 4, 7), random.Pick(glitchInks));
                    }
                    break;
                case BitKind.Bang:
                    p.Draw(bang, b.X, b.Y - 7 * Math.Sin(Curve.Clamp(b.Time / 0.14) * Math.PI), false, 2);
                    break;
            }
        }

        static void Star(Pixels p, double x, double y, int reach, int color)
        {
            int a = Pixels.Round(x), b = Pixels.Round(y);
            p.Row(a - reach, a + reach + 1, b, color);
            for (int i = -reach; i <= reach; i++) p.Dot(a, b + i, color);
            if (reach > 2) p.Box(a - 1, b - 1, 3, 3, Shade.White);
        }

        /// <summary>一片叶子，两半一亮一暗。open 是翻到哪：1 是正对着人，0 是侧着。</summary>
        static void Leaf(Pixels p, double x, double y, double turn, double open, double size, int color, int dark)
        {
            double q = Math.Cos(turn) * size, w = Math.Sin(turn) * size, f = 0.35 + 0.65 * Math.Abs(open);
            for (int side = -1; side <= 1; side += 2)
            {
                double v = 0.55 * side * f;
                p.Corner(x - q, y - w);
                p.Corner(x - 0.2 * q - v * w, y - 0.2 * w + v * q);
                p.Corner(x + q, y + w);
                p.Fill(side < 0 ? color : dark, 1);
            }
        }

        /// <summary>藤的第 i 节：从卡脚中间往外，到了边上再往上。side 是朝哪边长叶子。</summary>
        static Vector Stem(int i, out Vector side)
        {
            double sway = Math.Sin(i * 0.33) * 2.2;
            side = i < 48 ? new Vector(0, 1) : new Vector(1, 0);
            return i < 48 ? new Vector(4 + i, 73 + sway) : new Vector(53 + sway, 120 - i);
        }

        static void Vine(Pixels p, Bit b)
        {
            const int Long = 164;
            double grown = Curve.Out(b.Time / 0.7) * Long * (b.Quit > 0 ? Curve.Clamp(1 - (b.Time - b.Quit) / 0.16) : 1);
            Shade green = Shade.Tiers[1];
            Vector side;
            for (int mirror = -1; mirror <= 1; mirror += 2)
            {
                for (int layer = 0; layer < 2; layer++)
                {
                    for (int i = 1; i < grown; i++)
                    {
                        Vector to = Stem(i, out side), from = Stem(i - 1, out side);
                        int down = Smash.CenterY + 1 - layer;
                        p.Line(Smash.CenterX + mirror * from.X, down + from.Y, Smash.CenterX + mirror * to.X, down + to.Y, layer == 0 ? green.Deep : green.Main, 2 - layer);
                    }
                }
                for (int i = 5; i < grown; i += 6)
                {
                    double size = 5.4 * Curve.Back((grown - i) / 14);
                    if (size < 1) continue;
                    Vector at = Stem(i, out side);
                    Vector out3 = side * ((i / 6 & 1) == 1 ? 3 : -3);
                    Leaf(p, Smash.CenterX + mirror * (at.X + out3.X), Smash.CenterY + at.Y + out3.Y - 1, Math.Atan2(out3.Y / 3 - 0.5, mirror * out3.X / 3), 1, size, green.Lite, green.Main);
                    if (i % 24 != 17 || size <= 4) continue;
                    int x = Pixels.Round(Smash.CenterX + mirror * at.X), y = Pixels.Round(Smash.CenterY + at.Y);
                    p.Box(x - 2, y - 1, 5, 3, Shade.White);
                    p.Box(x - 1, y - 2, 3, 5, Shade.White);
                    p.Dot(x, y, Shade.Gold);
                }
            }
        }

        /// <summary>
        /// 小块的碎玻璃：一边飞一边翻，正反面颜色不同，正对着人的一下是白的，看着就在反光。left 是还剩多少寿命，0 到 1。
        /// </summary>
        static void Shard(Pixels p, Bit b, double left)
        {
            double c = Math.Cos(b.Flip), size = b.Size * (1 + b.Zoom * b.Time), q = Math.Cos(b.Turn) * size, w = Math.Sin(b.Turn) * size;
            foreach (Vector at in b.Shape) p.Corner(b.X + at.X * q - at.Y * c * w, b.Y + at.X * w + at.Y * c * q);
            p.Fill(Math.Abs(c) > 0.94 ? Shade.White : c > 0 ? b.Color : b.Dark, left < 0.25 ? left * 4 : 1);
        }

        /// <summary>
        /// 大块的碎玻璃：是透的，隔一格填一格；看得见的是白边、几道反光和一道深色的厚度。正对着人的一下整片发白。
        /// </summary>
        static void Pane(Pixels p, Bit b)
        {
            double c = Math.Cos(b.Flip), size = (1 + b.Zoom * b.Time) * Curve.Out((b.Life - b.Time) * 3.4), q = Math.Cos(b.Turn), w = Math.Sin(b.Turn);
            bool white = b.Time < 0.03 || Math.Abs(c) > 0.985;
            Outline(p, b, c, q * size, w * size, 1, glassEdge);
            if (Math.Abs(c) > 0.1)
            {
                foreach (Vector at in b.Shape) p.Corner(b.X + (at.X * q - at.Y * c * w) * size, b.Y + (at.X * w + at.Y * c * q) * size);
                int first, last;
                p.Spans(out first, out last);
                double across = (q - w / c * 0.7) / size, down = (w + q / c * 0.7) / size;
                for (int y = first; y <= last; y++)
                {
                    double far = down * (y - b.Y) + b.Slip + b.Time * 150;
                    for (int x = p.Left(y), end = p.Right(y); x < end; x++)
                    {
                        double m = far + across * (x - b.X);
                        m -= Math.Floor(m / 46) * 46;
                        if (white || m < 5 || m > 8 && m < 10) p.Cells[y * p.Width + x] = Shade.White;
                        else if ((x + y & 1) == 1) p.Cells[y * p.Width + x] = b.Color;
                    }
                }
            }
            Outline(p, b, c, q * size, w * size, 0, Shade.White);
        }

        static void Outline(Pixels p, Bit b, double c, double q, double w, int off, int color)
        {
            Vector before = b.Shape[b.Shape.Length - 1];
            foreach (Vector at in b.Shape)
            {
                p.Line(b.X + before.X * q - before.Y * c * w + off, b.Y + before.X * w + before.Y * c * q + off, b.X + at.X * q - at.Y * c * w + off, b.Y + at.X * w + at.Y * c * q + off, color);
                before = at;
            }
        }

        /// <summary>头朝着游的方向，跟着一起抬头、低头。</summary>
        static void Fish(Pixels p, Bit b)
        {
            double angle = Math.Atan2(b.SpeedY, Math.Abs(b.SpeedX)), c = Math.Cos(angle), s = Math.Sin(angle);
            for (int i = 0; i < fish.Cells.Length; i++)
            {
                if (fish.Cells[i] == 0) continue;
                double u = 6 - i % fish.Width, w = i / fish.Width - 3.5, x = u * c - w * s;
                int px = Pixels.Round(b.X + (b.SpeedX < 0 ? -x : x)), py = Pixels.Round(b.Y + u * s + w * c);
                // 转过角度以后格子之间会漏缝，一格画成两格宽。
                p.Dot(px, py, fish.Cells[i]);
                p.Dot(px + 1, py, fish.Cells[i]);
            }
        }

        /// <summary>闪电：每 0.03 秒换一条折线，再带一根分叉，外面一层颜色，里面是白的。</summary>
        static void Bolt(Pixels p, Bit b, Random random)
        {
            if (b.Line == null || b.Time - b.Drawn > 0.03)
            {
                b.Drawn = b.Time;
                Vector way = new Vector(b.EndX - b.X, b.EndY - b.Y);
                Vector side = new Vector(-way.Y, way.X) / way.Length;
                b.Line = new Point[10];
                for (int i = 0; i < b.Line.Length; i++) b.Line[i] = new Point(b.X, b.Y) + way * (i / 9.0) + side * (i > 0 && i < 9 ? random.Between(-9, 9) : 0);
                Point from = b.Line[random.Next(3, 7)];
                b.Twig = new[] { from, from + new Vector(random.Between(-16, 16), random.Between(-16, 16)), from + new Vector(random.Between(-28, 28), random.Between(-28, 28)) };
            }
            int wide = b.Time < b.Life * 0.5 ? 3 : 2;
            Stroke(p, b.Twig, -1, b.Color, 3);
            Stroke(p, b.Line, -1, b.Color, wide + 1);
            Stroke(p, b.Twig, 0, Shade.White, 1);
            Stroke(p, b.Line, 0, Shade.White, wide > 2 ? 2 : 1);
        }

        static void Stroke(Pixels p, Point[] line, int off, int color, int width)
        {
            for (int i = 1; i < line.Length; i++) p.Line(line[i - 1].X + off, line[i - 1].Y + off, line[i].X + off, line[i].Y + off, color, width);
        }

        /// <summary>
        /// 把 width×height 的玻璃切成不规则的碎块：每一块是离自己那颗种子最近的一片。种子往砸的那一点 (x, y) 收，所以近处碎、远处整。
        /// 每一块的角按它自己的中心算，中心在 center 里。
        /// </summary>
        public static List<Vector[]> Splinter(double x, double y, int width, int height, int columns, int rows, Random random, List<Vector> centers)
        {
            Vector at = new Vector(x, y);
            List<Vector> seeds = new List<Vector>();
            for (int i = 0; i < columns * rows; i++)
            {
                Vector seed = new Vector((i % columns + random.Between(0.12, 0.88)) / columns * width, (i / columns + random.Between(0.12, 0.88)) / rows * height);
                seeds.Add(at + (seed - at) * (0.5 + 0.5 * Math.Min(1, (seed - at).Length / 80)));
            }
            List<Vector[]> pieces = new List<Vector[]>();
            foreach (Vector seed in seeds)
            {
                List<Vector> shape = new List<Vector> { new Vector(0, 0), new Vector(width - 1, 0), new Vector(width - 1, height - 1), new Vector(0, height - 1) };
                foreach (Vector other in seeds)
                {
                    if (other == seed || shape.Count == 0) continue;
                    // 两颗种子正中间的那条线，留下靠自己的一边。
                    Vector way = other - seed;
                    double half = (other + seed) * way / 2;
                    List<Vector> kept = new List<Vector>();
                    for (int i = 0; i < shape.Count; i++)
                    {
                        Vector p = shape[i], q = shape[(i + 1) % shape.Count];
                        double a = p * way - half, b = q * way - half;
                        if (a <= 0) kept.Add(p);
                        if (a < 0 != b < 0) kept.Add(p + (q - p) * (a / (a - b)));
                    }
                    shape = kept;
                }
                if (shape.Count < 3) continue;
                Vector center = new Vector(shape.Average(p => p.X), shape.Average(p => p.Y));
                centers.Add(center);
                pieces.Add(shape.Select(p => p - center).ToArray());
            }
            return pieces;
        }
    }
}
