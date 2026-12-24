using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>
    /// 操縦役。課題ごとに見本を編集入力で組み（組んだ機械が見本と全セルで一致するかを確かめる）、
    /// 実行して 3 課題を達成する。達成のたびの自動保存を、実際の保存領域から読み戻して照合する。
    /// </summary>
    public sealed class Pilot
    {
        private readonly ContraptionFlow _flow;
        private readonly ISaveStore _store;
        private readonly List<string> _failures = new();
        private int _builtFor = -1;
        private int _verifiedClears;

        public Pilot(ContraptionFlow flow, ISaveStore store)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            if (flow.Screen != FlowScreen.Title || flow.Existing != ExistingSave.Missing)
            {
                throw new InvalidOperationException("操縦役はセーブのないタイトルから始める。");
            }
        }

        public bool Done { get; private set; }

        /// <summary>今の課題の見本を組み終え、次の Step で実行する。</summary>
        public bool Built => _builtFor == _flow.Challenge;

        public IReadOnlyList<string> Failures => _failures;

        public void RunToEnd()
        {
            var guard = 0;
            while (!Done)
            {
                if (++guard > 60 * 600)
                {
                    _failures.Add("操縦が長すぎる");
                    Done = true;
                    break;
                }

                Step();
            }
        }

        /// <summary>
        /// 操縦を終えて（Done）結果の画面にいて、全課題を達成し、最後の保存が読み戻せることを確かめる。
        /// Done の前に呼ぶと失敗にする。
        /// </summary>
        public bool Finish()
        {
            if (!Done)
            {
                _failures.Add("操縦が終わっていない");
            }

            if (_flow.Screen != FlowScreen.Result)
            {
                _failures.Add($"結果の画面にいない（{_flow.Screen}）");
            }

            if (!_flow.AllCleared)
            {
                _failures.Add("全課題を達成していない");
            }

            if (_verifiedClears != _flow.Config.ChallengeCount)
            {
                _failures.Add($"達成ごとの保存を {_verifiedClears} 回しか照合していない");
            }

            VerifyStore(_flow.Challenge, "最後");
            return _failures.Count == 0;
        }

        public void Step()
        {
            switch (_flow.Screen)
            {
                case FlowScreen.Title:
                    Tap(FlowKey.Confirm);
                    Expect(_flow.Screen == FlowScreen.Edit, "編集に入らない");
                    break;
                case FlowScreen.Edit:
                    if (!Built)
                    {
                        Build();
                        break;
                    }

                    Tap(FlowKey.ToggleRun);
                    Expect(_flow.Screen == FlowScreen.Run, $"課題 {_flow.Challenge + 1} が実行できない");
                    if (_flow.Screen != FlowScreen.Run)
                    {
                        Done = true;
                    }

                    break;
                case FlowScreen.Run:
                    DriveTick();
                    var clears = Enumerable.Range(0, _flow.Config.ChallengeCount).Count(_flow.IsCleared);
                    if (clears > _verifiedClears)
                    {
                        // 達成した Tick の自動保存。保存する課題は、演出の待ちの後に移る課題。
                        _verifiedClears = clears;
                        Expect(_flow.GoalPending, "達成したのに演出の待ちに入らない");
                        VerifyStore(NextUncleared(), $"{clears} 課題目の達成");
                    }

                    break;
                case FlowScreen.Result:
                    Done = true;
                    break;
                default:
                    Tap(FlowKey.Back);
                    break;
            }
        }

        private void DriveTick()
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(time, FlowKey.Right, true, 90);
            _flow.StepOneTick();
            var after = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(after, FlowKey.Right, false, 90);
        }

        private void Build()
        {
            _builtFor = _flow.Challenge;
            var design = SampleDesigns.For(_flow.Challenge);
            for (var y = 0; y < Machine.Height; y++)
            {
                for (var x = 0; x < Machine.Width; x++)
                {
                    var part = design.At(x, y);
                    if (part == Part.Empty || _flow.Machine.At(x, y) == part)
                    {
                        continue;
                    }

                    Tap((FlowKey)((int)FlowKey.Digit1 + (int)part - 1));
                    var time = _flow.TimeOf(_flow.Tick) + 0.001;
                    _flow.CellClick(time, x, y, false);
                    _flow.StepOneTick();
                }
            }

            Expect(
                _flow.MachineBytes(_flow.Challenge).SequenceEqual(design.ToBytes()),
                $"課題 {_flow.Challenge + 1} の組んだ機械が見本と一致しない");
        }

        private int NextUncleared()
        {
            var count = _flow.Config.ChallengeCount;
            for (var i = 1; i <= count; i++)
            {
                var next = (_flow.Challenge + i) % count;
                if (!_flow.IsCleared(next))
                {
                    return next;
                }
            }

            return _flow.Challenge;
        }

        /// <summary>保存領域から読み戻し、全課題の機械の全セル・達成状況・課題・実行時間の合計を照合する。</summary>
        private void VerifyStore(int expectedChallenge, string when)
        {
            if (_store.TryRead(out var text, out var failure) != SaveReadStatus.Loaded)
            {
                _failures.Add($"{when}：保存を読めない（{failure}）");
                return;
            }

            if (!SaveCodec.TryDecode(
                    text, _flow.Config, out var machines, out var cleared, out var challenge,
                    out var runTicks, out var reason))
            {
                _failures.Add($"{when}：保存を解けない（{reason}）");
                return;
            }

            for (var i = 0; i < _flow.Config.ChallengeCount; i++)
            {
                Expect(
                    machines![i].ToBytes().SequenceEqual(_flow.MachineBytes(i)),
                    $"{when}：課題 {i + 1} の機械が保存と一致しない");
                Expect(cleared![i] == _flow.IsCleared(i), $"{when}：課題 {i + 1} の達成が保存と一致しない");
            }

            Expect(challenge == expectedChallenge, $"{when}：保存した課題 {challenge + 1} が {expectedChallenge + 1} でない");
            Expect(runTicks == _flow.TotalRunTicks, $"{when}：実行時間の合計 {runTicks} が {_flow.TotalRunTicks} でない");
        }

        private void Tap(FlowKey key)
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(time, key, true, (int)key + 1);
            _flow.Key(time, key, false, (int)key + 1);
            _flow.StepOneTick();
        }

        private void Expect(bool condition, string message)
        {
            if (!condition)
            {
                _failures.Add(message);
            }
        }
    }

    /// <summary>開始時点で解けるかを見る静的な前提検査。</summary>
    public static class Playability
    {
        public static List<string> Check(ContraptionConfig config)
        {
            var failures = new List<string>();
            for (var challenge = 0; challenge < config.ChallengeCount; challenge++)
            {
                var design = SampleDesigns.For(challenge);
                if (design.TotalCost() > Challenges.Budget(challenge))
                {
                    failures.Add($"課題 {challenge + 1} の見本が予算超過");
                }

                if (design.Unconnected().Count > 0)
                {
                    failures.Add($"課題 {challenge + 1} の見本に未接続部品");
                }
            }

            return failures;
        }
    }
}
