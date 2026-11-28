#nullable enable
using System;
using System.Text;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 056</c> の撮影台本。シードは <see cref="EvidenceCapture.Seed"/> に固定し、人間の席は操縦役（<see cref="Pilot"/>）がキーの意図で動かす。
    /// 実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// タイトル・遊び方・よーい・対戦中・一時停止・連鎖の瞬間・観戦（早送り）・結果を撮る。
    /// </summary>
    public sealed class HanabiCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        public const int MaxTicks = 60_000;

        /// <summary>連鎖の場面で最初の玉が破裂する Tick。</summary>
        public const int ChainTick = 30;

        /// <summary>連鎖の場面で人間の足元の玉が破裂する Tick（観戦を撮る）。</summary>
        public const int HumanDownTick = 90;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<HanabiGame>();
            if (game == null) { throw new InvalidOperationException("HanabiGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize(EvidenceCapture.Seed);
            var flow = game.Flow;
            var cpu = game.Settings.ToCpu();
            var pilot = new Pilot(cpu.Strong);
            capture.Record("pilot", "人間の席は操縦役（強いの判断をキーの押下・解放に変える）");
            capture.Record("cpu", "普通");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var m = flow.Match;
                var state = m == null ? "" : $" (tick={m.Tick}, hash=0x{m.Hash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Press(InputButton b)
            {
                flow.Press(b);
                flow.Release(b);
                flow.StepTicks(1);
            }

            await Shoot("01_title", "タイトル");
            Press(InputButton.Down);
            Press(InputButton.Down);
            Press(InputButton.Confirm);
            await Shoot("02_howto", "遊び方");
            Press(InputButton.Confirm); // タイトルへ（選択は先頭）
            Press(InputButton.Confirm); // 始める
            if (flow.Screen != FlowScreen.Playing) { throw new InvalidOperationException("試合が始まりません"); }
            flow.StepTicks(30);
            await Shoot("03_ready", "よーい（操作を受け付けない）");

            for (var i = 0; i < 900 && flow.Screen == FlowScreen.Playing && !flow.Match!.IsOver; i++)
            {
                pilot.Drive(flow, flow.Enqueue);
                flow.StepTicks(1);
            }

            if (flow.Screen != FlowScreen.Playing || !flow.IsRunning || !flow.Match!.Fighters[BombFlow.HumanSeat].Alive)
            {
                throw new InvalidOperationException($"対戦中の場面になりません（{flow.Screen}、決着 {flow.Match?.IsOver}）");
            }

            await Shoot("04_playing", "対戦中（花火玉・火花・壊れる木箱・道具）");
            var pausedAt = flow.Match.Tick;
            Press(InputButton.Cancel);
            if (flow.Screen != FlowScreen.Paused || flow.Match.Tick != pausedAt) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("05_pause", "一時停止");

            // 連鎖の場面：一時停止からタイトルへ戻り、決まった盤で始める
            Press(InputButton.Down);
            Press(InputButton.Confirm);
            var config = game.Settings.ToConfig();
            flow.MatchFactory = _ => ChainScene(config);
            Press(InputButton.Confirm);
            for (var i = 0; i < MaxTicks && !(flow.IsRunning && flow.Match!.Tick >= ChainTick); i++) { flow.StepTicks(1); }
            if (Lab(flow.Match!, MatchEventKind.Detonated) < 3) { throw new InvalidOperationException("連鎖になりません"); }
            await Shoot("06_chain", "連鎖：左の玉の火花が 2 つの玉に届き、同じ Tick に 3 つ破裂する（木箱で止まる）");

            for (var i = 0; i < MaxTicks && flow.Match!.Fighters[BombFlow.HumanSeat].Alive; i++) { flow.StepTicks(1); }
            Press(InputButton.Confirm);
            if (!flow.IsSpectating || !flow.FastForward) { throw new InvalidOperationException("観戦の早送りになりません"); }
            flow.StepTicks(20);
            await Shoot("07_spectate", "やられた後の観戦（早送り）");

            for (var i = 0; i < MaxTicks && flow.Screen != FlowScreen.Result; i++) { flow.StepTicks(1); }
            if (flow.Screen != FlowScreen.Result) { throw new InvalidOperationException("結果の画面に着きません"); }
            await Shoot("08_result", "結果（順位）");
            flow.MatchFactory = null;
        }

        private static int Lab(Match match, MatchEventKind kind)
        {
            var n = 0;
            foreach (var e in match.Events)
            {
                if (e.Kind == kind) { n++; }
            }

            return n;
        }

        /// <summary>
        /// 連鎖を見せる決まった盤。行 7 に玉を 3 つ並べ、左の玉が <see cref="ChainTick"/> に破裂して残りを連鎖させる。
        /// 右端の木箱で火花が止まる。人間の足元の玉は <see cref="HumanDownTick"/> に破裂する。
        /// </summary>
        public static Match ChainScene(MatchConfig config)
        {
            const int w = StageLayout.Width;
            const int h = StageLayout.Height;
            var rows = new string[h];
            for (var y = 0; y < h; y++)
            {
                var r = h - 1 - y;
                var sb = new StringBuilder(w);
                for (var c = 0; c < w; c++)
                {
                    var seat = -1;
                    for (var s = 0; s < Match.Seats; s++)
                    {
                        if (Arena.SpawnColumn(w, s) == c && Arena.SpawnRow(h, s) == r) { seat = s; }
                    }

                    char ch;
                    if (Arena.IsStandardPillar(w, h, c, r)) { ch = '#'; }
                    else if (seat >= 0) { ch = (char)('0' + seat); }
                    else if (Arena.IsSpawnClearing(w, h, c, r)) { ch = '.'; }
                    else if (r == 7) { ch = c == 13 ? 'F' : '.'; }
                    else if (c == 5 && r == 9) { ch = 'f'; }
                    else if (c == 9 && r == 3) { ch = 'b'; }
                    else { ch = ((c * 5) + (r * 3)) % 4 == 0 ? '+' : '.'; }

                    sb.Append(ch);
                }

                rows[y] = sb.ToString();
            }

            var match = Match.FromMap(config, rows);
            match.AddBomb(1, 3, 7, ChainTick, 3);
            match.AddBomb(1, 6, 7, 400, 3);
            match.AddBomb(2, 9, 7, 400, 4);
            match.AddBomb(0, 1, 11, HumanDownTick, 1);
            return match;
        }
    }
}
