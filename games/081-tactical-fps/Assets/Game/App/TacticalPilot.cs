using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 人間と同じ <see cref="PlayerView"/> と <see cref="TacticalFlow"/> のコマンドだけを使う自動操縦役。
    /// 視界外の敵の位置は読まず、巡回索敵→視認→照準→バースト射撃→リロードで複数ラウンドを完走する。
    /// </summary>
    public sealed class TacticalPilot
    {
        private static readonly MapCell[] _sweepRoute =
        {
            new(2, 4),
            new(1, 8),
            new(2, 12),
            new(5, 14),
            new(10, 14),
            new(14, 12),
            new(14, 8),
            new(13, 4),
            new(7, 4),
        };

        private readonly TacticalFlow _flow;
        private readonly bool _preferAllWeapons;
        private int _routeIndex;
        private int _lastBuyRound;
        private int _commandsIssued;
        private int _commandsVerified;
        private int _lastVerifiedSequence;
        private bool _burstCooldown;

        public TacticalPilot(TacticalFlow flow, bool preferAllWeapons = true)
        {
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
            _preferAllWeapons = preferAllWeapons;
        }

        public int CommandsIssued => _commandsIssued;

        public int CommandsVerified => _commandsVerified;

        public bool UsedPistol { get; private set; }

        public bool UsedSmg { get; private set; }

        public bool UsedRifle { get; private set; }

        /// <summary>現在の <see cref="PlayerView"/> から 1 Tick 分の操作を判断・実行する。</summary>
        public TickInput StepDecision()
        {
            var view = _flow.CurrentView;
            if (view == null || _flow.Screen != ScreenState.Playing)
            {
                return TickInput.None;
            }

            if (view.Phase == RoundPhase.BuyPhase)
            {
                if (_lastBuyRound != view.RoundNumber)
                {
                    _lastBuyRound = view.RoundNumber;
                    _routeIndex = (view.RoundNumber - 1) * 2 % _sweepRoute.Length;
                    TryBuyBestWeapon(view);
                    IssueAndVerify(_flow.FinishBuyPhase());
                }

                return TickInput.None;
            }

            if (view.Phase != RoundPhase.Combat || !view.IsAlive)
            {
                return TickInput.None;
            }

            // 弾切れならリロード、予備も無ければサブ武器へ切替
            if (view.AmmoInMagazine == 0 && !view.IsReloading)
            {
                if (view.InfiniteReserve || view.ReserveAmmo > 0)
                {
                    IssueAndVerify(_flow.StartReload());
                }
                else if (view.ActiveWeapon != WeaponId.Pistol)
                {
                    IssueAndVerify(_flow.SwitchSlot(primary: false));
                }

                return TickInput.None;
            }

            // 1. 視界内に敵がいる場合：最も近い敵を狙ってバースト射撃
            if (view.VisibleEnemies.Count > 0)
            {
                var target = PickClosestEnemy(view);
                var aimPoint = target.HeadCenter;
                // 腰高カバー越し等で頭より胴体が見やすい場合も頭中心を狙う
                Angle3i.LookAt(view.EyePos, aimPoint, view.Yaw, out var desiredYaw, out var desiredPitch);
                var yawDelta = ClampTurn(Angle3i.ShortestDelta(view.Yaw, desiredYaw), 2400);
                var pitchDelta = ClampTurn(desiredPitch - view.Pitch, 1800);

                var aligned = Math.Abs(Angle3i.ShortestDelta(view.Yaw, desiredYaw)) <= 900
                    && Math.Abs(desiredPitch - view.Pitch) <= 900;

                // 反動が溜まりすぎたら一瞬射撃を止めて回復させる
                if (Math.Abs(view.RecoilPitchOffset) > 650)
                {
                    _burstCooldown = true;
                }
                else if (Math.Abs(view.RecoilPitchOffset) < 220)
                {
                    _burstCooldown = false;
                }

                var shouldFire = aligned && !view.IsReloading && !_burstCooldown && view.AmmoInMagazine > 0;
                if (shouldFire)
                {
                    RecordWeaponUsage(view.ActiveWeapon);
                }

                return new(
                    moveForward: 0,
                    moveRight: 0,
                    walk: true,
                    yawDelta,
                    pitchDelta,
                    fireHeld: shouldFire,
                    firePressed: shouldFire);
            }

            // 2. 視界内に敵がいない場合：アリーナ巡回ルートを移動しながら索敵
            var waypoint = _sweepRoute[_routeIndex % _sweepRoute.Length];
            var targetXY = waypoint.CenterXY;
            if ((targetXY - view.PlayerXY).LengthSquared <= 140L * 140L)
            {
                _routeIndex = (_routeIndex + 1) % _sweepRoute.Length;
                waypoint = _sweepRoute[_routeIndex % _sweepRoute.Length];
            }

            var currentCell = ArenaMap.CellOf(view.PlayerXY);
            var field = _flow.Map.BuildDistanceField(waypoint);
            var nextCell = field.NextStepFrom(currentCell);
            var stepTarget = nextCell.CenterXY;
            var moveYaw = Trig.Atan2(stepTarget.Y - view.PlayerXY.Y, stepTarget.X - view.PlayerXY.X, view.Yaw);
            var turnYaw = ClampTurn(Angle3i.ShortestDelta(view.Yaw, moveYaw), 2200);
            var pitchReset = ClampTurn(-view.Pitch, 1200);

            return new(
                moveForward: 1,
                moveRight: 0,
                walk: false,
                yawDelta: turnYaw,
                pitchDelta: pitchReset,
                fireHeld: false,
                firePressed: false);
        }

        /// <summary>試合終了または上限 Tick まで自動操縦で進める。</summary>
        public bool RunMatchToCompletion(int maxTicks = 12000)
        {
            for (var t = 0; t < maxTicks && _flow.Screen == ScreenState.Playing; t++)
            {
                var input = StepDecision();
                _flow.StepOneTick(input);
            }

            VerifyFinished();
            return _flow.Screen == ScreenState.MatchEnd;
        }

        public void VerifyFinished()
        {
            if (_commandsIssued != _commandsVerified)
            {
                throw new InvalidOperationException($"発行コマンド数 ({_commandsIssued}) と照合済み数 ({_commandsVerified}) が一致しません。");
            }
        }

        private void TryBuyBestWeapon(PlayerView view)
        {
            var riflePrice = _flow.Config.RiflePrice;
            var smgPrice = _flow.Config.SmgPrice;

            if (_preferAllWeapons && view.RoundNumber == 2 && view.Credits >= smgPrice && view.PrimaryWeapon == null)
            {
                IssueAndVerify(_flow.BuyWeapon(WeaponId.Smg));
                return;
            }

            if (view.Credits >= riflePrice && view.PrimaryWeapon != WeaponId.Rifle)
            {
                IssueAndVerify(_flow.BuyWeapon(WeaponId.Rifle));
            }
            else if (view.Credits >= smgPrice && view.PrimaryWeapon == null)
            {
                IssueAndVerify(_flow.BuyWeapon(WeaponId.Smg));
            }
        }

        private void IssueAndVerify(CommandRecord record)
        {
            _commandsIssued++;
            if (record.Sequence <= _lastVerifiedSequence)
            {
                throw new InvalidOperationException("コマンド記録の連番が単調増加していません。");
            }

            _lastVerifiedSequence = record.Sequence;
            _commandsVerified++;
        }

        private void RecordWeaponUsage(WeaponId weapon)
        {
            if (weapon == WeaponId.Pistol) { UsedPistol = true; }
            else if (weapon == WeaponId.Smg) { UsedSmg = true; }
            else if (weapon == WeaponId.Rifle) { UsedRifle = true; }
        }

        private static VisibleEnemyView PickClosestEnemy(PlayerView view)
        {
            var best = view.VisibleEnemies[0];
            var bestDist = (best.PositionXY - view.PlayerXY).LengthSquared;
            for (var i = 1; i < view.VisibleEnemies.Count; i++)
            {
                var cand = view.VisibleEnemies[i];
                var d = (cand.PositionXY - view.PlayerXY).LengthSquared;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = cand;
                }
            }

            return best;
        }

        private static int ClampTurn(int delta, int maxStep)
        {
            if (delta > maxStep) { return maxStep; }
            if (delta < -maxStep) { return -maxStep; }
            return delta;
        }
    }

    /// <summary>ビルド前検証・回帰テスト用のプレイアビリティ検査。</summary>
    public static class Playability
    {
        public static void VerifyDefaultConfig(TacticalConfig config)
        {
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            config.Validate();

            var seeds = new[] { 8101, 8102, 8103, 8104 };
            var playerWins = 0;
            for (var i = 0; i < seeds.Length; i++)
            {
                var flow = new TacticalFlow(config, seeds[i]);
                flow.StartNewMatch(seeds[i]);
                var pilot = new TacticalPilot(flow);
                var finished = pilot.RunMatchToCompletion();
                if (!finished)
                {
                    throw new InvalidOperationException($"シード {seeds[i]} が制限 Tick 内に決着しませんでした。");
                }

                var match = flow.CurrentMatch!;
                if (match.RoundNumber < config.RoundsToWin)
                {
                    throw new InvalidOperationException($"シード {seeds[i]} が複数ラウンドを完走していません。");
                }

                if (match.PlayerWonMatch)
                {
                    playerWins++;
                }
            }

            if (playerWins == 0)
            {
                throw new InvalidOperationException("検証シード群で操縦役が 1 試合も勝利できませんでした（難易度設定を確認してください）。");
            }
        }
    }
}
