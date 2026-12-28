using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SessionBoard
{
    /// <summary>攒卡和抽卡的规则。只使用调用方的测试目录，不碰这台电脑上真的贴纸。</summary>
    static class CardTests
    {
        const long Yi = 100000000;
        static readonly DateTime day = new DateTime(2026, 12, 28);
        static readonly UsageDays none = new UsageDays();
        static readonly List<string> notes = new List<string>();
        static int assertions;

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                string root = Path.GetFullPath(args[0]);
                Saving(Path.Combine(root, "saving"));
                Odds(root);
                Merging(root);
                Limited(Path.Combine(root, "limited"));
                Reopened(Path.Combine(root, "reopened"));
                Broken(Path.Combine(root, "broken"));
                Equal(notes.Count, 0, "没有别的问题");
                Console.WriteLine("Cards: " + assertions + " assertions passed");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        static void Saving(string dir)
        {
            Cards cards = Open(dir, 1);
            Check(!cards.Started && cards.Ready == 0, "还没数完今天的 token 时不能抽");
            cards.Collect(day, 3 * Yi, none, Calm());
            Equal(cards.Ready, 10, "开始用时送 10 张，今天已经用掉的不补");
            Equal(cards.Part, 0, "从零开始攒");
            Equal(cards.Lacking, 5 * Yi, "还差 5 亿");
            cards.Collect(day, 8 * Yi - 1, none, Calm());
            Equal(cards.Ready, 10, "差一个 token 也不算");
            Equal(cards.Part, 11, "差一点时是最后一格");
            Equal(cards.Lacking, 1, "还差一个");
            cards.Collect(day, 8 * Yi, none, Calm());
            Equal(cards.Ready, 11, "用满 5 亿多一张");

            // 过了零点：今天从零数，昨天的还没数进每天的用量里。
            cards.Collect(day.AddDays(1), Yi, none, Calm());
            Equal(cards.Ready, 11, "昨天的还没数完时不会变少");
            Equal(cards.Part, 0, "进度也不往回走");
            UsageDays days = new UsageDays();
            days.Add(day.AddDays(-1), Tool.Claude, 100 * Yi);
            days.Add(day, Tool.Claude, 7 * Yi);
            days.Add(day, Tool.Codex, 2 * Yi);
            cards.Collect(day.AddDays(1), Yi, days, Calm());
            Equal(cards.Ready, 11, "几个工具的加在一起，开始以前的那天不算");
            Equal(cards.Lacking, 3 * Yi, "昨天 6 亿加今天 1 亿");
            cards.Collect(day.AddDays(1), Yi, none, Calm());
            Equal(cards.Lacking, 3 * Yi, "记录被清掉以后也不会变少");
            for (int i = 0; i < 11; i++) cards.Draw();
            Equal(cards.Ready, 0, "抽完了");
            cards.Collect(day.AddDays(40), 5 * Yi, days, Calm());
            Equal(cards.Ready, 1, "隔很多天没开，攒着的接着算");
        }

        /// <summary>每一档出得多不多，和两种保底。抽一张要等它写进磁盘，几十份一起抽，不然要等很久。</summary>
        static void Odds(string root)
        {
            const int Players = 40, Draws = 100;
            int[] seen = new int[7];
            Parallel.For(0, Players, seed =>
            {
                Cards cards = Open(Path.Combine(root, "odds", seed.ToString()), seed);
                cards.Collect(day, 0, none, Calm());
                int purple = 0, top = 0;
                for (int i = 0; i < Draws; i++)
                {
                    Pull pull = cards.Draw();
                    Check(pull.First.Condition == null, "条件没碰上时不出限定的");
                    Interlocked.Increment(ref seen[pull.First.Tier]);
                    purple = pull.Last.Tier >= 3 ? 0 : purple + 1;
                    top = pull.Last.Tier == 6 ? 0 : top + 1;
                    Check(purple < 10, "10 张里总有一张紫的或更高的");
                    Check(top < 60, "60 张里总有一张彩的");
                }
            });
            double[] expected = { 0.32, 0.25, 0.185, 0.14, 0.057, 0.033, 0.018 };
            for (int tier = 0; tier < 7; tier++)
            {
                double share = seen[tier] / (double)(Players * Draws);
                Check(Math.Abs(share - expected[tier]) < 0.025, Sticker.Tiers[tier] + "的占 " + share);
            }
        }

        /// <summary>同一档三张重复的换一张更高的，直到抽齐。</summary>
        static void Merging(string root)
        {
            int[] full = new int[30];
            int ordinary = Sticker.All.Count(sticker => sticker.Condition == null);
            Parallel.For(0, full.Length, seed =>
            {
                Cards cards = Open(Path.Combine(root, "merging", seed.ToString()), seed);
                cards.Collect(day, 0, none, Calm());
                HashSet<Sticker> had = new HashSet<Sticker>();
                int[] spare = new int[7];
                while (had.Count < ordinary)
                {
                    Pull pull = cards.Draw();
                    full[seed]++;
                    bool again = !had.Add(pull.First);
                    if (again) spare[pull.First.Tier]++;
                    Sticker nearest = Sticker.All.FirstOrDefault(sticker => sticker.Tier > pull.First.Tier && sticker.Condition == null && !had.Contains(sticker));
                    bool due = again && spare[pull.First.Tier] >= 3 && nearest != null;
                    Check(due == (pull.Swap != null), "凑够三张重复的才换");
                    Check(pull.Fresh == (!again || due), "最后拿到手的那张以前没有，才算新的");
                    if (!due) continue;
                    spare[pull.First.Tier] -= 3;
                    Check(pull.Swap.Tier == nearest.Tier && pull.Swap.Condition == null && had.Add(pull.Swap), "换来的是最近的高一档里还没有的");
                }
                Check(had.All(cards.Owns), "抽到的都记着");
            });
            Array.Sort(full);
            Check(full[15] > 60 && full[15] < 110, "抽齐平常的那些要 " + full[15] + " 张");
        }

        static void Limited(string dir)
        {
            long now = Clock.At(day.AddHours(12).ToUniversalTime());
            Row waiting = new Row { Id = "w", Group = Group.Waiting, LastActivityAt = now - 30 * 60000 };
            Moment calm = Calm();
            calm.Now = now;
            Func<string, Moment, bool> met = (key, moment) => Find(key).Met(moment);
            Check(!Sticker.All.Any(sticker => sticker.Condition != null && sticker.Met(calm)), "什么事都没有时哪个也不出");

            calm.Rows = new[] { waiting };
            Check(met("mushroom", calm), "等了半小时");
            waiting.LastActivityAt += 1;
            Check(!met("mushroom", calm), "差一点不到半小时");

            Row[] six = Enumerable.Range(0, 6).Select(i => new Row { Id = "r" + i, Group = Group.Running, LastActivityAt = now }).ToArray();
            calm.Rows = six.Take(5).ToArray();
            Check(!met("octopus", calm), "五个会话在跑");
            calm.Rows = six;
            Check(met("octopus", calm), "六个会话在跑");
            calm.Stale = true;
            Check(!met("octopus", calm), "列表停更了，不知道还跑不跑");

            calm.PerMinute = 1;
            Check(!met("owl", calm), "中午");
            Moment night = Calm();
            night.Now = Clock.At(day.AddHours(2).ToUniversalTime());
            Check(!met("owl", night), "凌晨两点，没有在用");
            night.PerMinute = 1;
            Check(met("owl", night), "凌晨两点还在用");
            night.Now = Clock.At(day.AddHours(5).ToUniversalTime());
            Check(!met("owl", night), "早上五点算早起");

            calm.PerMinute = 6499999;
            Check(!met("car", calm), "快到红区");
            calm.PerMinute = 6500000;
            Check(met("car", calm), "进了红区");

            ToolQuota quota = new ToolQuota(Tool.Claude, now);
            quota.Add("5 小时", 0.5, 0);
            calm.Quotas = new[] { quota };
            Check(!met("fuel", calm), "额度还有一半");
            quota.Add("本周", 0.1, now + 1000);
            Check(met("fuel", calm), "只剩一成");
            calm.Now = now + 1000;
            Check(!met("fuel", calm), "恢复了");

            // 碰上了就是下一张，两张一起碰上时一张一张来，之后就和别的一样了。
            Cards cards = Open(dir, 5);
            Moment busy = Calm();
            busy.Rows = six;
            busy.PerMinute = 7000000;
            cards.Collect(day, 0, none, busy);
            cards = Open(dir, 5);
            Equal(cards.Draw().First.Key, "octopus", "关掉再打开，碰上过的也还记着");
            Equal(cards.Draw().First.Key, "car", "两张一起碰上时一张一张来");
            Check(cards.Draw().First.Condition == null, "没有碰上别的就按平常的抽");
            cards.Collect(day, 0, none, busy);
            Check(cards.Draw().First.Condition == null || cards.Owns(Find("octopus")), "有了的不再插队");

            // 正好轮到保底：先给紫的或更高的，蓝的蘑菇顺延一张。
            cards = Open(Path.Combine(dir, "late"), 5);
            cards.Collect(day, 0, none, Calm());
            for (int plain = 0; plain < 9;) plain = cards.Draw().Last.Tier < 3 ? plain + 1 : 0;
            Moment slow = Calm();
            slow.Rows = new[] { new Row { Id = "w", Group = Group.Waiting, LastActivityAt = slow.Now - 60 * 60000 } };
            cards.Collect(day, 0, none, slow);
            Check(cards.Draw().First.Tier >= 3, "第 10 张还是紫的或更高的");
            Equal(cards.Draw().First.Key, "mushroom", "碰上了的顺延到下一张");
        }

        static void Reopened(string dir)
        {
            Cards cards = Open(dir, 9);
            cards.Collect(day, 0, none, Calm());
            Sticker first = cards.Draw().First;
            for (int i = 0; i < 25; i++) cards.Draw();
            cards.Stick(first);
            string saved = File.ReadAllText(Path.Combine(dir, "cards.json"));
            Cards again = Open(dir, 9);
            Equal(again.Stuck.Key, first.Key, "贴着的还贴着");
            Check(Sticker.All.All(sticker => again.Owns(sticker) == cards.Owns(sticker)), "抽到的都在");
            again.Stick(first);
            Equal(File.ReadAllText(Path.Combine(dir, "cards.json")), saved, "存下来的和读回来的一样");
            again.Stick(null);
            Check(Open(dir, 9).Stuck == null, "揭下来以后重开也是没贴");
            File.WriteAllText(Path.Combine(dir, "cards.json"), saved.Replace("\"" + first.Key + "\"", "\"以前有过的\""), new UTF8Encoding(false));
            again = Open(dir, 9);
            Check(again.Started && !again.Owns(first) && again.Stuck == null, "认不出的贴纸不要");
            Check(!Directory.GetFiles(dir, "*.tmp").Any(), "不留临时文件");
        }

        static void Broken(string dir)
        {
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "cards.json");
            foreach (string text in new[] { "", "{\"version\":1,\"since\":\"2026", "{\"version\":1}", "{\"version\":2,\"since\":\"2026-12-20\",\"drawn\":3}" })
            {
                File.WriteAllText(path, text);
                Cards cards = Open(dir, 1);
                cards.Collect(day, 9 * Yi, none, Calm());
                Check(!cards.Started && cards.Ready == 0, "读不出来时不攒也不能抽");
                Equal(File.ReadAllText(path), text, "也不动那个文件");
                Equal(notes.Count, 1, "记一行日志");
                notes.Clear();
            }
        }

        static Cards Open(string dir, int seed)
        {
            return new Cards(dir, new Random(seed), notes.Add);
        }

        static Moment Calm()
        {
            return new Moment { Now = Clock.At(day.AddHours(12).ToUniversalTime()), Rows = new Row[0], Quotas = new ToolQuota[0] };
        }

        static Sticker Find(string key)
        {
            return Sticker.All.Single(sticker => sticker.Key == key);
        }

        static void Check(bool valid, string label)
        {
            Interlocked.Increment(ref assertions);
            if (!valid) throw new Exception(label);
        }

        static void Equal(object actual, object expected, string label)
        {
            Interlocked.Increment(ref assertions);
            if (Convert.ToString(actual) != Convert.ToString(expected)) throw new Exception(label + "：应该是 " + expected + "，实际是 " + actual);
        }
    }
}
