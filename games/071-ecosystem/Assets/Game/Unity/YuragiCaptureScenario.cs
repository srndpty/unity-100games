#nullable enable
using System;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using IntGeometry;
using UnityEngine;
using Rect = UnityEngine.Rect;

namespace Game.Unity
{
    /// <summary>
    /// <c>dev capture 071</c> の撮影台本。試合は打ち込んだシードで作り、実時間では進めず Tick で進めるので、毎回同じ画像になる。
    /// 画面の操作（メニュー・シードの打ち込み・地図のドラッグ・右クリックの取り消し）は台本が人と同じ入力で出す。
    /// 1 試合目（シード <see cref="WinSeed"/>）は操縦役（<see cref="Ranger"/>）が人と同じ意図で介入して期限まで共存させ、増減の波と勝ちの結果を撮る。
    /// 2 試合目（シード <see cref="LoseSeed"/>）は植える・焼くを予定してから介入せずに眺め、絶滅して負ける結果を撮る。
    /// </summary>
    public sealed class YuragiCaptureScenario : MonoBehaviour, ICaptureScenario
    {
        /// <summary>操縦役が共存させるシード（App のテストでも勝つことを確かめている）。</summary>
        public const int WinSeed = 1;

        /// <summary>介入なしで絶滅するシード。</summary>
        public const int LoseSeed = 3;

        public async Awaitable RunAsync(CaptureContext capture)
        {
            if (capture == null) { throw new ArgumentNullException(nameof(capture)); }
            var game = FindAnyObjectByType<YuragiGame>();
            if (game == null) { throw new InvalidOperationException("YuragiGame がありません。"); }
            await capture.WaitUntilAsync(() => game.Hud != null, 10f);
            game.Reinitialize();
            var flow = game.Flow;
            var map = flow.Map;
            capture.Record("pilot", "画面の操作は台本が人と同じキー・クリック・ドラッグで出す。1 試合目の介入は操縦役 Ranger が人と同じ意図（道具の数字キーとドラッグ）で出す");

            async Awaitable Shoot(string name, string note)
            {
                game.Render();
                var e = flow.Eco;
                var state = e == null || flow.Screen is FlowScreen.Title or FlowScreen.HowTo or FlowScreen.Setup
                    ? ""
                    : $" (tick={e.Tick}, day={e.Day}, grass={e.GrassTotal}, herbivores={e.HerbivoreCount}, carnivores={e.CarnivoreCount}, hash=0x{e.StateHash():X8})";
                await capture.ShootAsync(name, note + state);
            }

            void Key(InputKey k)
            {
                flow.Enqueue(Intent.Press(k));
                flow.FlushIntents();
            }

            // 画面が切り替わった直後は UI の配置がまだ計算されていないので、描いて 1 フレーム待ってから範囲を読む
            async Awaitable Click(Func<Rect> bounds, string what)
            {
                game.Render();
                await capture.WaitUntilAsync(() => bounds().width > 0f, 5f);
                var b = bounds();
                if (b.width <= 0f || game.ScreenOfPanel(b.center) is not { } screen) { throw new InvalidOperationException($"{what}が見えません（{b}、画面 {flow.Screen}）"); }
                game.PressAt(screen, PointerButton.Left, double.NaN);
                flow.FlushIntents();
            }

            void TypeSeed(int seed)
            {
                for (var i = 0; i < EcoFlow.SeedDigits; i++) { Key(InputKey.Backspace); }
                foreach (var c in seed.ToString(System.Globalization.CultureInfo.InvariantCulture)) { Key(InputKey.Digit0 + (c - '0')); }
                if (flow.SetupValue.Seed != seed) { throw new InvalidOperationException($"シードが {seed} になりません（{flow.SetupValue.Seed}）"); }
            }

            // 人と同じ経路：道具をキーで合わせ、始めのマスの画面の点を押して、終わりのマスへ動かす（離すのは呼ぶ側）
            void Press(ToolKind tool, Vec2i from, Vec2i to)
            {
                if (flow.Tool != tool) { Key(InputKey.Digit1 + (int)tool); }
                game.PressAt(game.ScreenOfCell(map.IndexOf(from)), PointerButton.Left, double.NaN);
                flow.FlushIntents();
                game.MoveTo(game.ScreenOfCell(map.IndexOf(to)));
            }

            Refusal Release(Vec2i to)
            {
                var executed = flow.Executed;
                game.ReleaseAt(game.ScreenOfCell(map.IndexOf(to)), PointerButton.Left, double.NaN);
                flow.FlushIntents();
                if (flow.Executed != executed + 1 || flow.Find(flow.Executed) is not { } record) { throw new InvalidOperationException("介入が記録されません"); }
                return record.Refusal;
            }

            // ---- タイトル・遊び方・設定 ----
            await Shoot("01_title", "タイトル");
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.HowTo) { throw new InvalidOperationException("遊び方が開きません"); }
            await Shoot("02_howto", "遊び方");
            Key(InputKey.Confirm);
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Title, EcoFlow.TitleStart), "「はじめる」");
            if (flow.Screen != FlowScreen.Setup) { throw new InvalidOperationException("開始前の設定が開きません"); }
            Key(InputKey.Up);
            Key(InputKey.Up);
            if (flow.MenuCursor != EcoFlow.SetupRegrow) { throw new InvalidOperationException("草の再生の行を選べません"); }
            Key(InputKey.Down);
            TypeSeed(WinSeed);
            game.MoveTo(Vector2.zero);
            await Shoot("03_setup", $"開始前の設定（シードを {WinSeed} と打ち込んだ。左はこの設定で始まる配置）");

            // ---- 1 試合目：操縦役で共存させる ----
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            if (flow.Screen != FlowScreen.Playing || flow.Speed != GameSpeed.Stopped) { throw new InvalidOperationException("止まった状態ではじまりません"); }
            var eco = flow.Eco!;
            var herb = FirstOf(eco, Animal.Herbivore);
            game.MoveTo(game.ScreenOfCell(map.IndexOf(herb)));
            await Shoot("04_start", "はじめ（止まった状態。草地・岩・水の地図に草食と肉食。右はマウスの下のマスの草と草食）");

            // 水の上へ放とうとして断られる（拒否は状態を変えない）
            var water = WaterCell(map);
            Press(ToolKind.ReleaseHerbivore, water, water);
            if (Release(water) != Refusal.Blocked) { throw new InvalidOperationException("水の上に放てました"); }
            game.MoveTo(game.ScreenOfCell(map.IndexOf(water)));
            await Shoot("05_refused", "水の上へ草食を放とうとして断られた（赤いプレビュー・下に理由。状態は変わらない）");

            var ranger = new Ranger();
            void Run(Func<bool> done, string what)
            {
                var limit = eco.EndTick + 10;
                for (var i = 0; i < limit; i++)
                {
                    if (done()) { return; }
                    ranger.Act(flow);
                    flow.StepTicks(1);
                }

                throw new InvalidOperationException($"{what}の場面になりません（{flow.Screen}、Tick {eco.Tick}）");
            }

            // 草食の多い所を間引くドラッグの途中を見せ、右クリックで取り消す（介入はしない）
            Run(() => eco.Day >= 4, "4 日目");
            var dense = DensestHerbivores(eco, eco.MaxAreaSide);
            Key(InputKey.Stop);
            Press(ToolKind.CullHerbivore, dense, dense + new Vec2i(eco.MaxAreaSide - 1, eco.MaxAreaSide - 1));
            if (flow.Preview(game.Pointer) is not { Refusal: Refusal.None }) { throw new InvalidOperationException("間引くドラッグが受け付けられる範囲になりません"); }
            await Shoot("06_drag_cull", "4 日目：時間を止めて草食を間引くドラッグの途中（緑の範囲を離すと間引く。1 辺 7 マスまで）");
            var executed = flow.Executed;
            game.PressAt(game.ScreenOfCell(map.IndexOf(dense)), PointerButton.Right, double.NaN);
            flow.FlushIntents();
            game.ReleaseAt(game.ScreenOfCell(map.IndexOf(dense)), PointerButton.Left, double.NaN);
            flow.FlushIntents();
            if (flow.Executed != executed || flow.DragCell >= 0) { throw new InvalidOperationException("右クリックでドラッグを取り消せません"); }
            Key(InputKey.Stop);

            Run(() => eco.Day >= 8, "8 日目");
            game.MoveTo(Vector2.zero);
            await Shoot("07_boom", "8 日目：草食が増えて草を食べ減らし、遅れて肉食が増えはじめた（右のグラフ。操縦役は間引きを使い切った）");

            Run(() => eco.Day >= 26, "26 日目");
            game.MoveTo(Vector2.zero);
            await Shoot("08_waves", "26 日目：操縦役が間引き・放つで波をならしている（グラフの山と谷、道具の残り回数）");

            Key(InputKey.Cancel);
            if (flow.Screen != FlowScreen.Paused) { throw new InvalidOperationException("一時停止になりません"); }
            await Shoot("09_pause", "一時停止");
            Key(InputKey.Cancel);

            Run(() => flow.Screen == FlowScreen.Result, "結果");
            ranger.Finish(flow);
            if (eco.Outcome != Outcome.Won) { throw new InvalidOperationException($"共存できません（{Texts.OutcomeText(eco)}）"); }
            if (!ranger.Clean || ranger.Accepted == 0) { throw new InvalidOperationException("操縦役の介入が狙いどおりに受理されません：" + string.Join(" / ", ranger.Failures)); }
            capture.Record("ranger", $"操縦役の介入 {ranger.Accepted} 回（全て受理）");
            await Shoot("10_result_won", "結果：期限まで 3 種が共存した（推移のグラフ）");

            // ---- 2 試合目：植える・焼くを予定してから眺めて、絶滅する ----
            await Click(() => game.Hud!.MenuRowBounds(FlowScreen.Result, EcoFlow.ResultSetup), "「設定を変える」");
            if (flow.Screen != FlowScreen.Setup) { throw new InvalidOperationException("設定に戻れません"); }
            Key(InputKey.Up);
            TypeSeed(LoseSeed);
            Key(InputKey.Down);
            Key(InputKey.Confirm);
            eco = flow.Eco!;
            var plantAt = new Vec2i(2, 2);
            Press(ToolKind.Plant, plantAt, plantAt + new Vec2i(4, 3));
            if (Release(plantAt + new Vec2i(4, 3)) != Refusal.None) { throw new InvalidOperationException("植えられません"); }
            var burnAt = new Vec2i(30, 16);
            Press(ToolKind.Burn, burnAt, burnAt + new Vec2i(3, 3));
            if (Release(burnAt + new Vec2i(3, 3)) != Refusal.None) { throw new InvalidOperationException("焼けません"); }
            game.MoveTo(game.ScreenOfCell(map.IndexOf(burnAt)));
            await Shoot("11_planned", $"2 試合目（シード {LoseSeed}）：止めたまま植える（左下）と焼く（右上）を予定した（黄色の枠）");

            Key(InputKey.Stop);
            flow.StepTicks(1);
            game.MoveTo(game.ScreenOfCell(map.IndexOf(burnAt)));
            await Shoot("12_applied", "時間を進めると次の Tick の始めに当たる（植えた草・焼け跡の燃えさし）");

            var limitB = eco.EndTick + 10;
            for (var i = 0; i < limitB && flow.Screen == FlowScreen.Playing; i++) { flow.StepTicks(1); }
            if (eco.Outcome != Outcome.Lost) { throw new InvalidOperationException($"介入なしで絶滅しません（{Texts.OutcomeText(eco)}）"); }
            await Shoot("13_result_lost", "結果：介入しないと草食が増えて草を食べ減らし、遅れて増えた肉食が草食を食べ減らした後に飢えて絶えて負ける（赤い縦線が絶滅）");
        }

        /// <summary>ID の一番小さい、その種の個体の位置。</summary>
        private static Vec2i FirstOf(Ecosystem eco, Animal animal)
        {
            foreach (var c in eco.Creatures)
            {
                if (c.Animal == animal && !c.Gone) { return c.Position; }
            }

            throw new InvalidOperationException($"{animal} がいません");
        }

        private static Vec2i WaterCell(EcoMap map)
        {
            for (var i = 0; i < map.CellCount; i++)
            {
                if (map.GroundAt(i) == Ground.Water) { return map.PointOf(i); }
            }

            throw new InvalidOperationException("水がありません");
        }

        /// <summary>辺 <paramref name="side"/> の正方形のうち、草食が一番多い位置（左上）。</summary>
        private static Vec2i DensestHerbivores(Ecosystem eco, int side)
        {
            var map = eco.Map;
            var best = -1;
            var at = Vec2i.Zero;
            for (var y = 0; y + side <= map.Height; y++)
            {
                for (var x = 0; x + side <= map.Width; x++)
                {
                    var n = 0;
                    for (var dy = 0; dy < side; dy++)
                    {
                        for (var dx = 0; dx < side; dx++)
                        {
                            if (eco.HerbivoreAt(new Vec2i(x + dx, y + dy)) != null) { n++; }
                        }
                    }

                    if (n > best)
                    {
                        best = n;
                        at = new Vec2i(x, y);
                    }
                }
            }

            return at;
        }
    }
}
