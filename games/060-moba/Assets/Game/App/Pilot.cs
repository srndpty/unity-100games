using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 人間の席の操縦役。CPU と同じ判断（<see cref="CpuHero"/>）の命令を、実際の右クリック・キー・HUD のボタンの意図に変えて Flow へ送る。
    /// 送るたびに Flow が実行した命令の通し番号・中身・結果を照合し、判断の命令ごとに次のどれか 1 つに数える（048・059）：
    /// 受理（狙いどおりの命令が受け付けられた）・拒否（狙いどおりの命令が届いたが Core が拒否した）・取り違え（違う命令になった）・届かず（意図にできなかった・届かなかった）。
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

        /// <summary>判断が出した命令の数（＝ 受理 ＋ 拒否 ＋ 取り違え ＋ 届かず）。</summary>
        public int Planned { get; private set; }

        public int Accepted { get; private set; }

        public int Rejected { get; private set; }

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

            Send(flow, _brain.Think(match));
        }

        /// <summary>
        /// 命令の列を順に意図にして送る。強化の画面はモーダルなので、購入の前に開き、購入以外の命令の前と列の終わりに閉じる
        /// （購入の後の移動が、開いたままの画面に捨てられないようにする）。
        /// </summary>
        public void Send(MobaFlow flow, IReadOnlyList<Command> commands)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (commands == null) { throw new ArgumentNullException(nameof(commands)); }
            foreach (var c in commands)
            {
                Planned++;
                if (c.Kind != CommandKind.Buy) { CloseShop(flow); }
                SendOne(flow, c);
            }

            CloseShop(flow);
        }

        private static void CloseShop(MobaFlow flow)
        {
            if (!flow.ShopOpen) { return; }
            flow.Press(InputButton.Shop);
            flow.FlushIntents();
        }

        private void SendOne(MobaFlow flow, Command c)
        {
            var match = flow.Match;
            if (match == null || flow.Screen != FlowScreen.Playing)
            {
                Lost++;
                return;
            }

            switch (c.Kind)
            {
                case CommandKind.Move:
                    // 敵の上を右クリックすると攻撃になるので、その移動は送らない（届かずと数える）。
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
                    Expect(flow, c, () => flow.Enqueue(Intent.Skill(c.Slot, c.Point, flow.ModeVersion)));
                    break;
                case CommandKind.Buy:
                    if (!flow.ShopOpen)
                    {
                        flow.Press(InputButton.Shop);
                        flow.FlushIntents();
                    }

                    Expect(flow, c, () => flow.Enqueue(Intent.Ui(UiAction.Buy, flow.Version, (int)c.Upgrade)));
                    break;
                default:
                    Lost++;
                    break;
            }
        }

        private void Expect(MobaFlow flow, Command c, Action send)
        {
            var before = flow.CommandSerial;
            send();
            flow.FlushIntents();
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

            if (flow.LastRejection == Rejection.None) { Accepted++; }
            else { Rejected++; }
        }

        private static bool Same(Command a, Command b) =>
            a.Kind == b.Kind && a.Target == b.Target && a.Slot == b.Slot && a.Upgrade == b.Upgrade
            && (a.Kind is CommandKind.Attack or CommandKind.Stop or CommandKind.Buy || a.Point == b.Point);
    }
}
