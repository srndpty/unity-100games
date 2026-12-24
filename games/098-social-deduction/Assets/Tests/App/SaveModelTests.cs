using System;
using System.Collections.Generic;
using System.Linq;
using Game.App;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 素朴な参照モデルとの照合。参加側を、乱択の対戦・受信・保存の操作で動かす。
    /// モデルは「ホストで決着した試合の並び」と「そのうち何試合目まで届いたか」と「書けていない勝者の並び」を持ち、毎回 1 つずつ数える。
    /// ホストは決着した試合しか送らないので、同じ試合のまま累計だけが増える受信は起きない（<see cref="NetRecordTests"/> で直接試す）。
    /// 製品の合算・TallySave・TallyRecovery・受信の差の計算は使わない。
    /// </summary>
    public sealed class SaveModelTests
    {
        private const int Max = 1000000;

        [Test]
        public void RandomOperationsMatchTheModel()
        {
            var seen = new HashSet<string>();
            for (var seed = 1; seed <= 400; seed++) { Run(seed, 60, seen); }
            foreach (var needed in new[]
            {
                "1 台", "接続", "再接続", "再戦", "タイトルへ", "決着の受信", "逃した試合", "同じ累計", "古いパケット", "前の接続", "タイトルで受信",
                "確認中に次の試合", "確認中に変化なし", "再試行", "読み直し", "つくりなおす", "やめる", "合算して復旧", "まとめて保存",
                "書き直さない復旧", "消失", "破損", "例外", "上限",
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
            for (var seed = 1000; seed < 11000; seed++) { Run(seed, 80, new HashSet<string>()); }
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

        private sealed class Packet
        {
            public byte[] Data = Array.Empty<byte>();
            public int Connection;
            public long Sequence;
            public int Match;
            public bool Finished;

            /// <summary>この接続で、送った時までに決着していた試合の数。</summary>
            public int Results;
        }

        private sealed class World
        {
            private readonly Random _random;
            private readonly HashSet<string> _seen;
            private readonly ProbeStore _store = new();
            private readonly Records _records = new();
            private readonly DeductionFlow _flow;

            // ホスト（製品のホストは使わない）
            private readonly List<string> _results = new();
            private readonly List<Packet> _packets = new();
            private FakeHost _host = new();
            private int _connection;
            private int _hostMatch;
            private bool _hostFinished;

            // 参加側がどうなっているはずか
            private FlowScreen _screen = FlowScreen.Title;
            private FlowScreen _askedFrom;
            private bool _online;
            private bool _waiting;
            private long _sequence;
            private int _match;
            private int _received;

            public World(Random random, HashSet<string> seen)
            {
                (_random, _seen) = (random, seen);
                _records.Put(random.Next(4) switch { 0 => "無い", 1 => "破損", _ => "正常" }, Some(), Some());
                _store.Memory.Content = _records.File;
                Lock(random.Next(3) == 0);
                _flow = SaveSteps.NewFlow(_store);
                _records.Load();
            }

            private int Some() => _random.Next(3) == 0 ? Max - _random.Next(4) : _random.Next(9);

            private void Lock(bool locked)
            {
                _records.ReadFails = locked;
                _store.Memory.ReadFailure = locked ? "ロック中" : null;
            }

            public void Compare(string message)
            {
                var (crew, impostor) = _records.Total();
                if (crew == Max || impostor == Max) { _seen.Add("上限"); }
                Assert.That(SaveSteps.Shown(_flow), Is.EqualTo((crew, impostor)), message);
                Assert.That((_flow.Screen, _flow.UsesUdp), Is.EqualTo((_screen, _online)), message);
                if (_online) { Assert.That(_flow.WaitingForMatch, Is.EqualTo(_waiting), message); }
                Assert.That(_flow.IsProtected, Is.EqualTo(_records.Protected), message);
                Assert.That(_flow.HasUnsaved, Is.EqualTo(_records.Unsaved.Count > 0), message);
                Assert.That(_store.Content, Is.EqualTo(_records.File), message);
                Assert.That((_store.WriteCalls, _store.DeleteCalls), Is.EqualTo((_records.Writes, 0)), message);
                if (_screen is not (FlowScreen.Title or FlowScreen.Result)) { return; }
                var items = _flow.CurrentItems;
                Assert.That(items.Contains(SaveSteps.Retry), Is.EqualTo(_records.Unsaved.Count > 0), message);
                Assert.That(items.Contains(SaveSteps.Remake), Is.EqualTo(_records.Known is "破損" or "消失"), message);
                Assert.That(
                    items.Contains(SaveSteps.Reread), Is.EqualTo(_records.Known == "失敗" && _records.Unsaved.Count == 0), message);
            }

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
                    case 3 when _records.Known is not ("正常" or "無い"):
                        _records.Put(_random.Next(3) switch { 0 => "無い", 1 => "破損", _ => "正常" }, Some(), Some());
                        _store.Memory.Content = _records.File;
                        return "外で変わる";
                    case 4 or 5:
                        return HostPlays();
                    case 6 or 7 or 8:
                        return Receive();
                    case 9 when _screen is FlowScreen.Title or FlowScreen.Result && _flow.CurrentItems.Contains(SaveSteps.Retry):
                        return Retry();
                    case 10 when _screen is FlowScreen.Title or FlowScreen.Result && _flow.CurrentItems.Contains(SaveSteps.Reread):
                        _seen.Add("読み直し");
                        SaveSteps.Choose(_flow, SaveSteps.Reread);
                        _records.LoadIfProtected();
                        return "読み直し";
                    case 11 or 12 when _screen == FlowScreen.RemakeConfirm:
                        return Answer();
                    case 11 or 12 when _screen is FlowScreen.Title or FlowScreen.Result && _flow.CurrentItems.Contains(SaveSteps.Remake):
                        _seen.Add(_records.Known);
                        SaveSteps.Choose(_flow, SaveSteps.Remake);
                        (_askedFrom, _screen) = (_screen, FlowScreen.RemakeConfirm);
                        return "確認";
                    default:
                        return Move();
                }
            }

            /// <summary>画面を移る。タイトルからは 1 台の対戦か接続、結果からは再戦かタイトル。</summary>
            private string Move()
            {
                switch (_screen)
                {
                    case FlowScreen.Title when _random.Next(3) == 0:
                        _seen.Add("1 台");
                        var crew = _random.Next(2) == 0;
                        Try(() => Rethrow(SaveSteps.Win(_flow, crew)));
                        _records.Add(new[] { crew ? "クルー" : "妨害者" });
                        SaveSteps.Choose(_flow, SaveSteps.ToTitle);
                        return "1 台：" + crew;
                    case FlowScreen.Title:
                        _seen.Add(_connection == 0 ? "接続" : "再接続");
                        _flow.TakeOutgoing();
                        SaveSteps.Begin(_flow, MatchMode.Guest);
                        _host = FakeHost.Of(_flow);
                        _connection++;
                        _hostMatch++;
                        _results.Clear();
                        _hostFinished = false;
                        (_online, _waiting, _screen, _sequence, _received, _match) = (true, true, FlowScreen.Play, 0, 0, 0);
                        return "接続";
                    case FlowScreen.Result when _random.Next(2) == 0:
                        _seen.Add("再戦");
                        SaveSteps.Begin(_flow);
                        (_screen, _waiting) = (FlowScreen.Play, true);
                        return "再戦";
                    case FlowScreen.Result:
                        SaveSteps.Choose(_flow, SaveSteps.ToTitle);
                        break;
                    case FlowScreen.Play when _random.Next(3) == 0:
                        SaveSteps.Tap(_flow, FlowKey.Back);
                        SaveSteps.Choose(_flow, SaveSteps.ToTitle);
                        break;
                    default:
                        return "なし";
                }

                _seen.Add("タイトルへ");
                (_screen, _online) = (FlowScreen.Title, false);
                return "タイトルへ";
            }

            /// <summary>ホストの試合が進み、画面を 1 つ送る。届くとは限らない。</summary>
            private string HostPlays()
            {
                if (_connection == 0) { return "なし"; }
                if (_hostFinished && _random.Next(2) == 0)
                {
                    // 次の試合が始まるまで、同じ結果を送り直す
                }
                else if (_hostFinished)
                {
                    _hostFinished = false;
                    _hostMatch++;
                    _host.NextMatch();
                }
                else if (_random.Next(3) > 0)
                {
                    _hostFinished = true;
                    _results.Add(_random.Next(2) == 0 ? "クルー" : "妨害者");
                }

                _host.Crew = _results.Count(winner => winner == "クルー");
                _host.Impostor = _results.Count(winner => winner == "妨害者");
                _packets.Add(new Packet
                {
                    Data = _host.Next(_hostFinished ? _results[^1] == "クルー" : null),
                    Connection = _connection,
                    Sequence = _host.Sequence,
                    Match = _hostMatch,
                    Finished = _hostFinished,
                    Results = _results.Count,
                });
                return "ホスト " + (_hostFinished ? "決着" : "試合") + _hostMatch;
            }

            /// <summary>送られたどれかが届く。新しいものが多いが、遅れたもの・二度目・前の接続のものも混ざる。</summary>
            private string Receive()
            {
                if (_packets.Count == 0) { return "なし"; }
                var packet = _packets[_random.Next(3) > 0 ? _packets.Count - 1 : _random.Next(_packets.Count)];
                var accepted = false;
                Try(() => accepted = _flow.ReceivePacket(packet.Data), () => accepted = true);
                var expected = _online && packet.Connection == _connection && packet.Sequence > _sequence;
                Assert.That(accepted, Is.EqualTo(expected), "受け付けたか");
                if (!_online) { _seen.Add("タイトルで受信"); }
                else if (packet.Connection != _connection) { _seen.Add("前の接続"); }
                else if (!expected) { _seen.Add("古いパケット"); }
                if (!expected) { return "届くが断る"; }

                _sequence = packet.Sequence;
                var won = _results.GetRange(_received, packet.Results - _received);
                _received = packet.Results;
                var asking = _screen == FlowScreen.RemakeConfirm;
                if (asking) { _seen.Add(packet.Match != _match ? "確認中に次の試合" : "確認中に変化なし"); }
                if (won.Count == 0) { _seen.Add("同じ累計"); }
                if (won.Count > (packet.Finished ? 1 : 0)) { _seen.Add("逃した試合"); }
                if (packet.Match != _match)
                {
                    (_match, _waiting, _screen) = (packet.Match, false, FlowScreen.Play);
                }

                if (!_waiting && packet.Finished && _screen == FlowScreen.Play)
                {
                    _seen.Add("決着の受信");
                    _screen = FlowScreen.Result;
                }

                _records.Add(won);
                return $"届く {packet.Match}{(packet.Finished ? "決着" : "")}＋{won.Count}";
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

            private void Try(Action action, Action? thrown = null)
            {
                if (SaveSteps.Catch(action) != null)
                {
                    _seen.Add("例外");
                    thrown?.Invoke();
                }
            }

            private static void Rethrow(Exception? error)
            {
                if (error != null) { throw error; }
            }
        }

        /// <summary>保存の仕様をそのまま書いたもの。読めた分と、書けたと確かめていない勝者の並び。</summary>
        private sealed class Records
        {
            public string? File;
            public bool ReadFails;
            public bool WriteFails;
            public bool Throws;
            public int Writes;
            public string Known = "";
            public readonly List<string> Unsaved = new();
            private (int Crew, int Impostor) _file;
            private (int Crew, int Impostor) _read;

            public bool Protected => Known is "失敗" or "破損" or "消失";

            public (int Crew, int Impostor) Total()
            {
                var (crew, impostor) = _read;
                foreach (var winner in Unsaved)
                {
                    if (winner == "クルー" && crew < Max) { crew++; }
                    if (winner == "妨害者" && impostor < Max) { impostor++; }
                }

                return (crew, impostor);
            }

            public void Put(string state, int crew, int impostor)
            {
                _file = (crew, impostor);
                File = state switch { "無い" => null, "破損" => SaveSteps.Broken, _ => SaveSteps.Saved(crew, impostor) };
            }

            public void Load()
            {
                if (ReadFails) { Known = "失敗"; }
                else if (File == null) { Known = Protected ? "消失" : "無い"; }
                else if (File == SaveSteps.Broken) { Known = "破損"; }
                else { (Known, _read) = ("正常", _file); }
            }

            public void LoadIfProtected()
            {
                if (Protected) { Load(); }
            }

            public void Add(IReadOnlyCollection<string> winners)
            {
                if (winners.Count == 0) { return; }
                Unsaved.AddRange(winners);
                Save(false);
            }

            public void Save(bool confirmed)
            {
                LoadIfProtected();
                if (Known == "失敗" || (Protected && !confirmed)) { return; }
                Writes++;
                if (WriteFails || Throws) { return; }
                _read = Total();
                Put("正常", _read.Crew, _read.Impostor);
                Known = "正常";
                Unsaved.Clear();
            }
        }
    }
}
