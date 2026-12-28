using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace SessionBoard
{
    /// <summary>砸窗抽卡的玩法、特效和声音：不开窗口，一帧一帧推着走；声音只算出来看，不放。</summary>
    static class SmashTests
    {
        static int assertions;

        [STAThread]
        static int Main()
        {
            try
            {
                EveryTier();
                DrawnAtFirstHit();
                TappedFast();
                Swapped();
                OneAfterAnother();
                LeftAlone();
                HeldDown();
                Hurried();
                Dragged();
                Still();
                Anything();
                SoundsEnd();
                Silent();
                Console.WriteLine("Smash: " + assertions + " assertions passed");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        /// <summary>一局：抽到什么由调用方定，每一帧的画面和声音都过一遍。</summary>
        sealed class Game
        {
            public readonly Smash Play;
            public readonly Sounds Sound;
            public readonly Random Random;
            public readonly List<Smash.Mode> Modes = new List<Smash.Mode>();
            public readonly List<int> Tones = new List<int>();
            public int Drawn;
            public int Stuck;
            public double Time;
            /// <summary>下一帧隔多少秒。</summary>
            public Func<double> Pace = () => 1 / 60.0;
            readonly bool paint;
            readonly Pixels low = new Pixels(Smash.Columns, Smash.Rows);
            readonly Pixels top = new Pixels(Smash.Columns, Smash.Rows);
            readonly float[] heard = new float[Mixer.Rate / 20];

            public Game(int seed, bool paint = false)
            {
                Random = new Random(seed);
                this.paint = paint;
                Sound = new Sounds(new Random(seed));
                Play = new Smash(Sound, Random)
                {
                    Tiny = new Vector(-20, -180), Album = new Vector(20, -180), Spot = new Vector(-90, -180), Bar = new Rect(-90, -198, 180, 36), Badge = new Rect(60, -196, 14, 14),
                };
                Play.Stuck += () => Stuck++;
            }

            public void Start(Pull pull)
            {
                Modes.Clear();
                Tones.Clear();
                Drawn = 0;
                Time = 0;
                Play.Start(() =>
                {
                    Drawn++;
                    return pull;
                });
            }

            public void Go(double seconds)
            {
                for (double end = Time + seconds; Time < end;) Step();
            }

            /// <summary>四周的夜色画了多少格。</summary>
            public int Night
            {
                get
                {
                    int night = Shade.Clear(Shade.Tiers[Play.Tone].Night, 0.886);
                    return low.Cells.Count(cell => cell == night);
                }
            }

            public void Step()
            {
                double pace = Pace();
                Time += pace;
                Play.Step(pace);
                if (Modes.Count == 0 || Modes.Last() != Play.Now) Modes.Add(Play.Now);
                if (Tones.Count == 0 || Tones.Last() != Play.Tone) Tones.Add(Play.Tone);
                if (paint) Play.Paint(low, top);
                Sound.Send();
                int count = (int)(Mixer.Rate * pace);
                Sound.Render(heard, count);
                if (heard.Take(count).Any(v => !(Math.Abs(v) <= 1))) throw new Exception("声音算坏了，或者破音了");
                Smash.Pose card = Play.Card;
                if (new[] { card.At.X, card.At.Y, card.TiltX, card.TiltY, card.Turn, card.ScaleX, card.ScaleY, Play.BarY, Play.Needle, Play.TinyY }.Any(v => !(Math.Abs(v) < 2000))) throw new Exception("算出了坏数，或者飞得没影了");
            }

            /// <summary>推到 done 为止，超过 limit 秒算没做到。</summary>
            public bool Until(Func<bool> done, double limit)
            {
                for (double end = Time + limit; Time < end && !done();) Step();
                return done();
            }

            public bool Rests(double limit)
            {
                return Until(() => !Play.Busy, limit);
            }

            /// <summary>隔一会儿砸一下，一直砸到 done 为止；不给就是砸到翻开。</summary>
            public bool Break(Func<bool> done = null)
            {
                double next = 0;
                return Until(() =>
                {
                    if (Play.Now == Smash.Mode.Wait && Time > next)
                    {
                        next = Time + Random.Between(0.15, 0.6);
                        Play.Down(new Vector(Random.Between(-90, 90), Random.Between(-130, 130)));
                        Play.Up();
                    }
                    return done == null ? Play.IsOpen : done();
                }, 30);
            }
        }

        static Sticker Of(int tier)
        {
            return Sticker.All.First(sticker => sticker.Tier == tier);
        }

        /// <summary>屏幕快慢不一样：60 帧、144 帧、30 帧，还有忽快忽慢的。</summary>
        static Func<double> Pace(int seed)
        {
            Random random = new Random(seed);
            switch (seed % 6)
            {
                case 3: return () => 1 / 144.0;
                case 4: return () => 1 / 30.0;
                case 5: return () => random.Between(0.004, 0.04);
                default: return () => 1 / 60.0;
            }
        }

        /// <summary>每一档都能砸出来：颜色只升不降，最后就是抽到的那一档；放完以后工具条上的东西都回到原位，也不再占着处理器。</summary>
        static void EveryTier()
        {
            for (int tier = 0; tier < Sticker.Tiers.Length; tier++)
            {
                for (int seed = 0; seed < 6; seed++)
                {
                    Game game = new Game(seed, seed == 0) { Pace = Pace(seed) };
                    game.Start(new Pull { First = Of(tier), Fresh = true });
                    string label = Sticker.Tiers[tier] + " " + seed;
                    Check(game.Break() && game.Drawn == 1 && game.Play.Sticker == Of(tier) && game.Play.Tone == tier, label + "：砸得开，抽到的就是它");
                    Check(game.Tones[0] == 0 && game.Tones.Last() == tier && game.Tones.Zip(game.Tones.Skip(1), (a, b) => a < b).All(up => up), label + "：颜色一档一档往上");
                    Check(game.Rests(9), label + "：放完就停");
                    Check(game.Play.BarY == 0 && game.Play.Needle == 0 && game.Play.AlbumSize == 1 && game.Play.LandSize == 1 && Enumerable.Range(0, 8).All(i => game.Play.Jump(i) == 0), label + "：工具条回到原位");
                    Check(game.Play.Quake == new Vector() && game.Play.Pill(2) == 1 && game.Play.Fresh == 1, label + "：不晃了，按钮和「新」都在");
                    game.Play.Keep();
                    Check(game.Until(() => game.Play.Now == Smash.Mode.Idle, 1) && game.Rests(3), label + "：收下");
                }
            }
        }

        /// <summary>第一锤砸到玻璃才真的抽。之前收回去，什么都没花掉。</summary>
        static void DrawnAtFirstHit()
        {
            Game game = new Game(1, true);
            game.Start(new Pull { First = Of(3) });
            game.Go(3);
            Check(game.Play.Now == Smash.Mode.Wait && game.Drawn == 0 && game.Play.Sticker == null, "掉下来等着砸，还没抽");
            Check(game.Play.Hammer.Size > 0, "锤子在旁边比划");
            Check(game.Rests(12) && game.Play.Hammer.Size == 0, "没人理它就停着不动，锤子也收起来");
            game.Play.Keep();
            Check(game.Until(() => game.Play.Now == Smash.Mode.Idle, 1) && game.Drawn == 0, "没砸就收回去，不算抽过");
            game.Start(new Pull { First = Of(3) });
            game.Until(() => game.Play.Now == Smash.Mode.Wait, 2);
            game.Play.Down(new Vector(10, 10));
            game.Play.Up();
            game.Go(0.05);
            Check(game.Drawn == 0, "锤子还没碰到玻璃");
            game.Go(0.15);
            Check(game.Drawn == 1 && game.Play.Sticker == Of(3) && !game.Play.IsOpen, "碰到了就抽好了，卡还没碎");
            game.Play.Keep();
            Check(game.Until(() => game.Play.Now == Smash.Mode.Idle, 1), "砸到一半也能收走");
        }

        /// <summary>连着乱点，玻璃一硬起来就停手：多出来的那一下当场弹开，不会过一会儿自己把卡砸开。</summary>
        static void TappedFast()
        {
            for (int seed = 0; seed < 8; seed++)
            {
                Game game = new Game(seed);
                game.Start(new Pull { First = Of(4 + seed % 3) });
                Check(game.Until(() =>
                {
                    game.Play.Down(new Vector(10, 10));
                    game.Play.Up();
                    return game.Play.Tone > 3;
                }, 10), "一直点到玻璃变硬");
                Check(!game.Until(() => game.Play.Now != Smash.Mode.Wait, 2), "停手以后还等着人来砸最后一下 " + seed);
            }
        }

        /// <summary>凑够三张重复的：先看到抽到的那张，再合成更高一档的；正合着的时候也能收走。</summary>
        static void Swapped()
        {
            Pull pull = new Pull { First = Of(0), Swap = Of(2), Fresh = true };
            Game game = new Game(2, true);
            game.Start(pull);
            Check(game.Break() && game.Modes.Contains(Smash.Mode.Merge) && game.Tones.SequenceEqual(new[] { 0, 2 }), "先翻开抽到的，再合成换到的");
            Check(game.Play.Sticker == pull.Swap && game.Play.Last == pull.Swap, "最后拿到手的是换到的那张");
            game.Start(pull);
            Check(game.Break(() => game.Play.Now == Smash.Mode.Merge) && game.Play.Sticker == pull.First && game.Play.Last == pull.Swap, "还没合成时看到的是抽到的那张");
            game.Play.Keep();
            Check(game.Until(() => game.Play.Now == Smash.Mode.Idle, 1) && game.Rests(3), "正合着的时候收走");
            for (int tier = 4; tier < Sticker.Tiers.Length; tier++)
            {
                int[] nights = new[] { new Pull { First = Of(tier) }, new Pull { First = Of(tier - 1), Swap = Of(tier) } }.Select(what =>
                {
                    Game big = new Game(tier, true);
                    big.Start(what);
                    big.Break(() => big.Play.IsOpen && big.Play.Tone == tier);
                    big.Go(0.6);
                    return big.Night;
                }).ToArray();
                Check(nights[0] > 2000 && nights[1] > nights[0] * 0.8, Sticker.Tiers[tier] + "：合成来的，四周也一样暗下来 " + nights[0] + " " + nights[1]);
            }
        }

        /// <summary>翻开了接着抽：先收下这张，再掉下一张；中间反悔，下一张就不掉了。</summary>
        static void OneAfterAnother()
        {
            Game game = new Game(8);
            game.Play.Place(Of(1));
            game.Start(new Pull { First = Of(5) });
            Check(game.Play.Again && game.Drawn == 0, "先收下翻开的这张");
            Check(game.Until(() => game.Play.Now == Smash.Mode.Wait, 2) && !game.Play.Again && game.Drawn == 0, "再掉下一张");
            Check(game.Break() && game.Play.Tone == 5, "砸得开");
            game.Start(new Pull { First = Of(5) });
            game.Go(0.1);
            game.Play.Keep();
            Check(!game.Play.Again && game.Rests(5) && game.Play.Now == Smash.Mode.Idle && game.Drawn == 0, "下一张不掉了，也没花掉");
        }

        /// <summary>砸了一下就走开：她自己从里面砸开。</summary>
        static void LeftAlone()
        {
            for (int tier = 1; tier < Sticker.Tiers.Length; tier++)
            {
                Game game = new Game(tier);
                game.Start(new Pull { First = Of(tier) });
                game.Until(() => game.Play.Now == Smash.Mode.Wait, 2);
                game.Play.Knock();
                game.Until(() => game.Drawn == 1, 1);
                game.Play.Alone = true;
                Check(game.Until(() => game.Play.IsOpen, 20) && game.Play.Tone == tier, Sticker.Tiers[tier] + "：没人砸也会开");
            }
        }

        static void HeldDown()
        {
            Game game = new Game(4);
            game.Start(new Pull { First = Of(2) });
            game.Play.Down(new Vector(0, 0));
            Check(game.Until(() => game.Play.IsOpen, 12), "按住不放，一下接一下地砸");
        }

        static void Hurried()
        {
            double[] took = new[] { -1, 0, 0.5 }.Select(wait =>
            {
                Game game = new Game(5);
                game.Start(new Pull { First = Of(6) });
                game.Break(() => game.Play.Now == Smash.Mode.Burst);
                double from = game.Time;
                if (wait >= 0)
                {
                    game.Go(wait);
                    game.Play.Knock();
                }
                game.Until(() => game.Play.IsOpen, 5);
                return game.Time - from;
            }).ToArray();
            Check(took[1] == took[0], "刚碎的那一下还是在砸，不算催");
            Check(took[2] < took[0] * 0.8, "碎了一会儿再点一下，快点看到结果 " + took[0].ToString("0.00") + " " + took[2].ToString("0.00"));
        }

        /// <summary>抓着贴纸拖到浮窗上松手就贴上，没到地方弹回去；只点一下不算拖。</summary>
        static void Dragged()
        {
            Game game = new Game(6, true);
            Action<Vector> drag = to =>
            {
                game.Play.Down(new Vector(10, 0));
                for (int i = 1; i <= 20; i++)
                {
                    game.Play.Move(new Vector(10, 0) + (to - new Vector(10, 0)) * (i / 20.0));
                    game.Step();
                }
                game.Go(0.4);
            };
            game.Play.Place(Of(4));
            Check(game.Play.IsOpen && game.Play.Claims(new Vector(0, 0)) && !game.Play.Claims(new Vector(0, 180)), "翻开以后，贴纸那一块可以抓");
            drag(new Vector(60, 90));
            Check(game.Play.Grabbing && !game.Play.StickerOn, "抓起来了");
            game.Play.Up();
            game.Go(0.5);
            Check(game.Play.IsOpen && game.Play.StickerOn && game.Stuck == 0, "没到浮窗上就松手，弹回卡上");
            game.Play.Down(new Vector(10, 0));
            game.Play.Up();
            game.Go(0.3);
            Check(game.Play.IsOpen && game.Stuck == 0, "点一下只是颤一颤");
            drag(game.Play.Spot);
            game.Play.Up();
            Check(game.Play.Now == Smash.Mode.Peel && game.Stuck == 0, "到了跟前松手，飞过去");
            Check(game.Until(() => game.Play.Now == Smash.Mode.Idle, 1) && game.Stuck == 1 && game.Rests(3), "贴上了，只说一次");
        }

        /// <summary>系统里关了动画：直接翻开、直接收走、直接贴上，不出声；指针过来、点一下、抓起来又松手，卡都不动。</summary>
        static void Still()
        {
            Game game = new Game(7, true);
            game.Play.Still = true;
            game.Start(new Pull { First = Of(0), Swap = Of(1), Fresh = true });
            Check(game.Play.IsOpen && game.Drawn == 1 && game.Play.Sticker == Of(1), "直接看到最后拿到的那张");
            game.Play.Peel();
            Check(game.Play.Now == Smash.Mode.Idle && game.Stuck == 1, "直接贴上");
            game.Start(new Pull { First = Of(6) });
            game.Play.Keep();
            Check(game.Play.Now == Smash.Mode.Idle, "直接收走");
            game.Sound.Send();
            float[] heard = new float[Mixer.Rate / 10];
            game.Sound.Render(heard, heard.Length);
            Check(heard.All(v => v == 0), "没有声音");
            game.Start(new Pull { First = Of(6) });
            game.Step();
            Smash.Pose rest = game.Play.Card;
            Action<string> unmoved = what =>
            {
                game.Step();
                Check(!game.Play.Busy && game.Play.IsOpen && game.Play.StickerOn && game.Play.Card.Equals(rest), what);
            };
            game.Play.Move(new Vector(60, 90));
            unmoved("指针过来");
            game.Play.Down(new Vector(10, 0));
            game.Play.Up();
            unmoved("点一下");
            game.Play.Down(new Vector(10, 0));
            game.Play.Move(new Vector(60, 90));
            game.Step();
            Check(game.Play.Grabbing, "还是抓得起来");
            game.Play.Up();
            unmoved("没到浮窗上就松手");
        }

        /// <summary>乱点乱拖乱收，什么时候做什么都不出错，最后都停得下来。</summary>
        static void Anything()
        {
            for (int seed = 0; seed < 60; seed++)
            {
                Game game = new Game(seed, seed % 20 == 0) { Pace = Pace(seed) };
                Random random = new Random(1000 + seed);
                Smash play = game.Play;
                for (int i = 0; i < 60; i++)
                {
                    Vector at = new Vector(random.Between(-160, 160), random.Between(-200, 200));
                    switch (random.Next(12))
                    {
                        case 0: case 1:
                            if (play.Now == Smash.Mode.Idle || play.IsOpen) game.Start(new Pull { First = random.Pick(Sticker.All), Swap = random.Next(3) == 0 ? Of(6) : null, Fresh = random.Next(2) == 0 });
                            break;
                        case 2: case 3: play.Down(at); break;
                        case 4: play.Up(); break;
                        case 5: play.Move(at); break;
                        case 6: play.Out(); break;
                        case 7: play.Knock(); break;
                        case 8: if (random.Next(3) == 0) play.Keep(); break;
                        case 9: if (play.IsOpen) play.Peel(); break;
                        case 10: play.Alone = !play.Alone; break;
                        case 11: play.Blink(); break;
                    }
                    game.Go(random.NextDouble() < 0.5 ? 0.03 : random.Between(0, 1.5));
                }
                play.Alone = false;
                play.Up();
                play.Out();
                play.Keep();
                Check(game.Until(() => play.Now == Smash.Mode.Idle, 2) && game.Rests(4), "乱来一通以后还收得回去 " + seed);
            }
        }

        /// <summary>每一个音效都听得见，也都会慢慢结束：留下来的声音不会越攒越多，收尾也没有咔哒一声。</summary>
        static void SoundsEnd()
        {
            string[] tools = { "Send", "Wake", "Render", "Hush" };
            foreach (MethodInfo method in typeof(Sounds).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Where(m => !m.IsSpecialName && !tools.Contains(m.Name)))
            {
                Sounds sound = new Sounds(new Random(1));
                method.Invoke(sound, method.GetParameters().Select(p => p.ParameterType == typeof(bool) ? true : p.ParameterType == typeof(double) ? 1.0 : (object)6).ToArray());
                sound.Send();
                float[] heard = new float[Mixer.Rate * 4];
                sound.Render(heard, heard.Length);
                Check(heard.Max() > 0.02 && heard.All(v => Math.Abs(v) <= 1), method.Name + " 听得见，不破音");
                int end = Array.FindLastIndex(heard, v => v != 0);
                Check(end < Mixer.Rate * 7 / 2, method.Name + " 会结束");
                Check(heard.Skip(end - Mixer.Rate / 250).Max(v => Math.Abs(v)) < 0.02, method.Name + " 收尾是淡下去的");
            }
        }

        /// <summary>按了静音，正在响的几毫秒里就收掉；静音的时候叫什么都不响，打开以后又有。</summary>
        static void Silent()
        {
            Sounds sound = new Sounds(new Random(1));
            float[] heard = new float[Mixer.Rate / 20];
            Func<bool> quiet = () =>
            {
                sound.Render(heard, heard.Length);
                return heard.Skip(Mixer.Rate / 100).All(v => v == 0);
            };
            sound.Hum();
            sound.Smash(6);
            sound.Send();
            Check(!quiet(), "在响");
            sound.Muted = true;
            Check(quiet(), "按了静音马上没声");
            sound.Knock(1, true);
            sound.Send();
            Check(quiet(), "静音的时候砸也没声");
            sound.Muted = false;
            Check(quiet(), "刚才没放的不补");
            sound.Knock(1, true);
            sound.Send();
            Check(!quiet(), "打开以后又有了");
            Mixer mixer = new Mixer();
            mixer.Add(new List<Voice> { new Hum(new Waves()) });
            float[] part = new float[Mixer.Rate / 2 + 100];
            mixer.Fill(part, part.Length);
            mixer.Clear();
            mixer.Fill(part, part.Length);
            Check(part.All(v => v == 0), "响着的时候设备没了，再接上不带出旧的");
        }

        static void Check(bool valid, string label)
        {
            assertions++;
            if (!valid) throw new Exception("断言失败：" + label);
        }
    }
}
