using System;
using System.Collections.Generic;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 操縦役：人間の陣営を CPU の頭（<see cref="CpuPlayer"/>）で考え、その指示を実際のプレイと同じ入力（クリック・Shift ＋ クリック・右クリック・キー・HUD のボタン）に変えて Flow に送る（撮影・テスト用）。
    /// 指示の対象のユニットの集合をそのまま選び（クリックで 1 体、Shift ＋ クリックで足す）、移動と攻撃移動を区別する。Tick ごとに 1 回 <see cref="Drive"/> を呼ぶ。
    /// 実行の確認は、Flow の指示の通し番号に加えて、最後の指示の内容（種類・対象のユニット・相手・点・建物と場所・兵種）が頭の指示と同じかで行う（048）。
    /// 入力に変える途中で対象が倒れた・点の上に別の物があるなどで成り立たなくなった指示は、失効として数える。
    /// </summary>
    public sealed class Pilot
    {
        private const int MaxSteps = 80;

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

        /// <summary>攻める時刻を 4 分まで遅らせた頭（撮影で、先に CPU の攻撃を受ける場面を作る）。</summary>
        public static CpuSettings PatientBrain() => new() { FirstAttackTicks = 4800 };

        /// <summary>頭の指示と同じ内容で実行された指示の数。</summary>
        public int Done { get; private set; }

        /// <summary>入力は届いたが、実行された指示が頭の指示と違った・拒否された数（0 のはず）。</summary>
        public int Mismatched { get; private set; }

        /// <summary>入力に変える途中で成り立たなくなった（対象が倒れた・選べない・点の上に別の物がある・手順が長すぎる）指示の数。</summary>
        public int Expired { get; private set; }

        /// <summary>頭（テスト用）。</summary>
        public CpuPlayer? Brain => _brain;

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
                var ok = flow.CommandSerial == _expect && flow.LastRejection == Rejection.None && flow.LastCommand is { } last && Same(last, _current!);
                if (ok) { Done++; }
                else { Mismatched++; }
                _brain.Report(_current!, ok ? Rejection.None : flow.LastRejection == Rejection.None ? Rejection.InvalidValue : flow.LastRejection);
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
                Expire();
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
                        if (b == null) { Expire(); return; }
                        if (flow.SelectedBuilding != b.Id) { Click(flow, send, b.Rect.CenterUnits, false); return; }
                        Final(flow, send, Intent.Ui(UiAction.Train, flow.Version, unit: c.Unit, selection: flow.SelectionVersion).AsMouse());
                        return;
                    }

                case CommandKind.Gather:
                case CommandKind.Resume:
                case CommandKind.Attack:
                    {
                        if (!SelectExactly(flow, match, c.Units, send)) { return; }
                        var p = c.Kind == CommandKind.Gather ? match.NodeById(c.Target)?.Rect.CenterUnits
                            : match.UnitById(c.Target)?.Position ?? match.BuildingById(c.Target)?.Rect.CenterUnits;
                        if (p is not { } point || !RightClickMeans(flow, match, point, c)) { Expire(); return; }
                        Final(flow, send, Intent.Right(point, flow.Version));
                        return;
                    }

                case CommandKind.Build:
                    {
                        if (!SelectExactly(flow, match, c.Units, send)) { return; }
                        if (flow.Mode != PointerMode.Place || flow.PlaceKind != c.Building)
                        {
                            send(Intent.Press(c.Building == BuildingKind.Barracks ? InputButton.BuildBarracks : InputButton.BuildDepot));
                            return;
                        }

                        var size = match.Rules.Size(c.Building);
                        Final(flow, send, Intent.Down(new CellRect(c.CellX, c.CellY, size, size).CenterUnits, false, flow.Version));
                        return;
                    }

                case CommandKind.AttackMove:
                    {
                        if (!SelectExactly(flow, match, c.Units, send)) { return; }
                        if (flow.Mode != PointerMode.AttackMove) { send(Intent.Press(InputButton.AttackMove)); return; }
                        Final(flow, send, Intent.Down(c.Point, false, flow.Version));
                        return;
                    }

                case CommandKind.Move:
                    {
                        if (!SelectExactly(flow, match, c.Units, send)) { return; }
                        if (!RightClickMeans(flow, match, c.Point, c)) { Expire(); return; }
                        Final(flow, send, Intent.Right(c.Point, flow.Version));
                        return;
                    }

                case CommandKind.Stop:
                    if (!SelectExactly(flow, match, c.Units, send)) { return; }
                    Final(flow, send, Intent.Press(InputButton.Stop));
                    return;
                default:
                    Expire();
                    return;
            }
        }

        /// <summary>
        /// 選択が指示の対象と同じ集合か。違えば 1 つ入力を送って false：余分を選んでいれば最初の 1 体をクリックで選び直し、足りなければ Shift ＋ クリックで足す。
        /// クリックする点で別のユニットが選ばれる（中心がもっと近い）なら、正しく選べないので失効にする。
        /// </summary>
        private bool SelectExactly(RtsFlow flow, Match match, IReadOnlyList<int> ids, Action<Intent> send)
        {
            foreach (var id in ids)
            {
                if (match.UnitById(id) == null)
                {
                    Expire();
                    return false;
                }
            }

            var extra = false;
            foreach (var id in flow.Selected)
            {
                if (!Contains(ids, id)) { extra = true; }
            }

            if (extra || flow.Selected.Count == 0 || flow.SelectedBuilding >= 0) { return ClickUnit(flow, match, ids[0], false, send); }
            foreach (var id in ids)
            {
                if (!Contains(flow.Selected, id)) { return ClickUnit(flow, match, id, true, send); }
            }

            return true;
        }

        private bool ClickUnit(RtsFlow flow, Match match, int id, bool shift, Action<Intent> send)
        {
            var u = match.UnitById(id)!;
            if (flow.UnitAt(u.Position, RtsFlow.Human)?.Id != id)
            {
                Expire();
                return false;
            }

            Click(flow, send, u.Position, shift);
            return false;
        }

        /// <summary>右クリックがその点で指示と同じ意味になるか（攻撃なら相手、採掘なら資源、続きなら自分の基礎、移動なら何もない地面）。</summary>
        private static bool RightClickMeans(RtsFlow flow, Match match, Vec2i p, Command c)
        {
            var foe = flow.UnitAt(p, RtsFlow.Computer)?.Id ?? flow.BuildingAt(p, RtsFlow.Computer)?.Id ?? -1;
            return c.Kind switch
            {
                CommandKind.Attack => foe == c.Target,
                CommandKind.Gather => foe < 0 && flow.NodeAt(p)?.Id == c.Target,
                CommandKind.Resume => foe < 0 && flow.NodeAt(p) == null && flow.BuildingAt(p, RtsFlow.Human) is { Complete: false } b && b.Id == c.Target,
                CommandKind.Move => foe < 0 && flow.NodeAt(p) == null && flow.BuildingAt(p, RtsFlow.Human) is not { Complete: false } && match.Grid.Inside(Space.CellOf(p.X), Space.CellOf(p.Y)),
                _ => false,
            };
        }

        /// <summary>実行された指示が頭の指示と同じか（ユニットは集合として比べる）。</summary>
        public static bool Same(Command a, Command b)
        {
            if (a == null) { throw new ArgumentNullException(nameof(a)); }
            if (b == null) { throw new ArgumentNullException(nameof(b)); }
            if (a.Kind != b.Kind || a.Units.Count != b.Units.Count) { return false; }
            foreach (var id in a.Units)
            {
                if (!Contains(b.Units, id)) { return false; }
            }

            return a.Kind switch
            {
                CommandKind.Move or CommandKind.AttackMove => a.Point == b.Point,
                CommandKind.Attack or CommandKind.Gather or CommandKind.Resume or CommandKind.CancelFoundation => a.Target == b.Target,
                CommandKind.Build => a.Building == b.Building && a.CellX == b.CellX && a.CellY == b.CellY,
                CommandKind.Train => a.Target == b.Target && a.Unit == b.Unit,
                CommandKind.CancelTrain => a.Target == b.Target && a.Slot == b.Slot,
                _ => true,
            };
        }

        private static bool Contains(IReadOnlyList<int> list, int id)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] == id) { return true; }
            }

            return false;
        }

        private static void Click(RtsFlow flow, Action<Intent> send, Vec2i p, bool shift)
        {
            send(Intent.Down(p, shift, flow.Version));
            send(Intent.Up(p, shift, flow.Version));
        }

        private void Final(RtsFlow flow, Action<Intent> send, Intent intent)
        {
            send(intent);
            _awaiting = true;
            _expect = flow.CommandSerial + 1;
        }

        private void Expire()
        {
            Expired++;
            _brain?.Report(_current!, Rejection.InvalidValue);
            _current = null;
        }
    }
}
