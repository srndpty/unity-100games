using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace SaveText.Tests
{
    /// <summary>
    /// 乱択の操作列で TallySave と参照モデルを 1 操作ごとに比べる。
    /// モデルは試合の一覧をそのまま持ち、期待値を毎回数え直す（製品の合算・差分の持ち方を使わない）。
    /// </summary>
    public sealed class TallyModelTests
    {
        private const int Steps = 30;

        [Test]
        public void T05_MatchesTheModel() => Run(1000);

        /// <summary>全件（20,000 シード）。手順は README。</summary>
        [Test]
        [Explicit("全件の照合。パッケージを変えたときに実行する")]
        public void T05_MatchesTheModel_Full() => Run(20000);

        [Test]
        public void T05_SameSeed_GivesTheSameOperations() =>
            Assert.That(new Session(12345).Play(), Is.EqualTo(new Session(12345).Play()));

        private static void Run(int seeds)
        {
            var seen = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int seed = 0; seed < seeds; seed++)
            {
                var session = new Session(seed);
                session.Play();
                foreach (var pair in session.Seen)
                {
                    seen.TryGetValue(pair.Key, out var n);
                    seen[pair.Key] = n + pair.Value;
                }
            }

            var text = new StringBuilder($"{seeds} シード × {Steps} 操作:");
            foreach (var pair in seen) { text.Append(' ').Append(pair.Key).Append('=').Append(pair.Value); }
            TestContext.WriteLine(text.ToString());
            foreach (var key in new[]
            {
                "Record-Saved", "Record-Failed", "Record-Blocked", "Save-Saved", "Save-Failed", "Save-Blocked",
                "Remake-Saved", "Remake-Failed", "Remake-Blocked", "作り直し", "読めて合算", "消失", "破損", "復元", "再起動",
                "Reload-読まない", "Reload-Valid", "Reload-Unreadable", "Reload-Rejected", "Reload-Vanished",
                "RemakeUnlessRestored-Saved", "RemakeUnlessRestored-Failed", "RemakeUnlessRestored-Blocked", "戻ったので書かない",
            })
            {
                Assert.That(seen.ContainsKey(key), Is.True, $"「{key}」が一度も起きていない");
            }
        }

        private sealed class Session
        {
            private readonly int _seed;
            private readonly StringBuilder _log = new();
            private readonly ProbeStore _store = new();
            private uint _random;
            private TallySave<BestTime> _tally;

            // モデル：試合ごとの (タイム) の一覧。回数は要素の数、最短は走査で求める
            private List<int>? _file;
            private bool _corrupt;
            private List<int> _known = new();
            private List<int> _pending = new();
            private ExistingSave _existing = ExistingSave.Unread;

            public Session(int seed)
            {
                _seed = seed;
                _random = unchecked(((uint)seed + 1) * 2654435761u) | 1u;
                if (Next(2) == 0)
                {
                    _file = new List<int>();
                    for (int i = Next(6); i >= 0; i--) { _file.Add(1 + Next(99)); }
                    _corrupt = Next(4) == 0;
                }

                if (Next(3) == 0) { _store.ReadFailure = "読めない"; }
                Sync();
                _tally = Open();
                Compare("起動");
            }

            public Dictionary<string, int> Seen { get; } = new();

            public string Play()
            {
                for (int i = 0; i < Steps; i++) { Step(); }
                return _log.ToString();
            }

            private void Step()
            {
                switch (Next(16))
                {
                    case 0:
                        _store.ReadFailure = _store.ReadFailure == null ? "読めない" : null;
                        Compare("読み込みの失敗を切替");
                        break;
                    case 1:
                        _store.WriteFailure = _store.WriteFailure == null ? "書けない" : null;
                        Compare("書き込みの失敗を切替");
                        break;
                    case 2:
                        if (Writable || _file == null) { break; }
                        _file = null;
                        _corrupt = false;
                        Sync();
                        Mark("消失");
                        Compare("消失");
                        break;
                    case 3:
                        // 単一ライターが前提なので、読めた後のファイルを外から変えるのは対象外
                        if (Writable || _file == null) { break; }
                        _corrupt = !_corrupt;
                        Sync();
                        Mark(_corrupt ? "破損" : "復元");
                        Compare(_corrupt ? "破損" : "復元");
                        break;
                    case 4:
                        _tally = Open();
                        Mark("再起動");
                        Compare("再起動");
                        break;
                    case 5:
                    case 6:
                        Check("Remake", _tally.RemakeConfirmed(), remake: true);
                        break;
                    case 14:
                    case 15:
                        CheckRemakeUnlessRestored();
                        break;
                    case 7:
                    case 8:
                    case 9:
                        var time = 1 + Next(99);
                        _pending.Add(time);
                        Check("Record", _tally.Record(new BestTime(time, 1)), remake: false);
                        break;
                    case 10:
                    case 11:
                        CheckReload();
                        break;
                    default:
                        Check("Save", _tally.Save(), remake: false);
                        break;
                }
            }

            private bool Writable => _existing == ExistingSave.Missing || _existing == ExistingSave.Valid;

            private TallySave<BestTime> Open()
            {
                _known = new List<int>();
                _pending = new List<int>();
                _existing = ExistingSave.Unread;
                ReadModel();
                return new TallySave<BestTime>(_store, BestTime.Empty, BestTime.Encode, BestTime.Decode, BestTime.Merge);
            }

            private void ReadModel()
            {
                if (_store.ReadFailure != null) { _existing = ExistingSave.Unreadable; }
                else if (_file == null) { _existing = _existing == ExistingSave.Unread ? ExistingSave.Missing : ExistingSave.Vanished; }
                else if (_corrupt) { _existing = ExistingSave.Rejected; }
                else
                {
                    if (_existing != ExistingSave.Unread) { Mark("読めて合算"); }
                    _existing = ExistingSave.Valid;
                    _known = new List<int>(_file);
                }
            }

            private void Check(string operation, SaveWriteResult result, bool remake)
            {
                if (!Writable) { ReadModel(); }
                var replace = remake && (_existing == ExistingSave.Rejected || _existing == ExistingSave.Vanished);
                var expected = !Writable && !replace ? SaveWriteStatus.Blocked
                    : _store.WriteFailure != null ? SaveWriteStatus.Failed
                    : SaveWriteStatus.Saved;
                if (expected == SaveWriteStatus.Saved)
                {
                    if (replace) { Mark("作り直し"); }
                    _known.AddRange(_pending);
                    _pending = new List<int>();
                    _file = new List<int>(_known);
                    _corrupt = false;
                    _existing = ExistingSave.Valid;
                }

                Mark(operation + "-" + expected);
                Compare(operation);
                Equal(result.Status, expected, "結果");
                Equal(result.Reason.Length == 0, expected == SaveWriteStatus.Saved, "理由の有無");
            }

            /// <summary>読めていて足す試合もなければ何もしない。ほかは RemakeConfirmed と同じ。</summary>
            private void CheckRemakeUnlessRestored()
            {
                var writes = _store.WriteCalls;
                var result = _tally.RemakeUnlessRestored();
                var reads = !Writable;
                if (reads) { ReadModel(); }
                if (!Writable || _pending.Count > 0)
                {
                    // 読み直しは済んだので、モデルにもう一度読ませても同じ状態になる
                    Check("RemakeUnlessRestored", result, remake: true);
                    return;
                }

                if (reads) { Mark("戻ったので書かない"); }
                Compare("RemakeUnlessRestored");
                Equal(result.Status, SaveWriteStatus.NotAttempted, "結果");
                Equal(_store.WriteCalls, writes, "書き込みの回数");
            }

            /// <summary>読み直しは、書けるときでも書かず、未保存の分もそのまま残す。</summary>
            private void CheckReload()
            {
                var reads = !Writable;
                if (reads) { ReadModel(); }
                var (writes, deletes) = (_store.WriteCalls, _store.DeleteCalls);
                var result = _tally.ReloadIfProtected();
                Mark("Reload-" + (reads ? _existing.ToString() : "読まない"));
                Compare("Reload");
                Equal(result, _existing, "読み直しの結果");
                Equal(_store.WriteCalls, writes, "書き込みの回数");
                Equal(_store.DeleteCalls, deletes, "削除の回数");
            }

            private void Compare(string operation)
            {
                _log.Append(operation).Append(" → ").Append(_existing).Append(' ').Append(_known.Count).Append('+').Append(_pending.Count).Append('\n');
                var all = new List<int>(_known);
                all.AddRange(_pending);
                Equal(_tally.Total, Tally(all), "累計");
                Equal(_tally.HasUnsaved, _pending.Count > 0, "未保存の印");
                Equal(_tally.Unsaved, Tally(_pending), "未保存の分");
                Equal(_tally.Existing, _existing, "既存データの状態");
                Equal(_tally.CanRemake, _existing == ExistingSave.Rejected || _existing == ExistingSave.Vanished, "作り直せるか");
                Equal(_store.Content ?? "（なし）", FileText() ?? "（なし）", "ファイル");
            }

            private void Sync() => _store.Content = FileText();

            private string? FileText() => _file == null ? null : _corrupt ? "壊れている" : BestTime.Encode(Tally(_file));

            private static BestTime Tally(List<int> plays)
            {
                var best = int.MaxValue;
                foreach (var time in plays)
                {
                    if (time < best) { best = time; }
                }

                return new BestTime(best, plays.Count);
            }

            private void Equal<TValue>(TValue actual, TValue expected, string what)
            {
                if (EqualityComparer<TValue>.Default.Equals(actual, expected)) { return; }
                Assert.Fail($"seed {_seed}：{what} が {actual}（期待 {expected}）\n操作列:\n{_log}");
            }

            private void Mark(string key)
            {
                Seen.TryGetValue(key, out var n);
                Seen[key] = n + 1;
            }

            // System.Random は Mono と .NET で系列が一致する保証がない
            private int Next(int bound)
            {
                _random ^= _random << 13;
                _random ^= _random >> 17;
                _random ^= _random << 5;
                return (int)((_random >> 4) % (uint)bound);
            }
        }
    }
}
