using System;
using Game.Core;
using IntGeometry;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>呼ばれた回数と、最後に読んだ結果を数える保存領域（書き込みは失敗した分も数える）。</summary>
    internal sealed class ProbeStore : ISaveStore
    {
        private readonly ISaveStore _inner;

        public ProbeStore(ISaveStore inner) => _inner = inner;

        public int Reads { get; private set; }

        public int WriteCalls { get; private set; }

        public int Deletes { get; private set; }

        /// <summary>読んだ直後に呼ぶ（読んでから書くまでの間の変化を起こす）。</summary>
        public Action<SaveReadStatus, string>? OnRead { get; set; }

        public SaveReadStatus TryRead(out string content, out string failure)
        {
            Reads++;
            var status = _inner.TryRead(out content, out failure);
            OnRead?.Invoke(status, content);
            return status;
        }

        public bool TryWrite(string content, out string failure)
        {
            WriteCalls++;
            return _inner.TryWrite(content, out failure);
        }

        public bool TryDelete(out string failure)
        {
            Deletes++;
            return _inner.TryDelete(out failure);
        }
    }

    /// <summary>保存のテストで共通の手順。操作は全てメニューの意図で送る。</summary>
    internal static class SaveSteps
    {
        public const string Locked = "他のプロセスが使用中です";
        public const string Broken = "kind=house\nversion=1\nこわれた本文\n";

        /// <summary><see cref="Broken"/> と違う中身で、拒否の理由は同じ。</summary>
        public const string Broken2 = "kind=house\nversion=1\n別のこわれた本文\n";

        /// <summary>既存のセーブ A：ふたり暮らしを設計図の半分まで建てた家（床・壁・家具・使った額が新しい家と違う）。</summary>
        public static string HouseA()
        {
            var b = new Builder(HouseRules.Default, 1);
            var plan = Blueprints.For(b.Rules, 1);
            for (var i = 0; i < plan.Count - 2; i++) { Assert.That(b.Apply(plan[i]), Is.EqualTo(Refusal.None)); }
            Assert.That(b.House.Pieces.Count, Is.GreaterThan(3));
            return HouseSaveCodec.Encode(b);
        }

        public static BuildFlow NewFlow(ISaveStore store) => new(new HouseConfig(), store);

        /// <summary>タイトルから依頼を選んで始める。</summary>
        public static void StartNew(BuildFlow flow, int brief = 0)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Pick(flow, BuildFlow.TitleStart);
            Pick(flow, brief);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Editing));
        }

        /// <summary>床を 1 列張り、植物を置く（使った額・床・家具・次の番号が変わる）。<paramref name="row"/> は 0〜11。</summary>
        public static void Build(BuildFlow flow, int row)
        {
            var before = flow.Builder!.House.Pieces.Count;
            FlowTests.Gesture(flow, Command.PaintFloor(new Vec2i(0, row), new Vec2i(2, row), FloorKind.Tile));
            FlowTests.Gesture(flow, Command.PlaceFurniture(18, new Vec2i(1, row), 0));
            Assert.That(flow.Builder.House.Pieces.Count, Is.EqualTo(before + 1));
        }

        public static void Key(BuildFlow flow, InputKey key) => FlowTests.Send(flow, Intent.KeyPress(key));

        public static void Pick(BuildFlow flow, int row) => FlowTests.Send(flow, Intent.Pick(PickTarget.Menu, row, flow.PickVersion));

        /// <summary>編集中なら一時停止してから、一時停止の行を選ぶ。</summary>
        public static void Pause(BuildFlow flow, int row)
        {
            if (flow.Screen == FlowScreen.Editing) { Key(flow, InputKey.Back); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Pick(flow, row);
        }

        public static void Save(BuildFlow flow) => Pause(flow, BuildFlow.PauseSave);

        public static void Yes(BuildFlow flow) => Pick(flow, BuildFlow.ConfirmYes);

        public static void No(BuildFlow flow) => Pick(flow, BuildFlow.ConfirmCancel);

        public static Builder Read(string? content)
        {
            Assert.That(HouseSaveCodec.TryDecode(HouseRules.Default, content, out var b, out var error), Is.True, error?.Message);
            return b!;
        }

        /// <summary>保存対象を 1 つずつ比べる（ハッシュだけに頼らない）。</summary>
        public static void AssertSameHouse(Builder actual, Builder expected)
        {
            Assert.That(actual.BriefIndex, Is.EqualTo(expected.BriefIndex), "依頼");
            Assert.That(actual.Spent, Is.EqualTo(expected.Spent), "使った額");
            Assert.That(actual.Remaining, Is.EqualTo(expected.Remaining), "残り");
            Assert.That(actual.House.NextId, Is.EqualTo(expected.House.NextId), "次の番号");
            Assert.That(actual.House.Pieces, Is.EqualTo(expected.House.Pieces), "家具");
            for (var i = 0; i < Lot.CellCount; i++) { Assert.That(actual.House.FloorAt(Lot.CellAt(i)), Is.EqualTo(expected.House.FloorAt(Lot.CellAt(i))), $"床 {i}"); }
            for (var i = 0; i < Lot.EdgeCount; i++) { Assert.That(actual.House.EdgeAt(Edge.FromIndex(i)), Is.EqualTo(expected.House.EdgeAt(Edge.FromIndex(i))), $"辺 {i}"); }
        }
    }
}
