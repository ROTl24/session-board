using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace SessionBoard
{
    /// <summary>
    /// 从砸的那一点往外长的裂纹：几条主裂，中间连两圈。每条都一直画到窗边，先只露出 Reach 这么长；
    /// 后面每砸一锤，老的裂纹就再往外裂一截。坐标是卡上的格子，100×140。
    /// </summary>
    sealed class Crack
    {
        public struct Node
        {
            public double X;
            public double Y;
            /// <summary>沿着裂纹离中心多远。</summary>
            public double Far;

            public Node(double x, double y, double far)
            {
                X = x;
                Y = y;
                Far = far;
            }
        }

        public readonly double X;
        public readonly double Y;
        public readonly List<Node[]> Lines = new List<Node[]>();
        /// <summary>正中间那个窟窿的角，和它多大。</summary>
        public readonly Vector[] Hole;
        public readonly double Size;
        public double Reach;
        public double Shown = 8;
        public double Time;

        /// <summary>power 从 1 到 5，5 是砸碎的那一下。</summary>
        public Crack(double x, double y, int power, Random random)
        {
            X = x;
            Y = y;
            Size = 1.3 + power * 0.4;
            Reach = new[] { 25, 30, 34, 38, 170 }[power - 1];
            Hole = Enumerable.Range(0, 7).Select(i =>
            {
                double a = i * 2 * Math.PI / 7;
                return new Vector(Math.Cos(a), Math.Sin(a)) * random.Between(0.7, 1.25);
            }).ToArray();

            int n = new[] { 6, 5, 5, 4, 12 }[power - 1];
            double turn = random.Between(0, 6);
            List<Node[]> spokes = new List<Node[]>();
            for (int i = 0; i < n; i++)
            {
                double a = turn + (i + random.Between(-0.3, 0.3)) / n * Math.PI * 2, px = x, py = y, run = 0, late = random.Between(-7, 7);
                List<Node> nodes = new List<Node> { new Node(x, y, 0) };
                while (px >= 8 && px <= 92 && py >= 8 && py <= 131)
                {
                    double step = run > 0 ? random.Between(9, 17) : random.Between(6, 9);
                    a += random.Between(-0.2, 0.2);
                    px += Math.Cos(a) * step;
                    py += Math.Sin(a) * step;
                    run += step;
                    nodes.Add(new Node(px, py, run + late));
                    if (run <= 12 || random.NextDouble() >= 0.18) continue;
                    double q = a + random.Pick(-1, 1) * random.Between(0.4, 0.8), twig = random.Between(7, 18);
                    Lines.Add(new[] { new Node(px, py, run + late), new Node(px + Math.Cos(q) * twig, py + Math.Sin(q) * twig, run + late + twig) });
                }
                spokes.Add(nodes.ToArray());
                Lines.Add(spokes[i]);
            }
            // 圈：相邻两条主裂之间，离中心一样远的地方连一道。
            for (int i = 0; i < n; i++)
            {
                for (int circle = 0; circle < 2; circle++)
                {
                    double r = circle == 0 ? 8 : 16;
                    Node? u = On(spokes[i], r * random.Between(0.9, 1.1)), v = On(spokes[(i + 1) % n], r * random.Between(0.9, 1.1));
                    if (!u.HasValue || !v.HasValue || random.NextDouble() >= (circle == 0 ? 0.9 : 0.55)) continue;
                    Lines.Add(new[] { u.Value, new Node((u.Value.X + v.Value.X) / 2 * 0.94 + x * 0.06, (u.Value.Y + v.Value.Y) / 2 * 0.94 + y * 0.06, r + 3), v.Value });
                }
            }
        }

        static Node? On(Node[] line, double far)
        {
            for (int i = 1; i < line.Length; i++)
            {
                if (line[i].Far < far) continue;
                double k = (far - line[i - 1].Far) / (line[i].Far - line[i - 1].Far);
                return new Node(Curve.Mix(line[i - 1].X, line[i].X, k), Curve.Mix(line[i - 1].Y, line[i].Y, k), far);
            }
            return null;
        }
    }

    /// <summary>描成大颗粒的像素字：3 是字，2 是黑边，1 是最外面的白边，0 是空的。</summary>
    sealed class Lettering
    {
        public readonly int Size;
        public readonly byte[] Cells;

        public Lettering(string text, int height)
        {
            Size = height + 10;
            Cells = new byte[Size * Size];
            bool[] on = CardArt.Letter(text, height, Size);
            for (int i = 0; i < on.Length; i++)
            {
                if (on[i])
                {
                    Cells[i] = 3;
                    continue;
                }
                int near = int.MaxValue;
                for (int dy = -4; dy <= 4; dy++)
                {
                    for (int dx = -4; dx <= 4; dx++)
                    {
                        int x = i % Size + dx, y = i / Size + dy;
                        if (x >= 0 && y >= 0 && x < Size && y < Size && on[y * Size + x]) near = Math.Min(near, dx * dx + dy * dy);
                    }
                }
                Cells[i] = (byte)(near < 2.6 * 2.6 ? 2 : near < 4.2 * 4.2 ? 1 : 0);
            }
        }
    }

    /// <summary>砸窗的特效怎么画。</summary>
    sealed partial class Smash
    {
        static readonly int dust = Shade.Rgb(0xF4F7FA);
        static readonly int dustDark = Shade.Rgb(0xC4CFDB);
        static readonly int smoke = Shade.Rgb(0xE8EDF2);
        static readonly int smokeDark = Shade.Rgb(0xBCC7D3);
        static readonly int glassDark = Shade.Rgb(0x5FA9D2);
        static readonly int water = Shade.Rgb(0x62B4FF);
        static readonly int red = Shade.Rgb(0xE8352F);

        /// <summary>放射光：宽窄不一的 36 格，0 是空的。</summary>
        static readonly double[] spokes = { 1, 1, 0, 0, 0.7, 0, 1, 1, 1, 0, 0, 0.8, 0.8, 0, 0, 1, 0, 0, 1, 1, 0, 0.7, 0, 0, 1, 1, 1, 0, 0, 0.8, 0, 0, 1, 1, 0, 0 };

        /// <summary>
        /// 每一格离卡的中心的方向（一圈是 1）和距离。距离到 1 正好是浮窗能画的范围的边，越靠边网点越稀，不会切出一个方框。
        /// </summary>
        readonly float[] angle = new float[Columns * Rows];
        readonly float[] edge = new float[Columns * Rows];

        readonly Lettering[] signs = new Lettering[Sticker.Tiers.Length];
        Lettering[] jackpot;
        /// <summary>准星落在哪（格子），不该有的时候是 null。</summary>
        Vector? aim;

        /// <summary>画这一帧的特效：low 在工具条和卡的后面，top 在最上面。</summary>
        public void Paint(Pixels low, Pixels top)
        {
            PlaceHammer();
            Card = CardNow;
            Quake = QuakeNow;
            low.Wipe();
            top.Wipe();
            bool stark = ink && freeze > 0;
            if (stark) PaintInk(low);
            else
            {
                PaintSky(low);
                if (tense > 0) PaintBeams(low, top);
                double open = age - booms[tone].Open;
                if (mode == Mode.Burst && open < 0) PaintCore(top, Curve.Clamp((age - DashTime * 0.4) / (booms[tone].Open - DashTime * 0.4)));
                else if (mode == Mode.Burst && open < 0.1) PaintFlood(top, open / 0.1);
                for (int kind = 0; kind < bits.Length; kind++)
                {
                    if (bits[kind].Count == 0) continue;
                    Bits.Draw(low, (BitKind)kind, bits[kind], true, random);
                    Bits.Draw(top, (BitKind)kind, bits[kind], false, random);
                }
                if (shout != null) PaintShout(top);
                if (Fresh > 0) PaintBadge(top, Fresh);
                if (lights > 0) PaintLights(top);
                if (grab != null) PaintTarget(top);
                if (words > 0 && mode == Mode.Open) PaintWords(top);
            }
            PaintShadow(low);
            foreach (Glow glow in glows)
            {
                if (glow.Arc) PaintArc(top, glow);
                else PaintPow(top, glow, stark);
            }
            if (aim.HasValue) PaintAim(top, Pixels.Round(aim.Value.X), Pixels.Round(aim.Value.Y));
            if (Badge.IsEmpty) return;
            // 角标跟着工具条走，不跟着特效一起震。
            Vector off = new Vector(0, BarY) - Quake, from = Cell((Vector)Badge.TopLeft + off), to = Cell((Vector)Badge.BottomRight + off);
            top.Erase(Pixels.Round(from.X) - 1, Pixels.Round(from.Y) - 1, Pixels.Round(to.X) + 1, Pixels.Round(to.Y) + 1);
        }

        /// <summary>
        /// 卡底下的影子，压在后面那些光上面：圆角矩形模糊开，横竖可以分开算，一格乘一次就行。卡颠起来的时候影子离得远一点，也小一点。
        /// </summary>
        void PaintShadow(Pixels p)
        {
            Pose card = Card;
            if (card.Opacity <= 0) return;
            const double Blur = 5.5;
            double lift = Math.Max(0, -hopY / 20 + push.X * 4), size = (1 + push.X) * (1 - lift * 0.05);
            if (mode == Mode.Drop || mode == Mode.Keep) size = card.ScaleX;
            double strong = 0.4 * card.Opacity * (mode == Mode.Drop ? Curve.Clamp(age / FallTime) * 0.875 : 1);
            Vector at = Cell(new Vector(card.At.X, card.At.Y - hopY + 14 + lift * 7));
            double wide = 47 * size, high = 67 * size;
            int left = Math.Max(0, (int)(at.X - wide - 3 * Blur)), right = Math.Min(Columns, (int)(at.X + wide + 3 * Blur) + 1);
            int top = Math.Max(0, (int)(at.Y - high - 3 * Blur)), bottom = Math.Min(Rows, (int)(at.Y + high + 3 * Blur) + 1);
            if (left >= right || top >= bottom) return;
            double[] across = new double[right - left];
            for (int x = left; x < right; x++) across[x - left] = Soft(x + 0.5 - at.X, wide, Blur);
            for (int y = top; y < bottom; y++)
            {
                double down = Soft(y + 0.5 - at.Y, high, Blur) * strong * 255;
                for (int x = left, i = y * Columns + left; x < right; x++, i++) p.Cells[i] = Sheet.Over(p.Cells[i], (int)(across[x - left] * down + 0.5) << 24);
            }
            p.Touch(left, top, right, bottom);
        }

        /// <summary>从 -half 到 half 的一段模糊开以后，离中心 x 的地方有多浓。用 S 形曲线近似高斯分布的累积。</summary>
        static double Soft(double x, double half, double blur)
        {
            double k = 1.7 / blur;
            return 1 / (1 + Math.Exp((x - half) * k)) - 1 / (1 + Math.Exp((x + half) * k));
        }

        /// <summary>四周暗下来，再转着放光。都是网点，越靠外越稀，到浮窗能画的边之前就散光了。</summary>
        void PaintSky(Pixels p)
        {
            if (dark <= 0 && ray <= 0) return;
            Shade shade = Shade.Tiers[halo];
            bool candy = halo == 6;
            int night = Shade.Clear(shade.Night, 0.886);
            double turn = spin - Math.Floor(spin);
            int[] cells = p.Cells;
            for (int y = 0, i = 0; y < Rows; y++)
            {
                int line = (y & 3) << 2, first = Columns, last = -1;
                for (int x = 0; x < Columns; x++, i++)
                {
                    double e = edge[i];
                    if (e >= 1) continue;
                    double dot = Pixels.Dots[line | x & 3];
                    if (ray > 0)
                    {
                        double a = angle[i] + turn;
                        int spoke = (int)((a >= 1 ? a - 1 : a) * 36) % 36;
                        double v = ray * spokes[spoke] * (1.3 - e * 1.38);
                        if (v > dot)
                        {
                            double w = v + dot * 0.3;
                            cells[i] = candy ? Shade.Candy[spoke >> 1 & 7] : w > 1.02 ? shade.Lite : w > 0.6 ? shade.Main : shade.Deep;
                            if (x < first) first = x;
                            last = x;
                            continue;
                        }
                    }
                    if ((dark - e) * 2.7 <= dot) continue;
                    cells[i] = night;
                    if (x < first) first = x;
                    last = x;
                }
                if (last >= 0) p.Touch(first, y, last + 1, y + 1);
            }
            for (int i = 0; candy && dark > 0.3 && i < 44; i++)
            {
                int x = 12 + i * 67 % 296, y = 8 + i * 41 % 196;
                double v = Math.Sin(now * (2 + i % 5) + i);
                if (v <= 0.1 || edge[y * Columns + x] >= 0.84) continue;
                p.Dot(x, y, Shade.White);
                if (v <= 0.8) continue;
                p.Row(x - 1, x + 2, y, Shade.White);
                p.Dot(x, y - 1, Shade.White);
                p.Dot(x, y + 1, Shade.White);
            }
        }

        /// <summary>裂缝里漏出来的光。卡后面照得实，卡前面只扫过薄薄一层，不挡她的脸。</summary>
        void PaintBeams(Pixels low, Pixels top)
        {
            const double Far = 210;
            foreach (Beam beam in beams)
            {
                double wide = beam.Wide * Curve.Out(beam.Time * 5) * (1 + 0.12 * Math.Sin(beam.Time * 13));
                Vector a = Way(beam.Angle - wide) * Far, b = Way(beam.Angle + wide) * Far;
                low.Corner(point.X, point.Y);
                low.Corner(point.X + a.X, point.Y + a.Y);
                low.Corner(point.X + b.X, point.Y + b.Y);
                int first, last;
                low.Spans(out first, out last);
                for (int y = first; y <= last; y++)
                {
                    for (int x = low.Left(y), end = low.Right(y); x < end; x++)
                    {
                        double dot = Pixels.Dots[(y & 3) << 2 | x & 3];
                        if (x <= CenterX - 51 || x >= CenterX + 51 || y <= CenterY - 70 || y >= CenterY + 70)
                        {
                            if (1.25 - edge[y * Columns + x] * 1.3 > dot) low.Cells[y * Columns + x] = beam.Color;
                            continue;
                        }
                        double near = 1 - Math.Sqrt((x - point.X) * (x - point.X) + (y - point.Y) * (y - point.Y)) / 32;
                        if (near * 0.9 > dot && !OnFace(x - CenterX + 50, y - CenterY + 70)) top.Dot(x, y, near > 0.8 ? Shade.White : beam.Color);
                    }
                }
            }
        }

        /// <summary>一颗朝外的尖刺：尖在 (x, y) 往 way 方向 far 远，底在 near 远的地方，左右各张开 open 弧度。</summary>
        static void Spike(Pixels p, double x, double y, double way, double far, double near, double open, int color)
        {
            p.Corner(x + Math.Cos(way) * far, y + Math.Sin(way) * far);
            p.Corner(x + Math.Cos(way - open) * near, y + Math.Sin(way - open) * near);
            p.Corner(x + Math.Cos(way + open) * near, y + Math.Sin(way + open) * near);
            p.Fill(color, 1);
        }

        /// <summary>慢镜头里，碎片往外飘，中间越来越亮。</summary>
        void PaintCore(Pixels p, double k)
        {
            double r = 4 + (12 + tone * 3.4) * k * k;
            for (int i = 0; i < 12; i++) Spike(p, CenterX, StickerY, i * Math.PI / 6 + real * 1.6, r * (i % 2 == 1 ? 2.7 : 1.9), r * 0.8, 0.2, tone == 6 ? Shade.Candy[i % 8] : Shade.Tiers[tone].Lite);
            p.Disc(CenterX, StickerY, r, tone == 6 ? Shade.Candy[(int)(real * 30) % 8] : Shade.Tiers[tone].Lite);
            p.Disc(CenterX, StickerY, r * 0.8, Shade.White);
        }

        /// <summary>最后一锤定住的那一瞬间：黑白漫画，四周的线往中间冲。</summary>
        void PaintInk(Pixels p)
        {
            bool flip = freeze < booms[tone].Stop * 0.45;
            int pen = flip ? Shade.Tiers[tone].Main : Shade.Ink;
            p.Fill(flip ? Shade.Ink : Shade.White);
            for (int i = 0; i < 40; i++)
            {
                double way = i * Math.PI / 20 + Rand(-0.07, 0.07), wide = Rand(0.012, 0.05);
                Spike(p, CenterX, CenterY, way, Rand(66, 108), 230, wide, pen);
            }
            for (int i = 0; i < p.Cells.Length; i++)
            {
                if ((1.04 - edge[i]) * 4 <= Pixels.Dots[(i / Columns & 3) << 2 | i % Columns & 3]) p.Cells[i] = 0;
            }
        }

        /// <summary>砸中的那一点：一朵炸开的星。</summary>
        void PaintPow(Pixels p, Glow glow, bool stark)
        {
            double k = glow.Time / glow.Life, r = glow.Size * (k < 0.3 ? 0.75 + k * 0.9 : 1.02 - (k - 0.3) * 0.5);
            PaintBlast(p, glow, r + 3, 0, stark ? Shade.White : Shade.Ink);
            PaintBlast(p, glow, r + 1.5, 0, stark ? Shade.Ink : Bits.Fire[3]);
            PaintBlast(p, glow, r * 0.66, 0.2, Shade.White);
        }

        static void PaintBlast(Pixels p, Glow glow, double size, double skew, int color)
        {
            for (int i = 0; i < 9; i++) Spike(p, glow.At.X, glow.At.Y, glow.Turn + skew + i * 2 * Math.PI / 9, size * (i % 2 == 1 ? 1 : 0.72), size * 0.4, 0.36, color);
            p.Disc(glow.At.X, glow.At.Y, size * 0.4, color);
        }

        /// <summary>窗户里的光涌出来盖住整张卡，边上毛毛的，再散成网点；散完，卡已经翻到正面了。</summary>
        void PaintFlood(Pixels p, double k)
        {
            int color = tone > 0 ? Shade.Tiers[tone].Lite : Shade.White;
            for (int y = CenterY - 82; y < CenterY + 84; y++)
            {
                for (int x = CenterX - 62; x < CenterX + 62; x++)
                {
                    double dot = Pixels.Dots[(y & 3) << 2 | x & 3];
                    double beyond = Math.Max(0, Math.Max(Math.Abs(x + 0.5 - CenterX) - 50, Math.Abs(y - 0.5 - CenterY) - 71)) / 11;
                    if (1.06 - k - beyond > dot) p.Dot(x, y, k > 0.45 && dot > 0.7 - k * 0.5 ? color : Shade.White);
                }
            }
        }

        /// <summary>准星：锤子举在一边，这里才是要砸的地方。</summary>
        static void PaintAim(Pixels p, int x, int y)
        {
            for (int grow = 1; grow >= 0; grow--)
            {
                int color = grow == 1 ? Shade.Ink : Shade.White, thick = 1 + 2 * grow, length = 3 + 2 * grow;
                p.Box(x - 5 - grow, y - grow, length, thick, color);
                p.Box(x + 3 - grow, y - grow, length, thick, color);
                p.Box(x - grow, y - 5 - grow, thick, length, color);
                p.Box(x - grow, y + 3 - grow, thick, length, color);
            }
        }

        /// <summary>她的眼睛和嘴这一块。裂纹和光都让开，表情得看得清。坐标是卡上的格子。</summary>
        bool OnFace(double x, double y)
        {
            double u = (x / 2 - 26.5) / 13.5, v = (y / 2 - 45.5 - Pixels.Round(duck.X)) / 10.5;
            return u * u + v * v < 1;
        }

        /// <summary>锤头扫过的一道影子：越靠近锤子越宽，砸到以后很快缩回去。</summary>
        void PaintArc(Pixels p, Glow glow)
        {
            const int Parts = 12;
            double k = glow.Time / glow.Life;
            int from = (int)(Math.Max(0, k * 1.5 - 0.5) * Parts), to = blow != null ? Pixels.Round((1 - lift / glow.Top) * Parts) : Parts;
            for (int layer = 0; layer < 2; layer++)
            {
                double thick = layer == 0 ? 1 : 0.62;
                int color = layer == 0 ? Shade.Tiers[tone].Lite : Shade.White;
                for (int i = from; i < to; i++)
                {
                    Vector a = Head(glow, i / (double)Parts), b = Head(glow, (i + 1.0) / Parts);
                    double wide = thick * (2 + (i - from) / (double)Parts * 11 * (1 - k * 0.4)) * glow.Size, next = thick * (2 + (i + 1 - from) / (double)Parts * 11 * (1 - k * 0.4)) * glow.Size;
                    p.Corner(a.X, a.Y - wide);
                    p.Corner(b.X, b.Y - next);
                    p.Corner(b.X, b.Y + next);
                    p.Corner(a.X, a.Y + wide);
                    p.Fill(color, 1);
                }
            }
        }

        /// <summary>抡下来走了 k（0 到 1）时，锤头在第几格。</summary>
        static Vector Head(Glow glow, double k)
        {
            Vector grip;
            double turn = Grip(glow.Top * (1 - k), out grip) * Math.PI / 180;
            return Cell(glow.At + (grip + new Vector(Math.Cos(turn) + 48 * Math.Sin(turn), Math.Sin(turn) - 48 * Math.Cos(turn))) * glow.Size);
        }

        /// <summary>把一个大字盖在 (x, y)，zoom 是放大几倍，cover 小于 1 时散成网点。shift 是彩色往前走了几格，负的是用 shade 的两种颜色。</summary>
        static void Stamp(Pixels p, Lettering word, double x, double y, double zoom, double cover, Shade shade, int shift)
        {
            int size = Pixels.Round(word.Size * zoom), left = Pixels.Round(x - size / 2.0), top = Pixels.Round(y - size / 2.0);
            for (int j = 0; j < size; j++)
            {
                int v = (int)(j / zoom);
                for (int i = 0; i < size; i++)
                {
                    int u = (int)(i / zoom), cell = word.Cells[v * word.Size + u];
                    if (cell == 0 || cover <= Pixels.Dots[(j & 3) << 2 | i & 3]) continue;
                    p.Dot(left + i, top + j, cell == 1 ? Shade.White : cell == 2 ? Shade.Ink : shift >= 0 ? Shade.Candy[(u + v >> 3) + shift & 7] : v * 2 < word.Size ? shade.Lite : shade.Main);
                }
            }
        }

        /// <summary>左边和右边放大字的地方。有一边在屏幕外面时都放到另一边。</summary>
        double SignX(bool right)
        {
            return CenterX + (Dock == DockEdge.Left || right && Dock != DockEdge.Right ? 102 : -102);
        }

        /// <summary>升档的大字：砸下来，停一下，散成网点。</summary>
        void PaintShout(Pixels p)
        {
            double t = shout.Time, late = t - 0.09;
            Lettering sign = signs[shout.Tier] ?? (signs[shout.Tier] = new Lettering(Sticker.Tiers[shout.Tier], 34 + shout.Tier * 2));
            double zoom = shout.Brief ? 1.2 - t : late < 0 ? Curve.Mix(2.5, 1, t / 0.09 * (t / 0.09)) : 1 + 0.14 * Math.Sin(late * 38) * Math.Exp(-late * 13);
            if (zoom <= 0) return;
            Stamp(p, sign, SignX(false), CenterY - 12 - Math.Max(0, t - 0.56) * 40, zoom, t < 0.56 ? 1 : 1 - (t - 0.56) / 0.22, Shade.Tiers[shout.Tier], shout.Tier == 6 ? (int)(now * 9) : -1);
        }

        /// <summary>第一次抽到的，角上贴个红色的星星，上面写「新」。</summary>
        void PaintBadge(Pixels p, double k)
        {
            for (int grow = 2; grow >= 0; grow -= 2)
            {
                double r = 12 * k + grow;
                int color = grow > 0 ? Shade.Ink : red;
                for (int i = 0; i < 10; i++) Spike(p, CenterX - 53, CenterY - 72, i * Math.PI / 5 + 0.2, r + 2, r * 0.7, 0.4, color);
                p.Disc(CenterX - 53, CenterY - 72, r * 0.82, color);
            }
        }

        /// <summary>手里抓着贴纸：浮窗上能贴的地方有一圈虚线，一胀一缩。</summary>
        void PaintTarget(Pixels p)
        {
            Vector at = Cell(new Vector(Spot.X, Spot.Y + BarY));
            double r = 12 * (1.12 + 0.08 * Math.Sin(real * 9));
            for (int grow = 1; grow >= 0; grow--)
            {
                for (int i = 0; i < 10; i++)
                {
                    double a = i * Math.PI / 5 + real * 0.8;
                    p.Line(at.X + Math.Cos(a) * r - grow, at.Y + Math.Sin(a) * r - grow, at.X + Math.Cos(a + 0.3) * r - grow, at.Y + Math.Sin(a + 0.3) * r - grow, grow == 1 ? Shade.Ink : Shade.White, 2 + 2 * grow);
                }
            }
        }

        /// <summary>抽到彩：工具条外面一圈跑马灯。</summary>
        void PaintLights(Pixels p)
        {
            Vector from = Cell(new Vector(Bar.Left, Bar.Top + BarY)), to = Cell(new Vector(Bar.Right, Bar.Bottom + BarY));
            double r = (to.Y - from.Y) / 2, straight = to.X - from.X - 2 * r, bend = Math.PI * r, round = 2 * (straight + bend);
            // 三盏一组：两盏亮，一盏只有一个小白点。凑成整数组，转一圈接得上。
            int count = Pixels.Round(round / 6.6 / 3) * 3, run = (int)(now * 14);
            for (int i = 0; i < count; i++)
            {
                double d = round * i / count, x, y;
                if (d < straight)
                {
                    x = from.X + r + d;
                    y = from.Y;
                }
                else if (d < straight + bend)
                {
                    double a = (d - straight) / r - Math.PI / 2;
                    x = to.X - r + Math.Cos(a) * r;
                    y = from.Y + r + Math.Sin(a) * r;
                }
                else if (d < 2 * straight + bend)
                {
                    x = to.X - r - (d - straight - bend);
                    y = to.Y;
                }
                else
                {
                    double a = (d - 2 * straight - bend) / r + Math.PI / 2;
                    x = from.X + r + Math.Cos(a) * r;
                    y = from.Y + r + Math.Sin(a) * r;
                }
                if ((i + run) % 3 > 0) p.Box(x - 1, y - 1, 3, 3, Shade.Candy[(i + run) % 8]);
                else p.Dot(Pixels.Round(x), Pixels.Round(y), Shade.White);
            }
        }

        /// <summary>抽到彩：两边各落下来一个大字。</summary>
        void PaintWords(Pixels p)
        {
            if (jackpot == null) jackpot = new[] { new Lettering("头", 44), new Lettering("奖", 44) };
            // 只有一边看得见时，两个字上下摞着。
            double apart = SignX(false) == SignX(true) ? 28 : 0;
            for (int i = 0; i < 2; i++)
            {
                double t = words - i * 0.16;
                if (t < 0) return;
                double fall = t < 0.16 ? Curve.Mix(-50, 0, t / 0.16 * (t / 0.16)) : -9 * Math.Abs(Math.Sin((t - 0.16) * 13)) * Math.Exp(-(t - 0.16) * 6);
                Stamp(p, jackpot[i], SignX(i == 1), CenterY - 6 + (2 * i - 1) * apart + fall, 1, 1, null, (int)(now * 7));
            }
        }

        // ───────────────────────── 卡背上的 ─────────────────────────

        /// <summary>窗户里面透出来的光，在她背后。p 是 50×70 格。</summary>
        public void PaintInner(Pixels p)
        {
            p.Wipe();
            if (heat <= 0.02) return;
            Shade shade = Shade.Tiers[tone];
            for (int y = 4; y < 58; y++)
            {
                for (int x = 4; x < 46; x++)
                {
                    double dx = x - 24.5, dy = y - 33, far = Math.Sqrt(dx * dx + dy * dy) / 40;
                    double a = Math.Atan2(dy, dx) / Math.PI / 2 + 0.5 + spin * 1.6;
                    int i = (int)((a - Math.Floor(a)) * 16);
                    bool odd = i % 2 == 1;
                    if (heat * 1.7 - far * 0.9 + (odd ? 0.12 : -0.05) <= Pixels.Dots[(y & 3) << 2 | x & 3]) continue;
                    p.Dot(x, y, tone == 6 ? Shade.Candy[i & 7] : odd ? (far > 0.62 || heat < 0.6 ? shade.Main : shade.Lite) : heat < 0.6 ? shade.Lite : shade.Pale);
                }
            }
        }

        static bool InWindow(int x, int y)
        {
            return x >= 8 && x < 92 && y >= 8 && y < 132;
        }

        /// <summary>玻璃上的反光、裂纹和胶带。p 是 100×140 格。</summary>
        public void PaintGlass(Pixels p)
        {
            Shade shade = Shade.Tiers[tone];
            p.Wipe();
            if (mode == Mode.Burst)
            {
                // 碎了：玻璃没了，框上还挂着几块尖的。
                int glass = Shade.Clear(Bits.Glare, 0.745);
                for (int i = 0; i < teeth.Length; i += 3)
                {
                    for (int k = 0; k < 3; k++) p.Corner(teeth[i + k].X, teeth[i + k].Y);
                    p.Fill(glass, 1);
                    p.Line(teeth[i].X, teeth[i].Y, teeth[i + 2].X, teeth[i + 2].Y, Shade.White);
                    p.Line(teeth[i + 1].X, teeth[i + 1].Y, teeth[i + 2].X, teeth[i + 2].Y, Shade.White);
                }
                return;
            }
            if (gleam > -0.2 && gleam < 1.6)
            {
                // 两道斜着的反光扫过去。
                double at = Curve.Mix(-70, 210, gleam) + 30;
                int light = Shade.Clear(Shade.White, 0.59);
                for (int y = 8; y < 132; y++)
                {
                    p.Row(Math.Max(8, (int)Math.Ceiling(at - y * 0.55)), Math.Min(92, (int)Math.Ceiling(at + 11 - y * 0.55)), y, light);
                    p.Row(Math.Max(8, (int)Math.Ceiling(at + 15 - y * 0.55)), Math.Min(92, (int)Math.Ceiling(at + 19 - y * 0.55)), y, light);
                }
            }
            // 挨砸的一瞬间整块玻璃发白，裂纹反过来变成深色，所以不会被白光盖掉。
            bool stark = flash > 0.24 || ink;
            if (flash > 0)
            {
                int light = Shade.Clear(flash > 0.5 ? Shade.White : shade.Lite, 0.92 * Math.Min(1, flash * 1.2));
                for (int y = 0; y < p.Height; y++)
                {
                    int cut = CardBody.Cut(y);
                    p.Row(cut, p.Width - cut, y, light);
                }
            }
            for (int i = 0; i < cracks.Count; i++) PaintCrack(p, cracks[i], i == cracks.Count - 1, stark, shade);
            if (taped > 0 && cracks.Count > 0) PaintTape(p, cracks[cracks.Count - 1]);
        }

        void PaintCrack(Pixels p, Crack crack, bool newest, bool stark, Shade shade)
        {
            double bright = crack.Time < 0.12 ? 1 : newest ? 0.863 : 0.451;
            int pen = stark ? 0x16406A : 0xFFFFFF;
            int line = Shade.Clear(pen, bright), thin = Shade.Clear(pen, bright * 0.44), shadow = stark ? 0 : Shade.Clear(0x0D2A4A, bright / 2);
            bool hot = heat > 0.05 && newest;
            // 靠近中心的一截亮着，光是从里面漏出来的。
            double lit = hot && !stark ? 10 + heat * 12 + leak * 2.4 : 0;
            for (int pass = 0; pass < 3; pass++)
            {
                if (pass == 1 && lit == 0) continue;
                foreach (Crack.Node[] nodes in crack.Lines)
                {
                    for (int i = 1; i < nodes.Length && nodes[i - 1].Far <= crack.Shown; i++)
                    {
                        Crack.Node a = nodes[i - 1], b = nodes[i];
                        int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y))));
                        for (int k = 0; k <= steps; k++)
                        {
                            double t = k / (double)steps, far = Curve.Mix(a.Far, b.Far, t);
                            if (far > crack.Shown) break;
                            int x = Pixels.Round(Curve.Mix(a.X, b.X, t)), y = Pixels.Round(Curve.Mix(a.Y, b.Y, t));
                            if (!InWindow(x, y)) continue;
                            if (OnFace(x, y))
                            {
                                if (pass == 2) p.Dot(x, y, thin);
                            }
                            else if (pass == 2) p.Dot(x, y, line);
                            else if (pass == 0)
                            {
                                if (InWindow(x + 1, y + 1)) p.Dot(x + 1, y + 1, shadow);
                            }
                            else if (far < lit)
                            {
                                int glow = tone == 6 ? Shade.Candy[x + y >> 3 & 7] : shade.Main;
                                if (InWindow(x + 1, y)) p.Dot(x + 1, y, glow);
                                if (InWindow(x, y + 1)) p.Dot(x, y + 1, glow);
                                if (InWindow(x - 1, y)) p.Dot(x - 1, y, glow);
                                if (InWindow(x, y - 1)) p.Dot(x, y - 1, glow);
                            }
                        }
                    }
                }
            }
            if (!stark && OnFace(crack.X, crack.Y)) return;
            double size = crack.Size + (newest ? leak * 0.35 : 0);
            PaintHole(p, crack, size * 1.6, stark ? line : Shade.White);
            PaintHole(p, crack, size, !hot ? hollow : leak > 2 ? Shade.White : shade.Lite);
        }

        static readonly int hollow = Shade.Rgb(0x24527C);

        static void PaintHole(Pixels p, Crack crack, double size, int color)
        {
            foreach (Vector at in crack.Hole) p.Corner(Math.Max(8, Math.Min(91, crack.X + at.X * size)), Math.Max(8, Math.Min(131, crack.Y + at.Y * size)));
            p.Fill(color, 1);
        }

        /// <summary>两条胶带交叉着贴在最新的那处裂纹上，贴上去的时候从大到小拍下来。</summary>
        void PaintTape(Pixels p, Crack crack)
        {
            double size = taped < 0.16 ? Curve.Mix(2.6, 1, taped / 0.16) : 1;
            double x = Math.Max(24, Math.Min(76, crack.X)), y = Math.Max(22, Math.Min(118, crack.Y));
            for (int side = -1; side <= 1; side += 2)
            {
                Vector way = Way(-0.62 * side) * size;
                PaintStrip(p, x, y, way, 18, -5, 5, tapeEdge);
                PaintStrip(p, x, y, way, 17, -4, 4, tapeMain);
                PaintStrip(p, x, y, way, 17, -4, -2, tapeLite);
            }
        }

        static readonly int tapeEdge = Shade.Rgb(0x9B7431);
        static readonly int tapeMain = Shade.Rgb(0xF0D592);
        static readonly int tapeLite = Shade.Rgb(0xFFF1C4);

        static void PaintStrip(Pixels p, double x, double y, Vector way, double half, double from, double to, int color)
        {
            p.Corner(x - way.X * half - way.Y * from, y - way.Y * half + way.X * from);
            p.Corner(x + way.X * half - way.Y * from, y + way.Y * half + way.X * from);
            p.Corner(x + way.X * half - way.Y * to, y + way.Y * half + way.X * to);
            p.Corner(x - way.X * half - way.Y * to, y - way.Y * half + way.X * to);
            p.Fill(color, 1);
        }

        // ───────────────────────── 窗户里的她 ─────────────────────────

        /// <summary>玻璃里的样子：第几个表情、蹲下去几格、发不发抖、头顶那撮毛甩多少度；只剩黑白的那一下不画她。</summary>
        public struct Girl
        {
            public int Face;
            public int Duck;
            public bool Shiver;
            public double Tail;
            public bool Hidden;
        }

        public Girl Inside
        {
            get
            {
                Face to = face;
                if (to == Face.Look && mouse.HasValue && mode == Mode.Wait) to = mouse.Value.X < -45 ? Face.Left : mouse.Value.X > 45 ? Face.Right : Face.Look;
                return new Girl { Face = (int)to, Duck = Pixels.Round(duck.X), Shiver = to == Face.Ouch && mode == Mode.Wait && age % 0.12 < 0.06 && idle < 2.5, Tail = wag.X, Hidden = ink && freeze > 0 };
            }
        }

        /// <summary>定在黑白漫画的那一下。</summary>
        public bool Stark
        {
            get { return ink && freeze > 0; }
        }

        /// <summary>
        /// 她手里的小金锤：平时在旁边敲，举起来再砸的时候，锤头正好落在要砸的那一点上。At 是锤柄末端，按卡上的格子算；
        /// Size 是 0 时没有；Mirror 是她在左边拿着。
        /// </summary>
        public struct Tool
        {
            public Vector At;
            public double Turn;
            public double Size;
            public bool Mirror;
        }

        public Tool GoldHammer
        {
            get
            {
                if (face != Face.Star || tense == 0 && !helping && !inside) return new Tool();
                bool mirror = point.X > CenterX;
                int side = mirror ? -1 : 1;
                double up = heave.X;
                if (inside && freeze > 0) return new Tool { At = new Vector(point.X - CenterX + 50 + side * 21, point.Y - CenterY + 70 + 27), Turn = -20, Size = 2.1, Mirror = mirror };
                return new Tool { At = new Vector((mirror ? 20 : 82) - side * 5 * up, 107 - 25 * up + 2 * Pixels.Round(duck.X)), Turn = 24 * up - smack.X, Size = 1 + 0.2 * up, Mirror = mirror };
            }
        }
    }
}
