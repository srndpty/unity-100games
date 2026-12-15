using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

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
        Gather,
        AwaitResult,
        Resume,
        Done,
    }

    /// <summary>
    /// 遊ぶときと同じくキー・マウスの入力を Flow に送る操縦役。撮影・App テスト・ビルド前の検証で共有する。
    /// スポーン地点で石まで真下に掘って柱登りで埋め戻し（チャンク境界への設置を含む）、後ろへ歩きながら 20 個置き、
    /// 保存してタイトルへ戻り、つづきからで保存した進行に戻ることを確かめる。続けて残りの種類のブロックへ歩いて掘り、
    /// 全ての目標の達成 → 自動保存 → 結果の画面 → 続けて建築する、まで通す。
    /// <para>
    /// 照合：操縦役の外で Flow の時計・世界が進んでいないか（Tick の連続と世界の番号）、遊ぶ Tick ごとに Flow の記録が
    /// ちょうど 1 件増え、その Tick・世界の番号（Round）・入力の中身が送った操作と一致するかを毎 Tick 確かめる。
    /// 遊ぶ画面でない Tick は記録が増えないこと、世界の番号は始める・読み込むときだけ 1 つ進むことも確かめる。
    /// 操縦役は断られる操作を送らない（断られたら失敗）。
    /// </para>
    /// </summary>
    public sealed class Pilot
    {
        private const int MaxPhaseTicks = 60 * 60;
        private const int MaxGatherTicks = 60 * 240;
        private const int MaxMineDown = 12;
        private const int Unit = VoxelConfig.UnitsPerBlock;

        private readonly VoxelFlow _flow;
        private readonly List<string> _failures = new();
        private readonly HashSet<FlowKey> _held = new();
        private readonly HashSet<FlowKey> _stale = new();
        private readonly HashSet<FlowKey> _pressed = new();
        private int _lookX;
        private int _lookY;
        private bool _menuKey;
        private bool _expectNewRound;
        private long _flowTick;
        private int _round;
        private int _phaseTicks;
        private int _mines;
        private int _fills;
        private int _lastPlaced;
        private int _stuckTicks;
        private int _sinceLastPlace;
        private int _menuStep;
        private string _beforeSave = string.Empty;
        private bool _hasTarget;
        private int _targetX;
        private int _targetY;
        private int _targetZ;
        private int _lastX;
        private int _lastZ;
        private int _blocked;
        private bool _digging;
        private int _digX;
        private int _digY;
        private int _digZ;
        private int _digTicks;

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

            _flowTick = flow.Tick;
            _round = flow.Round;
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

        /// <summary>照合まで含めた成否。操縦役の外で進んだ Tick・替わった世界があれば失敗。</summary>
        public bool Finish()
        {
            if (!Done)
            {
                _failures.Add("操縦が終わっていない");
            }

            CheckUntouched();
            return _failures.Count == 0;
        }

        /// <summary>1 Tick ぶんの入力を送って進める。</summary>
        public void Step()
        {
            if (Done) { return; }
            _phaseTicks++;
            if (_phaseTicks > (Phase == PilotPhase.Gather ? MaxGatherTicks : MaxPhaseTicks))
            {
                Fail($"段階 {Phase} が長すぎる");
                Phase = PilotPhase.Done;
                return;
            }

            switch (Phase)
            {
                case PilotPhase.StartNewWorld:
                    _expectNewRound = true;
                    MenuTap(FlowKey.Confirm);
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
                    Look(0, -460); // マウスを下へ動かして真下を向く
                    Advance();
                    Next(PilotPhase.MineDown);
                    break;
                case PilotPhase.MineDown:
                    MineDownStep();
                    break;
                case PilotPhase.FillHole:
                    FillHoleStep();
                    break;
                case PilotPhase.PlaceLine:
                    PlaceLineStep();
                    break;
                case PilotPhase.SaveAndReload:
                    SaveAndReloadStep();
                    break;
                case PilotPhase.Gather:
                    GatherStep();
                    break;
                case PilotPhase.AwaitResult:
                    AwaitResultStep();
                    break;
                case PilotPhase.Resume:
                    ResumeStep();
                    break;
            }
        }

        /// <summary>真下を、3 個以上かつ石に届くまで掘る（照準が掘れるブロックを指すときだけ押す）。</summary>
        private void MineDownStep()
        {
            var run = _flow.Run!;
            var enough = run.HasMined(BlockKind.Stone) && _mines >= 3;
            if (!enough && _phaseTicks % 14 == 1 && _mines < MaxMineDown &&
                run.PlayerGrounded && run.TryTarget(out var hit) && hit.Y >= 1)
            {
                MineAndCheck();
                _mines++;
                return;
            }

            Advance();
            if (enough && run.PlayerGrounded)
            {
                Next(PilotPhase.FillHole);
            }
            else if (_mines >= MaxMineDown)
            {
                Fail($"石まで掘れない（{_mines} 個掘った）");
                Next(PilotPhase.Done);
            }
        }

        /// <summary>
        /// 穴の中で跳んで、空中で足元に置けるようになったら置く（柱登り）。掘った数だけ置いて地面に戻る。
        /// スポーンの列 x=32 はチャンク境界なので、境界への設置もここで果たす。
        /// </summary>
        private void FillHoleStep()
        {
            var run = _flow.Run!;
            // 押している長さで高く跳ぶので、空中では押したままにし、着地したら離して押し直す。
            if (run.PlayerGrounded && _held.Contains(FlowKey.Jump))
            {
                Release(FlowKey.Jump);
            }
            else if (run.PlayerGrounded && _fills < _mines)
            {
                Press(FlowKey.Jump);
            }

            if (_fills < _mines && !run.PlayerGrounded && run.PlaceRefusal(out _, out _, out _) == EditRefusal.None)
            {
                PlaceAndCheck();
                _fills++;
            }
            else
            {
                Advance();
            }

            if (_fills >= _mines && run.PlayerGrounded && !_held.Contains(FlowKey.Jump))
            {
                if (!run.Goal.PlacedAcrossChunk)
                {
                    Fail("チャンク境界への設置が果たせていない");
                }

                // 並べる列は地面（草・砂）と見分けられるよう原木にする。
                Tap(FlowKey.Digit4);
                Advance();
                Look(0, 230); // 少し上げて斜め前の足元を見る
                Press(FlowKey.Down);
                _lastPlaced = run.PlacedCount;
                _sinceLastPlace = 0;
                Next(PilotPhase.PlaceLine);
            }
        }

        /// <summary>後ろへ歩きながら、置けるときだけ 14 Tick 以上空けて置く。</summary>
        private void PlaceLineStep()
        {
            var run = _flow.Run!;
            if (run.PlayerGrounded && _held.Contains(FlowKey.Jump) && _stuckTicks > 10)
            {
                Release(FlowKey.Jump);
            }

            _sinceLastPlace++;
            if (_sinceLastPlace >= 14 && run.PlaceRefusal(out _, out _, out _) == EditRefusal.None)
            {
                PlaceAndCheck();
                _sinceLastPlace = 0;
            }
            else
            {
                Advance();
            }

            var placed = run.PlacedCount;
            if (placed > _lastPlaced)
            {
                _lastPlaced = placed;
                _stuckTicks = 0;
            }
            else if (++_stuckTicks > 300)
            {
                // 置けなくなったら（自分で置いた段に囲まれたなど）向きを 90 度変え、跳んで段を越える。
                Look(512, 0);
                Press(FlowKey.Jump);
                _stuckTicks = 0;
            }

            if (placed >= _flow.Config.PlaceGoalCount)
            {
                ReleaseAll();
                _menuStep = 0;
                Next(PilotPhase.SaveAndReload);
            }
        }

        /// <summary>一時停止 → 保存してタイトルへ → つづきから、を 14 Tick 間隔で送り、保存した進行に戻ったかを確かめる。</summary>
        private void SaveAndReloadStep()
        {
            if (_phaseTicks % 14 == 1)
            {
                switch (_menuStep)
                {
                    case 0:
                        _beforeSave = Saved(_flow.Run!);
                        MenuTap(FlowKey.Back);
                        break;
                    case 1: MenuTap(FlowKey.Down); break;
                    case 2: MenuTap(FlowKey.Down); break;
                    case 3: MenuTap(FlowKey.Confirm); break;
                    case 4:
                        _expectNewRound = true;
                        MenuTap(FlowKey.Confirm);
                        break;
                }

                _menuStep++;
            }

            Advance();
            if (_menuStep >= 5)
            {
                // 読み込んだ Tick に比べる（遊び始めると位置が変わる）。
                if (_flow.Screen != FlowScreen.Play || _flow.Run == null)
                {
                    Fail("つづきからで遊ぶ画面に戻れなかった");
                }
                else
                {
                    var after = Saved(_flow.Run);
                    if (after != _beforeSave)
                    {
                        Fail($"保存再読込で変わった：{_beforeSave} → {after}");
                    }
                }

                _hasTarget = false;
                Next(PilotPhase.Gather);
            }
        }

        /// <summary>
        /// まだ掘っていない種類のブロックのうち、目から一番近いものへ歩き、届いたら狙って掘る。
        /// 手前に別のブロックがあればそれを掘って進む（石は地表に出ていないので掘り進めて届く）。
        /// 歩いて進めないときは跳び、それでも進めなければ前のブロックを掘る。
        /// </summary>
        private void GatherStep()
        {
            var run = _flow.Run!;
            if (run.Goal.MinedAllKinds)
            {
                ReleaseAll();
                Advance();
                Next(PilotPhase.AwaitResult);
                return;
            }

            var kind = run.BlockAt(_targetX, _targetY, _targetZ);
            if ((!_hasTarget || kind == BlockKind.Air || run.HasMined(kind)) && !ChooseTarget(run))
            {
                Fail("掘っていない種類のブロックが世界にない");
                Next(PilotPhase.Done);
                return;
            }

            run.PlayerPosition(out var px, out var py, out var pz);
            if (_digging)
            {
                DigStep(run, px, py, pz);
                return;
            }

            var dx = (long)(_targetX * Unit) + (Unit / 2) - px;
            var dy = (long)(_targetY * Unit) + (Unit / 2) - (py + PlayerBody.EyeHeight);
            var dz = (long)(_targetZ * Unit) + (Unit / 2) - pz;
            var horizontal = IntMath.Sqrt((dx * dx) + (dz * dz));
            var reach = (long)_flow.Config.ReachUnits - (Unit / 2);
            var wantYaw = Trig.Atan2(dx, dz, run.Yaw);
            if ((dx * dx) + (dy * dy) + (dz * dz) <= reach * reach || horizontal < Unit)
            {
                // 届く（または真上・真下）：狙い、照準の先を掘る（狙った物でなければ手前の邪魔な物）。
                if (AimAt(run, wantYaw, Trig.Atan2(dy, horizontal, run.Pitch)))
                {
                    StopWalking();
                    Advance();
                    return;
                }

                if (run.PlayerGrounded && run.TryTarget(out var hit) && hit.Y >= 1)
                {
                    StopWalking();
                    MineAndCheck();
                    _blocked = 0;
                    return;
                }

                // 狙っても届く所に何もない（掘り進めた穴の先など）：視線はそのままで狙いの方へ歩いて近づく。
                Walk(run, px, py, pz);
                return;
            }

            // 遠い：向きを合わせて前へ歩く。目線は水平に。
            if (AimAt(run, wantYaw, 0))
            {
                Advance();
                return;
            }

            Walk(run, px, py, pz);
        }

        private void StopWalking()
        {
            if (_held.Contains(FlowKey.Up)) { Release(FlowKey.Up); }
            if (_held.Contains(FlowKey.Jump)) { Release(FlowKey.Jump); }
        }

        /// <summary>前へ歩く。進めなければ跳び、それでも進めなければ前の 2 マスの高さを狙って掘る。</summary>
        private void Walk(VoxelRun run, int px, int py, int pz)
        {
            if (!_held.Contains(FlowKey.Up)) { Press(FlowKey.Up); }
            var moved = Math.Abs(px - _lastX) + Math.Abs(pz - _lastZ) > Unit / 64;
            _lastX = px;
            _lastZ = pz;
            _blocked = moved ? 0 : _blocked + 1;
            if (_blocked > 40 && run.PlayerGrounded)
            {
                // 跳んでも越えられない（壁、または天井が低くて跳べない）：前を 2 マスの高さで掘り抜く。
                // 掘ると決めたマスは掘り終えるまで変えない（歩く向きと交互に狙い直さない）。
                _blocked = 0;
                if (FrontObstacle(run, px, py, pz, out _digX, out _digY, out _digZ))
                {
                    _digging = true;
                    _digTicks = 0;
                    DigStep(run, px, py, pz);
                    return;
                }
            }

            if (run.PlayerGrounded && _held.Contains(FlowKey.Jump))
            {
                Release(FlowKey.Jump);
            }
            else if (_blocked > 6 && run.PlayerGrounded)
            {
                Press(FlowKey.Jump);
            }

            Advance();
        }

        /// <summary>止まって、掘ると決めたマスを狙い、照準の先を掘る。空気になったら（または長すぎたら）歩きに戻る。</summary>
        private void DigStep(VoxelRun run, int px, int py, int pz)
        {
            if (!run.World.IsSolid(_digX, _digY, _digZ) || ++_digTicks > 60)
            {
                _digging = false;
                Advance();
                return;
            }

            StopWalking();
            var ex = (long)(_digX * Unit) + (Unit / 2) - px;
            var ey = (long)(_digY * Unit) + (Unit / 2) - (py + PlayerBody.EyeHeight);
            var ez = (long)(_digZ * Unit) + (Unit / 2) - pz;
            if (AimAt(run, Trig.Atan2(ex, ez, run.Yaw), Trig.Atan2(ey, IntMath.Sqrt((ex * ex) + (ez * ez)), run.Pitch)))
            {
                Advance();
                return;
            }

            if (run.PlayerGrounded && run.TryTarget(out var hit) && hit.Y >= 1)
            {
                MineAndCheck();
                return;
            }

            Advance();
        }

        /// <summary>
        /// 歩く向きの前にある、体が通る 2 マスの高さのトンネルをふさぐ最初の固体（最下層は除く）。
        /// 体の中央と左右の端の 3 本の線で前を見て、頭の高さ → 足元の順に探す。
        /// </summary>
        private static bool FrontObstacle(VoxelRun run, int px, int py, int pz, out int x, out int y, out int z)
        {
            var feet = py / Unit;
            var sin = Trig.Sin(run.Yaw);
            var cos = Trig.Cos(run.Yaw);
            var ahead = Unit * 4 / 5;
            foreach (var height in new[] { feet + 1, feet })
            {
                foreach (var side in new[] { 0, PlayerBody.HalfWidth - 64, -(PlayerBody.HalfWidth - 64) })
                {
                    // 前へ ahead、右（前を時計回りに 90°）へ side。
                    var cx = FloorDiv(px + (int)((((long)sin * ahead) + ((long)cos * side)) / Trig.One), Unit);
                    var cz = FloorDiv(pz + (int)((((long)cos * ahead) - ((long)sin * side)) / Trig.One), Unit);
                    if (height >= 1 && run.World.IsSolid(cx, height, cz))
                    {
                        x = cx;
                        y = height;
                        z = cz;
                        return true;
                    }
                }
            }

            x = 0;
            y = 0;
            z = 0;
            return false;
        }

        private static int FloorDiv(int value, int divisor) =>
            value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);

        /// <summary>掘っていない種類のブロックのうち、目から一番近いもの（最下層は除く。同じ距離なら y → z → x の小さい順）。</summary>
        private bool ChooseTarget(VoxelRun run)
        {
            run.PlayerPosition(out var px, out var py, out var pz);
            var eyeY = py + PlayerBody.EyeHeight;
            var best = long.MaxValue;
            var world = run.World;
            for (var y = 1; y < VoxelWorld.SizeY; y++)
            {
                for (var z = 0; z < VoxelWorld.SizeZ; z++)
                {
                    for (var x = 0; x < VoxelWorld.SizeX; x++)
                    {
                        var kind = world.Get(x, y, z);
                        if (kind == BlockKind.Air || run.HasMined(kind)) { continue; }
                        var dx = (long)(x * Unit) + (Unit / 2) - px;
                        var dy = (long)(y * Unit) + (Unit / 2) - eyeY;
                        var dz = (long)(z * Unit) + (Unit / 2) - pz;
                        var distance = (dx * dx) + (dy * dy) + (dz * dz);
                        if (distance >= best) { continue; }
                        best = distance;
                        _targetX = x;
                        _targetY = y;
                        _targetZ = z;
                    }
                }
            }

            _hasTarget = best != long.MaxValue;
            _blocked = 0;
            _digging = false;
            return _hasTarget;
        }

        /// <summary>視点を狙いの向きへ回すマウスの動きを送る。もう合っている（マウスの 1 刻みの半分以下）なら false。</summary>
        private bool AimAt(VoxelRun run, int wantYaw, int wantPitch)
        {
            var sensitivity = _flow.Settings.MouseSensitivity;
            var pitchLimit = (Trig.FullTurn / 4) - 64;
            wantPitch = IntMath.Clamp(SignedAngle(wantPitch), -pitchLimit, pitchLimit);
            var yawPixels = Pixels(SignedAngle(wantYaw - run.Yaw), sensitivity);
            var pitchPixels = Pixels(wantPitch - run.Pitch, sensitivity);
            if (yawPixels == 0 && pitchPixels == 0) { return false; }
            Look(yawPixels, _flow.Settings.InvertY ? -pitchPixels : pitchPixels);
            return true;
        }

        /// <summary>角度の差に最も近いマウスの刻み数。ちょうど半分は動かさない（行き来し続けないように）。</summary>
        private static int Pixels(int delta, int sensitivity)
        {
            var pixels = (Math.Abs(delta) + (sensitivity / 2) - 1) / sensitivity;
            return delta < 0 ? -pixels : pixels;
        }

        private static int SignedAngle(int angle)
        {
            var normalized = Trig.Normalize(angle);
            return normalized >= Trig.FullTurn / 2 ? normalized - Trig.FullTurn : normalized;
        }

        /// <summary>目標の達成で自動保存され、決めた待ちの後に結果の画面へ移ることを確かめる。</summary>
        private void AwaitResultStep()
        {
            Advance();
            if (_flow.Screen == FlowScreen.Play) { return; }
            if (_flow.Screen != FlowScreen.Result)
            {
                Fail($"目標の達成で結果の画面へ移らなかった（{_flow.Screen}）");
                Next(PilotPhase.Done);
                return;
            }

            if (_phaseTicks > _flow.Settings.GoalDelayTicks)
            {
                Fail($"結果へ移るのが遅い（{_phaseTicks} Tick）");
            }

            if (!_flow.HasSave || _flow.Notice != Texts.GoalAchieved)
            {
                Fail($"達成の自動保存を確かめられない（案内：{_flow.Notice}）");
            }

            if (_flow.Run == null || !_flow.Run.Goal.All || _flow.Run.GoalTick < 0)
            {
                Fail("結果の画面なのに目標がそろっていない");
            }

            Next(PilotPhase.Resume);
        }

        /// <summary>結果の画面を少し見てから「続けて建築する」を選び、同じ世界の遊ぶ画面に戻る。</summary>
        private void ResumeStep()
        {
            if (_phaseTicks == 14)
            {
                MenuTap(FlowKey.Confirm);
            }

            Advance();
            if (_phaseTicks <= 14) { return; }
            if (_flow.Screen != FlowScreen.Play || _flow.Run == null || !_flow.Run.Goal.All)
            {
                Fail("結果の画面から続けて建築できなかった");
            }

            Next(PilotPhase.Done);
        }

        /// <summary>
        /// 1 Tick 進め、送った操作どおりに当たったかを照合する。断られた操作は失敗にする（操縦役は断られる操作を送らない）。
        /// </summary>
        private void Advance()
        {
            CheckUntouched();
            var tickBefore = _flow.Tick;
            var screenBefore = _flow.Screen;
            var recordsBefore = _flow.Records.Count;
            var expected = ExpectedInput();
            var playTick = screenBefore == FlowScreen.Play && _flow.Run != null && !_menuKey;
            _flow.StepOneTick();
            _flowTick = _flow.Tick;
            if (_flow.Tick != tickBefore + 1)
            {
                Fail($"1 Tick 進めたのに Flow の時計が {tickBefore} → {_flow.Tick}");
            }

            if (_expectNewRound)
            {
                if (_flow.Round == _round + 1 && _flow.Records.Count == 0)
                {
                    _round = _flow.Round;
                    _expectNewRound = false;
                }
                else if (_flow.Round != _round)
                {
                    Fail($"世界の番号が {_round} → {_flow.Round}（記録 {_flow.Records.Count} 件）");
                    _round = _flow.Round;
                }
            }
            else if (_flow.Round != _round)
            {
                Fail($"操縦役の始めていない世界になった（{_round} → {_flow.Round}）");
                _round = _flow.Round;
            }
            else if (playTick)
            {
                CheckRecord(recordsBefore, tickBefore, expected);
            }
            else if (_flow.Records.Count != recordsBefore)
            {
                Fail($"遊ぶ Tick ではないのに記録が {recordsBefore} → {_flow.Records.Count} 件");
            }

            if (_flow.Screen != screenBefore)
            {
                // 画面が変わると、押しているキーは押し直すまで効かない。
                _stale.UnionWith(_held);
            }

            _pressed.Clear();
            _lookX = 0;
            _lookY = 0;
            _menuKey = false;
            var run = _flow.Run;
            if (run == null || !playTick) { return; }
            foreach (var runEvent in run.Events)
            {
                if (runEvent.Kind == RunEventKind.Refused)
                {
                    Fail($"断られた：{runEvent.Refusal}（{runEvent.X},{runEvent.Y},{runEvent.Z}）");
                }
            }
        }

        private void CheckRecord(int recordsBefore, long tickBefore, VoxelInput expected)
        {
            if (_flow.Records.Count != recordsBefore + 1)
            {
                Fail($"遊ぶ Tick の記録が {recordsBefore} → {_flow.Records.Count} 件（1 件増えるはず）");
                return;
            }

            var record = _flow.Records[recordsBefore];
            if (record.Tick != tickBefore || record.Round != _round)
            {
                Fail($"記録の Tick・世界 ({record.Tick},{record.Round}) が送った ({tickBefore},{_round}) と違う");
            }

            var input = record.Input;
            if (input.Strafe != expected.Strafe || input.Forward != expected.Forward ||
                input.JumpHeld != expected.JumpHeld || input.JumpPressed != expected.JumpPressed ||
                input.MineHeld != expected.MineHeld || input.MinePressed != expected.MinePressed ||
                input.PlaceHeld != expected.PlaceHeld || input.PlacePressed != expected.PlacePressed ||
                input.Select != expected.Select || input.YawDelta != expected.YawDelta ||
                input.PitchDelta != expected.PitchDelta || input.RespawnPressed != expected.RespawnPressed)
            {
                Fail($"Tick {tickBefore} の入力が送った操作と違う");
            }
        }

        /// <summary>操縦役の外で Flow の時計が進んでいない・世界が替わっていないこと。</summary>
        private void CheckUntouched()
        {
            if (_flow.Tick != _flowTick)
            {
                Fail($"操縦役の外で Flow が進んだ（{_flowTick} → {_flow.Tick}）");
                _flowTick = _flow.Tick;
            }

            if (_flow.Round != _round)
            {
                Fail($"操縦役の外で世界が替わった（{_round} → {_flow.Round}）");
                _round = _flow.Round;
            }
        }

        /// <summary>この Tick に送った操作から、Flow が Core に渡すはずの入力。</summary>
        private VoxelInput ExpectedInput()
        {
            var select = 0;
            for (var digit = 1; digit <= BlockTiles.KindCount; digit++)
            {
                if (_pressed.Contains(FlowKey.Digit1 + digit - 1)) { select = digit; }
            }

            var sensitivity = _flow.Settings.MouseSensitivity;
            return new VoxelInput(
                (Holding(FlowKey.Right) ? 1 : 0) - (Holding(FlowKey.Left) ? 1 : 0),
                (Holding(FlowKey.Up) ? 1 : 0) - (Holding(FlowKey.Down) ? 1 : 0),
                Holding(FlowKey.Jump), _pressed.Contains(FlowKey.Jump),
                Holding(FlowKey.Mine), _pressed.Contains(FlowKey.Mine),
                Holding(FlowKey.Place), _pressed.Contains(FlowKey.Place),
                select, _lookX * sensitivity,
                (_flow.Settings.InvertY ? -_lookY : _lookY) * sensitivity,
                _pressed.Contains(FlowKey.Respawn));
        }

        private bool Holding(FlowKey key) => (_held.Contains(key) && !_stale.Contains(key)) || _pressed.Contains(key);

        /// <summary>照準が掘れるブロックを指す Tick に掘り、実際に 1 個増えたことを確かめる。</summary>
        private void MineAndCheck()
        {
            var before = _flow.Run!.MinedCount;
            Tap(FlowKey.Mine);
            Advance();
            if (_flow.Run.MinedCount != before + 1)
            {
                Fail($"掘れるはずの Tick で掘れなかった（{before} → {_flow.Run.MinedCount}）");
            }
        }

        /// <summary>置けると予告された Tick に置き、実際に 1 個増えたことを確かめる。</summary>
        private void PlaceAndCheck()
        {
            var before = _flow.Run!.PlacedCount;
            Tap(FlowKey.Place);
            Advance();
            if (_flow.Run.PlacedCount != before + 1)
            {
                Fail($"置けるはずの Tick で置けなかった（{before} → {_flow.Run.PlacedCount}）");
            }
        }

        private double Now => _flow.TimeOf(_flow.Tick) + 0.001;

        private void Press(FlowKey key)
        {
            _flow.Key(Now, key, true);
            _held.Add(key);
            _stale.Remove(key);
            _pressed.Add(key);
        }

        private void Release(FlowKey key)
        {
            _flow.Key(Now, key, false);
            _held.Remove(key);
            _stale.Remove(key);
        }

        private void ReleaseAll()
        {
            foreach (var key in new List<FlowKey>(_held))
            {
                Release(key);
            }
        }

        private void Tap(FlowKey key)
        {
            Press(key);
            Release(key);
        }

        /// <summary>画面を変えうるキー（メニュー・一時停止）。この Tick は遊ぶ Tick として照合しない。</summary>
        private void MenuTap(FlowKey key)
        {
            Tap(key);
            _menuKey = true;
        }

        private void Look(int deltaX, int deltaY)
        {
            _flow.Look(Now, deltaX, deltaY);
            _lookX += deltaX;
            _lookY += deltaY;
        }

        private void Next(PilotPhase phase)
        {
            Phase = phase;
            _phaseTicks = 0;
        }

        private void Fail(string message) => _failures.Add($"{Phase}: {message}");

        /// <summary>保存に入る値を並べた文（速度・猶予は保存しないので含めない）。保存再読込の前後で比べる。</summary>
        private static string Saved(VoxelRun run)
        {
            run.PlayerPosition(out var x, out var y, out var z);
            var kinds = new char[BlockTiles.KindCount];
            for (var kind = 1; kind <= BlockTiles.KindCount; kind++)
            {
                kinds[kind - 1] = run.HasMined((BlockKind)kind) ? '1' : '0';
            }

            var goal = run.Goal;
            return $"seed={run.Seed} tick={run.Tick} goalTick={run.GoalTick} pos=({x},{y},{z}) yaw={run.Yaw} " +
                $"pitch={run.Pitch} selected={run.Selected} mined={run.MinedCount} kinds={new string(kinds)} " +
                $"placed={run.PlacedCount} goal=({goal.MinedAllKinds},{goal.PlacedEnough},{goal.PlacedAcrossChunk}) " +
                $"world={run.WorldHash()}";
        }
    }
}
