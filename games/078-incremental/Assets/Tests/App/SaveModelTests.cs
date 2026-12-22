using System;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>
    /// 乱択の操作を、テスト側だけで書いた素朴なモデルと 1 手ごとに照合する。
    /// モデルは製品の状態を読まず、ファイルの中身・時計・自分が覚えている「見たもの」だけから次を決める。
    /// </summary>
    public sealed class SaveModelTests
    {
        private const long T0 = 1_700_000_000;
        private const long MaxOffline = 1_000;
        private const string BrokenA = "kind=incremental\nこわれたA\n";
        private const string BrokenB = "kind=incremental\nこわれたB\n";

        /// <summary>テスト用の xorshift。</summary>
        private sealed class Rng
        {
            private uint _state;

            public Rng(int seed) => _state = ((uint)seed * 2_654_435_761u) | 1u;

            /// <summary>min 以上 max 未満。</summary>
            public int Range(int min, int max)
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                return min + (int)((_state >> 8) % (uint)(max - min));
            }
        }

        private enum Seen
        {
            None,
            Mine,
            Other,
            Bad,
            Gone,
            Locked,
        }

        /// <summary>規則を手で書き直した進行。施設は 1 種類（毎秒 1）だけを使う。</summary>
        private struct Rec
        {
            public decimal Balance;
            public decimal Total;
            public decimal Rem;
            public long Ticks;
            public long Offline;
            public long Clicks;
            public long Saved;
            public int Owned;

            public (decimal, decimal, decimal, long, long, long, (long, int)) Key => (Balance, Total, Rem, Ticks, Offline, Clicks, (Saved, Owned));

            public static Rec Of(IncrementalGame g) => new()
            {
                Balance = g.Balance,
                Total = g.TotalProduced,
                Rem = g.ProductionRemainder,
                Ticks = g.OnlineTicks,
                Offline = g.OfflineSeconds,
                Clicks = g.TotalClicks,
                Saved = g.LastSavedUtcSeconds,
                Owned = g.OwnedCount(0),
            };
        }

        private sealed class Model
        {
            public object? Disk; // null・壊れた文字列・Rec
            public bool ReadLocked;
            public bool WriteLocked;
            public long Now = T0;
            public Seen Seen;
            public object? SeenDisk;
            public ScreenState Screen = ScreenState.Title;
            public ScreenState From;
            public ConfirmKind Kind;
            public (Seen, object?) Target;
            public Rec? Game;
            public int SinceSave;
            public decimal Paid;

            public void Launch()
            {
                Screen = ScreenState.Title;
                Game = null;
                Seen = Seen.Mine;
                Look();
            }

            public void Look()
            {
                SeenDisk = null;
                if (ReadLocked) { Seen = Seen.Locked; }
                else if (Disk == null) { Seen = Seen is Seen.Locked or Seen.Bad or Seen.Gone ? Seen.Gone : Seen.None; }
                else
                {
                    SeenDisk = Disk;
                    Seen = Disk is string ? Seen.Bad : Seen == Seen.Mine ? Seen.Mine : Seen.Other;
                }
            }

            public void Start()
            {
                Look();
                if (Seen is Seen.None or Seen.Locked)
                {
                    Play(new Rec { Saved = Now });
                    Save(ConfirmKind.None);
                }
                else { Ask(ConfirmKind.StartNew); }
            }

            public void Continue()
            {
                Look();
                if (!(Seen is Seen.Mine or Seen.Other)) { return; }
                var rec = (Rec)Disk!;
                var elapsed = Math.Min(Now - rec.Saved, MaxOffline);
                var gain = 0m;
                if (elapsed > 0)
                {
                    if (WriteLocked) { return; }
                    gain = elapsed * rec.Owned;
                    rec.Balance += gain;
                    rec.Total += gain;
                    rec.Offline += elapsed;
                    rec.Saved = Now;
                    Disk = rec;
                }

                else if (Seen == Seen.Other)
                {
                    // 見つけたセーブの引き継ぎは、同じ中身を書けたときだけ
                    if (WriteLocked) { return; }
                }

                Seen = Seen.Mine;
                Paid = gain;
                Play(rec);
            }

            public void Save(ConfirmKind ask)
            {
                if (Seen != Seen.Mine) { Look(); }
                if (Seen is Seen.None or Seen.Mine)
                {
                    if (Put(Stamped())) { Commit(ask); }
                }
                else if (ask != ConfirmKind.None && Seen != Seen.Locked) { Ask(ask); }
            }

            public void Yes()
            {
                Screen = From;
                Look();
                if (Seen == Seen.Locked || Target.Item1 != Seen || !Equals(Target.Item2, Disk)) { return; }
                if (Kind == ConfirmKind.StartNew)
                {
                    var fresh = new Rec { Saved = Now };
                    if (Put(fresh)) { Play(fresh); }
                }
                else if (Put(Stamped())) { Commit(Kind); }
            }

            public void Tick()
            {
                var g = Game!.Value;
                g.Ticks++;
                var sum = g.Rem + g.Owned;
                var gain = sum >= 60m ? 1m : 0m; // 施設は 60 基より少ない
                g.Rem = sum - (gain * 60m);
                g.Balance += gain;
                g.Total += gain;
                Game = g;
                if (++SinceSave == 600)
                {
                    SinceSave = 0;
                    Save(ConfirmKind.None);
                }
            }

            private void Play(Rec rec)
            {
                Game = rec;
                SinceSave = 0;
                Screen = ScreenState.Playing;
            }

            private void Ask(ConfirmKind kind)
            {
                From = Screen;
                Screen = ScreenState.Confirm;
                Kind = kind;
                Target = (Seen, SeenDisk);
            }

            private Rec Stamped()
            {
                var g = Game!.Value;
                g.Saved = Math.Max(g.Saved, Now);
                return g;
            }

            private bool Put(Rec rec)
            {
                if (WriteLocked) { return false; }
                Disk = rec;
                Seen = Seen.Mine;
                return true;
            }

            private void Commit(ConfirmKind kind)
            {
                Game = Stamped();
                SinceSave = 0;
                if (kind == ConfirmKind.SaveAndReturnToTitle) { Leave(); }
            }

            public void Leave()
            {
                Game = null;
                Screen = ScreenState.Title;
                Look();
            }
        }

        [Test]
        public void MatchesTheModel() => Run(1_000);

        [Test]
        [Explicit("全件の照合。手で流す")]
        public void MatchesTheModel_Full() => Run(20_000);

        private static void Run(int seeds)
        {
            var config = IncrementalConfig.CreateDefault();
            config.MaxOfflineSeconds = MaxOffline;
            var rules = IncrementalRules.From(config);
            var (settled, asked, overwritten, held) = (0, 0, 0, 0);
            for (var seed = 1; seed <= seeds; seed++)
            {
                var rng = new Rng(seed);
                var store = new MemorySaveStore();
                var clock = new FakeClock(T0);
                var m = new Model();
                m.Launch();
                var flow = new IncrementalFlow(rules, store, clock);
                for (var step = 0; step < 60; step++)
                {
                    if (flow.Screen != ScreenState.Playing)
                    {
                        for (var i = 0; i < 4; i++) { flow.StepRealTime(0.25f); }
                    }

                    var diskBefore = m.Disk;
                    var op = rng.Range(0, 12);
                    if (op == 0)
                    {
                        var by = rng.Range(0, 5) switch { 0 => 0L, 1 => 1L, 2 => MaxOffline, 3 => MaxOffline + 1, _ => 60L };
                        clock.Advance(by);
                        m.Now += by;
                    }
                    else if (op == 1 && rng.Range(0, 2) == 0)
                    {
                        clock.Rewind(90);
                        m.Now -= 90;
                    }
                    else if (op == 2) { m.ReadLocked = rng.Range(0, 3) == 0; }
                    else if (op == 3) { m.WriteLocked = rng.Range(0, 3) == 0; }
                    else if (op == 4 && rng.Range(0, 2) == 0)
                    {
                        // 外からの差し替え
                        switch (rng.Range(0, 4))
                        {
                            case 0: store.Content = null; break;
                            case 1: store.Content = BrokenA; break;
                            case 2: store.Content = BrokenB; break;
                            default:
                                var other = new IncrementalGame(rules, clock.NowUtcSeconds);
                                for (var i = 0; i < 100 + rng.Range(0, 3); i++) { other.Click(out _); }
                                store.Content = IncrementalSaveCodec.Encode(other);
                                break;
                        }

                        m.Disk = store.Content is null or BrokenA or BrokenB ? store.Content : (object)Disk(rules, store.Content);
                    }
                    else if (op == 5 && rng.Range(0, 3) == 0)
                    {
                        store.ReadFailure = m.ReadLocked ? "読めません" : null;
                        store.WriteFailure = m.WriteLocked ? "書けません" : null;
                        flow = new IncrementalFlow(rules, store, clock);
                        m.Launch();
                    }
                    else
                    {
                        store.ReadFailure = m.ReadLocked ? "読めません" : null;
                        store.WriteFailure = m.WriteLocked ? "書けません" : null;
                        Act(flow, m, rng);
                    }

                    var at = $"seed={seed} step={step} op={op}";
                    Assert.That((flow.Screen, Look(flow)), Is.EqualTo((m.Screen, m.Seen)), at);
                    Assert.That(flow.Game == null, Is.EqualTo(m.Game == null), at);
                    if (flow.Game != null) { Assert.That(Rec.Of(flow.Game).Key, Is.EqualTo(m.Game!.Value.Key), at); }
                    if (m.Disk is Rec rec) { Assert.That(Disk(rules, store.Content).Key, Is.EqualTo(rec.Key), at); }
                    else { Assert.That(store.Content, Is.EqualTo(m.Disk), at); }
                    if (m.Paid > 0)
                    {
                        Assert.That(flow.LastOfflineResult!.Value.Produced, Is.EqualTo(m.Paid), at);
                        settled++;
                        m.Paid = 0;
                    }

                    if (m.Screen == ScreenState.Confirm) { asked++; }
                    if (m.Game != null && m.Seen is Seen.Other or Seen.Bad or Seen.Gone or Seen.Locked) { held++; }
                    if (op > 5 && diskBefore is string && m.Disk is Rec) { overwritten++; }
                }
            }

            // 乱択が、確かめたい場面を実際に通っている
            Assert.That(Math.Min(Math.Min(settled, asked), Math.Min(overwritten, held)), Is.GreaterThan(seeds / 20), $"{settled} {asked} {overwritten} {held}");
        }

        private static Rec Disk(IncrementalRules rules, string? content)
        {
            Assert.That(IncrementalSaveCodec.TryDecode(rules, content, out var game, out var error), Is.True, error?.Message);
            return Rec.Of(game!);
        }

        private static Seen Look(IncrementalFlow flow) => flow.SaveStatus switch
        {
            SaveSlotStatus.Missing => Seen.None,
            SaveSlotStatus.Valid => flow.FoundSave ? Seen.Other : Seen.Mine,
            SaveSlotStatus.Corrupted => Seen.Bad,
            SaveSlotStatus.Vanished => Seen.Gone,
            _ => Seen.Locked,
        };

        private static void Act(IncrementalFlow flow, Model m, Rng rng)
        {
            switch (m.Screen)
            {
                case ScreenState.Title:
                    if (rng.Range(0, 3) == 0)
                    {
                        flow.Apply(Intent.StartNew());
                        m.Start();
                    }
                    else
                    {
                        var kind = m.Seen is Seen.Mine or Seen.Other ? IntentKind.ContinueSave
                            : m.Seen == Seen.None ? IntentKind.StartNew
                            : IntentKind.RereadSave;
                        Assert.That(flow.DefaultTitleIntent.Kind, Is.EqualTo(kind));
                        flow.Apply(flow.DefaultTitleIntent);
                        if (kind == IntentKind.ContinueSave) { m.Continue(); }
                        else if (kind == IntentKind.StartNew) { m.Start(); }
                        else { m.Look(); }
                    }

                    break;

                case ScreenState.Confirm:
                    var yes = rng.Range(0, 2) == 0;
                    flow.Apply(yes ? Intent.ConfirmYes() : Intent.ConfirmNo());
                    if (yes) { m.Yes(); }
                    else { m.Screen = m.From; }
                    if (m.Kind == ConfirmKind.StartNew || m.Screen != ScreenState.Playing) { break; }

                    // 閉じた直後の選ぶ操作は捨てられ、時間だけが進む
                    var dropped = rng.Range(0, 3) switch { 0 => Intent.ManualSave(), 1 => Intent.Pause(), _ => Intent.BuyFacility(0) };
                    Assert.That(flow.Apply(dropped), Is.False);
                    flow.StepFixedTicks(60);
                    for (var i = 0; i < 60; i++) { m.Tick(); }
                    break;

                case ScreenState.Paused:
                    switch (rng.Range(0, 4))
                    {
                        case 0:
                            flow.Apply(Intent.Resume());
                            m.Screen = ScreenState.Playing;
                            break;
                        case 1:
                            flow.Apply(Intent.SaveAndReturnToTitle());
                            m.Save(ConfirmKind.SaveAndReturnToTitle);
                            break;
                        case 2:
                            flow.Apply(Intent.ReturnToTitle());
                            m.Leave();
                            break;
                        default:
                            flow.Apply(Intent.ManualSave());
                            m.Save(ConfirmKind.Save);
                            break;
                    }

                    break;

                default:
                    PlayOne(flow, m, rng);
                    break;
            }
        }

        private static void PlayOne(IncrementalFlow flow, Model m, Rng rng)
        {
            var g = m.Game!.Value;
            switch (rng.Range(0, 6))
            {
                case 0:
                    for (var i = 0; i < 20; i++) { flow.Apply(Intent.ClickProduce()); }
                    g.Balance += 20m;
                    g.Total += 20m;
                    g.Clicks += 20;
                    m.Game = g;
                    break;
                case 1:
                    var bought = flow.Apply(Intent.BuyFacility(0));
                    var cost = 15m;
                    for (var i = 0; i < g.Owned; i++) { cost = Math.Ceiling(cost * 115m / 100m); }
                    Assert.That(bought, Is.EqualTo(g.Balance >= cost));
                    if (!bought) { break; }
                    g.Balance -= cost;
                    g.Owned++;
                    m.Game = g;
                    m.Save(ConfirmKind.None);
                    break;
                case 2:
                    var ticks = 200 + rng.Range(0, 600);
                    flow.StepFixedTicks(ticks);
                    for (var i = 0; i < ticks; i++) { m.Tick(); }
                    break;
                case 3:
                    flow.Apply(Intent.ManualSave());
                    m.Save(ConfirmKind.Save);
                    break;
                case 4:
                    flow.Apply(Intent.AutoSave());
                    m.Save(ConfirmKind.None);
                    break;
                default:
                    flow.Apply(Intent.Pause());
                    m.Screen = ScreenState.Paused;
                    break;
            }
        }
    }
}
