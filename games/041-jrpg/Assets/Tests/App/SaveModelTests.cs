using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>
    /// 保存先の簡単な参照モデルと、固定シードの操作列の照合。モデルは「ディスクの中身」「最後に見た状態」「確かめている相手」だけを持ち、
    /// 製品の SaveSlot・SnapshotSave は使わない。
    /// </summary>
    public sealed class SaveModelTests
    {
        /// <summary>どの環境でも同じ列になる小さな乱数（xorshift）。</summary>
        private sealed class Dice
        {
            private uint _state;

            public Dice(int seed) => _state = unchecked((uint)seed * 2654435769u) | 1u;

            public int Next(int count)
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                return (int)((_state >> 8) % (uint)count);
            }
        }

        private enum Seen
        {
            Missing,
            Own,
            Found,
            Unreadable,
            Broken,
            Vanished,
        }

        private enum At
        {
            Title,
            Church,
            Asking,
        }

        private sealed class Model
        {
            private readonly ProbeStore _store;
            private string? _asked;

            public Model(ProbeStore store)
            {
                (_store, Content) = (store, store.Content);
                Seen = ReadFails ? Seen.Unreadable : Content == null ? Seen.Missing : IsBroken ? Seen.Broken : Seen.Own;
            }

            public string? Content { get; set; }

            public Seen Seen { get; private set; }

            public At At { get; set; }

            public int Writes { get; private set; }

            public int Saves { get; private set; }

            public bool Readable => Seen is Seen.Own or Seen.Found;

            private bool ReadFails => _store.ReadFailure != null || _store.ReadThrows;

            private bool IsBroken => Content is SaveSteps.Broken or SaveSteps.Broken2;

            public void Reread()
            {
                if (ReadFails) { Seen = Seen.Unreadable; }
                else if (Content == null) { Seen = Seen is Seen.Missing or Seen.Own or Seen.Found ? Seen.Missing : Seen.Vanished; }
                else if (IsBroken) { Seen = Seen.Broken; }
                else { Seen = Seen == Seen.Own ? Seen.Own : Seen.Found; }
            }

            public void Pray(string text)
            {
                Reread();
                if (Seen is Seen.Missing or Seen.Own) { Write(text); }
                else if (Seen != Seen.Unreadable) { (_asked, At) = (Content, At.Asking); }
            }

            public void Agree(string text)
            {
                var before = Seen;
                Reread();
                At = At.Church;
                if (Seen == before && Content == _asked) { Write(text); }
            }

            public bool Continue()
            {
                Reread();
                if (!Readable) { return false; }
                (Seen, At) = (Seen.Own, At.Church);
                return true;
            }

            private void Write(string text)
            {
                Writes++;
                if (_store.WriteFailure != null || _store.WriteThrows) { return; }
                (Content, Seen) = (text, Seen.Own);
                Saves++;
            }
        }

        private static readonly string[] _valid = { SaveSteps.Adventure(7), SaveSteps.Adventure(8, gold: 40) };

        [Test]
        public void RandomOperationsMatchTheModel([Range(1, 40)] int seed)
        {
            var dice = new Dice(seed);
            var store = new ProbeStore(new[] { null, _valid[0], SaveSteps.Broken }[seed % 3]) { ReadFailure = seed % 4 == 0 ? SaveSteps.Locked : null };
            var model = new Model(store);
            var flow = SaveSteps.NewFlow(store);
            var log = new List<string>();
            for (var i = 0; i < 400; i++)
            {
                log.Add(Outside(dice, model, store) ?? Step(dice, model, flow, store));
                var trace = $"{i}: {string.Join(" → ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";
                var at = flow.Screen == QuestScreen.Title ? At.Title : flow.ChurchMode == ChurchSubMode.OverwriteConfirm ? At.Asking : At.Church;
                Assert.That((at, flow.Screen is QuestScreen.Title or QuestScreen.Church), Is.EqualTo((model.At, true)), trace);
                Assert.That(store.Content, Is.EqualTo(model.Content), trace);
                Assert.That((store.WriteCalls, store.DeleteCalls, flow.AudioCues.Save), Is.EqualTo((model.Writes, 0, model.Saves)), trace);
                if (at == At.Title)
                {
                    Assert.That((flow.HasValidSave, SaveSteps.Has(flow, TitleOptionKind.Continue)), Is.EqualTo((model.Readable, model.Readable)), trace);
                    Assert.That(flow.CorruptSaveNotice.Length > 0, Is.EqualTo(model.Seen is Seen.Unreadable or Seen.Broken or Seen.Vanished), trace);
                }
            }

            foreach (var op in new[] { "いのる", "はじめから", "タイトルへ" }) { Assert.That(log.Contains(op), Is.True, op); }
        }

        /// <summary>外の変化。今の冒険のものになったセーブは外から変わらない（単一ライター）。確認の間は多めに起こす。</summary>
        private static string? Outside(Dice dice, Model model, ProbeStore store)
        {
            var asking = model.At == At.Asking;
            switch (dice.Next(asking ? 8 : 20))
            {
                case 0:
                    var read = dice.Next(4);
                    store.ReadFailure = read == 0 ? SaveSteps.Locked : null;
                    store.ReadThrows = read == 1;
                    return read == 0 ? "読めなくする" : read == 1 ? "読むと例外" : "読めるようにする";
                case 1:
                    var write = dice.Next(4);
                    store.WriteFailure = write == 0 ? SaveSteps.Full : null;
                    store.WriteThrows = write == 1;
                    return write == 0 ? "書けなくする" : write == 1 ? "書くと例外" : "書けるようにする";
                case 2 when model.Seen != Seen.Own:
                case 3 when asking:
                    var next = new[] { _valid[0], _valid[1], SaveSteps.Broken, SaveSteps.Broken2, null }[dice.Next(5)];
                    store.Content = model.Content = next;
                    return next == null ? "消える" : Array.IndexOf(_valid, next) >= 0 ? "別のセーブになる" : "壊れる";
                default:
                    return null;
            }
        }

        /// <summary>保存先の例外は入口から元のまま伝わる。</summary>
        private static void Do(ProbeStore store, Action act)
        {
            try
            {
                act();
            }
            catch (NotSupportedException error)
            {
                Assert.That(error, Is.SameAs(store.LastInjected));
            }
        }

        private static string Step(Dice dice, Model model, QuestFlow flow, ProbeStore store)
        {
            void Try(Action act) => Do(store, act);
            switch (model.At)
            {
                case At.Title when model.Readable && dice.Next(2) == 0:
                    Try(() => SaveSteps.Start(flow, TitleOptionKind.Continue));
                    if (!model.Continue()) { return "つづきからできない"; }
                    SaveSteps.ToChurch(flow);
                    return "つづきから";
                case At.Title when dice.Next(3) == 0:
                    SaveSteps.Start(flow, TitleOptionKind.HowTo);
                    Try(() => flow.TapButton(InputButton.Cancel));
                    if (model.Seen == Seen.Unreadable) { model.Reread(); }
                    return "あそびかた";
                case At.Title:
                    SaveSteps.Start(flow, TitleOptionKind.NewGame);
                    SaveSteps.ToChurch(flow);
                    model.At = At.Church;
                    return "はじめから";
                case At.Church when dice.Next(4) == 0:
                    Try(() => SaveSteps.ToTitle(flow));
                    model.At = At.Title;
                    model.Reread();
                    return "タイトルへ";
                case At.Church:
                    flow.World!.AddGold(1 + dice.Next(9));
                    Try(() => SaveSteps.Pray(flow));
                    model.Pray(SaveSteps.Text(flow.World));
                    return "いのる";
                case At.Asking when dice.Next(3) == 0:
                    SaveSteps.Key(flow, dice.Next(2) == 0 ? InputButton.Cancel : InputButton.Confirm);
                    model.At = At.Church;
                    return "やめる";
                default:
                    Try(() => SaveSteps.Agree(flow));
                    model.Agree(SaveSteps.Text(flow.World!));
                    return "上書きする";
            }
        }
    }
}
