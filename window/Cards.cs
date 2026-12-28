using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SessionBoard
{
    /// <summary>此刻的几样情况，限定贴纸的条件看的是这些。</summary>
    sealed class Moment
    {
        public long Now;
        public IList<Row> Rows;
        /// <summary>会话列表停更了，里面的“运行中”不能算数。</summary>
        public bool Stale;
        public long PerMinute;
        public IList<ToolQuota> Quotas;
    }

    /// <summary>一张贴纸：哪一档，叫什么，卡上写的那句话。</summary>
    sealed class Sticker
    {
        /// <summary>从低到高七档。</summary>
        public static readonly string[] Tiers = { "白", "绿", "蓝", "紫", "红", "金", "彩" };

        /// <summary>全部贴纸，从低到高。window/stickers.png 里的图和贴纸册里的位置都按这个顺序。</summary>
        public static readonly Sticker[] All =
        {
            new Sticker(0, "hourglass", "沙漏", "它还在想。"),
            new Sticker(0, "hand", "小手", "同意，同意，都同意。"),
            new Sticker(0, "stool", "小板凳", "它在干活，我坐着看。"),
            new Sticker(0, "coffee", "咖啡", "今天第几杯了？"),
            new Sticker(0, "noodles", "泡面", "跑完这个就吃。"),
            new Sticker(0, "parrot", "鹦鹉", "你骂它，它夸你骂得对。"),
            new Sticker(0, "paper", "卷纸", "问它行不行，回八百字。"),
            new Sticker(0, "plaster", "创可贴", "先这样，能跑就行。"),
            new Sticker(0, "doll", "套娃", "最终版里还有最终版。"),
            new Sticker(0, "lens", "放大镜", "第五次找到根本原因。"),
            new Sticker(1, "duck", "小黄鸭", "讲给它听，自己就懂了。"),
            new Sticker(1, "ladybug", "虫子", "修好一个，来了两个。"),
            new Sticker(1, "eraser", "橡皮", "改一行，顺手删了一页。"),
            new Sticker(1, "cube", "魔方", "这面修好，那面乱了。"),
            new Sticker(1, "chameleon", "变色龙", "刚说不行，一问又行了。"),
            new Sticker(1, "onion", "洋葱", "以为改一行，越剥越多。"),
            new Sticker(1, "snail", "蜗牛", "还在装依赖。"),
            new Sticker(1, "clock", "闹钟", "改完这个就睡，天亮了。"),
            new Sticker(2, "goldfish", "金鱼", "聊太久，前面的忘了。"),
            new Sticker(2, "wok", "黑锅", "谁改的？反正不是我。"),
            new Sticker(2, "yarn", "毛线球", "两边改同一处，缠上了。"),
            new Sticker(2, "bubble", "泡泡", "说得真像，查无此事。"),
            new Sticker(2, "disco", "灯球", "要的极简，给的赛博紫。"),
            new Sticker(2, "boomerang", "回旋镖", "改二十版，还是第一版好。"),
            new Sticker(2, "mushroom", "蘑菇", "等你回话，等到长蘑菇。", "有会话等了你半小时",
                m => m.Rows.Any(row => row.Group == Group.Waiting && m.Now - row.LastActivityAt >= 30 * 60000)),
            new Sticker(3, "poop", "屎山", "能跑，别动。"),
            new Sticker(3, "woodfish", "木鱼", "功德加一，报错减一。"),
            new Sticker(3, "dice", "骰子", "同一句话，两回两个样。"),
            new Sticker(3, "crystal", "水晶球", "话说一半，它全猜中了。"),
            new Sticker(3, "owl", "猫头鹰", "都睡了，你俩在熬鹰。", "凌晨两点还在用",
                m => m.PerMinute > 0 && Clock.Local(m.Now).Hour >= 2 && Clock.Local(m.Now).Hour < 5),
            new Sticker(3, "octopus", "章鱼", "八只手，还是忙不过来。", "六个会话一起跑",
                m => m.Rows.Count(row => row.Group == Group.Running && !row.WasRunning(m.Stale)) >= 6),
            new Sticker(4, "bomb", "炸弹", "周五下午上线。"),
            new Sticker(4, "extinguisher", "灭火器", "别慌，先看日志。"),
            new Sticker(4, "fuel", "油桶", "额度见底，先歇会儿。", "额度只剩一成",
                m => m.Quotas.Any(quota => quota.Tightest(m.Now).Percent(m.Now) <= 10)),
            new Sticker(4, "car", "跑车", "一脚油门，进红区了。", "转速进红区",
                m => Tach.InRed(m.PerMinute)),
            new Sticker(5, "trophy", "奖杯", "一次就跑通了。"),
            new Sticker(5, "scroll", "圣旨", "需求不改了。"),
            new Sticker(5, "pillow", "枕头", "睡一觉，它全做完了。"),
            new Sticker(6, "angelbug", "升天虫", "今天零 Bug。"),
            new Sticker(6, "pencil", "彩虹铅笔", "这次是你自己写的。"),
        };

        public readonly int Tier;
        public readonly string Key;
        public readonly string Name;
        public readonly string Line;
        /// <summary>限定贴纸要先碰上什么事才会出；平常就能抽到的是 null。</summary>
        public readonly string Condition;
        public readonly Func<Moment, bool> Met;

        Sticker(int tier, string key, string name, string line, string condition = null, Func<Moment, bool> met = null)
        {
            Tier = tier;
            Key = key;
            Name = name;
            Line = line;
            Condition = condition;
            Met = met;
        }

        /// <summary>在 All 里排第几。</summary>
        public int Index
        {
            get { return Array.IndexOf(All, this); }
        }
    }

    /// <summary>抽一次的结果。Swap 不是 null 时，这张凑够了重复的，自动换成更高一档还没有的那张。</summary>
    sealed class Pull
    {
        public Sticker First;
        public Sticker Swap;
        /// <summary>最后拿到手的那张以前没有。</summary>
        public bool Fresh;

        public Sticker Last
        {
            get { return Swap ?? First; }
        }
    }

    /// <summary>
    /// 攒卡和抽卡。每用掉 5 亿 token 能抽一张，开始用时送 10 张；攒着的不过期，以前用掉的不补。
    /// 存在 cards.json：抽一张存一次，攒的时候小卡上的图变了才存。
    /// </summary>
    sealed class Cards
    {
        /// <summary>用掉这么多 token 能抽一张。</summary>
        public const long Step = 500000000;
        /// <summary>攒一张分成几格，小卡上的人一格露出来一行。</summary>
        public const int Parts = 12;
        const int Gifts = 10;
        /// <summary>各档的概率，百分之几。</summary>
        static readonly double[] Odds = { 33, 26, 19, 12, 5.5, 3.2, 1.3 };
        const int Purple = 3;
        const int Top = 6;
        /// <summary>10 张里至少有一张紫或更高的，60 张里至少有一张彩的。</summary>
        const int PurpleWithin = 10;
        const int TopWithin = 60;
        /// <summary>同一档凑够几张重复的，换一张更高一档的。</summary>
        const int SwapFor = 3;
        const string Format = "yyyy-MM-dd";

        readonly string path;
        readonly Random random;
        readonly Action<string> note;
        /// <summary>存的文件读不出来。里面可能是攒了几个月的贴纸，所以这次不攒也不存，免得用空的盖掉它。</summary>
        readonly bool unreadable;
        readonly HashSet<Sticker> owned = new HashSet<Sticker>();
        /// <summary>条件已经碰上、还没抽到的限定贴纸，下一张就是它。</summary>
        readonly HashSet<Sticker> due = new HashSet<Sticker>();
        /// <summary>各档攒着几张重复的。</summary>
        readonly int[] spare = new int[Sticker.Tiers.Length];
        /// <summary>从哪一天开始攒，和那天开始攒之前已经用掉的。</summary>
        DateTime? since;
        long before;
        /// <summary>开始攒以后一共用掉多少。</summary>
        long most;
        long drawn;
        int sincePurple;
        int sinceTop;

        /// <summary>贴在浮窗上的那张，没贴是 null。</summary>
        public Sticker Stuck { get; private set; }

        public Cards(string dir, Random random, Action<string> note)
        {
            path = Path.Combine(dir, "cards.json");
            this.random = random;
            this.note = note;
            if (!File.Exists(path)) return;
            IDictionary<string, object> saved = Json.ReadObject(path);
            DateTime day = default(DateTime);
            unreadable = saved == null || Json.Long(saved, "version") != 1 || !DateTime.TryParseExact(Json.Str(saved, "since"), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
            if (unreadable)
            {
                note("读不出 " + path + "，这次先不攒卡，也不动它。");
                return;
            }
            since = day;
            before = Json.Long(saved, "before");
            most = Json.Long(saved, "most");
            drawn = Json.Long(saved, "drawn");
            sincePurple = (int)Json.Long(saved, "sincePurple");
            sinceTop = (int)Json.Long(saved, "sinceTop");
            object value;
            saved.TryGetValue("spare", out value);
            IDictionary<string, object> spares = value as IDictionary<string, object> ?? new Dictionary<string, object>();
            for (int tier = 0; tier < spare.Length; tier++) spare[tier] = (int)Json.Long(spares, Sticker.Tiers[tier]);
            owned.UnionWith(Read(saved, "owned"));
            due.UnionWith(Read(saved, "due"));
            Stuck = owned.FirstOrDefault(sticker => sticker.Key == Json.Str(saved, "stuck"));
        }

        static IEnumerable<Sticker> Read(IDictionary<string, object> saved, string name)
        {
            object value;
            saved.TryGetValue(name, out value);
            List<object> keys = value as List<object> ?? new List<object>();
            return Sticker.All.Where(sticker => keys.Contains(sticker.Key));
        }

        /// <summary>开始攒了没有：第一次数完今天的 token 才开始。</summary>
        public bool Started
        {
            get { return since.HasValue; }
        }

        /// <summary>现在能抽几张。</summary>
        public long Ready
        {
            get { return Started ? Gifts + most / Step - drawn : 0; }
        }

        /// <summary>下一张攒到第几格，0 到 Parts - 1。</summary>
        public int Part
        {
            get { return (int)(most % Step * Parts / Step); }
        }

        /// <summary>再用掉多少 token 又能抽一张。</summary>
        public long Lacking
        {
            get { return Step - most % Step; }
        }

        public bool Owns(Sticker sticker)
        {
            return owned.Contains(sticker);
        }

        /// <summary>
        /// 记下用掉了多少，顺便看限定贴纸的条件碰上没有。today 是 day 这一天各工具一共用掉的，days 是以前每一天的。
        /// 过了零点，昨天的要等数完才进 days，中间合计会变小，所以只往上加。
        /// </summary>
        public void Collect(DateTime day, long today, UsageDays days, Moment moment)
        {
            if (unreadable) return;
            bool changed = !since.HasValue;
            if (changed)
            {
                since = day;
                before = today;
            }
            long total = today - before;
            for (DateTime past = since.Value; past < day; past = past.AddDays(1)) total += (days.On(past) ?? new long[0]).Sum();
            long shown = most * Parts / Step;
            most = Math.Max(most, total);
            changed |= most * Parts / Step != shown;
            foreach (Sticker sticker in Sticker.All)
            {
                if (sticker.Condition != null && !owned.Contains(sticker) && !due.Contains(sticker) && sticker.Met(moment)) changed |= due.Add(sticker);
            }
            if (changed) Save();
        }

        /// <summary>抽一张，马上存好：动画没放完就关了窗口，抽到的也不会丢。</summary>
        public Pull Draw()
        {
            drawn++;
            Pull pull = new Pull { First = Next() };
            int tier = pull.First.Tier;
            pull.Fresh = Take(pull.First);
            if (!pull.Fresh && ++spare[tier] >= SwapFor)
            {
                Sticker[] missing = Sticker.All.Where(sticker => sticker.Tier > tier && sticker.Condition == null && !owned.Contains(sticker)).ToArray();
                if (missing.Length > 0)
                {
                    spare[tier] -= SwapFor;
                    Sticker[] nearest = missing.Where(sticker => sticker.Tier == missing[0].Tier).ToArray();
                    pull.Swap = nearest[random.Next(nearest.Length)];
                    pull.Fresh = Take(pull.Swap);
                }
            }
            Save();
            return pull;
        }

        /// <summary>限定贴纸的条件碰上了就先出它，除非这一张要保底、它又不够高；抽到过以后它和别的一样按概率出。</summary>
        Sticker Next()
        {
            sincePurple++;
            sinceTop++;
            int tier = sinceTop >= TopWithin ? Top : sincePurple >= PurpleWithin ? Purple : 0;
            Sticker waiting = Sticker.All.FirstOrDefault(sticker => due.Contains(sticker) && sticker.Tier >= tier);
            if (waiting != null) return waiting;
            double roll = random.NextDouble() * Odds.Skip(tier).Sum();
            while (tier < Top && roll >= Odds[tier]) roll -= Odds[tier++];
            Sticker[] pool = Sticker.All.Where(sticker => sticker.Tier == tier && (sticker.Condition == null || owned.Contains(sticker))).ToArray();
            return pool[random.Next(pool.Length)];
        }

        /// <summary>收下一张，返回是不是第一次有。</summary>
        bool Take(Sticker sticker)
        {
            if (sticker.Tier >= Purple) sincePurple = 0;
            if (sticker.Tier == Top) sinceTop = 0;
            due.Remove(sticker);
            return owned.Add(sticker);
        }

        /// <summary>贴到浮窗上，null 是揭下来。</summary>
        public void Stick(Sticker sticker)
        {
            Stuck = sticker;
            Save();
        }

        void Save()
        {
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["version"] = 1;
            root["since"] = since.Value.ToString(Format, CultureInfo.InvariantCulture);
            root["before"] = before;
            root["most"] = most;
            root["drawn"] = drawn;
            root["sincePurple"] = sincePurple;
            root["sinceTop"] = sinceTop;
            root["spare"] = Enumerable.Range(0, spare.Length).ToDictionary(tier => Sticker.Tiers[tier], tier => (object)spare[tier]);
            root["owned"] = Sticker.All.Where(owned.Contains).Select(sticker => sticker.Key).ToArray();
            root["due"] = Sticker.All.Where(due.Contains).Select(sticker => sticker.Key).ToArray();
            root["stuck"] = Stuck == null ? null : Stuck.Key;
            // 磁盘满了、文件正被占着时存不下来，照样接着用，下次变了再存。
            try { Json.WriteAtomic(path, Json.Write(root), true); }
            catch (Exception e) { note("存不下 " + path + "：" + e.Message); }
        }
    }
}
