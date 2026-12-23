using System;
using System.Collections.Generic;
using Game.Core;
using SaveText;

namespace Game.App
{
    /// <summary>
    /// 操縦役。Flow の入力経路だけで目標 3 件を達成し、保存・再読込まで通す。
    /// 送った操作は事後条件で照合し、効かなかったら失敗に数える（091 の教訓）。
    /// </summary>
    public sealed class Pilot
    {
        public enum PilotPhase
        {
            StartNewWorld,
            PoolWater,
            BurnWood,
            PileSand,
            WaitResult,
            ContinueAndSave,
            Done,
        }

        private readonly SandFlow _flow;
        private readonly List<string> _failures = new();
        private readonly long _startTick;
        private int _phaseTicks;
        private long _recordsAtSave;
        private long _steps;
        private int _pendingPaints;
        private Material? _pendingSelect;

        public Pilot(SandFlow flow)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            if (flow.Screen != FlowScreen.Title || flow.Existing != ExistingSave.Missing)
            {
                throw new InvalidOperationException("操縦役はセーブのないタイトルから始める。");
            }

            _startTick = flow.Tick;
        }

        public PilotPhase Phase { get; private set; } = PilotPhase.StartNewWorld;

        public bool Done => Phase == PilotPhase.Done;

        public IReadOnlyList<string> Failures => _failures;

        public void RunToEnd()
        {
            var guard = 0;
            while (!Done)
            {
                if (++guard > 60 * 300)
                {
                    _failures.Add("操縦が長すぎる");
                    Phase = PilotPhase.Done;
                    break;
                }

                Step();
            }
        }

        /// <summary>
        /// 最後まで操縦して、目標を達成し、Flow の Tick を操縦役だけが進めたか。
        /// 途中（目標を達成しただけで、結果・保存・再読込の前）で呼んでも失敗にする。
        /// </summary>
        public bool Finish()
        {
            if (!Done)
            {
                _failures.Add("操縦が完了していない");
            }

            if (_flow.Tick - _startTick != _steps)
            {
                _failures.Add($"操縦役の外で Tick が進んだ（操縦 {_steps}・Flow {_flow.Tick - _startTick}）");
            }

            if (_flow.Run == null)
            {
                _failures.Add("世界がない");
            }
            else if (!_flow.Run.Goal.All)
            {
                _failures.Add("目標が未達成");
            }

            return _failures.Count == 0;
        }

        public void Step()
        {
            _phaseTicks++;
            switch (Phase)
            {
                case PilotPhase.StartNewWorld:
                    Tap(FlowKey.Confirm);
                    if (_flow.Screen != FlowScreen.Play)
                    {
                        Fail("新しい世界が始まらない");
                        Next(PilotPhase.Done);
                        break;
                    }

                    Next(PilotPhase.PoolWater);
                    break;
                case PilotPhase.PoolWater:
                    PoolWater();
                    break;
                case PilotPhase.BurnWood:
                    BurnWood();
                    break;
                case PilotPhase.PileSand:
                    PileSand();
                    break;
                case PilotPhase.WaitResult:
                    if (_flow.Screen == FlowScreen.Result)
                    {
                        // セーブのないタイトルから始めたので、ここで保存があれば達成時の自動保存が成功した。
                        // 後の手動保存で上書きされる前に確かめる。
                        Expect(_flow.HasSave, "達成時の自動保存がない");
                        Next(PilotPhase.ContinueAndSave);
                    }
                    else if (_phaseTicks > 600)
                    {
                        Fail("結果画面に進まない");
                        Next(PilotPhase.ContinueAndSave);
                    }
                    else
                    {
                        StepAndCheck();
                    }

                    break;
                case PilotPhase.ContinueAndSave:
                    ContinueAndSave();
                    break;
                case PilotPhase.Done:
                    break;
            }
        }

        private void PoolWater()
        {
            var run = _flow.Run!;
            if (run.Goal.WaterPooled)
            {
                ReleasePointer();
                Next(PilotPhase.BurnWood);
                return;
            }

            if (_phaseTicks > 60 * 60)
            {
                Fail("水がたまらない");
                Next(PilotPhase.BurnWood);
                return;
            }

            // 水の器の上から水を注ぐ。器の位置は既存の水の重心から探す。
            Select(Material.Water);
            var (x, y) = FindMaterialCenter(Material.Water);
            var top = Math.Min(y + 30, SandWorld.Height - 1);
            if (_flow.Run!.World.At(x, top) == Material.Air)
            {
                // 注ぐ位置がまだ水で満ちている Tick は塗らない（塗っても変わらない操作は送らない）。
                PointerPaint(x, top);
            }
            StepAndCheck();
        }

        private void BurnWood()
        {
            var run = _flow.Run!;
            if (run.Goal.WoodBurned)
            {
                ReleasePointer();
                Next(PilotPhase.PileSand);
                return;
            }

            if (_phaseTicks > 60 * 120)
            {
                Fail($"木が燃え切らない（{run.World.BurnedWood}/{run.InitialWood}）");
                Next(PilotPhase.PileSand);
                return;
            }

            // 木のすぐ上に火を置いて燃え移らせる（上書きすると燃えた数に入らない）。
            if (_phaseTicks == 1)
            {
                Tap(FlowKey.BrushSmaller, advance: false);
                Tap(FlowKey.BrushSmaller, advance: false);
            }

            if (_phaseTicks % 10 == 1)
            {
                Select(Material.Fire);
                var world = run.World;
                var seen = 0;
                for (var y = 0; y < SandWorld.Height; y++)
                {
                    for (var x = 0; x < SandWorld.Width; x++)
                    {
                        if (world.At(x, y) == Material.Wood && ++seen % 8 == 0 &&
                            world.At(x, y + 1) == Material.Air)
                        {
                            PointerPaint(x, y + 1);
                        }
                    }
                }
            }

            StepAndCheck();
        }

        private void PileSand()
        {
            var run = _flow.Run!;
            if (run.Goal.SandPiled)
            {
                ReleasePointer();
                Next(PilotPhase.WaitResult);
                return;
            }

            if (_phaseTicks > 60 * 60)
            {
                Fail($"砂山が積めない（高さ {run.World.SandPileHeight()}）");
                Next(PilotPhase.WaitResult);
                return;
            }

            Select(Material.Sand);
            var (x, _) = FindMaterialCenter(Material.Sand);
            PointerPaint(x, SandWorld.Height - 10);
            StepAndCheck();
        }

        private void ContinueAndSave()
        {
            // 結果→続けて遊ぶ→一時停止→保存してタイトル→つづきから、で往復を確かめる。
            Tap(FlowKey.Confirm);
            Expect(_flow.Screen == FlowScreen.Play, "続けて遊ぶに戻れない");
            Tap(FlowKey.Back);
            Expect(_flow.Screen == FlowScreen.Paused, "一時停止しない");
            Tap(FlowKey.Down);
            Tap(FlowKey.Down);
            _recordsAtSave = _flow.Records.Count;
            var expected = _flow.Run!.Clone();
            expected.Step();
            var hashBefore = expected.Hash();
            Tap(FlowKey.Confirm);
            Expect(_flow.Screen == FlowScreen.Title, "保存してタイトルに戻れない");
            Expect(_flow.HasSave, "保存されていない");
            Tap(FlowKey.Confirm);
            Expect(_flow.Screen == FlowScreen.Play, "つづきから再開できない");
            if (_flow.Run != null)
            {
                Expect(_flow.Run.Hash() == hashBefore, "保存・再読込で世界が変わった");
            }

            Expect(_recordsAtSave > 0, "記録が残っていない");
            Next(PilotPhase.Done);
        }

        private (int X, int Y) FindMaterialCenter(Material material)
        {
            var world = _flow.Run!.World;
            long sumX = 0;
            long sumY = 0;
            var count = 0;
            for (var y = 0; y < SandWorld.Height; y++)
            {
                for (var x = 0; x < SandWorld.Width; x++)
                {
                    if (world.At(x, y) == material)
                    {
                        sumX += x;
                        sumY += y;
                        count++;
                    }
                }
            }

            if (count == 0)
            {
                return (SandWorld.Width / 2, SandWorld.Height / 2);
            }

            return ((int)(sumX / count), (int)(sumY / count));
        }

        private (int X, int Y) FindFirstMaterial(Material material)
        {
            var world = _flow.Run!.World;
            for (var y = SandWorld.Height - 1; y >= 0; y--)
            {
                for (var x = 0; x < SandWorld.Width; x++)
                {
                    if (world.At(x, y) == material)
                    {
                        return (x, y);
                    }
                }
            }

            return (SandWorld.Width / 2, SandWorld.Height / 2);
        }

        private void Select(Material material)
        {
            if (_flow.Selected == material)
            {
                return;
            }

            var key = (FlowKey)((int)FlowKey.Digit1 + (int)material - 1);
            Tap(key, advance: false);
            _pendingSelect = material;
        }

        private void PointerPaint(int x, int y)
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.BrushPointer(time, x, Math.Min(y, SandWorld.Height - 1), 0, true);
            _flow.BrushPointer(time, x, Math.Min(y, SandWorld.Height - 1), 0, false);
            _pendingPaints++;
        }

        /// <summary>
        /// 1 Tick 進め、遊ぶ Tick なら記録が 1 件増えたこと・記録の Tick が世界と合うこと・
        /// 送ったブラシが塗ったこと・選んだ物質に替わったことを照合する。
        /// </summary>
        private void StepAndCheck()
        {
            var wasPlay = _flow.Screen == FlowScreen.Play;
            var before = _flow.Records.Count;
            _flow.StepOneTick();
            _steps++;
            // 結果へ移る Tick も、移る前に記録を残すので照合する（一時停止へ移る Tick は記録を残さない）。
            if (wasPlay && _flow.Screen is FlowScreen.Play or FlowScreen.Result)
            {
                if (_flow.Records.Count != before + 1)
                {
                    Fail($"遊ぶ Tick の記録が 1 件増えない（{before} → {_flow.Records.Count}）");
                }
                else
                {
                    var record = _flow.Records[_flow.Records.Count - 1];
                    Expect(record.Tick == _flow.Run!.World.Tick, "記録の Tick が世界と合わない");
                    Expect(record.Hash == _flow.Run.Hash(), "記録のハッシュが世界と合わない");
                    // 送ったブラシの操作が全て当たったか（数で照合）と、何かが変わったかは分けて見る。
                    // 塗り重ねでは当たっても変わらないことがあるので、変化は 1 セル以上だけを求める。
                    Expect(
                        record.BrushApplied == _pendingPaints,
                        $"送ったブラシの操作が当たらない（送った {_pendingPaints}・当たった {record.BrushApplied}、{Phase}・{_phaseTicks}）");
                    Expect(_pendingPaints == 0 || record.PaintedCells > 0, $"送ったブラシが何も変えない（{Phase}・{_phaseTicks}）");
                }

                Expect(_pendingSelect == null || _flow.Selected == _pendingSelect, "選んだ物質に替わらない");
            }

            _pendingPaints = 0;
            _pendingSelect = null;
        }

        private void ReleasePointer()
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.BrushPointer(time, 0, 0, 0, false);
        }

        private void Tap(FlowKey key, bool advance = true)
        {
            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            _flow.Key(time, key, true, (int)key + 1);
            _flow.Key(time, key, false, (int)key + 1);
            if (advance)
            {
                StepAndCheck();
            }
        }

        private void Expect(bool condition, string message)
        {
            if (!condition)
            {
                _failures.Add(message);
            }
        }

        private void Fail(string message) => _failures.Add(message);

        private void Next(PilotPhase phase)
        {
            Phase = phase;
            _phaseTicks = 0;
        }
    }

    /// <summary>開始時点で目標が達成可能そうかを見る静的な前提検査。</summary>
    public static class Playability
    {
        public static List<string> Check(int seed, SandConfig config)
        {
            var failures = new List<string>();
            var run = new SandRun(config, seed);
            if (run.InitialWood == 0)
            {
                failures.Add("木がない");
            }

            if (run.World.CountOf(Material.Water) == 0)
            {
                failures.Add("水がない");
            }

            if (run.World.CountOf(Material.Sand) == 0)
            {
                failures.Add("砂がない");
            }

            if (run.Goal.All)
            {
                failures.Add("開始時点で達成済み");
            }

            return failures;
        }

        public static List<string> CheckSeeds(int firstSeed, int count, SandConfig config)
        {
            var failures = new List<string>();
            for (var seed = firstSeed; seed < firstSeed + count; seed++)
            {
                foreach (var failure in Check(seed, config))
                {
                    failures.Add($"seed {seed}: {failure}");
                }
            }

            return failures;
        }
    }
}
