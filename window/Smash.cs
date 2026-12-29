using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace SessionBoard
{
    /// <summary>一个值被弹簧拉着往 To 去。时间由玩的人推着走（会定住、会放慢），所以不用界面上那个 Spring。</summary>
    sealed class Elastic
    {
        readonly double stiffness;
        readonly double damping;
        /// <summary>离 To 这么近，也几乎不动了，就算停下。</summary>
        readonly double least;
        public double X;
        public double Speed;
        public double To;

        public Elastic(double stiffness, double damping, double least, double at = 0)
        {
            this.stiffness = stiffness;
            this.damping = damping;
            this.least = least;
            X = To = at;
        }

        public bool Calm
        {
            get { return Math.Abs(X - To) < least && Math.Abs(Speed) < least * 20; }
        }

        /// <summary>一下子放到 at，停在那里。</summary>
        public void Set(double at)
        {
            X = at;
            Speed = 0;
        }

        public void Reset(double at = 0)
        {
            Set(at);
            To = at;
        }

        public void Step(double dt)
        {
            int parts = (int)Math.Ceiling(dt / 0.004);
            double h = dt / parts;
            for (int i = 0; i < parts; i++)
            {
                Speed += ((To - X) * stiffness - Speed * damping) * h;
                X += Speed * h;
            }
            if (Calm) Set(To);
        }
    }

    /// <summary>
    /// 砸窗抽卡的玩法。卡掉下来，她站在窗户里；砸一下：碎了，就是现在这个颜色；没碎，颜色至少升一档。越稀有的越难砸。
    /// 这里只管什么时候发生什么、各样东西在哪、怎么动，不碰窗口上的元素；画特效在 SmashPaint.cs。
    /// 位置都从卡的中心算（DIP）；特效按小画布的格子算，一格 2 DIP。
    /// </summary>
    sealed partial class Smash
    {
        public enum Mode { Idle, Drop, Wait, Burst, Open, Merge, Keep, Peel }

        enum Face { Look, Left, Right, Shut, Wide, Ouch, Star, Glad }

        /// <summary>特效画布的大小，和卡的中心在第几格。</summary>
        public const int Columns = 320;
        public const int Rows = 215;
        public const int CenterX = 160;
        public const int CenterY = 109;
        /// <summary>「新」字的中心。</summary>
        public static readonly Vector FreshAt = new Vector(-106, -144);
        /// <summary>卡上贴纸的中心比卡的中心高多少。</summary>
        const double Raise = 4;
        const int StickerY = CenterY - 2;

        /// <summary>每一档可以怎么升上去：一项是砸一下，数字是没碎、升到第几档；砸完这些再砸一下才碎。</summary>
        static readonly int[][][] paths =
        {
            new[] { new int[0] },
            new[] { new[] { 1 } },
            new[] { new[] { 1, 2 }, new[] { 2 } },
            new[] { new[] { 1, 3 }, new[] { 2, 3 }, new[] { 1, 2, 3 } },
            new[] { new[] { 1, 3, 4 }, new[] { 2, 3, 4 } },
            new[] { new[] { 2, 3, 5 }, new[] { 1, 3, 5 } },
            new[] { new[] { 2, 3, 6 }, new[] { 1, 3, 5, 6 } },
        };

        /// <summary>碎开以后（秒）：定住多久、慢镜头多久、贴纸飞起来多久、停多久、飞到多大；玻璃切成几列几行，晃多狠，光和暗各多强。</summary>
        struct Boom
        {
            public double Stop, Slow, Rise, Hang, Peak, Shake, Ray, Dark;
            public int Columns, Rows;

            public Boom(double stop, double slow, double rise, double hang, double peak, int columns, int rows, double shake, double ray, double dark)
            {
                Stop = stop;
                Slow = slow;
                Rise = rise;
                Hang = hang;
                Peak = peak;
                Columns = columns;
                Rows = rows;
                Shake = shake;
                Ray = ray;
                Dark = dark;
            }

            /// <summary>先猛地炸开，再慢下来；到这时候贴纸才从窗户里出来。</summary>
            public double Open
            {
                get { return DashTime + Slow; }
            }

            public double Slam
            {
                get { return Rise + Hang + DiveTime; }
            }
        }

        static readonly Boom[] booms =
        {
            new Boom(0.06, 0.028, 0.2, 0.05, 1.16, 4, 4, 0.6, 0, 0),
            new Boom(0.075, 0.03, 0.21, 0.07, 1.22, 4, 4, 0.65, 0.45, 0),
            new Boom(0.08, 0.034, 0.22, 0.09, 1.3, 4, 5, 0.7, 0.55, 0),
            new Boom(0.1, 0.055, 0.23, 0.16, 1.4, 4, 5, 0.85, 0.85, 0.85),
            new Boom(0.1, 0.07, 0.24, 0.2, 1.46, 5, 5, 1, 1, 1),
            new Boom(0.1, 0.075, 0.24, 0.22, 1.5, 5, 5, 1, 1, 1),
            new Boom(0.125, 0.095, 0.26, 0.34, 1.56, 5, 6, 1, 1, 1),
        };

        const double FallTime = 0.27;
        const double DashTime = 0.06;
        const double DiveTime = 0.075;
        const double KeepTime = 0.26;
        const double PeelTime = 0.42;
        /// <summary>凑够三张重复的：先让人看清抽到什么，两张旧的滑出来再合回去，换成新的一张。</summary>
        const double MergeAfter = 1.1;
        const double MergeTime = 0.74;
        /// <summary>抡一下多久，最后一下重的多久；前一半往后扬，后一半砸下去。</summary>
        const double SwingTime = 0.095;
        const double HeavyTime = 0.17;
        const double BackPart = 0.5;
        const double BigHammer = 1.35;
        /// <summary>抓着贴纸离浮窗上的位置这么近，松手就贴上。</summary>
        const double StickWithin = 75;

        /// <summary>安排在后面的一件事。</summary>
        struct Plan
        {
            public double At;
            public Action Do;
        }

        /// <summary>正在抡的一下：砸哪，玻璃是不是正硬着，扬多高，从哪里开始扬。</summary>
        sealed class Blow
        {
            public Vector At;
            public bool Hard;
            public double Time;
            public double From;
            public double Top;
            public double Long;
            public bool Swept;
        }

        /// <summary>一闪而过的亮光：砸中时炸开的一朵星，或者锤头扫过的一道影子（Arc）。</summary>
        sealed class Glow
        {
            public bool Arc;
            /// <summary>星按格子算；影子从卡的中心算（DIP）。</summary>
            public Vector At;
            public double Size;
            public double Turn;
            public double Top;
            public double Time;
            public double Life;
        }

        sealed class Beam
        {
            public double Angle;
            public double Wide;
            public double Turn;
            public double Time;
            public int Color;
        }

        /// <summary>脱手飞出去的锤子，At 是锤柄末端。</summary>
        sealed class Toss
        {
            public Vector At;
            public Vector Speed;
            public double Turn;
            public double TurnSpeed;
        }

        /// <summary>左边砸出来的大字。</summary>
        sealed class Shout
        {
            public int Tier;
            public double Time;
            /// <summary>一下跳好几档，路过的那几档只闪一下。</summary>
            public bool Brief;
        }

        /// <summary>抓在手里的贴纸。At 是它的中心，跟着 To 走，比指针慢一点点。</summary>
        sealed class Grab
        {
            public Vector At;
            public Vector To;
            public Vector Offset;
            public double Turn;
            public double Size = 1;
        }

        readonly Random random;
        readonly Sounds sound;
        readonly List<Bit>[] bits = Enumerable.Range(0, Enum.GetValues(typeof(BitKind)).Length).Select(i => new List<Bit>()).ToArray();
        readonly List<Plan> plans = new List<Plan>();
        readonly List<Glow> glows = new List<Glow>();
        readonly List<Beam> beams = new List<Beam>();
        readonly List<Crack> cracks = new List<Crack>();

        // 卡：大小、朝哪边歪、转多少、挪多少、压扁多少；整个台子被震得挪多少。
        readonly Elastic push = new Elastic(620, 21, 0.0008);
        readonly Elastic tiltX = new Elastic(380, 17, 0.02);
        readonly Elastic tiltY = new Elastic(380, 17, 0.02);
        readonly Elastic roll = new Elastic(420, 15, 0.02);
        readonly Elastic moveX = new Elastic(520, 22, 0.025);
        readonly Elastic moveY = new Elastic(520, 20, 0.025);
        readonly Elastic squash = new Elastic(760, 19, 0.0008);
        readonly Elastic jelly = new Elastic(560, 13, 0.001);
        readonly Elastic kickX = new Elastic(560, 24, 0.025);
        readonly Elastic kickY = new Elastic(560, 24, 0.025);
        // 锤子：举着是 1，砸到玻璃是 0，往后扬超过 1；变大多少；被弹开多远。
        readonly Elastic swing = new Elastic(420, 21, 0.004, 1);
        readonly Elastic big = new Elastic(520, 17, 0.004, 1);
        readonly Elastic away = new Elastic(300, 22, 0.05);
        // 她：蹲下去几格，头顶那撮毛甩多少度；小金锤敲的角度，举起来多少。
        readonly Elastic duck = new Elastic(420, 26, 0.02);
        readonly Elastic wag = new Elastic(260, 9, 0.05);
        readonly Elastic smack = new Elastic(700, 26, 0.1, -28);
        readonly Elastic heave = new Elastic(520, 26, 0.01);
        // 工具条：沉下去多少，转速表的指针甩多少度；小卡冒上来，贴纸册和贴着的贴纸弹一下。
        readonly Elastic bar = new Elastic(520, 17, 0.01);
        readonly Elastic gauge = new Elastic(150, 10, 0.1);
        readonly Elastic tiny = new Elastic(520, 17, 0.02);
        readonly Elastic album = new Elastic(520, 15, 0.002);
        readonly Elastic land = new Elastic(520, 15, 0.002);
        readonly Elastic[] springs;

        Mode mode;
        double now;
        double age;
        double real;
        /// <summary>定住多久；定住完先快后慢各多久；点了一下想快点看到结果。</summary>
        double freeze;
        double dash;
        double drift;
        bool hurry;
        double ready;
        double trauma;
        double flash;
        double gleam = 9;
        double heat, heatTo;
        double ray, rayTo;
        double dark, darkTo;
        double spin;
        double leak;
        int clanks;
        /// <summary>抽一张，第一下砸到玻璃时才用；在这之前收回去，什么都没花掉。</summary>
        Func<Pull> draw;
        /// <summary>看得见正面了。</summary>
        bool turned;
        /// <summary>飞回哪里：没砸过的回小卡，砸过的进贴纸册。</summary>
        bool untouched;
        /// <summary>现在是第几档；后面那圈光是第几档的颜色。</summary>
        int tone;
        int halo;
        int[] path;
        int hits;
        double tense;
        double idle;
        double taped;
        double broke;
        double rang;
        bool inside;
        bool helping;
        bool ink;
        Face face;
        Face after;
        double until;
        double hopY, hopSpeed;
        Vector? mouse;
        double held;
        Vector? pressed;
        Vector? next;
        Blow blow;
        Vector pin;
        double pinned;
        /// <summary>锤子这一刻指着哪，和举着多高；没有锤子是 null。</summary>
        Vector? hammer;
        double lift;
        Toss toss;
        Shout shout;
        Grab grab;
        Grab peeled;
        double peelLong;
        /// <summary>上一次砸在哪（格子）。</summary>
        Vector point;
        Vector home;
        double badge;
        double lights;
        double words;
        double ripple = 9;
        double rippleSize;
        int rippleFrom;
        /// <summary>框上挂着的几块尖玻璃，按卡上的格子算。</summary>
        Vector[] teeth;
        Sticker swap;
        bool swapFresh;
        bool fresh;

        public Smash(Sounds sound, Random random)
        {
            this.sound = sound;
            this.random = random;
            springs = new[] { push, tiltX, tiltY, roll, moveX, moveY, squash, jelly, kickX, kickY, swing, big, away, duck, wag, smack, heave, bar, gauge, tiny, album, land };
            // 上下左右都对称，只算四分之一。
            double[] across = Enumerable.Range(0, CenterX).Select(x => Math.Pow((x + 0.5) / 158, 2.4)).ToArray();
            for (int y = 0; y < CenterY; y++)
            {
                double down = Math.Pow((y + 0.5) / 106, 2.4);
                int above = (CenterY - 1 - y) * Columns + CenterX, below = (CenterY + y) * Columns + CenterX;
                for (int x = 0; x < CenterX; x++)
                {
                    float far = (float)Math.Pow(across[x] + down, 1 / 2.4), way = (float)(Math.Atan2(y + 0.5, x + 0.5) / Math.PI / 2);
                    edge[above + x] = edge[above - 1 - x] = far;
                    angle[above + x] = 0.5f - way;
                    angle[above - 1 - x] = way;
                    if (CenterY + y >= Rows) continue;
                    edge[below + x] = edge[below - 1 - x] = far;
                    angle[below + x] = 0.5f + way;
                    angle[below - 1 - x] = 1 - way;
                }
            }
        }

        /// <summary>工具条里几样东西的中心，从卡的中心算。每一步之前由外面量好，不含这里让工具条沉下去的那一截。</summary>
        public Vector Tiny;
        public Vector Album;
        public Vector Spot;
        public Rect Bar;
        /// <summary>「等你」的角标，特效要让开它。没有角标时是空的。</summary>
        public Rect Badge;
        /// <summary>工具条吸在左边或者右边时，那一边在屏幕外面，大字换到另一边。</summary>
        public DockEdge Dock;
        /// <summary>贴纸在浮窗上是卡上的几分之几大。</summary>
        public double Shrink = 0.3;
        /// <summary>指针早就走了，她自己从里面砸开。</summary>
        public bool Alone;
        /// <summary>系统里关了动画：不飞也不晃，直接看到结果。</summary>
        public bool Still;
        /// <summary>贴纸到了浮窗上的位置，该换上去了。</summary>
        public event Action Stuck;

        /// <summary>现在这张卡上的贴纸，还没砸过时是 null。</summary>
        public Sticker Sticker { get; private set; }

        /// <summary>最后拿到手的是哪张：凑够三张重复的，换到的那张还没亮相时也算它。</summary>
        public Sticker Last
        {
            get { return swap ?? Sticker; }
        }

        public Mode Now
        {
            get { return mode; }
        }

        /// <summary>翻开了，也不再变了：可以收下、贴上、再抽。</summary>
        public bool IsOpen
        {
            get { return mode == Mode.Open && swap == null; }
        }

        double Rand(double from, double to)
        {
            return random.Between(from, to);
        }

        double Rand(double to)
        {
            return random.NextDouble() * to;
        }

        int Candy()
        {
            return random.Pick(Shade.Candy);
        }

        int Side()
        {
            return random.Next(2) * 2 - 1;
        }

        void At(double wait, Action act)
        {
            Plan plan = new Plan { At = now + wait, Do = act };
            int i = plans.Count;
            while (i > 0 && plans[i - 1].At > plan.At) i--;
            plans.Insert(i, plan);
        }

        void Add(BitKind kind, Bit bit)
        {
            bits[(int)kind].Add(bit);
        }

        /// <summary>卡的中心往外 at 的地方在小画布的第几格。</summary>
        static Vector Cell(Vector at)
        {
            return new Vector(CenterX + at.X / 2, CenterY + at.Y / 2);
        }

        static Vector Way(double angle)
        {
            return new Vector(Math.Cos(angle), Math.Sin(angle));
        }

        void Shake(double least)
        {
            trauma = Math.Max(trauma, least);
        }

        void Begin(Mode to)
        {
            mode = to;
            age = 0;
            // 预先点好的下一锤，只对还等着砸的卡有用。
            if (to != Mode.Wait) next = null;
        }

        void Look(Face to, double wait = 0, Face then = Face.Look)
        {
            face = to;
            until = wait > 0 ? now + wait : 0;
            after = then;
        }

        /// <summary>工具条上的图标从第 from 个开始，一个接一个地跳。</summary>
        void Wave(int from, double size)
        {
            rippleFrom = from;
            rippleSize = size;
            ripple = 0;
        }

        // ───────────────────────── 小卡从工具条里掉下来，变成大卡 ─────────────────────────

        /// <summary>
        /// 开始抽一张，上一张还开着就先飞回贴纸册。take 是真的去抽，砸下第一锤时才调用：结果那时就定好了，后面几下只是把它砸出来。
        /// </summary>
        public void Start(Func<Pull> take)
        {
            if (Still)
            {
                Place(take().Last);
                return;
            }
            if (mode == Mode.Open)
            {
                Leave();
                Begin(Mode.Keep);
                untouched = false;
                At(KeepTime - 0.04, () =>
                {
                    album.Set(0.34);
                    Fall(take);
                });
                return;
            }
            Clear();
            Fall(take);
        }

        /// <summary>直接摆出一张翻开了的卡，不放动画。</summary>
        public void Place(Sticker sticker)
        {
            Clear();
            foreach (List<Bit> list in bits) list.Clear();
            foreach (Elastic spring in springs) spring.Set(spring.To);
            Sticker = sticker;
            swap = null;
            fresh = false;
            turned = true;
            tone = halo = sticker.Tier;
            Begin(Mode.Open);
            age = 9;
        }

        void Fall(Func<Pull> take)
        {
            draw = take;
            Sticker = null;
            turned = false;
            home = Tiny;
            Begin(Mode.Drop);
            tone = hits = 0;
            tense = leak = taped = idle = 0;
            heat = 0;
            cracks.Clear();
            face = Face.Look;
            until = 0;
            helping = inside = false;
            duck.Reset();
            hopY = hopSpeed = 0;
            gleam = 9;
            shout = null;
            foreach (Elastic spring in new[] { push, tiltX, tiltY, roll, moveX, moveY, squash }) spring.Reset();
            bar.Speed += 95;
            Wave(5, 0.9);
            sound.Pop();
            Vector from = Cell(home);
            for (int i = 0; i < 6; i++) Add(BitKind.Chip, new Bit { X = from.X, Y = from.Y, SpeedX = Rand(-60, 60), SpeedY = Rand(-40, 60), Gravity = 300, Life = Rand(0.25, 0.45), Size = 1, Color = Shade.White });
        }

        /// <summary>还没放完就要走，或者开始下一张：没到点的事都不要了。</summary>
        void Clear()
        {
            plans.Clear();
            blow = null;
            pinned = 0;
            freeze = dash = drift = tense = lights = words = badge = 0;
            ink = hurry = helping = false;
            sound.Hush();
            foreach (Bit vine in bits[(int)BitKind.Vine]) if (vine.Quit == 0) vine.Quit = Math.Max(0.001, vine.Time);
            foreach (Bit coin in bits[(int)BitKind.Coin])
            {
                coin.Life = Math.Min(coin.Life, coin.Time + 0.4);
                coin.Hits = 9;
            }
            heatTo = rayTo = darkTo = 0;
            beams.Clear();
            grab = null;
            pressed = null;
            push.To = away.To = heave.To = 0;
            big.To = 1;
        }

        void Landed()
        {
            Begin(Mode.Wait);
            ready = now + 0.05;
            idle = 0;
            hopSpeed = -280;
            squash.Set(0.17);
            Shake(0.42);
            kickY.Speed += 130;
            gleam = -0.25;
            wag.Speed += 420;
            bar.Speed += 30;
            sound.Land();
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 7; i++)
                {
                    Add(BitKind.Puff, new Bit { Low = true, X = CenterX + side * Rand(30, 54), Y = CenterY + 71 + Rand(-2, 3), SpeedX = side * Rand(30, 150), SpeedY = Rand(-30, 0), Drag = 5, Life = Rand(0.25, 0.5), Size = Rand(3, 7), Color = dust, Dark = dustDark });
                }
            }
        }

        // ───────────────────────── 砸 ─────────────────────────

        /// <summary>现在还不能抡：上一下还没完。玻璃正硬着就不用等，抡上去会弹开；只差一点点就能砸了，也等一下。</summary>
        bool Early
        {
            get { return blow != null || freeze > 0 || now < ready && (tense == 0 || ready - now < 0.15); }
        }

        /// <summary>点一下先往后一扬，再抡下去，锤头碰到玻璃才算数。玻璃正硬着的时候只会「当」的一声弹开。来早了的先记着。</summary>
        void Hit(Vector at)
        {
            if (mode == Mode.Drop || mode == Mode.Wait && Early)
            {
                next = at;
                return;
            }
            if (mode != Mode.Wait) return;
            at.X = Math.Max(-79, Math.Min(79, at.X));
            at.Y = Math.Max(-118, Math.Min(118, at.Y));
            bool hard = now < ready;
            bool heavy = tense > 0 && !hard;
            blow = new Blow { At = at, Hard = hard, From = swing.X, Top = heavy ? 2.1 : 1.8, Long = heavy ? HeavyTime : SwingTime };
            pin = at;
            pinned = 1;
            if (helping && tense == 0)
            {
                plans.Clear();
                helping = false;
                heave.To = 0;
            }
            sound.Whoosh(heavy);
            if (!heavy) return;
            // 最后一锤抡下去之前先静一下，她看见大锤子来了就往下躲。
            plans.Clear();
            sound.Hush();
            duck.To = 46;
            big.To = BigHammer;
            away.To = 0;
        }

        /// <summary>锤头碰到玻璃。fromInside 是她自己用小金锤从里面砸的。</summary>
        void Strike(Vector at, bool fromInside)
        {
            int n = ++hits;
            if (n == 1)
            {
                Pull pull = draw();
                Sticker = pull.First;
                swap = pull.Swap;
                fresh = pull.Fresh && swap == null;
                swapFresh = pull.Fresh;
                path = random.Pick(paths[Sticker.Tier]);
            }
            double dx = at.X / 100, dy = at.Y / 140;
            bool last = n > path.Length;
            double hard = last ? 1 : Math.Min(1, 0.42 + n * 0.14);
            int lite = Shade.Tiers[tone].Lite;
            Boom boom = booms[tone];
            point = Cell(at);
            idle = 0;
            plans.Clear();
            // 先把卡按到最深、锤子贴住，定住一会儿，再放开让它弹回来：分量全在这一下停顿里。
            push.Set(fromInside ? 0.1 : -(0.055 + 0.06 * hard));
            tiltY.Set(dx * 15 * (0.6 + hard * 0.5));
            tiltX.Set(-dy * 13 * (0.6 + hard * 0.5));
            roll.Set(-1.6 * hard + dx * -2.6 * hard);
            moveX.Set(-3.5 * hard - dx * 6);
            moveY.Set(8 * hard);
            kickX.Set(-3 * hard - dx * 7 * hard);
            kickY.Set(6.5 * hard);
            swing.Set(0);
            away.Reset();
            big.To = 1;
            inside = fromInside;
            foreach (Crack crack in cracks)
            {
                crack.Reach += 14 + hard * 14;
                crack.Time = 0;
            }
            freeze = last ? boom.Stop : 0.045 + n * 0.009;
            ink = last && tone > 3;
            ready = now + 0.1;
            trauma = Math.Min(1, trauma + 0.3 + hard * 0.32);
            bar.Speed += 35 + 45 * hard;
            gauge.Speed += 1500 * hard;
            wag.Speed += (dx < 0 ? 1 : -1) * 500;
            cracks.Add(new Crack(at.X / 2 + 50, at.Y / 2 + 70, last ? 5 : Math.Min(4, n), random));
            flash = last ? 0.5 : 0.36;
            sound.Knock(n, last);
            if (!fromInside) glows.Add(new Glow { At = point, Life = 0.1 + hard * 0.05, Size = 15 + 11 * hard, Turn = Rand(3) });
            for (int i = 10 + Pixels.Round(hard * 12); i > 0; i--)
            {
                Vector speed = Way(Rand(Math.PI * 2)) * Rand(70, 250);
                Add(BitKind.Chip, new Bit { X = point.X, Y = point.Y, SpeedX = speed.X, SpeedY = speed.Y - 50, Gravity = 620, Drag = 1.6, Life = Rand(0.35, 0.75), Size = random.Pick(1, 1, 2, 2, 3), Color = random.Pick(Shade.White, Bits.Glare, Bits.Sky, lite) });
            }
            Burst(BitKind.Streak, 7 + Pixels.Round(hard * 6), 0.3, way =>
            {
                Vector speed = way * Rand(240, 420);
                return new Bit { X = point.X, Y = point.Y, SpeedX = speed.X, SpeedY = speed.Y, Drag = 10, Tail = 0.055, Life = Rand(0.13, 0.24), Size = 2, Color = random.Pick(Shade.White, Shade.White, lite) };
            });
            Add(BitKind.Ring, new Bit { X = point.X, Y = point.Y, From = 4, To = 24 + hard * 18, Size = 4, Life = 0.24, Color = Shade.White });
            if (taped > 0)
            {
                taped = 0;
                Add(BitKind.Tape, new Bit { X = point.X, Y = point.Y, SpeedX = Rand(-90, 90), SpeedY = -190, Gravity = 620, TurnSpeed = 14, Life = 1.1 });
            }
            if (last)
            {
                Look(fromInside ? Face.Star : Face.Ouch);
                At(0.001, () => Shatter(point));
                return;
            }
            if (fromInside)
            {
                Look(Face.Star, 0.45);
                At(0.3, () => { helping = false; });
                heave.To = 0;
            }
            else if (n == 1)
            {
                Look(Face.Wide, 0.6);
                duck.X = -3;
                Add(BitKind.Bang, new Bit { X = CenterX + (dx < 0 ? 31 : -31), Y = CenterY - 46, Life = 0.6 });
            }
            else
            {
                Look(Face.Ouch);
                duck.To = n == 2 ? 5 : 25;
            }
            int to = path[n - 1];
            At(0.001, () => Climb(to));
        }

        /// <summary>围着一圈，每隔差不多的角度放一个。loose 是角度可以偏多少。</summary>
        void Burst(BitKind kind, int count, double loose, Func<Vector, Bit> make)
        {
            for (int i = 0; i < count; i++) Add(kind, make(Way(i * 2 * Math.PI / count + Rand(-loose, loose))));
        }

        /// <summary>没碎：升一档，左边砸出一个大字。一下跳好几档的时候，路过的几档也飞快地翻过去。</summary>
        void Climb(int to)
        {
            const double Gap = 0.2;
            inside = false;
            int first = tone + 1;
            double wait = (to - first) * Gap;
            ready = Math.Max(ready, now + wait + 0.1);
            for (int i = first; i < to; i++)
            {
                int passing = i;
                At((i - first) * Gap, () =>
                {
                    tone = halo = passing;
                    flash = 0.5;
                    shout = new Shout { Tier = passing, Brief = true };
                    push.Speed -= 0.8;
                    Shake(0.3);
                    sound.Step(passing);
                    Add(BitKind.Ring, new Bit { Low = true, X = CenterX, Y = CenterY, From = 50, To = 86, Size = 5, Life = 0.2, Color = Shade.Tiers[passing].Main });
                });
            }
            At(wait, () => Reach(to));
        }

        void Reach(int to)
        {
            Shade shade = Shade.Tiers[to];
            tone = halo = to;
            heatTo = new[] { 0, 0.22, 0.34, 0.5, 1, 1, 1 }[to];
            flash = 0.6;
            sound.Rise(to);
            Wave(5, 0.5 + to * 0.12);
            Announce(to);
            for (int i = 0; i < 6 + to; i++)
            {
                Add(BitKind.Chevron, new Bit
                {
                    Time = -Rand(0.22), X = CenterX + (i % 2 == 1 ? 1 : -1) * Rand(60, 82), Y = CenterY + Rand(-10, 72), SpeedY = -Rand(110, 190), Life = Rand(0.45, 0.7),
                    Color = to == 6 ? Candy() : shade.Lite, Dark = to == 6 ? Candy() : shade.Main,
                });
            }
            if (to > 2)
            {
                // 紫以上的玻璃硬得很，锤子会被弹开。
                swing.Speed += 30;
                away.Speed += 550;
                push.Speed += 2.4;
                for (int i = 0; i < 12; i++)
                {
                    Vector way = Way(i * Math.PI / 6);
                    Add(BitKind.Star, new Bit { X = point.X + way.X * Rand(8, 26), Y = point.Y + way.Y * Rand(8, 26), Time = -Rand(0.1), Life = Rand(0.22, 0.42), Size = Rand(2, 6), Color = shade.Lite });
                }
            }
            if (to > 3) Press(to);
        }

        /// <summary>升到这一档的大字和往外冲的一圈。</summary>
        void Announce(int tier)
        {
            Shade shade = Shade.Tiers[tier];
            shout = new Shout { Tier = tier };
            At(0.09, () => Shake(0.34 + tier * 0.03));
            Add(BitKind.Ring, new Bit { Low = true, X = CenterX, Y = CenterY, From = 46, To = 118, Size = 9 + tier, Life = 0.42, Color = shade.Main });
            if (tier > 3) Add(BitKind.Ring, new Bit { Low = true, X = CenterX, Y = CenterY, Time = -0.07, From = 44, To = 100, Size = 4, Life = 0.4, Color = shade.Lite });
        }

        /// <summary>玻璃正硬着，锤子当的一声弹开。</summary>
        void Clank(Vector at)
        {
            freeze = 0.03;
            swing.Set(0);
            swing.Speed = 34;
            away.Speed = 450;
            push.Speed -= 0.9 + clanks * 0.12;
            trauma = Math.Min(0.75, Math.Max(trauma, 0.36 + clanks * 0.05));
            leak = Math.Min(9, leak + 0.6);
            kickY.Speed += 75;
            bar.Speed += 20;
            sound.Clang(clanks++);
            Vector cell = Cell(at);
            glows.Add(new Glow { At = cell, Life = 0.08, Size = 11, Turn = Rand(3) });
            for (int i = 0; i < 7; i++)
            {
                Vector speed = Way(Rand(Math.PI * 2)) * Rand(140, 280);
                Add(BitKind.Streak, new Bit { X = cell.X, Y = cell.Y, SpeedX = speed.X, SpeedY = speed.Y, Drag = 8, Tail = 0.05, Life = 0.18, Size = 1, Color = Shade.Tiers[tone].Lite });
            }
        }

        /// <summary>
        /// 红、金、彩：四周暗下来，裂缝漏光，她拿着小金锤从里面帮着砸。一直不动手，她自己也能砸出来。
        /// </summary>
        void Press(int to)
        {
            Shade shade = Shade.Tiers[to];
            double locked = hits < path.Length ? 0.6 : new[] { 0.8, 0.95, 1.05 }[to - 4];
            ready = now + locked;
            clanks = 0;
            darkTo = 1;
            rayTo = 0.14;
            tense = 0.001;
            beams.Clear();
            away.To = 40;
            heave.Reset();
            sound.Hush();
            At(0.1, sound.Hum);
            duck.To = 32;
            At(0.28, () =>
            {
                Look(Face.Star);
                duck.To = -1;
                wag.Speed += 900;
            });
            // 一下比一下急，急到能砸开为止；能砸了先缓一口气等人，再一下比一下急。
            double[] beats = { 0.4, 0.62, 0.8, 0.93, 1.5, 1.9, 2.22, 2.46 };
            for (int i = 0; i < beats.Length; i++)
            {
                int beat = i;
                if (i > 3 || beats[i] < locked - 0.06) At(beats[i], () => Thump(beat, shade, to == 6));
            }
            // 能砸开了：锤子变大，光一圈一圈往落锤的地方收。
            At(locked, () =>
            {
                away.To = 0;
                big.To = BigHammer;
                big.Speed = 7;
                push.Speed += 2.2;
                sound.Ready(to);
            });
            for (double wait = locked; wait < 2.6; wait += 0.5) At(wait, () => Add(BitKind.Ring, new Bit { X = point.X, Y = point.Y, From = 44, To = 6, Size = 6, Life = 0.36, Color = Shade.White }));
            At(2.5, () => { heave.To = 1; });
            At(2.62, () => sound.Whoosh(true));
            At(2.8, () => Strike(new Vector((point.X - CenterX) * 2, (point.Y - CenterY) * 2), true));
        }

        /// <summary>她在里面敲一下，裂缝多漏一点光。</summary>
        void Thump(int beat, Shade shade, bool candy)
        {
            leak = beat + 1;
            smack.X = 34;
            smack.Speed = -900;
            push.To = 0.007 * (beat + 1);
            push.Speed += 1.5 + beat * 0.14;
            duck.Speed -= 80 + beat * 14;
            kickY.Speed -= 45 + beat * 8;
            trauma = Math.Min(0.7, trauma + 0.2 + beat * 0.035);
            flash = 0.16;
            rayTo = Math.Min(0.55, rayTo + 0.05);
            wag.Speed += 260;
            bar.Speed += 18;
            sound.Thump(beat);
            for (int i = beat > 0 ? 2 : 4; i > 0; i--) beams.Add(new Beam { Angle = Rand(Math.PI * 2), Wide = Rand(0.05, 0.12), Turn = Rand(-0.12, 0.12), Color = candy ? Candy() : random.Pick(shade.Main, shade.Lite) });
            Add(BitKind.Ring, new Bit { Low = true, X = CenterX, Y = CenterY, From = 52, To = 86 + beat * 4, Size = 4, Life = 0.34, Color = candy ? Shade.Candy[beat] : shade.Lite });
            for (int i = 0; i < 5 + beat; i++)
            {
                Vector speed = Way(Rand(Math.PI * 2)) * Rand(60, 190);
                Add(BitKind.Chip, new Bit { X = point.X, Y = point.Y, SpeedX = speed.X, SpeedY = speed.Y - 60, Gravity = 500, Life = Rand(0.3, 0.6), Size = random.Pick(1, 2, 2), Color = random.Pick(Shade.White, Bits.Glare, shade.Lite) });
            }
        }

        /// <summary>没有人在，她自己拿小金锤砸一下。</summary>
        void HelpHerself()
        {
            helping = true;
            Look(Face.Star);
            duck.To = -1;
            heave.Reset();
            heave.To = 1;
            Vector at = hits > 0 ? new Vector((point.X - CenterX) * 2, (point.Y - CenterY) * 2) : new Vector(Rand(-45, 45), Rand(-60, 60));
            point = Cell(at);
            At(0.12, () => sound.Whoosh(true));
            At(0.3, () => Strike(at, true));
        }

        // ───────────────────────── 碎了 ─────────────────────────

        void Shatter(Vector at)
        {
            Boom boom = booms[tone];
            Shade shade = Shade.Tiers[tone];
            bool candy = tone == 6;
            int tier = tone;
            int[] glass = candy ? Shade.Candy : new[] { Shade.White, Shade.White, Bits.Glare, Bits.Sky, shade.Lite };
            plans.Clear();
            bits[(int)BitKind.Bang].Clear();
            Begin(Mode.Burst);
            broke = real;
            tense = leak = flash = 0;
            ink = helping = false;
            halo = tier;
            heatTo = 1;
            beams.Clear();
            cracks.Clear();
            shout = null;
            sound.Smash(tier);
            // 玻璃一碎她就缩到窗台底下去。
            duck.To = 46;
            At(boom.Open, () => Appear(tier));
            if (!inside && hammer.HasValue)
            {
                // 锤子脱手，转着圈飞出去。
                Vector grip;
                double turn = Grip(0, out grip);
                int side = hammer.Value.X < 0 ? -1 : 1;
                toss = new Toss { At = hammer.Value + grip * big.X, Speed = new Vector(side * Rand(500, 625), -Rand(310, 410)), Turn = turn, TurnSpeed = side * Rand(900, 1300) };
            }
            push.To = 0;
            push.Speed = 3.6;
            trauma = boom.Shake;
            kickY.Set(8);
            bar.Speed += 160;
            gauge.Speed += 2600;
            Wave(5, 1.5);
            dash = DashTime;
            drift = boom.Slow;
            ray = rayTo = boom.Ray;
            darkTo = boom.Dark;
            List<Vector> centers = new List<Vector>();
            List<Vector[]> pieces = Bits.Splinter(at.X - CenterX + 42, at.Y - CenterY + 62, 84, 124, boom.Columns, boom.Rows, random, centers);
            for (int i = 0; i < pieces.Count; i++)
            {
                double x = CenterX - 42 + centers[i].X, y = CenterY - 62 + centers[i].Y, dx = x - at.X, dy = y - at.Y;
                double far = Math.Sqrt(dx * dx + dy * dy) + 4;
                double fast = Rand(210, 350) * (1 + 18 / (far + 10)) * (0.8 + boom.Shake * 0.4);
                Bit pane = new Bit
                {
                    X = x, Y = y, SpeedX = dx / far * fast, SpeedY = dy / far * fast - Rand(20, 80), Gravity = 820, Drag = 0.5, Life = Rand(0.75, 1), Zoom = Rand(0, 1), TurnSpeed = Rand(-5, 5),
                    Flip = Rand(0.25, 0.5), FlipSpeed = Rand(2, 9), Shape = pieces[i], Slip = Rand(60), Color = candy ? Candy() : random.Pick(Bits.Glare, Bits.Sky, tier > 0 ? shade.Lite : Bits.Glare),
                };
                // 飞出去一会儿以后落到卡后面，不挡后面的贴纸。
                pane.Step = dt => { if (pane.Time > 0.3) pane.Low = true; };
                Add(BitKind.Pane, pane);
            }
            GrowTeeth();
            for (int i = 0; i < 16 + tier * 5; i++)
            {
                Vector speed = Way(Rand(Math.PI * 2)) * Rand(120, 460);
                int corners = random.Pick(3, 3, 4);
                Add(BitKind.Shard, new Bit
                {
                    X = at.X + Rand(-14, 14), Y = at.Y + Rand(-18, 18), SpeedX = speed.X, SpeedY = speed.Y - Rand(20, 90), Gravity = 600, Drag = 1.4, Life = Rand(0.5, 1), Size = Rand(1.6, 5), Zoom = 0.1,
                    Turn = Rand(6), TurnSpeed = Rand(-12, 12), Flip = Rand(6), FlipSpeed = Rand(-18, 18), Color = random.Pick(glass), Dark = candy ? Candy() : random.Pick(glassDark, shade.Deep),
                    Shape = Enumerable.Range(0, corners).Select(k => Way(k * 2 * Math.PI / corners + Rand(-0.4, 0.4)) * Rand(0.6, 1.1)).ToArray(),
                });
            }
            Burst(BitKind.Streak, 14 + tier * 4, 0.2, way =>
            {
                double fast = Rand(300, 620);
                return new Bit { X = at.X + way.X * 14, Y = at.Y + way.Y * 18, SpeedX = way.X * fast, SpeedY = way.Y * fast, Drag = 7, Tail = 0.05, Life = Rand(0.2, 0.42), Size = 2, Color = candy ? Candy() : random.Pick(Shade.White, shade.Lite, shade.Main) };
            });
            Add(BitKind.Ring, new Bit { Low = true, X = CenterX, Y = CenterY, From = 34, To = 128, Size = 12, Life = 0.42, Color = candy ? Shade.Candy[0] : shade.Main });
            Add(BitKind.Ring, new Bit { Low = true, X = CenterX, Y = CenterY, Time = -0.05, From = 28, To = 108, Size = 6, Life = 0.4, Color = Shade.White });
            for (int i = 0; candy && i < 2; i++) Add(BitKind.Ring, new Bit { Low = true, X = CenterX, Y = CenterY, Time = -0.1 - i * 0.06, From = 30, To = 150, Size = 7, Life = 0.55, Color = Shade.Candy[2 + i * 3] });
            Show(tier, false);
        }

        /// <summary>框上还挂着几块尖的，沿着窗户四边排一圈。</summary>
        void GrowTeeth()
        {
            teeth = new Vector[26 * 3];
            for (int i = 0; i < 26; i++)
            {
                double wide = Rand(5, 13), from = i / 26.0 * 416;
                teeth[i * 3] = OnFrame(from, 0);
                teeth[i * 3 + 1] = OnFrame(Math.Min(415, from + wide), 0);
                teeth[i * 3 + 2] = OnFrame(Math.Min(415, from + wide / 2 + Rand(-5, 5)), Rand(3, 12));
            }
        }

        /// <summary>从窗户左上角沿着边顺时针走 along，再往里 deep。</summary>
        static Vector OnFrame(double along, double deep)
        {
            return along < 84 ? new Vector(8 + along, 8 + deep)
                : along < 208 ? new Vector(92 - deep, along - 76)
                : along < 292 ? new Vector(300 - along, 132 - deep)
                : new Vector(8 + deep, 424 - along);
        }

        /// <summary>贴纸从窗户里飞出来，停一下，再拍到卡上。</summary>
        void Appear(int tier)
        {
            Boom boom = booms[tier];
            turned = true;
            sound.Appear(tier, boom.Rise + boom.Hang);
            rayTo = boom.Ray * 0.5;
            Add(BitKind.Ring, new Bit { X = CenterX, Y = StickerY, From = 8, To = 74, Size = 8, Life = 0.3, Color = Shade.White });
            Shake(0.5);
            kickY.Speed -= 110;
            if (tier > 2)
            {
                double[][] sparks = { new[] { 0.02, 30, -34, 8 }, new[] { 0.09, -36, -12, 6 }, new[] { 0.15, 22, 26, 7 }, new[] { 0.22, -20, 30, 5 } };
                foreach (double[] s in sparks.Where(s => s[0] < boom.Hang)) At(boom.Rise + s[0], () => Add(BitKind.Star, new Bit { X = CenterX + s[1] * boom.Peak, Y = StickerY + s[2] * boom.Peak - 6, Life = 0.24, Size = s[3], Color = Shade.White }));
            }
            At(boom.Slam, () => Slam(tier));
        }

        /// <summary>贴纸拍到卡上，后面一下一下把章、名字、那句话打上去。</summary>
        void Slam(int tier)
        {
            Shade shade = Shade.Tiers[tier];
            bool candy = tier == 6;
            hurry = false;
            dash = drift = flash = 0;
            heat = heatTo = 0;
            Begin(Mode.Open);
            ray = rayTo = booms[tier].Ray;
            freeze = 0.045 + tier * 0.007;
            push.Set(-0.09 - tier * 0.008);
            moveY.Set(7 + tier);
            kickY.Set(6 + tier);
            roll.Speed += Side() * 40;
            jelly.Set(0.2);
            Shake(0.5 + tier * 0.08);
            bar.Speed += 80 + tier * 10;
            gauge.Speed += 1300;
            Wave(5, 0.7);
            sound.Slam(tier);
            Add(BitKind.Ring, new Bit { Low = true, X = CenterX, Y = CenterY, From = 50, To = 112 + tier * 5, Size = 7 + tier, Life = 0.36, Color = shade.Lite });
            for (int i = 0; i < 2 * (6 + tier); i++)
            {
                int side = i % 2 == 0 ? -1 : 1;
                bool level = Rand(1) < 0.4;
                Add(BitKind.Puff, new Bit
                {
                    Low = true, X = CenterX + side * (level ? Rand(10, 50) : 52), Y = CenterY + (level ? random.Pick(-70, 72) : Rand(-60, 70)), SpeedX = side * Rand(80, 230), SpeedY = Rand(-40, 24), Drag = 6,
                    Life = Rand(0.22, 0.42), Size = Rand(3, 7), Color = dust, Dark = tier > 0 ? Shade.Mix(shade.Lite, Shade.White, 0.35) : dustDark,
                });
            }
            At(0.06, () => sound.Prize(tier));
            Show(tier, true);
            At(0.13, () =>
            {
                sound.Stamp();
                Shake(0.4);
                roll.Speed += 46;
                moveY.Speed += 45;
                Burst(BitKind.Streak, 9, 0, way => new Bit { X = CenterX + 33, Y = CenterY - 53, SpeedX = way.X * 230, SpeedY = way.Y * 230, Drag = 9, Tail = 0.04, Life = 0.2, Size = 1, Color = candy ? Candy() : tier > 0 ? shade.Main : shade.Deep });
            });
            for (int i = 0; i < Sticker.Name.Length; i++)
            {
                int letter = i;
                At(0.22 + i * 0.055, () => sound.Tick(letter));
            }
            At(0.4, () => sound.Tick(5));
            if (fresh)
            {
                At(0.46, () =>
                {
                    badge = 0.001;
                    sound.Pop();
                    Shake(0.3);
                    Burst(BitKind.Star, 8, 0, way => new Bit { X = CenterX - 53 + way.X * 16, Y = CenterY - 72 + way.Y * 16, SpeedX = way.X * 40, SpeedY = way.Y * 40, Life = Rand(0.25, 0.4), Size = Rand(2, 4), Color = Bits.Fire[3] });
                });
            }
            for (int i = 0; tier > 2 && i < 8 + tier * 4; i++)
            {
                At(Rand(0.1, 1.5), () => Add(BitKind.Star, new Bit { X = CenterX + Side() * Rand(54, 96), Y = CenterY + Rand(-78, 76), Life = Rand(0.3, 0.6), Size = Rand(2, 6), Color = candy ? Candy() : shade.Lite }));
            }
            double calm = new[] { 0.5, 0.8, 0.9, 1.2, 1.7, 2, 3.4 }[tier];
            if (candy) At(2.1, () => { rayTo = 0.55; });
            At(calm, () => { rayTo = 0; });
            At(calm + 0.15, () => { darkTo = 0; });
            if (swap != null) At(MergeAfter, Merge);
        }

        /// <summary>两张重复的从后面滑出来，再合到一起。</summary>
        void Merge()
        {
            Begin(Mode.Merge);
            tiltX.To = tiltY.To = 0;
            rayTo = darkTo = 0;
            sound.Fly();
            At(MergeTime * 0.5, () => sound.Whoosh(true));
            At(MergeTime, Reforge);
        }

        /// <summary>合好了，换成更高一档的那张。玻璃早就碎了，所以直接从贴纸飞出来的那一步接着演。</summary>
        void Reforge()
        {
            // 第一张的光和夜色到点会退掉，别让它们把这一张的也退掉。
            plans.Clear();
            Sticker = swap;
            fresh = swapFresh;
            swap = null;
            tone = halo = Sticker.Tier;
            Boom boom = booms[tone];
            foreach (Bit vine in bits[(int)BitKind.Vine]) vine.Quit = vine.Time;
            Begin(Mode.Burst);
            age = boom.Open;
            broke = real;
            dash = drift = 0;
            Announce(tone);
            sound.Rise(tone);
            trauma = boom.Shake;
            push.Speed = 3.6;
            kickY.Set(8);
            bar.Speed += 160;
            gauge.Speed += 2600;
            Wave(5, 1.5);
            ray = boom.Ray;
            darkTo = boom.Dark;
            Appear(tone);
        }

        // ───────────────────────── 每一档自己的花样 ─────────────────────────

        /// <summary>slammed 是 false 时是玻璃刚碎，true 是贴纸刚拍到卡上。</summary>
        void Show(int tier, bool slammed)
        {
            switch (tier)
            {
                case 0: if (!slammed) FreeMoth(); break;
                case 1: if (slammed) Add(BitKind.Vine, new Bit { Life = double.MaxValue }); else FlyLeaves(); break;
                case 2: if (slammed) Wet(); else Splash(); break;
                case 3: Storm(slammed); break;
                case 4: Blaze(slammed); break;
                case 5: if (slammed) RainCoins(); else SprayCoins(); break;
                case 6: if (slammed) Party(); break;
            }
        }

        /// <summary>白：一团灰，飞出来一只小飞蛾。</summary>
        void FreeMoth()
        {
            Burst(BitKind.Puff, 14, 0, way => new Bit { X = CenterX + way.X * 18, Y = CenterY + way.Y * 26, SpeedX = way.X * Rand(30, 120), SpeedY = way.Y * Rand(30, 100) - 20, Drag = 3.4, Life = Rand(0.4, 0.85), Size = Rand(5, 11), Color = smoke, Dark = smokeDark });
            At(0.5, () =>
            {
                sound.Flutter();
                int side = Side();
                double x = CenterX + side * 20, y = CenterY - 30;
                Bit moth = new Bit { X = x, Y = y, Life = 1.7 };
                moth.Step = dt =>
                {
                    moth.X = x + side * (moth.Time * 74 + Math.Sin(moth.Time * 9) * 11);
                    moth.Y = y - moth.Time * 26 + Math.Sin(moth.Time * 14) * 6;
                };
                Add(BitKind.Moth, moth);
            });
        }

        /// <summary>绿：一把叶子。</summary>
        void FlyLeaves()
        {
            Shade green = Shade.Tiers[1];
            sound.Sprout();
            Burst(BitKind.Leaf, 26, 0, way => Swaying(new Bit
            {
                X = CenterX + way.X * 20, Y = CenterY + way.Y * 30, SpeedX = way.X * Rand(80, 260), SpeedY = way.Y * Rand(60, 220) - 60, Gravity = 90, Drag = 2.6, Life = Rand(1, 2), Size = Rand(3, 5),
                Turn = Rand(6), TurnSpeed = Rand(-5, 5), Spin = Rand(6), SpinSpeed = Rand(4, 9), Color = random.Pick(green.Lite, green.Main), Dark = random.Pick(green.Main, green.Deep),
            }, 5, 9, 26));
        }

        /// <summary>一边走一边左右晃：每秒晃 rate 弧度，各自错开，最快每秒 far 格。</summary>
        static Bit Swaying(Bit bit, double rate, double apart, double far)
        {
            bit.Step = dt => bit.X += Math.Sin(bit.Time * rate + bit.Life * apart) * far * dt;
            return bit;
        }

        void Spray(int count, double x, double y, bool up)
        {
            Shade blue = Shade.Tiers[2];
            for (int i = 0; i < count; i++)
            {
                Vector speed = Way(up ? Rand(-2.7, -0.44) : Rand(Math.PI * 2)) * Rand(70, 270);
                Add(BitKind.Drop, new Bit { X = x + Rand(-26, 26), Y = y + Rand(-14, 14), SpeedX = speed.X, SpeedY = speed.Y - 60, Gravity = 560, Drag = 0.9, Life = Rand(0.6, 1.1), Size = Rand(1.6, 6), Color = random.Pick(blue.Main, blue.Main, water), Dark = blue.Deep });
            }
        }

        /// <summary>蓝：水泼出来，带着两条鱼。</summary>
        void Splash()
        {
            sound.Splash();
            Spray(44, CenterX, CenterY, false);
            At(0.2, () =>
            {
                int side = Side();
                Add(BitKind.Fish, new Bit { X = CenterX + side * 26, Y = CenterY + 10, SpeedX = side * 92, SpeedY = -270, Gravity = 560, Life = 1.25 });
            });
            At(0.32, () => Add(BitKind.Fish, new Bit { X = CenterX - 20, Y = CenterY + 20, SpeedX = -70, SpeedY = -215, Gravity = 560, Life = 1.1 }));
        }

        /// <summary>蓝：卡脚两边溅水，慢慢冒泡。</summary>
        void Wet()
        {
            Spray(18, CenterX - 46, CenterY + 66, true);
            Spray(18, CenterX + 46, CenterY + 66, true);
            for (int i = 0; i < 14; i++)
            {
                At(Rand(0.9), () => Add(BitKind.Bubble, Swaying(new Bit { X = CenterX + Side() * Rand(56, 100), Y = CenterY + Rand(10, 80), SpeedY = -Rand(26, 70), Life = Rand(0.6, 1.3), Size = Rand(2, 6), Color = Shade.Tiers[2].Lite }, 7, 20, 12)));
            }
        }

        /// <summary>紫：闪电，拍下来再加花屏，像游戏卡带松了。</summary>
        void Storm(bool slammed)
        {
            Action<int> strikes = count =>
            {
                sound.Zap();
                Shake(0.45);
                for (int i = 0; i < count; i++)
                {
                    Vector way = Way(Rand(Math.PI * 2));
                    double far = Math.Min(150 / Math.Abs(way.X), 98 / Math.Abs(way.Y));
                    Add(BitKind.Bolt, new Bit { Time = -Rand(0.1), Life = Rand(0.1, 0.2), X = CenterX + way.X * 44, Y = CenterY + way.Y * 60, EndX = CenterX + way.X * far, EndY = CenterY + way.Y * far, Color = random.Pick(Shade.Tiers[3].Main, Shade.Tiers[3].Deep) });
                }
            };
            strikes(6);
            if (!slammed)
            {
                At(0.16, () => strikes(4));
                At(0.34, () => strikes(4));
                return;
            }
            Add(BitKind.Glitch, new Bit { Life = 0.13 });
            At(0.28, () =>
            {
                Add(BitKind.Glitch, new Bit { Life = 0.07 });
                strikes(3);
            });
            At(0.62, () => strikes(2));
        }

        /// <summary>红：火从窗户里喷出来，拍下来以后沿着卡边接着烧一会儿。</summary>
        void Blaze(bool slammed)
        {
            sound.Blaze();
            Burst(BitKind.Flame, slammed ? 36 : 30, 0, way =>
            {
                double fast = slammed ? Rand(170, 260) : Rand(110, 280);
                return slammed
                    ? new Bit { Low = true, X = CenterX + way.X * 48, Y = CenterY + way.Y * 68, SpeedX = way.X * fast, SpeedY = way.Y * fast, Drag = 4.4, Life = Rand(0.3, 0.55), Size = Rand(8, 14) }
                    : new Bit { X = CenterX + way.X * 26, Y = CenterY + way.Y * 40, SpeedX = way.X * fast, SpeedY = way.Y * fast, Drag = 3.4, Life = Rand(0.32, 0.6), Size = Rand(7, 15) };
            });
            for (int i = 0; i < (slammed ? 44 : 40); i++)
            {
                int flames = !slammed ? 3 : i < 28 ? 4 : 2;
                At((slammed ? 0 : 0.05) + i * 0.03, () => Burn(flames, slammed ? 0.75 : 0.7, slammed ? 2 : 1));
            }
        }

        /// <summary>卡边上再添几团火和几点火星。beside 是火在两侧的机会，其余在上下。</summary>
        void Burn(int flames, double beside, int embers)
        {
            for (int i = 0; i < flames; i++)
            {
                int side = Side();
                bool wide = Rand(1) < beside;
                Add(BitKind.Flame, Swaying(new Bit
                {
                    Low = true, X = CenterX + (wide ? side * Rand(48, 64) : Rand(-52, 52)), Y = CenterY + (wide ? Rand(-20, 78) : random.Pick(-66, 76)), SpeedX = side * Rand(0, 24), SpeedY = -Rand(50, 150), Life = Rand(0.35, 0.75), Size = Rand(6, 14),
                }, 15, 30, 30));
            }
            for (int i = 0; i < embers; i++)
            {
                Add(BitKind.Chip, new Bit { X = CenterX + Rand(-70, 70), Y = CenterY + Rand(20, 80), SpeedX = Rand(-34, 34), SpeedY = -Rand(70, 210), Drag = 0.6, Life = Rand(0.6, 1.4), Size = random.Pick(1, 1, 2), Color = Bits.Fire[random.Next(1, 4)] });
            }
        }

        /// <summary>金：金币往两边喷，中间空出来给贴纸。</summary>
        void SprayCoins()
        {
            Coins(26, 300, 260, true);
            foreach (double wait in new[] { 0.05, 0.066, 0.082, 0.1, 0.122 }) At(wait, () => sound.Coin(1));
        }

        /// <summary>金：再喷一把，后面天上接着往下掉。</summary>
        void RainCoins()
        {
            Coins(20, 380, 200, false);
            for (int i = 0; i < 26; i++)
            {
                int side = i % 2 == 1 ? 1 : -1;
                At(0.1 + i * 0.045, () => Add(BitKind.Coin, new Bit { X = CenterX + side * Rand(58, 132), Y = -8, SpeedX = side * Rand(-6, 16), SpeedY = Rand(40, 150), Gravity = 300, Life = 2, Spin = Rand(4), SpinSpeed = Rand(10, 24) }));
            }
        }

        /// <summary>落下来的时候从卡和工具条后面过，碰到它们的上沿会弹两下。front 是喷的时候先挡在卡前面。</summary>
        void Coins(int count, double up, double wide, bool front)
        {
            for (int i = 0; i < count; i++)
            {
                int side = i % 2 == 1 ? 1 : -1;
                Bit coin = new Bit { X = CenterX + side * Rand(front ? 22 : 4, 40), Y = CenterY + Rand(-34, 24), SpeedX = side * Rand(front ? 120 : 20, wide), SpeedY = -Rand(up * 0.5, up), Gravity = 520, Life = 2.4, Spin = Rand(4), SpinSpeed = Rand(10, 24) };
                coin.Step = dt =>
                {
                    coin.Low = Math.Abs(coin.X - CenterX) < 54 && (coin.SpeedY > 0 || !front);
                    if (coin.SpeedY <= 0 || coin.Hits > 2) return;
                    Vector left = Cell(new Vector(Bar.Left, Bar.Top)), right = Cell(new Vector(Bar.Right, Bar.Top));
                    if (!Bounce(coin, left.X, right.X, left.Y) && !Bounce(coin, CenterX - 51, CenterX + 51, CenterY - 72)) return;
                    if (coin.Y < CenterY - 80) bar.Speed += 7;
                    if (now - rang <= 0.13 || age >= 1.4) return;
                    rang = now;
                    sound.Coin(0.8);
                };
                Add(BitKind.Coin, coin);
            }
        }

        bool Bounce(Bit coin, double left, double right, double top)
        {
            if (coin.Y <= top || coin.Y - coin.SpeedY * 0.02 >= top + 2 || coin.X <= left || coin.X >= right) return false;
            coin.Y = top;
            coin.SpeedY *= -0.42;
            coin.SpeedX += (coin.X < CenterX ? -1 : 1) * Rand(10, 46);
            coin.Hits++;
            return true;
        }

        /// <summary>彩：先只让贴纸亮相，拍稳了再放彩纸、落大字，最后才是烟花。</summary>
        void Party()
        {
            At(0.05, () =>
            {
                sound.Burst(1);
                for (int i = 0; i < 76; i++)
                {
                    int color = random.Next(8);
                    Add(BitKind.Confetti, Swaying(new Bit
                    {
                        X = CenterX + (i % 2 == 0 ? -70 : 70) + Rand(-6, 6), Y = CenterY + 88, SpeedX = Rand(-110, 110), SpeedY = -Rand(188, 470), Gravity = 190, Drag = 1.7, Life = Rand(1.6, 3), Spin = Rand(4), SpinSpeed = Rand(8, 18),
                        Color = Shade.Candy[color], Dark = Shade.Candy[(color + 1) % 8],
                    }, 6, 9, 22));
                }
            });
            At(0.1, () => { lights = 3.2; });
            At(0.18, () => { words = 0.001; });
            int[][] sky = { new[] { 38, 50 }, new[] { 282, 164 }, new[] { 280, 50 }, new[] { 40, 164 }, new[] { 36, 52 } };
            for (int i = 0; i < sky.Length; i++)
            {
                int[] at = sky[i];
                double loud = 1 / (1 + i * 0.4);
                At(0.5 + i * 0.44, () => Launch(at[0] + Rand(-4, 4), at[1] + Rand(-3, 3), loud));
            }
        }

        /// <summary>一支烟花从下面升到 (x, y) 炸开。</summary>
        void Launch(double x, double y, double loud)
        {
            const double Long = 0.36;
            int c = random.Next(8);
            sound.Rocket(loud);
            Bit rocket = new Bit { Low = true, X = x, Y = 208, SpeedY = (y - 208) / Long, Life = Long, Color = Shade.Candy[c] };
            rocket.Step = dt =>
            {
                if (Rand(1) < 0.7) trail.Add(new Bit { Low = true, X = rocket.X, Y = rocket.Y + 6, SpeedX = Rand(-12, 12), SpeedY = Rand(20, 60), Life = 0.25, Size = 1, Color = rocket.Color });
            };
            Add(BitKind.Rocket, rocket);
            At(Long, () =>
            {
                sound.Burst(loud);
                Shake(0.3);
                Add(BitKind.Ring, new Bit { Low = true, X = x, Y = y, From = 2, To = 30, Size = 3, Life = 0.3, Color = Shade.White });
                for (int layer = 0; layer < 2; layer++)
                {
                    double far = layer == 0 ? 122 : 66;
                    int color = Shade.Candy[(c + layer * 3) % 8];
                    Burst(BitKind.Streak, layer == 0 ? 22 : 14, 0, way => new Bit { Low = true, X = x, Y = y, SpeedX = way.X * far * Rand(0.85, 1.1), SpeedY = way.Y * far * Rand(0.85, 1.1), Gravity = 46, Drag = 2.7, Tail = 0.1, Life = Rand(0.6, 1), Size = 2, Color = color });
                }
                for (int i = 0; i < 9; i++) Add(BitKind.Star, new Bit { Low = true, X = x + Rand(-26, 26), Y = y + Rand(-26, 26), Time = -Rand(0.2, 0.5), Life = Rand(0.25, 0.5), Size = Rand(2, 4), Color = Shade.White });
            });
        }

        // ───────────────────────── 收下、贴上去 ─────────────────────────

        void Leave()
        {
            Clear();
            tiltX.To = tiltY.To = 0;
        }

        /// <summary>
        /// 收起来。抽到的早就存好了，没砸完、没换成高一档的那张也一样收进贴纸册；一下都没砸过的回到小卡里，下次再抽。
        /// 正要接着掉下一张的，下一张就不掉了。
        /// </summary>
        public void Keep()
        {
            if (Again) plans.Clear();
            if (mode == Mode.Idle || mode == Mode.Keep || mode == Mode.Peel) return;
            swap = null;
            untouched = Sticker == null;
            Leave();
            Begin(Still ? Mode.Idle : Mode.Keep);
            if (untouched) duck.To = 46;
        }

        /// <summary>贴纸从卡上揭下来，飞到浮窗上。from 是手里松开的那张，null 是从卡上飞过去。</summary>
        void Peel(Grab from)
        {
            Leave();
            if (Still)
            {
                Begin(Mode.Idle);
                if (Stuck != null) Stuck();
                return;
            }
            Begin(Mode.Peel);
            peeled = from;
            peelLong = from != null ? 0.12 : PeelTime;
            sound.Peel();
            if (from == null) sound.Fly();
            At(peelLong, Stick);
        }

        public void Peel()
        {
            if (IsOpen) Peel(null);
        }

        void Stick()
        {
            Vector at = Cell(Spot);
            sound.Slap();
            land.Set(0.5);
            bar.Speed += 210;
            Shake(0.4);
            Wave(0, 1.3);
            Begin(Mode.Idle);
            tiny.X = 14;
            tiny.Speed = -160;
            Burst(BitKind.Streak, 14, 0, way => new Bit { X = at.X, Y = at.Y, SpeedX = way.X * 260, SpeedY = way.Y * 260, Drag = 9, Tail = 0.05, Life = 0.22, Size = 2, Color = random.Pick(Shade.White, Shade.Tiers[tone].Lite) });
            Add(BitKind.Ring, new Bit { X = at.X, Y = at.Y, From = 8, To = 30, Size = 4, Life = 0.26, Color = Shade.White });
            Burst(BitKind.Puff, 8, 0, way => new Bit { X = at.X + way.X * 10, Y = at.Y + way.Y * 8, SpeedX = way.X * 110, SpeedY = way.Y * 80, Drag = 6, Life = Rand(0.22, 0.36), Size = Rand(2, 5), Color = dust, Dark = dustDark });
            if (Stuck != null) Stuck();
        }

        void Kept()
        {
            Vector at = Cell(untouched ? Tiny : Album);
            Begin(Mode.Idle);
            if (!untouched) album.Set(0.34);
            tiny.X = 14;
            tiny.Speed = -160;
            sound.Away();
            Burst(BitKind.Star, 8, 0, way => new Bit { X = at.X + way.X * 9, Y = at.Y + way.Y * 8, Time = -Rand(0.06), Life = Rand(0.2, 0.36), Size = Rand(2, 4), Color = Shade.Tiers[tone].Lite });
        }

        // ───────────────────────── 指针 ─────────────────────────

        /// <summary>在 at 按下去是冲着卡来的，不是要拖浮窗：等着砸、正在碎的时候是整张卡，翻开以后只有贴纸那一块。</summary>
        public bool Claims(Vector at)
        {
            if (mode == Mode.Open) return IsOpen && Math.Abs(at.X) < 88 && Math.Abs(at.Y + Raise) < 84;
            return (mode == Mode.Drop || mode == Mode.Wait || mode == Mode.Burst) && Math.Abs(at.X) < 103 && Math.Abs(at.Y) < 143;
        }

        public void Down(Vector at)
        {
            mouse = at;
            if (mode == Mode.Wait || mode == Mode.Drop)
            {
                held = 0.001;
                Hit(at);
            }
            else if (mode == Mode.Burst) Hurry();
            else if (Claims(at)) pressed = at;
        }

        /// <summary>碎了以后再点一下，快点放完；刚碎的那一下不算，那是还在接着砸。</summary>
        void Hurry()
        {
            if (real - broke > 0.45) hurry = true;
        }

        public void Move(Vector at)
        {
            mouse = at;
            if (pressed.HasValue && grab == null && IsOpen && (at - pressed.Value).Length > 5)
            {
                Vector rest = new Vector(0, -Raise);
                grab = new Grab { At = rest, To = rest, Offset = rest - pressed.Value };
                sound.Peel();
                if (!Still) push.Speed -= 0.6;
            }
            // 越靠近浮窗上的位置，贴纸的中心越往指针下面收。
            if (grab != null) grab.To = at + grab.Offset * Curve.Clamp(((at - Spot).Length - 30) / 165);
            if (mode != Mode.Open || Still) return;
            bool on = grab == null && Math.Abs(at.X) < 100 && Math.Abs(at.Y) < 140;
            tiltY.To = on ? at.X / 100 * 11 : 0;
            tiltX.To = on ? -at.Y / 140 * 9 : 0;
        }

        public void Up()
        {
            held = 0;
            Vector? was = pressed;
            pressed = null;
            if (grab != null)
            {
                Grab hand = grab;
                grab = null;
                if ((hand.At - Spot).Length < StickWithin)
                {
                    Peel(hand);
                    return;
                }
                // 没到地方就松手，贴纸弹回卡上。
                if (Still) return;
                jelly.Set(0.16);
                push.Set(-0.05);
                sound.Slam(0);
                Shake(0.4);
            }
            else if (was.HasValue && mode == Mode.Open && !Still)
            {
                jelly.Speed += 5.4;
                push.Speed -= 0.7;
                sound.Boing();
                Vector at = Cell(was.Value);
                Burst(BitKind.Star, 7, 0, way => new Bit { X = at.X + way.X * 9, Y = at.Y + way.Y * 9, SpeedX = way.X * 40, SpeedY = way.Y * 40, Life = Rand(0.25, 0.45), Size = Rand(2, 5), Color = Shade.Tiers[tone].Lite });
            }
        }

        /// <summary>指针离开了卡这一片。</summary>
        public void Out()
        {
            mouse = null;
            held = 0;
            if (mode == Mode.Open && grab == null) tiltX.To = tiltY.To = 0;
        }

        /// <summary>正把翻开的这张收起来，收好就掉下一张。</summary>
        public bool Again
        {
            get { return mode == Mode.Keep && plans.Count > 0; }
        }

        public bool Grabbing
        {
            get { return grab != null; }
        }

        /// <summary>翻开这么多秒以后才看得清是什么。</summary>
        public const double SeenAfter = 1;

        /// <summary>翻开有一会儿了，看得清是什么了。</summary>
        public bool Seen
        {
            get { return IsOpen && age > SeenAfter; }
        }

        /// <summary>不用指针也能砸：随便挑个地方来一下；已经碎了就快点放完。</summary>
        public void Knock()
        {
            if (mode == Mode.Wait || mode == Mode.Drop) Hit(new Vector(Rand(-45, 45), Rand(-55, 55)));
            else if (mode == Mode.Burst) Hurry();
        }

        /// <summary>她眨一下眼。</summary>
        public void Blink()
        {
            if (mode == Mode.Wait && face == Face.Look && hits < 2) Look(Face.Shut, 0.11);
        }

        // ───────────────────────── 每一帧 ─────────────────────────

        /// <summary>还有东西在动，要接着画。都停下来就不再画了。</summary>
        public bool Busy
        {
            get
            {
                return mode == Mode.Drop || mode == Mode.Burst || mode == Mode.Merge || mode == Mode.Keep || mode == Mode.Peel
                    || freeze > 0 || blow != null || pinned > 0.02 || plans.Count > 0 || glows.Count > 0 || next.HasValue || toss != null || shout != null
                    || badge > 0 && badge < 0.4 || hopSpeed != 0 || trauma > 0 || gleam < 1.6 || flash > 0 || ray > 0 || rayTo > 0 || dark > 0 || darkTo > 0
                    || Math.Abs(heat - heatTo) > 0.01 || heatTo > 0.9 || lights > 0 || ripple < 0.8 || until > 0 || grab != null || held > 0
                    || mode == Mode.Open && age < 1.2 || words > 0 && words < 1 || mode == Mode.Wait && (Alone || idle < (hits > 0 ? 3 : 9))
                    || springs.Any(spring => !spring.Calm) || bits.Where((list, kind) => kind != (int)BitKind.Vine).Any(list => list.Count > 0)
                    || bits[(int)BitKind.Vine].Any(vine => vine.Quit > 0 || vine.Time < 0.8);
            }
        }

        static double Near(double value, double to, double dt, double rate)
        {
            return value + (to - value) * (1 - Math.Exp(-dt * rate));
        }

        /// <summary>往前走 seconds 秒。</summary>
        public void Step(double seconds)
        {
            double dt = Math.Min(0.04, seconds);
            real += dt;
            foreach (Glow glow in glows) glow.Time += dt;
            glows.RemoveAll(glow => glow.Time >= glow.Life);
            flash = Math.Max(0, flash - dt * 9);
            foreach (Crack crack in cracks)
            {
                crack.Time += dt;
                crack.Shown = Near(crack.Shown, crack.Reach, dt, 26);
            }
            if (freeze > 0)
            {
                double k = Math.Min(freeze, dt);
                freeze -= k;
                dt -= k;
                if (freeze > 0 || dt <= 0) return;
            }
            if (blow != null)
            {
                Blow b = blow;
                b.Time += dt;
                if (!b.Swept && b.Time > b.Long * BackPart)
                {
                    b.Swept = true;
                    glows.Add(new Glow { Arc = true, At = b.At, Top = b.Top, Size = big.X, Life = b.Long * (1 - BackPart) + 0.08 });
                }
                if (b.Time >= b.Long)
                {
                    blow = null;
                    if (b.Hard) Clank(b.At);
                    else Strike(b.At, false);
                    return;
                }
            }
            else pinned *= Math.Exp(-dt * 13);
            double steady = dt;
            if (hurry) dt *= 4;
            else if (dash > 0)
            {
                dt *= 1.6;
                dash -= dt;
            }
            else if (drift > 0)
            {
                dt *= 0.26;
                drift -= dt;
            }
            now += dt;
            age += dt;
            if (next.HasValue && mode == Mode.Wait && !Early)
            {
                Vector at = next.Value;
                next = null;
                Hit(at);
            }
            while (plans.Count > 0 && plans[0].At <= now)
            {
                Action act = plans[0].Do;
                plans.RemoveAt(0);
                act();
                // 砸到了、拍下去了，就停在按到最深的样子，这一帧剩下的时间不走了。
                if (freeze > 0) return;
            }
            foreach (Elastic spring in springs) spring.Step(spring == duck && mode == Mode.Burst ? steady : dt);
            trauma = Math.Max(0, trauma - dt * 2.5);
            spin += dt * (tense > 0 ? 0.05 + tense * 0.07 : 0.085);
            gleam += dt * 2.6;
            ray = Near(ray, rayTo, dt, rayTo > 0 ? 9 : 5);
            dark = Near(dark, darkTo, dt, darkTo > 0 ? 8 : 5);
            heat = Near(heat, heatTo, dt, 12);
            if (rayTo == 0 && ray < 0.02) ray = 0;
            if (darkTo == 0 && dark < 0.02) dark = 0;
            if (tense > 0) tense += dt;
            foreach (Beam beam in beams)
            {
                beam.Time += dt;
                beam.Angle += beam.Turn * dt;
            }
            if (until > 0 && now > until)
            {
                until = 0;
                face = after;
            }
            ripple += dt;
            if (shout != null && (shout.Time += dt) > 0.8) shout = null;
            if (lights > 0) lights -= dt;
            if (words > 0) words += dt;
            if (badge > 0) badge += dt;
            if (toss != null)
            {
                toss.Speed.Y += 1300 * dt;
                toss.At += toss.Speed * dt;
                toss.Turn += toss.TurnSpeed * dt;
                if (toss.At.Y > 344 || Math.Abs(toss.At.X) > 420) toss = null;
            }
            Hop(dt);
            if (mode == Mode.Drop && age >= FallTime) Landed();
            if (mode == Mode.Wait) Wait(dt);
            if (taped > 0) taped += dt;
            if (mode == Mode.Keep && age >= KeepTime) Kept();
            if (grab != null)
            {
                Vector way = (grab.To - grab.At) * (1 - Math.Exp(-dt * 22));
                grab.At += way;
                grab.Turn = Near(grab.Turn, Math.Max(-24, Math.Min(24, way.X / Math.Max(dt, 0.004) * 0.04)), dt, 14);
                // 离浮窗上的位置越近越小，到了跟前比贴上去的样子大一点。
                grab.Size = Curve.Mix(1.3 * Shrink, 1.06, Curve.Clamp(((grab.At - Spot).Length - 30) / 165));
            }
            Fly(dt);
        }

        /// <summary>落地以后颠两下。</summary>
        void Hop(double dt)
        {
            if (hopSpeed == 0 && hopY == 0) return;
            hopSpeed += 2600 * dt;
            hopY += hopSpeed * dt;
            if (hopY < 0) return;
            hopY = 0;
            if (hopSpeed > 150)
            {
                hopSpeed *= -0.36;
                squash.Speed += 1.6;
            }
            else hopSpeed = 0;
        }

        void Wait(double dt)
        {
            idle += dt;
            if (held > 0 && (held += dt) > 0.42 && mouse.HasValue)
            {
                // 按住不放，接着一下一下地砸。
                held = 0.18;
                Hit(mouse.Value);
            }
            if (tense > 0) return;
            if (Alone && !helping && plans.Count == 0 && blow == null && now >= ready && idle > 0.5) HelpHerself();
            // 砸了一两下就停手，她会拿胶带把裂缝粘上。
            if (hits == 0 || idle < 2.6 || taped > 0 || helping) return;
            taped = 0.001;
            Look(Face.Glad, 1.1);
            duck.To = 0;
            wag.Speed += 500;
            sound.Tape();
            At(0.16, () =>
            {
                push.Speed += 0.7;
                flash = 0.15;
            });
        }

        /// <summary>烟花尾巴上掉下来的火星，走完这一步再放进去：边走边加会把正在走的那一串弄乱。</summary>
        readonly List<Bit> trail = new List<Bit>();

        void Fly(double dt)
        {
            foreach (List<Bit> list in bits)
            {
                foreach (Bit b in list)
                {
                    b.Time += dt;
                    if (b.Time < 0) continue;
                    double d = b.Drag > 0 ? Math.Exp(-b.Drag * dt) : 1;
                    b.SpeedX *= d;
                    b.SpeedY = b.SpeedY * d + b.Gravity * dt;
                    b.X += b.SpeedX * dt;
                    b.Y += b.SpeedY * dt;
                    b.Flip += b.FlipSpeed * dt;
                    b.Turn += b.TurnSpeed * dt;
                    b.Spin += b.SpinSpeed * dt;
                    if (b.Step != null) b.Step(dt);
                }
                list.RemoveAll(b => b.Time >= b.Life || b.Y > Rows + 60 && b.SpeedY > 0 || b.Quit > 0 && b.Time - b.Quit > 0.17);
            }
            bits[(int)BitKind.Chip].AddRange(trail);
            trail.Clear();
        }

        // ───────────────────────── 各样东西现在在哪 ─────────────────────────

        /// <summary>卡的位置和样子：中心、上下左右各歪多少度、转多少度、横竖放大多少、透多少。</summary>
        public struct Pose
        {
            public Vector At;
            public double TiltX;
            public double TiltY;
            public double Turn;
            public double ScaleX;
            public double ScaleY;
            public double Opacity;
        }

        /// <summary>这一帧的卡。里面有随机的抖动，每一帧画之前算一次。</summary>
        public Pose Card { get; private set; }

        Pose CardNow
        {
            get
            {
                Vector at = new Vector(moveX.X, moveY.X + hopY);
                double size = 1 + push.X, sx = 1 + squash.X * 0.55, sy = 1 - squash.X, turn = roll.X, opacity = 1;
                double k;
                switch (mode)
                {
                    case Mode.Idle:
                        opacity = 0;
                        break;
                    case Mode.Drop:
                        k = Curve.Clamp(age / FallTime);
                        at = new Vector(home.X * (1 - Curve.Out(k)), home.Y * (1 - k * k));
                        size = Curve.Mix(0.065, 1, Math.Pow(k, 1.5));
                        turn = -26 * (1 - k);
                        sx = 0.93;
                        sy = 1.09;
                        break;
                    case Mode.Keep:
                        k = Curve.Clamp(age / KeepTime);
                        double e = k * k * k;
                        Vector to = untouched ? Tiny : Album;
                        at = new Vector(to.X * e, to.Y * e - 20 * Math.Sin(k * Math.PI));
                        size = Curve.Mix(1, 0.05, e) * (1 + 0.05 * Math.Sin(Math.Min(1, k * 3) * Math.PI));
                        turn = 26 * e;
                        sy = 1 + 0.2 * e;
                        break;
                    case Mode.Peel:
                        k = Curve.Clamp(age / 0.22);
                        at.Y += 30 * k * k;
                        size *= 1 - 0.08 * k;
                        opacity = 1 - k;
                        break;
                }
                if (tense > 0)
                {
                    double q = Math.Min(1, tense / 2.8) * 2;
                    at += new Vector(Rand(-q, q), Rand(-q, q));
                }
                return new Pose { At = at, TiltX = tiltX.X, TiltY = tiltY.X, Turn = turn, ScaleX = size * sx, ScaleY = size * sy, Opacity = opacity };
            }
        }

        /// <summary>两张重复的滑出来多远，0 是藏在卡后面。</summary>
        public double Apart
        {
            get { return mode == Mode.Merge ? Math.Sin(Curve.Clamp(age / MergeTime) * Math.PI) : 0; }
        }

        /// <summary>看着的是卡的背面，也就是那扇窗。</summary>
        public bool Rear
        {
            get { return !turned; }
        }

        /// <summary>现在是第几档的颜色。</summary>
        public int Tone
        {
            get { return tone; }
        }

        /// <summary>卡和特效这一帧一起被震得偏了多少。里面有随机的抖动，每一帧画之前算一次。</summary>
        public Vector Quake { get; private set; }

        /// <summary>定住的时候在原地打颤，松开以后越晃越小。</summary>
        Vector QuakeNow
        {
            get
            {
                double x = freeze > 0 ? 1.5 : trauma * trauma * 13, y = freeze > 0 ? 1.5 : trauma * trauma * 11;
                return new Vector(kickX.X + Rand(-x, x), kickY.X + Rand(-y, y));
            }
        }

        /// <summary>飞着的贴纸：中心在哪、多大、转多少度、从左到右刷上颜色刷了多少。没有时 Size 是 0。</summary>
        public struct Flight
        {
            public Vector At;
            public double Size;
            public double Turn;
            public double Inked;
            /// <summary>抓在手里，底下要有影子。</summary>
            public bool Held;

            public Pose Pose
            {
                get { return new Pose { At = At, Turn = Turn, ScaleX = Size, ScaleY = Size, Opacity = 1 }; }
            }
        }

        public Flight Flyer
        {
            get
            {
                Boom boom = booms[tone];
                double u = age - boom.Open;
                if (mode == Mode.Burst && u >= 0)
                {
                    double up = 30 * (boom.Peak - 1), size, y, turn;
                    if (u < boom.Rise)
                    {
                        double k = u / boom.Rise;
                        size = Curve.Mix(0.12, boom.Peak, Curve.Back(k, 1.8));
                        y = -up * Curve.Out(k);
                        turn = Curve.Mix(tone > 3 ? -250 : -40, -9, Curve.Out(k));
                    }
                    else if (u < boom.Rise + boom.Hang)
                    {
                        double k = (u - boom.Rise) / boom.Hang;
                        size = boom.Peak * (1 + 0.035 * k);
                        y = -up - 3 * k;
                        turn = Curve.Mix(-9, 6, k);
                    }
                    else
                    {
                        double k = Curve.Clamp((u - boom.Rise - boom.Hang) / DiveTime);
                        k *= k;
                        size = Curve.Mix(boom.Peak * 1.035, 0.97, k);
                        y = Curve.Mix(-up - 3, 0, k);
                        turn = Curve.Mix(6, 0, k);
                    }
                    return new Flight { At = new Vector(0, y - Raise), Size = size, Turn = turn, Inked = Curve.Clamp((u - boom.Rise * 0.6) / 0.13) };
                }
                if (mode == Mode.Peel)
                {
                    double k = Curve.Clamp(age / peelLong), e = k < 0.5 ? 4 * k * k * k : 1 - Math.Pow(-2 * k + 2, 3) / 2;
                    bool thrown = peeled == null;
                    Vector from = thrown ? new Vector(0, -Raise) : peeled.At;
                    Vector at = from + (Spot - from) * e;
                    if (thrown) at.Y -= 45 * Math.Sin(e * Math.PI);
                    return new Flight
                    {
                        At = at, Size = Curve.Mix(thrown ? 1 : peeled.Size, Shrink, e) * (1 + 0.12 * Math.Sin(Math.Min(1, k * 4) * Math.PI)),
                        Turn = thrown ? -20 * Math.Sin(e * Math.PI) : peeled.Turn * (1 - e), Inked = 1,
                    };
                }
                if (grab != null) return new Flight { At = grab.At, Size = grab.Size, Turn = grab.Turn, Inked = 1, Held = true };
                return new Flight();
            }
        }

        /// <summary>卡面上打出来几个字、章、那句话。从贴纸拍下来开始算；还没拍是 -1，全都有了是 9。</summary>
        public double Printed
        {
            get { return mode == Mode.Open ? age : mode == Mode.Burst ? -1 : 9; }
        }

        /// <summary>贴纸在不在卡上，和它颤得多厉害。</summary>
        public bool StickerOn
        {
            get { return mode == Mode.Open && grab == null || mode == Mode.Merge || mode == Mode.Keep; }
        }

        public double Jelly
        {
            get { return jelly.X; }
        }

        /// <summary>按钮一个接一个弹出来，第 i 个现在多大。</summary>
        public double Pill(int i)
        {
            return IsOpen ? Popped((age - 0.55 - i * 0.055) / 0.2, 2.4) : 0;
        }

        static double Popped(double k, double over)
        {
            return k <= 0 ? 0 : Curve.Back(k, over);
        }

        /// <summary>「新」字多大，0 是没有。</summary>
        public double Fresh
        {
            get { return mode == Mode.Open && grab == null ? Popped(badge / 0.16, 2.6) : 0; }
        }

        /// <summary>抡到 k 时锤柄末端离落点多远，返回锤子转多少度。手也跟着往后带。</summary>
        static double Grip(double k, out Vector grip)
        {
            double far = Math.Max(0, k - 1);
            grip = new Vector(32 + 5 * k + 45 * far, 43 - 10 * k - 30 * far);
            return 48 * k - 8;
        }

        /// <summary>锤子：锤柄末端在哪、转多少度、多大。没有时 Size 是 0。</summary>
        public Flight Hammer
        {
            get
            {
                Vector grip;
                if (hammer.HasValue)
                {
                    double turn = Grip(lift, out grip), slack = away.X * Curve.Clamp(lift);
                    return new Flight { At = hammer.Value + grip * big.X + new Vector(slack * 0.5, -slack * 0.4), Turn = turn, Size = big.X };
                }
                if (toss == null) return new Flight();
                // 飞出去的时候绕着锤子中间转，不是绕着锤柄末端。
                double angle = toss.Turn * Math.PI / 180;
                return new Flight { At = toss.At + new Vector(-30 * Math.Sin(angle), 30 * Math.Cos(angle) - 30), Turn = toss.Turn, Size = big.X };
            }
        }

        /// <summary>
        /// 锤子跟着指针；砸的时候钉在落点上；指针还没过来就先在旁边比划两下，告诉人这块玻璃是用来砸的。每一帧画之前算一次。
        /// </summary>
        void PlaceHammer()
        {
            bool over = mouse.HasValue && Math.Abs(mouse.Value.X) < 103 && Math.Abs(mouse.Value.Y) < 143;
            Vector? at = over ? mouse : null;
            lift = swing.X;
            if (pinned > 0.02 && mode == Mode.Wait) at = at.HasValue ? at.Value + (pin - at.Value) * pinned : pin;
            if (!at.HasValue && mode == Mode.Wait && hits == 0 && !helping && age > 0.9 && idle < 9)
            {
                double q = (age - 0.9) % 1.3;
                at = new Vector(20, -30);
                lift = 1 + (q < 0.7 ? 0.42 * Math.Sin(q / 0.7 * Math.PI * 4) : 0);
            }
            if (blow != null)
            {
                double q = blow.Time / blow.Long;
                lift = q < BackPart ? Curve.Mix(blow.From, blow.Top, Curve.Out(q / BackPart)) : blow.Top * (1 - Math.Pow((q - BackPart) / (1 - BackPart), 1.4));
            }
            bool on = at.HasValue && !inside && (mode == Mode.Wait || mode == Mode.Drop);
            hammer = on ? at : null;
            aim = on && over && mode == Mode.Wait && blow == null && glows.Count == 0 ? Cell(mouse.Value) : (Vector?)null;
        }

        // ───────────────────────── 工具条怎么动 ─────────────────────────

        public double BarY
        {
            get { return bar.X; }
        }

        /// <summary>转速表的指针多转几度。</summary>
        public double Needle
        {
            get { return Math.Max(-20, gauge.X); }
        }

        /// <summary>小卡：抽着的时候不在，回来的时候冒上来。</summary>
        public double TinyY
        {
            get { return tiny.X; }
        }

        public double AlbumSize
        {
            get { return 1 + album.X; }
        }

        public double LandSize
        {
            get { return 1 + land.X; }
        }

        /// <summary>工具条上第 i 个图标跳起来多高。</summary>
        public double Jump(int i)
        {
            double q = ripple - Math.Abs(i - rippleFrom) * 0.03;
            return q > 0 && ripple < 0.8 ? -7 * rippleSize * Math.Sin(q * 26) * Math.Exp(-q * 8) : 0;
        }

        /// <summary>只有卡和特效在动，工具条、按钮都停着：玻璃后面的模糊层不用跟着重摆。</summary>
        public bool InPlace
        {
            get { return bar.Calm && ripple >= 0.8 && tiny.Calm && album.Calm && land.Calm && (mode != Mode.Open || age < 0.5 || age > 1); }
        }
    }
}
