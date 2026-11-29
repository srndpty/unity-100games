using System;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 人間の席の操縦役。CPU と同じ判断（<see cref="CpuHero"/>）の命令を、実際の右クリック・キー・HUD のボタンの意図に変えて Flow へ送る。
    /// 送るたびに Flow が実行した命令の通し番号と中身を照合し、狙った命令になったかを数える（048・059）。
    /// テスト・撮影で使う（実時間の入力は通さず、呼んだ時点で意図を当てる）。
    /// </summary>
    public sealed class Pilot
    {
        private readonly CpuSettings _settings;
        private CpuHero? _brain;
        private int _serial = -1;

        public Pilot(CpuSettings settings)
        {
            _settings = (settings ?? throw new ArgumentNullException(nameof(settings))).Copy();
        }

        /// <summary>送った命令の数と、狙いどおりに実行された数・違う命令になった数・届かなかった数。</summary>
        public int Sent { get; private set; }

        public int Executed { get; private set; }

        public int Mismatched { get; private set; }

        public int Lost { get; private set; }

        /// <summary>今の判断の状態（撮影・テストの表示用）。</summary>
        public CpuMode Mode => _brain?.Mode ?? CpuMode.Farm;

        /// <summary>この Tick の判断を意図にして送る（対戦中だけ）。</summary>
        public void Act(MobaFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var match = flow.Match;
            if (flow.Screen != FlowScreen.Playing || match == null || match.Status != MatchStatus.Running) { return; }
            if (_brain == null || _serial != flow.MatchSerial)
            {
                // 試合が替わったら判断の状態を捨てる（023）。
                _brain = new CpuHero(MobaFlow.Human, _settings, flow.MatchSeed);
                _serial = flow.MatchSerial;
            }

            var bought = false;
            foreach (var c in _brain.Think(match))
            {
                Send(flow, c, ref bought);
            }

            if (bought && flow.ShopOpen)
            {
                flow.Press(InputButton.Shop);
                flow.FlushIntents();
            }
        }

        private void Send(MobaFlow flow, Command c, ref bool shopping)
        {
            var match = flow.Match!;
            switch (c.Kind)
            {
                case CommandKind.Move:
                    // 敵の上を右クリックすると攻撃になるので、その移動は送らない（届かなかったと数える）。
                    if (flow.EnemyAt(c.Point) != null)
                    {
                        Lost++;
                        return;
                    }

                    Expect(flow, c, () => flow.Enqueue(Intent.Right(c.Point, flow.Version)));
                    break;
                case CommandKind.Attack:
                    {
                        var t = match.Find(c.Target);
                        if (t == null)
                        {
                            Lost++;
                            return;
                        }

                        Expect(flow, c, () => flow.Enqueue(Intent.Right(t.Position, flow.Version)));
                        break;
                    }

                case CommandKind.AttackMove:
                    flow.Press(InputButton.AttackMove);
                    flow.FlushIntents();
                    Expect(flow, c, () => flow.Enqueue(Intent.Down(c.Point, flow.Version)));
                    break;
                case CommandKind.Stop:
                    Expect(flow, c, () => flow.Press(InputButton.Stop));
                    break;
                case CommandKind.Cast:
                    Expect(flow, c, () => flow.Enqueue(Intent.Skill(c.Slot, c.Point)));
                    break;
                case CommandKind.Buy:
                    if (!flow.ShopOpen)
                    {
                        flow.Press(InputButton.Shop);
                        flow.FlushIntents();
                    }

                    shopping = true;
                    Expect(flow, c, () => flow.Enqueue(Intent.Ui(UiAction.Buy, flow.Version, (int)c.Upgrade)));
                    break;
            }
        }

        private void Expect(MobaFlow flow, Command c, Action send)
        {
            var before = flow.CommandSerial;
            send();
            flow.FlushIntents();
            Sent++;
            if (flow.CommandSerial == before)
            {
                Lost++;
                return;
            }

            if (flow.CommandSerial != before + 1 || flow.LastCommand == null || !Same(flow.LastCommand.Value, c))
            {
                Mismatched++;
                return;
            }

            Executed++;
        }

        private static bool Same(Command a, Command b) =>
            a.Kind == b.Kind && a.Target == b.Target && a.Slot == b.Slot && a.Upgrade == b.Upgrade
            && (a.Kind is CommandKind.Attack or CommandKind.Stop or CommandKind.Buy || a.Point == b.Point);
    }
}
