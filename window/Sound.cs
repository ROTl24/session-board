using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace SessionBoard
{
    enum Timbre { Sine, Triangle, Square, Saw, Pulse }

    enum Pass { Low, Band, High }

    /// <summary>正在响的一样东西。</summary>
    abstract class Voice
    {
        /// <summary>从混音的第几个采样开始响。</summary>
        public long From;

        /// <summary>把接下来 count 个采样加到 to 里从 at 开始的地方；响完了返回 false。</summary>
        public abstract bool Mix(float[] to, int at, int count);
    }

    /// <summary>
    /// 各种音色一个周期的样子，按谐波一个一个加出来：超过采样率一半的谐波不加，高音就没有杂音。
    /// 用到才算，谐波的个数归成几档，十几张表就够所有的音用。
    /// </summary>
    sealed class Waves
    {
        /// <summary>一张表多少格，末尾再多一格和开头一样，取两格之间的值时不用绕回去。</summary>
        public const int Size = 2048;
        /// <summary>老游戏机那种方波的谐波只加到这么多。</summary>
        const int PulseMost = 23;

        readonly float[] sine = Enumerable.Range(0, Size + 1).Select(i => (float)Math.Sin(i * 2 * Math.PI / Size)).ToArray();
        readonly Dictionary<int, float[]> made = new Dictionary<int, float[]>();

        /// <summary>最高唱到 top 赫兹时用的表。</summary>
        public float[] Of(Timbre timbre, double top)
        {
            if (timbre == Timbre.Sine) return sine;
            int most = (int)(Mixer.Rate / 2 / top), count = 1;
            if (timbre == Timbre.Pulse) count = most >= PulseMost ? PulseMost : Math.Max(1, most - most % 3);
            else while (count * 2 <= Math.Min(512, most)) count *= 2;
            int key = (int)timbre * 1000 + count;
            float[] wave;
            if (made.TryGetValue(key, out wave)) return wave;
            wave = new float[Size + 1];
            // 四分之一方波是一串余弦，其余的都是正弦。
            int shift = timbre == Timbre.Pulse ? Size / 4 : 0;
            for (int n = 1; n <= count; n++)
            {
                double strong = Harmonic(timbre, n);
                for (int i = 0; strong != 0 && i <= Size; i++) wave[i] += (float)(strong * sine[i * n + shift & Size - 1]);
            }
            made[key] = wave;
            return wave;
        }

        /// <summary>第 n 个谐波多强。最高的地方都调到 1；方波和锯齿波在拐角上会冲过头一点，所以平的地方不到 1。</summary>
        static double Harmonic(Timbre timbre, int n)
        {
            bool odd = n % 2 == 1;
            switch (timbre)
            {
                case Timbre.Triangle: return odd ? 8 / (Math.PI * Math.PI * n * n) * (n % 4 == 1 ? 1 : -1) : 0;
                case Timbre.Square: return odd ? 4 / (Math.PI * n) / 1.179 : 0;
                case Timbre.Saw: return 2 / (Math.PI * n) * (odd ? 1 : -1) / 1.179;
                default: return 2 / (Math.PI * n) * Math.Sin(n * Math.PI / 4) / 0.847;
            }
        }
    }

    /// <summary>一个音：高低从 from 滑到 to；两毫秒升到最响，停一会儿，再一路落到没声。</summary>
    sealed class Tone : Voice
    {
        const int Attack = Mixer.Rate / 500;

        readonly float[] wave;
        readonly double bend;
        readonly double loud;
        readonly double fade;
        readonly int hold;
        readonly int length;
        double phase;
        double step;
        double gain;
        int age;

        public Tone(float[] wave, double from, double to, double length, double loud, double hold)
        {
            this.wave = wave;
            this.loud = loud;
            this.length = (int)(length * Mixer.Rate);
            this.hold = Math.Max(Attack, (int)(hold * Mixer.Rate));
            step = from / Mixer.Rate;
            bend = Math.Pow(Math.Max(20, to) / from, 1.0 / this.length);
            fade = Math.Pow(Mixer.Least / loud, 1.0 / Math.Max(1, this.length - this.hold));
        }

        public override bool Mix(float[] to, int at, int count)
        {
            for (int end = at + Math.Min(count, length - age); at < end; at++, age++)
            {
                if (age < Attack) gain = loud * age / Attack;
                else if (age < hold) gain = loud;
                else gain *= fade;
                double x = phase * Waves.Size;
                int i = (int)x;
                to[at] += (float)((wave[i] + (wave[i + 1] - wave[i]) * (x - i)) * gain);
                phase += step;
                if (phase >= 1) phase -= 1;
                step *= bend;
            }
            return age < length;
        }
    }

    /// <summary>双二阶滤波，算法和浏览器里的 BiquadFilter 一样：高通、低通的 q 是分贝，带通的 q 是倍数。</summary>
    struct Biquad
    {
        /// <summary>隔几个采样重调一次频率。</summary>
        public const int Turn = 32;

        double b0, b1, b2, a1, a2, x1, x2, y1, y2;

        public void Tune(Pass pass, double hertz, double q)
        {
            double w = 2 * Math.PI * hertz / Mixer.Rate, cos = Math.Cos(w), a = Math.Sin(w) / 2 / (pass == Pass.Band ? q : Math.Pow(10, q / 20)), all = 1 + a;
            b0 = (pass == Pass.Band ? a : pass == Pass.Low ? (1 - cos) / 2 : (1 + cos) / 2) / all;
            b1 = pass == Pass.Band ? 0 : pass == Pass.Low ? 2 * b0 : -2 * b0;
            b2 = pass == Pass.Band ? -b0 : b0;
            a1 = -2 * cos / all;
            a2 = (1 - a) / all;
        }

        public double Next(double x)
        {
            double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1;
            x1 = x;
            y2 = y1;
            y1 = y;
            return y;
        }
    }

    /// <summary>一阵沙沙声：白噪声过一道滤波，滤波的频率从 from 滑到 to。rise 是前面多少的时间慢慢变响，其余的时间落下去。</summary>
    sealed class Hiss : Voice
    {
        readonly Pass pass;
        readonly double q;
        readonly double glide;
        readonly double grow;
        readonly double fade;
        readonly int peak;
        readonly int length;
        Biquad filter;
        double hertz;
        double gain;
        uint seed;
        int age;

        public Hiss(double length, double loud, Pass pass, double from, double to, double q, double rise, int seed)
        {
            this.pass = pass;
            this.q = q;
            this.seed = (uint)seed | 1;
            this.length = (int)(length * Mixer.Rate);
            hertz = from;
            glide = Math.Pow(to / from, (double)Biquad.Turn / this.length);
            peak = (int)(this.length * rise);
            gain = rise > 0 ? loud * 0.06 : loud;
            grow = rise > 0 ? Math.Pow(1 / 0.06, 1.0 / peak) : 1;
            fade = Math.Pow(Mixer.Least / loud, 1.0 / (this.length - peak));
        }

        public override bool Mix(float[] to, int at, int count)
        {
            for (int end = at + Math.Min(count, length - age); at < end; at++, age++)
            {
                if (age % Biquad.Turn == 0)
                {
                    filter.Tune(pass, hertz, q);
                    hertz *= glide;
                }
                // 白噪声一个一个现算，不用存。
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                to[at] += (float)(filter.Next((int)seed / 2147483648.0) * gain);
                gain *= age < peak ? grow : fade;
            }
            return age < length;
        }
    }

    /// <summary>低低地往上爬的一声，三秒爬高一倍，叫停就停。里面掺一点小音箱也放得出来的中音。</summary>
    sealed class Hum : Voice
    {
        const double Long = 3;
        const double Loud = 0.12;
        const double Quiet = 0.0001;

        readonly Tone[] low;
        readonly Tone middle;
        readonly float[] deep = new float[Mixer.Block];
        readonly float[] clear = new float[Mixer.Block];
        readonly double grow = Math.Pow(Loud / Quiet, 1 / (0.5 * Mixer.Rate));
        readonly double shut = Math.Pow(Quiet, 1 / (0.03 * Mixer.Rate));
        Biquad filter;
        double gain = Quiet;
        double gate = 1;
        int age;
        volatile bool quit;

        public Hum(Waves waves)
        {
            low = Array.ConvertAll(new[] { 55, 55.6, 82.5 }, hertz => new Tone(waves.Of(Timbre.Saw, hertz * 2), hertz, hertz * 2, Long, 1, Long));
            middle = new Tone(waves.Of(Timbre.Triangle, 440), 220, 440, Long, 0.35, Long);
        }

        public void Quit()
        {
            quit = true;
        }

        public override bool Mix(float[] to, int at, int count)
        {
            Array.Clear(deep, 0, count);
            Array.Clear(clear, 0, count);
            foreach (Tone tone in low) tone.Mix(deep, 0, count);
            bool on = middle.Mix(clear, 0, count);
            for (int i = 0; i < count; i++, age++)
            {
                if (age % Biquad.Turn == 0) filter.Tune(Pass.Low, 140 * Math.Pow(1500.0 / 140, age / (Long * Mixer.Rate)), 5);
                to[at + i] += (float)((filter.Next(deep[i]) + clear[i]) * gain * gate);
                if (gain < Loud) gain *= grow;
                if (quit || age > (Long - 0.05) * Mixer.Rate) gate *= shut;
            }
            return on && gate > Quiet;
        }
    }

    /// <summary>
    /// 压住太响的地方：好几样东西同时砸下来不会破音，轻的也听得清。声音先存 6 毫秒再放出去，突然冒出来的一下也压得住。
    /// 做法和浏览器里的 DynamicsCompressor 一样，设计稿里的声音就是经过它调出来的。
    /// </summary>
    sealed class Press
    {
        const double Threshold = -14;
        const double Knee = 30;
        const double Ratio = 5;
        const double AttackFrames = 0.002 * Mixer.Rate;
        const double ReleaseFrames = 0.12 * Mixer.Rate;
        const int Turn = 32;

        readonly double floor = Loud(Threshold);
        readonly double bend;
        readonly double makeup;
        readonly float[] late = new float[(int)(0.006 * Mixer.Rate)];
        int at;
        double average = 1;
        double gain = 1;
        double worst = -1;
        double wanted;
        double rate;
        int turn;

        public Press()
        {
            // 过了门槛以后越压越狠，到膝盖的另一头正好是 1/Ratio：弯得多狠试出来。
            double least = 0.1, most = 10000;
            bend = 5;
            for (int i = 0; i < 15; i++)
            {
                double x = Loud(Threshold + Knee);
                double slope = (Decibels(Curved(x * 1.001)) - Decibels(Curved(x))) / (Decibels(x * 1.001) - Decibels(x));
                if (slope < 1 / Ratio) most = bend;
                else least = bend;
                bend = Math.Sqrt(least * most);
            }
            makeup = Math.Pow(1 / Shaped(1), 0.6);
        }

        static double Loud(double decibels)
        {
            return Math.Pow(10, decibels / 20);
        }

        static double Decibels(double loud)
        {
            return 20 * Math.Log10(loud);
        }

        double Curved(double x)
        {
            return x < floor ? x : floor + (1 - Math.Exp(-bend * (x - floor))) / bend;
        }

        double Shaped(double x)
        {
            double knee = Loud(Threshold + Knee);
            return x < knee ? Curved(x) : Loud(Decibels(Curved(knee)) + (Decibels(x) - Threshold - Knee) / Ratio);
        }

        public float Next(float x)
        {
            if (turn == 0) Aim();
            turn = (turn + 1) % Turn;

            double input = Math.Abs(x), kept = input <= floor ? 1 : Shaped(input) / input;
            // 要压得更狠时马上跟上，松开时慢慢来，压得越狠松得越快。
            average = kept > average ? Math.Min(1, average + (kept - average) * (Math.Pow(Math.Min(kept, 0.794), -1 / (0.0025 * Mixer.Rate)) - 1)) : kept;
            gain = rate < 1 ? gain + (wanted - gain) * rate : Math.Min(1, gain * rate);

            float was = late[at];
            late[at] = x;
            at = (at + 1) % late.Length;
            return (float)(was * makeup * Math.Sin(Math.PI / 2 * gain));
        }

        /// <summary>接下来这一小段往哪边走、走多快。</summary>
        void Aim()
        {
            wanted = Math.Asin(average) / (Math.PI / 2);
            double off = Decibels(gain / wanted);
            if (wanted > gain)
            {
                worst = -1;
                double x = 0.25 * (Math.Max(-12, Math.Min(0, off)) + 12);
                // 四个点连成的曲线：压着 12、8、4、0 分贝时，松开 5 分贝各要总时间的几分之几。
                double frames = ReleaseFrames * (0.09 + x * (0.00599 + x * (0.05041 + x * (0.01266 + x * 0.00095))));
                rate = Loud(5 / frames);
                return;
            }
            worst = Math.Max(worst, off);
            rate = 1 - Math.Pow(0.25 / Math.Max(0.5, worst), 1 / AttackFrames);
        }
    }

    /// <summary>把正在响的都加到一起，压一压，收住顶上。</summary>
    sealed class Mixer
    {
        public const int Rate = 48000;
        /// <summary>一次算这么多个采样。</summary>
        public const int Block = 256;
        /// <summary>落到这么小就当没声了。</summary>
        public const double Least = 0.0006;

        readonly List<Voice> voices = new List<Voice>();
        Press press = new Press();
        readonly float[] block = new float[Block];
        int used = Block;
        long now;
        /// <summary>都响完以后还剩一点尾巴在 press 里。</summary>
        int tail;
        double open = 1;

        /// <summary>不出声：正在响的几毫秒里收掉。</summary>
        public volatile bool Muted;

        public bool Busy
        {
            get { lock (voices) return tail > 0; }
        }

        /// <summary>这些一起开始响，From 从现在算。</summary>
        public void Add(List<Voice> more)
        {
            lock (voices)
            {
                foreach (Voice voice in more) voice.From += now;
                voices.AddRange(more);
                tail = Block * 2;
            }
        }

        /// <summary>设备没了，还没放出去的都不要了：剩下的留到下次开设备再放，开头会冒出一小截旧的。</summary>
        public void Clear()
        {
            lock (voices)
            {
                voices.Clear();
                tail = 0;
            }
            press = new Press();
            used = Block;
        }

        public void Fill(float[] to, int count)
        {
            for (int at = 0; at < count;)
            {
                if (used == Block) Render();
                int part = Math.Min(count - at, Block - used);
                Array.Copy(block, used, to, at, part);
                used += part;
                at += part;
            }
        }

        void Render()
        {
            used = 0;
            Array.Clear(block, 0, Block);
            lock (voices)
            {
                for (int i = voices.Count - 1; i >= 0; i--)
                {
                    int wait = (int)Math.Max(0, voices[i].From - now);
                    if (wait < Block && !voices[i].Mix(block, wait, Block - wait)) voices.RemoveAt(i);
                }
                if (Muted && open <= 0) voices.Clear();
                if (voices.Count > 0) tail = Block * 2;
                else tail = Math.Max(0, tail - Block);
                now += Block;
            }
            for (int i = 0; i < Block; i++)
            {
                open = Muted ? Math.Max(0, open - 1.0 / 240) : Math.Min(1, open + 1.0 / 240);
                double x = press.Next(block[i] * 0.5f) * 0.8, a = Math.Min(1, Math.Abs(x));
                // 顶上那一点慢慢收住，不会破音。
                if (a > 0.6) x = Math.Sign(x) * (0.6 + 0.35 * Math.Tanh((a - 0.6) / 0.35));
                block[i] = (float)(x * open);
            }
        }
    }

    /// <summary>
    /// 把混好的声音送到默认的播放设备（WASAPI 共享模式）。有声音才开，静了两秒多就把设备还回去：
    /// 一直开着的话电脑不会自动睡眠。没有设备、中途拔掉了就不出声，下一次有声音时再试。
    /// </summary>
    sealed class Speaker
    {
        const int LingerMs = 2500;
        /// <summary>提前送过去多少声音（百纳秒）。太短了一忙就断断续续，太长了声音跟不上画面。</summary>
        const long Ahead = 30 * 10000;
        const int EventDriven = 0x00040000;
        const int ConvertAny = unchecked((int)0x80000000) | 0x08000000;

        readonly Mixer mixer;
        readonly object gate = new object();
        readonly AutoResetEvent hungry = new AutoResetEvent(false);
        Thread thread;
        int until;
        // 下面几样只有那个线程用。
        IAudioClient client;
        IAudioRenderClient render;
        float[] buffer;
        bool playing;

        public Speaker(Mixer mixer)
        {
            this.mixer = mixer;
        }

        /// <summary>有东西要响，或者马上就会有。</summary>
        public void Play()
        {
            lock (gate)
            {
                until = Environment.TickCount + LingerMs;
                if (thread != null) return;
                thread = new Thread(Loop) { IsBackground = true, Name = "声音", Priority = ThreadPriority.Highest };
                thread.Start();
            }
        }

        void Loop()
        {
            while (true)
            {
                while (Wanted)
                {
                    if (Feed()) continue;
                    // 没有设备，或者中途没了：这些声音不留到以后再放。
                    Drop();
                    mixer.Clear();
                    lock (gate) until = Environment.TickCount;
                }
                Drop();
                lock (gate)
                {
                    if (Wanted) continue;
                    thread = null;
                    return;
                }
            }
        }

        bool Wanted
        {
            get
            {
                lock (gate) return mixer.Busy || until - Environment.TickCount > 0;
            }
        }

        bool Feed()
        {
            if (client == null && !Open()) return false;
            if (playing && !hungry.WaitOne(500)) return false;
            int queued;
            if (client.GetCurrentPadding(out queued) != 0) return false;
            int count = buffer.Length - queued;
            if (count > 0)
            {
                IntPtr to;
                if (render.GetBuffer(count, out to) != 0) return false;
                mixer.Fill(buffer, count);
                Marshal.Copy(buffer, 0, to, count);
                if (render.ReleaseBuffer(count, 0) != 0) return false;
            }
            if (playing) return true;
            playing = client.Start() == 0;
            return playing;
        }

        bool Open()
        {
            Guid enumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), asEnumerator = typeof(IMMDeviceEnumerator).GUID, asClient = typeof(IAudioClient).GUID, asRender = typeof(IAudioRenderClient).GUID;
            IMMDeviceEnumerator devices;
            IMMDevice device;
            object made;
            if (CoCreateInstance(ref enumerator, IntPtr.Zero, 23, ref asEnumerator, out devices) != 0) return false;
            int failed = devices.GetDefaultAudioEndpoint(0, 0, out device);
            Marshal.ReleaseComObject(devices);
            if (failed != 0) return false;
            failed = device.Activate(ref asClient, 23, IntPtr.Zero, out made);
            Marshal.ReleaseComObject(device);
            if (failed != 0) return false;
            client = (IAudioClient)made;
            WaveFormat format = new WaveFormat { Tag = 3, Channels = 1, Rate = Mixer.Rate, BytesPerSecond = Mixer.Rate * 4, Align = 4, Bits = 32 };
            int size;
            if (client.Initialize(0, EventDriven | ConvertAny, Ahead, 0, ref format, IntPtr.Zero) != 0) return false;
            if (client.SetEventHandle(hungry.SafeWaitHandle.DangerousGetHandle()) != 0) return false;
            if (client.GetBufferSize(out size) != 0) return false;
            if (client.GetService(ref asRender, out made) != 0) return false;
            render = (IAudioRenderClient)made;
            buffer = new float[size];
            return true;
        }

        void Drop()
        {
            if (playing) client.Stop();
            if (render != null) Marshal.ReleaseComObject(render);
            if (client != null) Marshal.ReleaseComObject(client);
            render = null;
            client = null;
            playing = false;
        }

        [DllImport("ole32.dll")]
        static extern int CoCreateInstance(ref Guid type, IntPtr outer, int context, ref Guid wanted, out IMMDeviceEnumerator made);

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct WaveFormat
        {
            public short Tag;
            public short Channels;
            public int Rate;
            public int BytesPerSecond;
            public short Align;
            public short Bits;
            public short Extra;
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid wanted, int context, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            [PreserveSig] int Initialize(int mode, int flags, long buffer, long period, ref WaveFormat format, IntPtr session);
            [PreserveSig] int GetBufferSize(out int frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out int frames);
            [PreserveSig] int IsFormatSupported(int mode, ref WaveFormat format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long usual, out long least);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid wanted, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        }

        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioRenderClient
        {
            [PreserveSig] int GetBuffer(int frames, out IntPtr data);
            [PreserveSig] int ReleaseBuffer(int frames, int flags);
        }
    }

    /// <summary>
    /// 抽卡的音效，全是现算的，没有声音文件。叫一个名字只是先记下来，Send 的时候一起开始响：同一帧里的几层声音不会错开。
    /// </summary>
    sealed class Sounds
    {
        /// <summary>每一档的音高，比标准音高几个半音。</summary>
        static readonly int[] pitch = { 0, 3, 7, 10, 15, 19, 22 };

        readonly Random random;
        readonly Waves waves = new Waves();
        readonly Mixer mixer = new Mixer();
        /// <summary>null 是不接设备，自己用 Render 把声音取走。</summary>
        readonly Speaker speaker;
        readonly List<Voice> chord = new List<Voice>();
        Hum hum;

        public Sounds()
        {
            random = new Random();
            speaker = new Speaker(mixer);
        }

        /// <summary>不接设备。</summary>
        public Sounds(Random random)
        {
            this.random = random;
        }

        public bool Muted
        {
            get { return mixer.Muted; }
            set { mixer.Muted = value; }
        }

        /// <summary>刚才叫的这些一起响。</summary>
        public void Send()
        {
            if (chord.Count == 0) return;
            mixer.Add(chord);
            chord.Clear();
            if (speaker != null) speaker.Play();
        }

        /// <summary>马上就要用了，先把设备开起来，第一声就不会晚。</summary>
        public void Wake()
        {
            if (!Muted && speaker != null) speaker.Play();
        }

        public void Render(float[] to, int count)
        {
            mixer.Fill(to, count);
        }

        // ───────────────────────── 几样零件 ─────────────────────────

        double Rand(double from, double to)
        {
            return from + (to - from) * random.NextDouble();
        }

        double Rand(double to = 1)
        {
            return random.NextDouble() * to;
        }

        static double Hertz(double note)
        {
            return 440 * Math.Pow(2, note / 12);
        }

        void Say(Voice voice, double wait)
        {
            voice.From = (long)(wait * Mixer.Rate);
            chord.Add(voice);
        }

        void Note(Timbre timbre, double from, double to, double length, double loud, double wait = 0, double hold = 0)
        {
            if (!Muted) Say(new Tone(waves.Of(timbre, Math.Max(from, to)), from, to, length, loud, hold), wait);
        }

        void Noise(double length, double loud, Pass pass, double from, double to, double wait = 0, double q = 0.8, double rise = 0)
        {
            if (!Muted) Say(new Hiss(length, loud, pass, from, to, q, rise, random.Next()), wait);
        }

        /// <summary>小铃：一个正音，加两个不成倍数、没得更快的泛音。</summary>
        void Bell(double note, double length, double loud, double wait)
        {
            double f = Hertz(note);
            Note(Timbre.Sine, f, f, length, loud, wait);
            Note(Timbre.Sine, f * 2.76, f * 2.76, length * 0.5, loud * 0.3, wait);
            Note(Timbre.Sine, f * 5.4, f * 5.4, length * 0.22, loud * 0.08, wait);
        }

        /// <summary>一串音，最后一个拖长到 end 拍。up 是整串抬高几个半音。</summary>
        void Tune(int[] notes, int up, double beat, double loud, Timbre timbre, double end)
        {
            for (int i = 0; i < notes.Length; i++)
            {
                double f = Hertz(notes[i] + up);
                bool last = i == notes.Length - 1;
                Note(timbre, f, f, beat * (last ? end : 1.6), loud, i * beat, beat * (last ? end * 0.4 : 0.7));
            }
        }

        // ───────────────────────── 砸 ─────────────────────────

        public void Pop()
        {
            Note(Timbre.Triangle, 260, 1100, 0.11, 0.8);
            Noise(0.16, 0.4, Pass.Band, 900, 3000);
        }

        public void Land()
        {
            Note(Timbre.Sine, 150, 48, 0.16, 0.9);
            Noise(0.07, 0.5, Pass.Low, 900, 160);
        }

        /// <summary>抡锤子带起的风，越抡越响，到碰上玻璃为止。最后一锤更慢更沉。</summary>
        public void Whoosh(bool heavy)
        {
            Noise(heavy ? 0.2 : 0.115, heavy ? 1.3 : 0.75, Pass.Band, heavy ? 320 : 520, heavy ? 2200 : 2900, 0, 1.2, 0.8);
        }

        /// <summary>一锤三层：锤头的分量、玻璃绷住的那一下、脆的尾音。每一锤高低轻重都差一点。</summary>
        public void Knock(int n, bool last)
        {
            double p = (1 + n * 0.07) * Rand(0.97, 1.03), v = Rand(0.9, 1.1);
            Note(Timbre.Sine, 215 * p, 74, 0.09, 1.25 * v);
            Note(Timbre.Square, 170, 62, 0.06, 0.32 * v);
            Note(Timbre.Triangle, 1150 * p, 720 * p, 0.05, 0.5 * v);
            Noise(0.045, 1.3 * v, Pass.Band, 1050 * p, 800, 0, 1.6);
            Noise(0.02, 0.7 * v, Pass.High, 2600, 4600);
            int[] rings = { 2380, 3350, 4420 };
            for (int i = 0; i < rings.Length; i++) Note(Timbre.Sine, rings[i] * p, rings[i] * p, 0.1 - i * 0.02, 0.13 / (1 + i));
            for (int i = 0; i < 4 + n; i++) Noise(0.01, Rand(0.15, 0.4), Pass.Band, Rand(2600, 5200), 3000, 0.025 + Rand(0.15), 2);
            if (!last) return;
            Note(Timbre.Sine, 108, 40, 0.2, 1.3);
            Noise(0.09, 0.8, Pass.Low, 900, 140);
        }

        /// <summary>升档：叮、叮、叮——，第三个音最亮也最长。</summary>
        public void Rise(int tier)
        {
            double top = pitch[tier], end = tier > 4 ? 0.36 : 0.2;
            Note(Timbre.Pulse, Hertz(top - 12), Hertz(top - 12), 0.09, 0.15, 0, 0.09 * 0.45);
            Note(Timbre.Pulse, Hertz(top - 5), Hertz(top - 5), 0.1, 0.17, 0.07, 0.1 * 0.45);
            Note(Timbre.Pulse, Hertz(top), Hertz(top), end, 0.22, 0.145, end * 0.45);
            if (tier > 3) Note(Timbre.Triangle, Hertz(top - 12), Hertz(top - 12), end, 0.3, 0.145, end * 0.5);
            int[] rings = { 1187, 1571, 2489 };
            for (int i = 0; tier > 2 && i < rings.Length; i++) Note(Timbre.Sine, rings[i] * (1 + tier * 0.03), rings[i] * (1 + tier * 0.03), 0.7 - i * 0.14, 0.1 / (1 + i * 0.6), 0.145);
            if (tier < 6) return;
            Note(Timbre.Pulse, Hertz(top), Hertz(top), 0.16, 0.11, 0.225);
            Note(Timbre.Pulse, Hertz(top), Hertz(top), 0.16, 0.055, 0.305);
        }

        /// <summary>一下跳好几档的时候，路过的那几档只响一声。</summary>
        public void Step(int tier)
        {
            double f = Hertz(pitch[tier] - 12);
            Note(Timbre.Pulse, f, f, 0.12, 0.22, 0, 0.06);
            Note(Timbre.Triangle, f / 2, f / 2, 0.12, 0.3);
        }

        public void Clang(int n)
        {
            double p = Math.Pow(2, Math.Min(n, 9) / 12.0);
            int[] rings = { 660, 1480, 1960, 3110 };
            for (int i = 0; i < rings.Length; i++) Note(Timbre.Sine, rings[i] * p, rings[i] * p, 0.32 - i * 0.05, 0.34 / (1 + i * 0.6));
            Noise(0.02, 0.9, Pass.High, 3000, 6000);
        }

        public void Hum()
        {
            if (Muted) return;
            hum = new Hum(waves);
            Say(hum, 0);
        }

        public void Hush()
        {
            if (hum != null) hum.Quit();
            hum = null;
        }

        public void Thump(int n)
        {
            Note(Timbre.Sine, 120 + n * 8, 44, 0.2, 1);
            Note(Timbre.Triangle, 420 + n * 60, 180, 0.06, 0.25);
            Noise(0.05, 0.3, Pass.Low, 1200, 200);
        }

        /// <summary>可以砸了：三个小铃，和这一档同一个调。</summary>
        public void Ready(int tier)
        {
            int[] notes = { -5, 0, 7 };
            for (int i = 0; i < notes.Length; i++) Bell(pitch[tier] + notes[i], 0.3 + i * 0.16, 0.17, i * 0.05);
        }

        /// <summary>玻璃碎：先「咔嚓」两下脆的，再「哗啦啦」落下去一片。</summary>
        public void Smash(int tier)
        {
            Hush();
            bool big = tier > 2;
            double tail = big ? 0.95 : 0.55;
            Noise(0.03, 1.9, Pass.Band, 1900, 1150, 0, 1.1);
            Noise(0.045, 1.5, Pass.Band, 2700, 1500, 0.03, 0.9);
            Note(Timbre.Triangle, 1500, 620, 0.03, 0.6);
            Note(Timbre.Triangle, 1950, 840, 0.035, 0.45, 0.03);
            Note(Timbre.Sine, big ? 165 : 150, big ? 34 : 46, big ? 0.42 : 0.22, big ? 0.85 : 0.7);
            Noise(big ? 0.34 : 0.2, 0.75, Pass.High, 5000, 2800, 0.02, 0.6);
            for (int i = 0; i < 16 + tier * 3; i++)
            {
                double k = Math.Pow(Rand(), 1.7), f = Rand(2400, 6200), v = Rand(0.07, 0.17) * (1 - k * 0.7), wait = 0.03 + k * tail;
                Note(Timbre.Sine, f, f * 0.99, Rand(0.05, 0.17), v, wait);
                Note(Timbre.Sine, f * 1.52, f * 1.5, Rand(0.03, 0.08), v * 0.5, wait);
            }
            for (int i = 0; i < 20 + tier * 3; i++)
            {
                double k = Rand();
                Noise(Rand(0.008, 0.022), Rand(0.35, 0.8) * (1 - k * 0.75), Pass.Band, Rand(2800, 6500), 3200, 0.04 + k * tail, 2.2);
            }
        }

        /// <summary>贴纸从窗户里冒出来：由低到高爬上去，爬多久看它在外面停多久；拍下去之前先安静一小会儿。</summary>
        public void Appear(int tier, double seconds)
        {
            Fly();
            if (tier < 3) return;
            int[] notes = tier > 4 ? new[] { -5, -1, 2, 7, 11, 14, 19 } : new[] { -2, 3, 7, 10, 15 };
            double gap = (seconds - 0.06) / notes.Length;
            for (int i = 0; i < notes.Length; i++) Bell(notes[i] + 12, 0.12 + gap * 2.4, 0.18, i * gap);
        }

        public void Fly()
        {
            Noise(0.26, 1.4, Pass.Band, 420, 4200, 0, 1.4);
        }

        /// <summary>贴纸拍上去：「啪」一下脆的，纸面一蹭，再「嗒」地粘住。</summary>
        public void Slam(int tier)
        {
            Note(Timbre.Sine, 185, 48, 0.16, 0.75);
            Noise(0.04, 2, Pass.Band, 1650, 900, 0, 0.8);
            Noise(0.07, 0.8, Pass.Band, 4300, 3000, 0.012, 0.9);
            Noise(0.022, 0.9, Pass.Band, 950, 620, 0.075, 1.2);
            Note(Timbre.Sine, 250, 130, 0.035, 0.45, 0.075);
            if (tier > 3) Noise(0.5, 0.3, Pass.Low, 420, 60);
        }

        public void Stamp()
        {
            Note(Timbre.Square, 330, 80, 0.07, 0.9);
            Note(Timbre.Sine, 150, 70, 0.07, 0.8);
            Noise(0.05, 1.5, Pass.Low, 3600, 500);
        }

        public void Tick(int i)
        {
            Note(Timbre.Square, 1300 + i * 90, 1300 + i * 90, 0.024, 0.28);
        }

        // ───────────────────────── 抽到了 ─────────────────────────

        static readonly int[][] prizes =
        {
            null, new[] { 3, 7, 10 }, new[] { 3, 7, 10, 15 }, new[] { 0, 3, 7, 12, 7, 12 }, new[] { -5, -5, 7, 10, 12, 14 },
            new[] { 3, 7, 10, 15, 10, 15, 19 }, new[] { 3, 7, 10, 15, 14, 15, 17, 19, 22 },
        };

        /// <summary>每一档一小段曲子，越稀有越长。</summary>
        public void Prize(int tier)
        {
            if (tier == 0)
            {
                foreach (double[] note in new[] { new[] { 523, 0, 0.07 }, new[] { 659, 0.07, 0.07 }, new[] { 784, 0.14, 0.16 } })
                {
                    Note(Timbre.Pulse, note[0], note[0], note[2], 0.15, note[1], note[2] * 0.5);
                    Note(Timbre.Triangle, note[0], note[0], note[2], 0.16, note[1], note[2] * 0.5);
                }
                return;
            }
            int[] notes = prizes[tier];
            double beat = tier > 4 ? 0.085 : 0.07, end = tier == 6 ? 8 : tier == 5 ? 5 : 4;
            Tune(notes, 0, beat, tier > 4 ? 0.2 : 0.24, Timbre.Pulse, end);
            Tune(notes, -12, beat, tier > 2 ? 0.34 : 0.2, Timbre.Triangle, end);
            if (tier < 5) return;
            Tune(notes, 4, beat, 0.07, Timbre.Pulse, end);
            Tune(notes, -24, beat, 0.3, Timbre.Triangle, end);
        }

        /// <summary>金币：每一枚高低都不一样，叮的一下，尾巴很短。</summary>
        public void Coin(double loud)
        {
            double f = Rand(1700, 2500), length = Rand(0.08, 0.15);
            Note(Timbre.Sine, f, f, length, 0.3 * loud);
            Note(Timbre.Sine, f * 1.53, f * 1.53, length * 0.75, 0.24 * loud);
            Note(Timbre.Sine, f * 2.41, f * 2.41, length * 0.5, 0.12 * loud);
            Note(Timbre.Sine, f * 3.6, f * 3.6, length * 0.3, 0.04 * loud);
            Noise(0.008, 0.6 * loud, Pass.High, 5000, 4200, 0, 1);
        }

        public void Zap()
        {
            for (int i = 0; i < 9; i++) Note(Timbre.Saw, Rand(90, 1500), Rand(60, 700), 0.022, 0.22, i * 0.017);
            Noise(0.2, 0.5, Pass.High, 1500, 6000);
        }

        public void Splash()
        {
            Noise(0.7, 0.85, Pass.Low, 3000, 260);
            for (int i = 0; i < 9; i++)
            {
                double f = Rand(280, 620);
                Note(Timbre.Sine, f, f * 2.3, 0.07, 0.34, 0.18 + i * Rand(0.05, 0.09));
            }
        }

        public void Blaze()
        {
            Noise(1.3, 0.9, Pass.Low, 900, 240);
            for (int i = 0; i < 16; i++) Noise(0.012, Rand(0.5, 1.2), Pass.Band, Rand(1200, 3600), 2400, Rand(1.2), 3);
        }

        public void Sprout()
        {
            for (int i = 0; i < 7; i++)
            {
                Noise(0.05, 0.16, Pass.High, 3600, 6000, i * 0.07);
                Note(Timbre.Triangle, 420 + i * 95, 520 + i * 110, 0.05, 0.2, i * 0.07);
            }
        }

        /// <summary>小飞蛾扑翅膀，很轻。</summary>
        public void Flutter()
        {
            for (int i = 0; i < 18; i++) Noise(0.024, 1.1 * Math.Sin((i + 1) / 19.0 * Math.PI), Pass.Band, 1600, 800, i * 0.048, 1.5);
        }

        public void Rocket(double loud)
        {
            Note(Timbre.Sine, 620, 1850, 0.3, 0.16 * loud);
            Noise(0.3, 0.7 * loud, Pass.Band, 900, 3200, 0, 2);
        }

        /// <summary>烟花：闷闷地炸开一声，后面跟一片噼噼啪啪。</summary>
        public void Burst(double loud)
        {
            Noise(0.09, 1.7 * loud, Pass.Low, 2600, 260);
            Note(Timbre.Sine, 145, 48, 0.13, 0.9 * loud);
            Noise(0.35, 0.3 * loud, Pass.Band, 1900, 700, 0.02, 0.5);
            for (int i = 0; i < 14; i++)
            {
                double k = Rand();
                Noise(Rand(0.005, 0.014), Rand(0.4, 1) * loud * (1 - k * 0.7), Pass.High, Rand(2600, 6500), 4200, 0.07 + k * 0.38);
            }
        }

        // ───────────────────────── 贴上去、收下 ─────────────────────────

        public void Peel()
        {
            for (int i = 0; i < 7; i++) Noise(0.022, 1.3, Pass.Band, 1300 + i * 330, 1500 + i * 330, i * 0.018, 4);
        }

        public void Slap()
        {
            Noise(0.05, 0.9, Pass.Band, 2400, 700, 0, 0.7);
            Note(Timbre.Sine, 260, 80, 0.1, 0.9);
        }

        public void Boing()
        {
            Note(Timbre.Triangle, 210, 520, 0.09, 0.5);
            Note(Timbre.Triangle, 520, 300, 0.16, 0.4, 0.09);
        }

        public void Away()
        {
            Note(Timbre.Triangle, 1300, 380, 0.13, 0.42);
            Noise(0.2, 0.9, Pass.Band, 3400, 600, 0, 1.2);
            Note(Timbre.Sine, 2093, 2093, 0.4, 0.18, 0.2);
            Note(Timbre.Sine, 3136, 3136, 0.4, 0.1, 0.24);
        }

        public void Tape()
        {
            Noise(0.16, 0.4, Pass.Band, 900, 3200, 0, 2.5);
            Note(Timbre.Sine, 300, 120, 0.07, 0.6, 0.17);
        }
    }
}
