using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 証跡の撮影台本。タイトル・操作説明・暗い玄関ホール・扉で追跡者を足止め・徘徊者を撃つ・鍵の扉・脱出の結果を、
    /// 戦う操縦役（<see cref="Survivor"/>）で撮り、2 試合目で弾を撃ち尽くした弾切れと、その後の結果（収支）を撮る。
    /// 実時間では進めず、Tick を台本が進める（同じビルドなら毎回同じ画像）。
    /// </summary>
    public sealed class YoiyamiCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        /// <summary>1 つの場面を待つ Tick の上限。</summary>
        public const int StepLimit = 20000;

        [SerializeField] private YoiyamiGame _game;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            if (_game == null) { _game = FindAnyObjectByType<YoiyamiGame>(); }
            await capture.WaitUntilAsync(() => _game.Hud != null, 10);
            capture.Record("settings", JsonUtility.ToJson(_game.Settings));
            var flow = _game.Flow;

            await Shoot(capture, "01-title", "タイトル");
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            await Shoot(capture, "02-briefing", "操作説明");

            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            flow.Pilot = new Survivor(SurvivorStyle.Fight, flow.Config, EvidenceCapture.Seed);
            StepUntil(() => flow.Match!.Ticks >= 40, "玄関ホール");
            await Shoot(capture, "03-dark-hall", "暗い玄関ホール。懐中電灯の扇と周りの円の中だけが見える");

            StepUntil(() => Has(FlowEvents.DoorClosed), "扉を閉める");
            await Shoot(capture, "04-door-shut", "追跡者の手前で扉を閉めて足止めする");

            StepUntil(() => Has(FlowEvents.Hit), "命中");
            await Shoot(capture, "05-shoot", "徘徊者を撃つ（射線と命中）");

            StepUntil(() => Has(FlowEvents.DoorUnlocked), "鍵の扉");
            await Shoot(capture, "06-unlock", "鍵で扉を開ける");

            StepUntil(() => flow.Screen == AppScreen.Result, "脱出");
            if (flow.View!.Status != MatchStatus.Escaped) { throw new InvalidOperationException($"撮影の試合が脱出で終わりませんでした：{flow.View.Status}"); }
            await Shoot(capture, "07-escaped", "脱出の結果と資源の収支");

            // 2 試合目：玄関ホールで立ったまま撃ち尽くす。発砲の音で敵が寄ってくる。
            flow.Apply(Intent.Of(IntentKind.Submit, 0));
            flow.Pilot = new EmptyGun(flow.Config.FireIntervalTicks);
            StepUntil(() => Has(FlowEvents.Empty), "弾切れ");
            await Shoot(capture, "08-empty", "撃ち尽くして弾切れ（予備の弾なし）");

            StepUntil(() => Has(FlowEvents.Damaged), "被弾");
            StepUntil(() => flow.View!.KnockLeft <= flow.Config.KnockbackTicks / 2, "突き飛ばされる途中");
            await Shoot(capture, "09-knockback", "触れられて突き飛ばされる（無敵で点滅、触れた敵は立ち止まる）");

            StepUntil(() => flow.Screen == AppScreen.Result, "決着");
            await Shoot(capture, "10-result", "撃ち尽くした後の結果と収支");
            capture.Record("ticks", flow.Match!.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
            flow.Pilot = null;
        }

        private bool Has(FlowEvents events) => (_game.LastEvents & events) != 0;

        // 1 Tick ずつ進め、出来事を毎 Tick 取り出す（音・知らせ・条件の判定）。
        private void StepUntil(Func<bool> done, string scene)
        {
            var flow = _game.Flow;
            for (var i = 0; i < StepLimit; i++)
            {
                flow.StepTick();
                _game.ConsumeEvents();
                if (done()) { return; }
                if (flow.Screen != AppScreen.Playing && i > 0) { break; }
            }

            if (!done()) { throw new InvalidOperationException($"撮影の場面「{scene}」に届きませんでした（{flow.Screen}、{flow.Match?.Ticks} Tick）。"); }
        }

        private async Awaitable Shoot(CaptureContext capture, string name, string note)
        {
            _game.Render();
            await capture.ShootAsync(name, note);
        }

        /// <summary>立ったまま撃ち続け、弾倉が空になってからも撃てる間合いが来るまで引き金を引き（弾切れ）、その後は立ち止まる。</summary>
        private sealed class EmptyGun : IPilot
        {
            private readonly int _interval;
            private int _sinceEmpty = -1;

            public EmptyGun(int interval) => _interval = interval;

            public PlayerInput InputFor(PlayerView view)
            {
                if (view.Magazine == 0 && _sinceEmpty < 0) { _sinceEmpty = 0; }
                if (_sinceEmpty >= 0 && _sinceEmpty++ > _interval + 1) { return PlayerInput.None; }
                return new PlayerInput(0, 0, fire: view.FireCooldown == 0);
            }
        }
    }
}
