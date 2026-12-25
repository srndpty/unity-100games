using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 素朴な参照モデルとの照合。対戦・失敗した対戦・遅れたパケット・保存の操作を、乱択の順に行う。
    /// モデルは「読めた記録」と「書けたと確かめていない勝敗の並び」を持ち、毎回 1 つずつ数える。
    /// 製品の合算・TallySave・TallyRecovery は使わない。
    /// </summary>
    public sealed class SaveModelTests
    {
        private const int Max = 1000000;

        [Test]
        public void RandomOperationsMatchTheModel()
        {
            var seen = new HashSet<string>();
            for (var seed = 1; seed <= 400; seed++) { Run(seed, 50, seen); }
            foreach (var needed in new[]
            {
                "ホスト", "参加", "再戦", "タイトルへ", "失敗した対戦", "遅れたパケット", "確認中のパケット", "再試行", "読み直し", "つくりなおす", "やめる",
                "合算して復旧", "まとめて保存", "書き直さない復旧", "設定の復旧", "既定の設定で作る", "消失", "破損", "例外", "上限",
            })
            {
                Assert.That(seen, Has.Member(needed), "この組は一度も起きなかった");
            }
        }

        /// <summary>時間をかけた照合。名前を指定したときだけ動く。</summary>
        [Test]
        [Explicit]
        public void ManyRandomOperationsMatchTheModel()
        {
            for (var seed = 1000; seed < 4000; seed++) { Run(seed, 60, new HashSet<string>()); }
        }

        private static void Run(int seed, int steps, HashSet<string> seen)
        {
            var random = new Random(seed);
            var world = new World(random, seen);
            var log = new List<string>();
            for (var step = 0; step < steps; step++)
            {
                log.Add(world.Operate());
                world.Compare($"シード {seed}：{string.Join("→", log)}");
            }
        }

        private sealed class World
        {
            private readonly Random _random;
            private readonly HashSet<string> _seen;
            private readonly ProbeStore _store = new();
            private readonly Records _records;
            private readonly RallyFlow _flow;
            private readonly List<byte[]> _late = new();
            private FlowScreen _screen = FlowScreen.Title;
            private FlowScreen _askedFrom;

            public World(Random random, HashSet<string> seen)
            {
                (_random, _seen) = (random, seen);
                _records = new Records(seen);
                Put(random.Next(4) switch { 0 => "無い", 1 => "破損", _ => "正常" });
                Lock(random.Next(3) == 0);
                _flow = SaveSteps.NewFlow(_store);
                _records.Load();
            }

            private int Some() => _random.Next(3) == 0 ? Max - _random.Next(4) : _random.Next(9);

            private void Put(string state)
            {
                var link = _random.Next(4) switch
                {
                    0 => (0, 0, 0, 0),
                    1 => (120, 60, 1000, 1000),
                    _ => (_random.Next(121), _random.Next(61), _random.Next(1001), _random.Next(1001)),
                };
                _records.Put(state, Some(), Some(), link);
                _store.Memory.Content = _records.File;
            }

            private void Lock(bool locked)
            {
                _records.ReadFails = locked;
                _store.Memory.ReadFailure = locked ? "ロック中" : null;
            }

            public void Compare(string message)
            {
                var (wins, losses) = _records.Total();
                if (wins == Max || losses == Max) { _seen.Add("上限"); }
                Assert.That(SaveSteps.Shown(_flow), Is.EqualTo((wins, losses)), message);
                Assert.That(SaveSteps.Link(_flow), Is.EqualTo(_records.Link), message);
                Assert.That(_flow.Screen, Is.EqualTo(_screen), message);
                Assert.That(_flow.IsProtected, Is.EqualTo(_records.Protected), message);
                Assert.That(_flow.HasUnsaved, Is.EqualTo(_records.Unsaved.Count > 0), message);
                Assert.That(_store.Content, Is.EqualTo(_records.File), message);
                Assert.That((_store.WriteCalls, _store.DeleteCalls), Is.EqualTo((_records.Writes, 0)), message);
                if (!HasSaveMenu) { return; }
                var items = _flow.CurrentItems;
                Assert.That(items.Contains(SaveSteps.Retry), Is.EqualTo(_records.Unsaved.Count > 0), message);
                Assert.That(items.Contains(SaveSteps.Remake), Is.EqualTo(_records.Known is "破損" or "消失"), message);
                Assert.That(
                    items.Contains(SaveSteps.Reread), Is.EqualTo(_records.Known == "失敗" && _records.Unsaved.Count == 0), message);
            }

            private bool HasSaveMenu => _screen is FlowScreen.Title or FlowScreen.Result;

            private bool Offers(string item) => HasSaveMenu && _flow.CurrentItems.Contains(item);

            public string Operate()
            {
                switch (_random.Next(16))
                {
                    case 0:
                        Lock(!_records.ReadFails);
                        return "読み込み " + !_records.ReadFails;
                    case 1:
                        _records.WriteFails = !_records.WriteFails;
                        _store.Memory.WriteFailure = _records.WriteFails ? "書き込み不可" : null;
                        return "書き込み " + !_records.WriteFails;
                    case 2:
                        _records.Throws = !_records.Throws;
                        _store.WriteThrows = _records.Throws;
                        return "例外 " + _records.Throws;
                    case 3 when _records.Protected:
                    case 8 or 9 when _records.Protected && _screen == FlowScreen.RemakeConfirm:
                        Put(_random.Next(3) switch { 0 => "無い", 1 => "破損", _ => "正常" });
                        return "外で変わる";
                    case 4 or 5 when _late.Count > 0:
                        return Late();
                    case 6 or 7 when Offers(SaveSteps.Retry):
                        return Retry();
                    case 8 or 9 when Offers(SaveSteps.Reread):
                        _seen.Add("読み直し");
                        SaveSteps.Choose(_flow, SaveSteps.Reread);
                        _records.LoadIfProtected();
                        return "読み直し";
                    case 10 or 11 when Offers(SaveSteps.Remake):
                        _seen.Add(_records.Known);
                        SaveSteps.Choose(_flow, SaveSteps.Remake);
                        (_askedFrom, _screen) = (_screen, FlowScreen.RemakeConfirm);
                        return "確認";
                    case > 7 when _screen == FlowScreen.RemakeConfirm:
                        return Answer();
                    case 12 or 13 or 14 when _screen != FlowScreen.RemakeConfirm:
                        return Match();
                    case 15 when _screen is FlowScreen.Result or FlowScreen.SyncFailed:
                        _seen.Add("タイトルへ");
                        SaveSteps.Choose(_flow, SaveSteps.ToTitle);
                        _screen = FlowScreen.Title;
                        return "タイトルへ";
                    default:
                        return "なし";
                }
            }

            /// <summary>1 試合する。4 回に 1 回は、決着しうる長さになる前に通信が切れ、数えない。</summary>
            private string Match()
            {
                var mode = _random.Next(2) == 0 ? MatchMode.Host : MatchMode.Guest;
                if (_screen != FlowScreen.Title) { _seen.Add("再戦"); }
                SaveSteps.Begin(_flow, mode);
                _seen.Add(_flow.Mode == MatchMode.Host ? "ホスト" : "参加");
                var peer = SaveSteps.NewFlow(new MemorySaveStore());
                SaveSteps.Begin(peer, _flow.Mode == MatchMode.Host ? MatchMode.Guest : MatchMode.Host);
                if (_random.Next(4) == 0)
                {
                    _seen.Add("失敗した対戦");
                    for (var i = _random.Next(60); i > 0; i--)
                    {
                        SaveSteps.Exchange(peer, _flow);
                        SaveSteps.Exchange(_flow, peer);
                        _flow.StepOneTick();
                        peer.StepOneTick();
                    }

                    _flow.FailTransport("切れた");
                    _screen = FlowScreen.SyncFailed;
                    return "失敗した対戦";
                }

                var won = _random.Next(2) == 0;
                if (SaveSteps.Play(_flow, peer, won) != null) { _seen.Add("例外"); }
                _screen = FlowScreen.Result;
                _records.Unsaved.Add(won);
                _records.Save(false);
                peer.StepOneTick();
                _late.AddRange(peer.TakeOutgoing());
                return won ? "勝ち" : "負け";
            }

            /// <summary>終わった試合の最終パケットが、今の画面に届く。</summary>
            private string Late()
            {
                _seen.Add(_screen == FlowScreen.RemakeConfirm ? "確認中のパケット" : "遅れたパケット");
                foreach (var packet in _late) { _flow.ReceivePacket(packet, out _); }
                for (var i = 0; i < 3; i++) { _flow.StepOneTick(); }
                return "遅れたパケット";
            }

            private string Retry()
            {
                _seen.Add("再試行");
                var (was, many) = (_records.Protected, _records.Unsaved.Count > 1);
                Try(() => SaveSteps.Choose(_flow, SaveSteps.Retry));
                _records.Save(false);
                if (_records.Unsaved.Count == 0)
                {
                    if (was) { _seen.Add("合算して復旧"); }
                    if (many) { _seen.Add("まとめて保存"); }
                }

                return "再試行";
            }

            private string Answer()
            {
                _screen = _askedFrom;
                if (_random.Next(3) == 0)
                {
                    _seen.Add("やめる");
                    SaveSteps.Choose(_flow, SaveSteps.Cancel);
                    return "やめる";
                }

                _seen.Add("つくりなおす");
                Try(() => SaveSteps.Choose(_flow, SaveSteps.RemakeYes));
                _records.LoadIfProtected();
                if (_records.Known == "正常" && _records.Unsaved.Count == 0) { _seen.Add("書き直さない復旧"); }
                else if (_records.Known != "失敗" || _records.Unsaved.Count > 0) { _records.Save(true); }
                return "つくりなおす";
            }

            private void Try(Action action)
            {
                if (SaveSteps.Catch(action) != null) { _seen.Add("例外"); }
            }
        }

        /// <summary>保存の仕様をそのまま書いたもの。</summary>
        private sealed class Records
        {
            private readonly HashSet<string> _seen;
            public string? File;
            public bool ReadFails;
            public bool WriteFails;
            public bool Throws;
            public int Writes;
            public string Known = "";
            public readonly List<bool> Unsaved = new();
            private (int Wins, int Losses) _file;
            private (int Delay, int Jitter, int Loss, int Reorder) _fileLink;
            private (int Wins, int Losses) _read;

            public Records(HashSet<string> seen) => _seen = seen;

            /// <summary>読めた設定。読めたことがなければ既定値。</summary>
            public (int Delay, int Jitter, int Loss, int Reorder) Link { get; private set; } = SaveSteps.Default;

            public bool Protected => Known is "失敗" or "破損" or "消失";

            public (int Wins, int Losses) Total()
            {
                var (wins, losses) = _read;
                foreach (var won in Unsaved)
                {
                    if (won && wins < Max) { wins++; }
                    if (!won && losses < Max) { losses++; }
                }

                return (wins, losses);
            }

            public void Put(string state, int wins, int losses, (int Delay, int Jitter, int Loss, int Reorder) link)
            {
                (_file, _fileLink) = ((wins, losses), link);
                File = state switch { "無い" => null, "破損" => SaveSteps.Broken, _ => SaveSteps.Saved(wins, losses, link) };
            }

            public void Load()
            {
                if (ReadFails) { Known = "失敗"; }
                else if (File == null) { Known = Protected ? "消失" : "無い"; }
                else if (File == SaveSteps.Broken) { Known = "破損"; }
                else
                {
                    if (Protected) { _seen.Add("設定の復旧"); }
                    (Known, _read, Link) = ("正常", _file, _fileLink);
                }
            }

            public void LoadIfProtected()
            {
                if (Protected) { Load(); }
            }

            public void Save(bool confirmed)
            {
                LoadIfProtected();
                if (Known == "失敗" || (Protected && !confirmed)) { return; }
                Writes++;
                if (WriteFails || Throws) { return; }
                if (Known != "正常") { _seen.Add("既定の設定で作る"); }
                _read = Total();
                Put("正常", _read.Wins, _read.Losses, Link);
                Known = "正常";
                Unsaved.Clear();
            }
        }
    }
}
