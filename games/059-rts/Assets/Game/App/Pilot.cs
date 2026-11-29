using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 操縦役：人間の陣営を CPU の頭（<see cref="CpuPlayer"/>）で考え、その指示を実際のプレイと同じ入力（クリック・右クリック・キー・HUD のボタン）に変えて Flow に送る（撮影・テスト用）。
    /// 兵への指示は「全ての兵を選ぶ」キーでまとめて選んで送る。Tick ごとに 1 回 <see cref="Drive"/> を呼ぶ。
    /// 指示ごとに Flow の指示の通し番号と結果で、実行されたかを確かめる（048）。
    /// </summary>
    public sealed class Pilot
    {
        private const int MaxSteps = 6;

        private readonly CpuSettings _settings;
        private readonly Queue<Command> _plan = new();
        private CpuPlayer? _brain;
        private int _serial = -1;
        private Command? _current;
        private int _steps;
        private bool _awaiting;
        private int _expect;

        public Pilot(CpuSettings settings)
        {
            _settings = settings?.Copy() ?? throw new ArgumentNullException(nameof(settings));
        }

        /// <summary>攻める時刻を 6 分まで遅らせた頭（撮影で、先に CPU の攻撃を受ける場面を作る）。</summary>
        public static CpuSettings PatientBrain() => new() { FirstAttackTicks = 7200 };

        /// <summary>実行された指示・受け付けられなかった（または諦めた）指示の数。</summary>
        public int Done { get; private set; }

        public int Failed { get; private set; }

        public void Drive(RtsFlow flow, Action<Intent> send)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (send == null) { throw new ArgumentNullException(nameof(send)); }
            if (flow.MatchSerial != _serial)
            {
                _serial = flow.MatchSerial;
                _brain = new CpuPlayer(RtsFlow.Human, _settings, flow.MatchSeed);
                _plan.Clear();
                _current = null;
                _awaiting = false;
            }

            if (!flow.IsPlaying || _brain == null)
            {
                _awaiting = false;
                _current = null;
                return;
            }

            var match = flow.Match!;
            if (_awaiting)
            {
                if (flow.CommandSerial == _expect && flow.LastRejection == Rejection.None) { Done++; }
                else { Failed++; }
                _awaiting = false;
                _current = null;
            }

            if (_current == null)
            {
                if (_plan.Count == 0)
                {
                    foreach (var c in _brain.Think(match)) { _plan.Enqueue(c); }
                }

                if (_plan.Count == 0) { return; }
                _current = _plan.Dequeue();
                _steps = 0;
            }

            if (++_steps > MaxSteps)
            {
                Failed++;
                _current = null;
                return;
            }

            Step(flow, match, _current, send);
        }

        private void Step(RtsFlow flow, Match match, Command c, Action<Intent> send)
        {
            switch (c.Kind)
            {
                case CommandKind.Train:
                    {
                        var b = match.BuildingById(c.Target);
                        if (b == null) { Drop(); return; }
                        if (flow.SelectedBuilding != b.Id) { Click(flow, send, b.Rect.CenterUnits); return; }
                        Final(flow, send, Intent.Ui(UiAction.Train, flow.Version, unit: c.Unit).AsMouse());
                        return;
                    }

                case CommandKind.Gather:
                case CommandKind.Resume:
                    {
                        var w = match.UnitById(c.Units[0]);
                        if (w == null) { Drop(); return; }
                        if (!Only(flow, w.Id)) { Click(flow, send, w.Position); return; }
                        var target = c.Kind == CommandKind.Gather ? match.NodeById(c.Target)?.Rect.CenterUnits : match.BuildingById(c.Target)?.Rect.CenterUnits;
                        if (target is not { } p) { Drop(); return; }
                        Final(flow, send, Intent.Right(p, flow.Version));
                        return;
                    }

                case CommandKind.Build:
                    {
                        var w = match.UnitById(c.Units[0]);
                        if (w == null) { Drop(); return; }
                        if (!Only(flow, w.Id)) { Click(flow, send, w.Position); return; }
                        if (flow.Mode != PointerMode.Place || flow.PlaceKind != c.Building)
                        {
                            send(Intent.Press(c.Building == BuildingKind.Barracks ? InputButton.BuildBarracks : InputButton.BuildDepot));
                            return;
                        }

                        var size = match.Rules.Size(c.Building);
                        Final(flow, send, Intent.Down(new CellRect(c.CellX, c.CellY, size, size).CenterUnits, false, flow.Version));
                        return;
                    }

                case CommandKind.Move:
                case CommandKind.AttackMove:
                    {
                        if (!AllArmy(flow, match)) { send(Intent.Press(InputButton.SelectArmy)); return; }
                        if (flow.Selected.Count == 0) { Drop(); return; }
                        if (flow.Mode != PointerMode.AttackMove) { send(Intent.Press(InputButton.AttackMove)); return; }
                        Final(flow, send, Intent.Down(c.Point, false, flow.Version));
                        return;
                    }

                default:
                    // 作業員の突撃・停止は使わない。
                    Drop();
                    return;
            }
        }

        private static bool Only(RtsFlow flow, int id) => flow.Selected.Count == 1 && flow.Selected[0] == id;

        private static bool AllArmy(RtsFlow flow, Match match)
        {
            var n = 0;
            foreach (var u in match.Units)
            {
                if (u.Side == RtsFlow.Human && u.Kind != UnitKind.Worker) { n++; }
            }

            if (n != flow.Selected.Count) { return false; }
            foreach (var id in flow.Selected)
            {
                if (match.UnitById(id) is not { Kind: not UnitKind.Worker }) { return false; }
            }

            return true;
        }

        private static void Click(RtsFlow flow, Action<Intent> send, Vec2i p)
        {
            send(Intent.Down(p, false, flow.Version));
            send(Intent.Up(p, false, flow.Version));
        }

        private void Final(RtsFlow flow, Action<Intent> send, Intent intent)
        {
            send(intent);
            _awaiting = true;
            _expect = flow.CommandSerial + 1;
        }

        private void Drop()
        {
            Failed++;
            _current = null;
        }
    }
}
