using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Game.Core;
using IntGeometry;

namespace Game.App
{
    /// <summary>
    /// 操縦役：設計図の命令を、人と同じ入力（道具のキー・カタログの札・R・敷地の押す／離す）に変えて Flow に送る。
    /// 1 歩ごとに Flow の命令の記録で、ちょうど 1 つの命令が送られ、それが設計図の命令そのもので、受理されたかを確かめる（059・069）。
    /// 確かめられなかった歩は <see cref="Failures"/> に理由を残す。撮影と PlayMode で 1 歩ずつ進められる。
    /// </summary>
    public sealed class Architect
    {
        private readonly Command[] _plan;
        private readonly List<string> _failures = new();
        private readonly ReadOnlyCollection<string> _failuresView;

        public Architect(IReadOnlyList<Command> plan)
        {
            // 渡されたリストを後から書き換えられても、建てる命令は変わらない（012）
            _plan = new List<Command>(plan ?? throw new ArgumentNullException(nameof(plan))).ToArray();
            _failuresView = _failures.AsReadOnly();
        }

        /// <summary>次に建てる設計図の命令の番号。</summary>
        public int Next { get; private set; }

        public bool Done => Next >= _plan.Length;

        public int Total => _plan.Length;

        /// <summary>送った命令・記録で受理を確かめた命令の数。</summary>
        public int Sent { get; private set; }

        public int Confirmed { get; private set; }

        /// <summary>確かめられなかった命令（読み取り専用の窓口。キャストしても書き換えられない、012）。</summary>
        public IReadOnlyList<string> Failures => _failuresView;

        /// <summary>全ての命令を建てる（編集中の Flow で）。</summary>
        public void BuildAll(BuildFlow flow)
        {
            while (Step(flow)) { }
        }

        /// <summary>設計図の次の命令を 1 つ建てる。建てる物が残っていなければ false。</summary>
        public bool Step(BuildFlow flow)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (Done) { return false; }
            if (flow.Screen != FlowScreen.Editing || flow.Builder == null)
            {
                _failures.Add($"{Next + 1} 手目：編集中ではありません（{flow.Screen}）");
                Next = _plan.Length;
                return false;
            }

            var want = _plan[Next];
            Next++;
            var before = flow.Executed;
            foreach (var intent in Gesture(flow, want)) { flow.Enqueue(intent); }
            flow.FlushIntents();
            Sent++;
            if (flow.Executed != before + 1)
            {
                _failures.Add($"{Next} 手目 {want}：送られた命令の数が {flow.Executed - before}");
                return true;
            }

            var record = flow.Find(flow.Executed);
            if (record is not CommandRecord r || r.Serial != flow.Serial)
            {
                _failures.Add($"{Next} 手目 {want}：記録がありません");
                return true;
            }

            if (r.Command != want)
            {
                _failures.Add($"{Next} 手目：{want} のつもりが {r.Command}");
                return true;
            }

            if (r.Refusal != Refusal.None)
            {
                _failures.Add($"{Next} 手目 {want}：拒否 {r.Refusal}");
                return true;
            }

            Confirmed++;
            return true;
        }

        /// <summary>命令を人の入力の列にする（道具 → 種類 → 向き → 押す → 離す）。</summary>
        public static IReadOnlyList<Intent> Gesture(BuildFlow flow, Command c)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var list = new List<Intent>();
            var v = flow.PickVersion;
            switch (c.Kind)
            {
                case CommandKind.PaintFloor:
                    list.Add(Intent.Pick(PickTarget.Floor, (int)c.Floor, v));
                    Drag(list, LotPoint.CellCenter(c.From), LotPoint.CellCenter(c.To), v);
                    break;
                case CommandKind.BuildWalls:
                    list.Add(Intent.KeyPress(InputKey.ToolWall));
                    Drag(list, LotPoint.CornerPoint(c.From), LotPoint.CornerPoint(c.To), v);
                    break;
                case CommandKind.PlaceDoor:
                case CommandKind.PlaceWindow:
                    {
                        list.Add(Intent.KeyPress(c.Kind == CommandKind.PlaceDoor ? InputKey.ToolDoor : InputKey.ToolWindow));
                        var p = LotPoint.EdgePoint(c.Edge);
                        Drag(list, p, p, v);
                        break;
                    }

                case CommandKind.PlaceFurniture:
                    {
                        list.Add(Intent.Pick(PickTarget.Furniture, c.Furniture, v));
                        for (var r = flow.Rotation; r != c.Rotation; r = (r + 1) % 4) { list.Add(Intent.KeyPress(InputKey.Rotate)); }
                        var p = LotPoint.CellCenter(c.From);
                        Drag(list, p, p, v);
                        break;
                    }

                case CommandKind.RemoveFurniture:
                    {
                        list.Add(Intent.KeyPress(InputKey.ToolRemove));
                        if (!flow.Builder!.House.TryGetPiece(c.PieceId, out var piece)) { throw new ArgumentException($"家具 #{c.PieceId} はありません", nameof(c)); }
                        var p = LotPoint.CellCenter(piece.Origin);
                        Drag(list, p, p, v);
                        break;
                    }

                default:
                    throw new ArgumentException($"操縦役が建てない命令です：{c}", nameof(c));
            }

            return list;
        }

        private static void Drag(List<Intent> list, Vec2i from, Vec2i to, int version)
        {
            list.Add(Intent.Press(from, version));
            list.Add(Intent.Release(to, version));
        }
    }
}
