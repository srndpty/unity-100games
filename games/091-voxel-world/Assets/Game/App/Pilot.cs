using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>操縦役の段階。撮影台本は段階の変わり目で撮る。</summary>
    public enum PilotPhase
    {
        StartNewWorld,
        Settle,
        LookDown,
        MineDown,
        FillHole,
        PlaceLine,
        SaveAndReload,
        Done,
    }

    /// <summary>
    /// 遊ぶときと同じくキー・マウスの入力を Flow に送る操縦役。撮影・App テスト・ビルド前の検証で共有する。
    /// スポーン地点で掘って埋め戻し（チャンク境界への設置を含む）、後ろへ歩きながら 20 個置き、
    /// 保存してタイトルへ戻り、つづきからで同じ世界になることを確かめる。
    /// 送った Tick と Flow の記録が 1 対 1 で対応することも照合する（余分な記録・欠けた記録は失敗）。
    /// </summary>
    public sealed class Pilot
    {
        private const int MaxPhaseTicks = 60 * 60;

        private readonly VoxelFlow _flow;
        private readonly List<string> _failures = new();
        private int _phaseTicks;
        private int _mines;
        private int _fills;
        private int _lastPlaced;
        private int _stuckTicks;
        private int _menuStep;
        private uint _hashBeforeSave;
        private int _placedBeforeSave;
        private long _tickBeforeSave;

        public Pilot(VoxelFlow flow)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            if (flow.Screen != FlowScreen.Title)
            {
                throw new InvalidOperationException("タイトル画面で作ります。");
            }

            if (flow.HasSave)
            {
                throw new InvalidOperationException("保存データのない状態で作ります（撮影は一時領域を使う）。");
            }
        }

        public PilotPhase Phase { get; private set; }

        public bool Done => Phase == PilotPhase.Done;

        public IReadOnlyList<string> Failures => _failures;

        /// <summary>最後まで通して、失敗がなければ true。</summary>
        public bool RunToEnd()
        {
            while (!Done)
            {
                Step();
            }

            return Finish();
        }

        /// <summary>照合まで含めた成否。送っていない記録が残っていたら失敗。</summary>
        public bool Finish()
        {
            if (!Done)
            {
                _failures.Add("操縦が終わっていない");
            }

            if (_flow.Run != null && _flow.Records.Count != _flow.Run.Tick - _tickBeforeSave)
            {
                _failures.Add($"読み込み後の記録 {_flow.Records.Count} 件が進んだ Tick {_flow.Run.Tick - _tickBeforeSave} と合わない");
            }

            return _failures.Count == 0;
        }

        /// <summary>1 Tick ぶんの入力を送って進める。</summary>
        public void Step()
        {
            if (Done) { return; }
            _phaseTicks++;
            if (_phaseTicks > MaxPhaseTicks)
            {
                Fail($"段階 {Phase} が長すぎる");
                Phase = PilotPhase.Done;
                return;
            }

            var time = _flow.TimeOf(_flow.Tick) + 0.001;
            switch (Phase)
            {
                case PilotPhase.StartNewWorld:
                    Tap(time, FlowKey.Confirm);
                    Advance();
                    if (_flow.Screen != FlowScreen.Play || _flow.Run == null)
                    {
                        Fail("あたらしい世界を始められなかった");
                        Phase = PilotPhase.Done;
                        return;
                    }

                    Next(PilotPhase.Settle);
                    break;
                case PilotPhase.Settle:
                    Advance();
                    if (_flow.Run!.PlayerGrounded)
                    {
                        Next(PilotPhase.LookDown);
                    }

                    break;
                case PilotPhase.LookDown:
                    _flow.Look(time, 0, 460);
                    Advance();
                    Next(PilotPhase.MineDown);
                    break;
                case PilotPhase.MineDown:
                    if (_phaseTicks % 14 == 1 && _mines < 3)
                    {
                        Tap(time, FlowKey.Mine);
                        _mines++;
                    }

                    Advance();
                    if (_mines >= 3 && _phaseTicks > 14 * 3)
                    {
                        if (_flow.Run!.MinedCount < 3)
                        {
                            Fail($"掘れた数が足りない（{_flow.Run.MinedCount}）");
                        }

                        Next(PilotPhase.FillHole);
                    }

                    break;
                case PilotPhase.FillHole:
                    // 穴の中で跳んで足元に置く（柱登り）。3 回で地面に戻る。
                    // スポーンの列 x=32 はチャンク境界なので、境界への設置もここで果たす。
                    if (_phaseTicks % 20 == 1 && _fills < 3)
                    {
                        _flow.Key(time, FlowKey.Jump, true);
                    }
                    else if (_phaseTicks % 20 == 10 && _fills < 3)
                    {
                        Tap(time, FlowKey.Place);
                        _fills++;
                    }
                    else if (_phaseTicks % 20 == 15)
                    {
                        _flow.Key(time, FlowKey.Jump, false);
                    }

                    Advance();
                    if (_fills >= 3 && _phaseTicks > 20 * 3)
                    {
                        if (!_flow.Run!.Goal.PlacedAcrossChunk)
                        {
                            Fail("チャンク境界への設置が果たせていない");
                        }

                        _flow.Look(time, 0, -230);
                        _flow.Key(time, FlowKey.Down, true);
                        _lastPlaced = _flow.Run.PlacedCount;
                        Next(PilotPhase.PlaceLine);
                    }

                    break;
                case PilotPhase.PlaceLine:
                    if (_phaseTicks % 14 == 1)
                    {
                        Tap(time, FlowKey.Place);
                    }

                    Advance();
                    var placed = _flow.Run!.PlacedCount;
                    if (placed > _lastPlaced)
                    {
                        _lastPlaced = placed;
                        _stuckTicks = 0;
                    }
                    else if (++_stuckTicks > 300)
                    {
                        // 置けなくなったら向きを 90 度変える。
                        _flow.Look(_flow.TimeOf(_flow.Tick) + 0.001, 512, 0);
                        _stuckTicks = 0;
                    }

                    if (placed >= _flow.Config.PlaceGoalCount)
                    {
                        _flow.Key(_flow.TimeOf(_flow.Tick) + 0.001, FlowKey.Down, false);
                        _hashBeforeSave = _flow.Run.WorldHash();
                        _placedBeforeSave = placed;
                        _tickBeforeSave = _flow.Run.Tick;
                        if (_flow.Records.Count != _tickBeforeSave)
                        {
                            Fail($"記録 {_flow.Records.Count} 件が進んだ Tick {_tickBeforeSave} と合わない");
                        }
                        _menuStep = 0;
                        Next(PilotPhase.SaveAndReload);
                    }

                    break;
                case PilotPhase.SaveAndReload:
                    SaveAndReloadStep(time);
                    break;
            }
        }

        private void SaveAndReloadStep(double time)
        {
            // 一時停止 → 保存してタイトルへ → つづきから、を 14 Tick 間隔で送る。
            if (_phaseTicks % 14 == 1)
            {
                switch (_menuStep)
                {
                    case 0: Tap(time, FlowKey.Back); break;
                    case 1: Tap(time, FlowKey.Down); break;
                    case 2: Tap(time, FlowKey.Down); break;
                    case 3: Tap(time, FlowKey.Confirm); break;
                    case 4: Tap(time, FlowKey.Confirm); break;
                }

                _menuStep++;
            }

            Advance();
            if (_menuStep >= 5 && _phaseTicks > 14 * 5)
            {
                if (_flow.Screen != FlowScreen.Play || _flow.Run == null)
                {
                    Fail("つづきからで遊ぶ画面に戻れなかった");
                }
                else
                {
                    if (_flow.Run.WorldHash() != _hashBeforeSave)
                    {
                        Fail("保存再読込で世界が変わった");
                    }

                    if (_flow.Run.PlacedCount != _placedBeforeSave)
                    {
                        Fail("保存再読込で置いた数が変わった");
                    }
                }

                Next(PilotPhase.Done);
            }
        }

        private void Advance() => _flow.StepOneTick();

        private void Tap(double time, FlowKey key)
        {
            _flow.Key(time, key, true);
            _flow.Key(time, key, false);
        }

        private void Next(PilotPhase phase)
        {
            Phase = phase;
            _phaseTicks = 0;
        }

        private void Fail(string message) => _failures.Add($"{Phase}: {message}");
    }
}
