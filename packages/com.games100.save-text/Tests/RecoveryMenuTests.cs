using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SaveText.TestSupport;

namespace SaveText.Tests
{
    /// <summary>復旧のメニュー：挟む位置、名前と操作と元の番号の一致、範囲外、独立性。期待値は並びを直接書く。</summary>
    public sealed class RecoveryMenuTests
    {
        private static readonly string[] _plain = { "A", "B", "C" };
        private static readonly string[] _other = { "X" };

        private static string Label(RecoveryAction action) => action switch
        {
            RecoveryAction.Retry => "再試行",
            RecoveryAction.Reload => "読み直し",
            RecoveryAction.Remake => "つくりなおし",
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        /// <summary>番号ごとに「名前＝操作または元の番号」を並べる。前後の範囲外も含める。</summary>
        private static string Describe(RecoveryMenu menu)
        {
            var items = menu.Items;
            Assert.That(menu.Count, Is.EqualTo(items.Length));
            var parts = new List<string>();
            for (var i = -1; i <= items.Length; i++)
            {
                var name = i < 0 || i == items.Length ? "外" : items[i];
                parts.Add($"{name}={menu.ActionAt(i)},{menu.BaseIndexAt(i)}");
            }

            return string.Join(" ", parts);
        }

        [TestCase(0, "", "外=None,-1 A=None,0 B=None,1 C=None,2 外=None,-1", -1)]
        [TestCase(1, "", "外=None,-1 A=None,0 B=None,1 C=None,2 外=None,-1", -1)]
        [TestCase(3, "", "外=None,-1 A=None,0 B=None,1 C=None,2 外=None,-1", -1)]
        [TestCase(0, "Retry", "外=None,-1 再試行=Retry,-1 A=None,0 B=None,1 C=None,2 外=None,-1", 0)]
        [TestCase(1, "Retry", "外=None,-1 A=None,0 再試行=Retry,-1 B=None,1 C=None,2 外=None,-1", 1)]
        [TestCase(3, "Retry", "外=None,-1 A=None,0 B=None,1 C=None,2 再試行=Retry,-1 外=None,-1", 3)]
        [TestCase(0, "Reload", "外=None,-1 読み直し=Reload,-1 A=None,0 B=None,1 C=None,2 外=None,-1", 0)]
        [TestCase(2, "Reload", "外=None,-1 A=None,0 B=None,1 読み直し=Reload,-1 C=None,2 外=None,-1", 2)]
        [TestCase(3, "Reload", "外=None,-1 A=None,0 B=None,1 C=None,2 読み直し=Reload,-1 外=None,-1", 3)]
        [TestCase(0, "Remake", "外=None,-1 つくりなおし=Remake,-1 A=None,0 B=None,1 C=None,2 外=None,-1", 0)]
        [TestCase(1, "Remake", "外=None,-1 A=None,0 つくりなおし=Remake,-1 B=None,1 C=None,2 外=None,-1", 1)]
        [TestCase(3, "Remake", "外=None,-1 A=None,0 B=None,1 C=None,2 つくりなおし=Remake,-1 外=None,-1", 3)]
        [TestCase(0, "Retry,Remake", "外=None,-1 再試行=Retry,-1 つくりなおし=Remake,-1 A=None,0 B=None,1 C=None,2 外=None,-1", 0)]
        [TestCase(1, "Retry,Remake", "外=None,-1 A=None,0 再試行=Retry,-1 つくりなおし=Remake,-1 B=None,1 C=None,2 外=None,-1", 1)]
        [TestCase(3, "Retry,Remake", "外=None,-1 A=None,0 B=None,1 C=None,2 再試行=Retry,-1 つくりなおし=Remake,-1 外=None,-1", 3)]
        public void NamesActionsAndNumbersAgree(int at, string actions, string expected, int first)
        {
            var given = actions.Split(',').Where(name => name.Length > 0)
                .Select(name => Enum.Parse<RecoveryAction>(name)).ToArray();
            var menu = new RecoveryMenu(_plain, at, given, Label);
            Assert.That(Describe(menu), Is.EqualTo(expected));
            Assert.That(menu.FirstRecovery, Is.EqualTo(first));
        }

        [Test]
        public void PlainMenuHasNoRecovery()
        {
            Assert.That(Describe(new RecoveryMenu("A", "B")), Is.EqualTo("外=None,-1 A=None,0 B=None,1 外=None,-1"));
            Assert.That(Describe(new RecoveryMenu()), Is.EqualTo("外=None,-1 外=None,-1"));
            Assert.That(new RecoveryMenu("A").FirstRecovery, Is.EqualTo(-1));
            Assert.That(Describe(new RecoveryMenu(Array.Empty<string>(), 0, new[] { RecoveryAction.Retry }, Label)),
                Is.EqualTo("外=None,-1 再試行=Retry,-1 外=None,-1"));
        }

        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void FarNumbersMeanNothing(int index)
        {
            var menu = new RecoveryMenu(_plain, 1, new[] { RecoveryAction.Retry }, Label);
            Assert.That((menu.ActionAt(index), menu.BaseIndexAt(index)), Is.EqualTo((RecoveryAction.None, -1)));
        }

        /// <summary>渡した配列と受け取った配列を書き換えても、メニューは変わらない。</summary>
        [Test]
        public void ChangingTheCallersArraysHasNoEffect()
        {
            var items = new[] { "A", "B" };
            var actions = new[] { RecoveryAction.Retry, RecoveryAction.Remake };
            var menu = new RecoveryMenu(items, 1, actions, Label);
            var plain = new RecoveryMenu(items);
            var before = Describe(menu);
            items[0] = items[1] = "書き換え";
            actions[0] = actions[1] = RecoveryAction.Reload;
            menu.Items[1] = "書き換え";
            Assert.That(Describe(menu), Is.EqualTo(before));
            Assert.That(string.Join(" ", plain.Items), Is.EqualTo("A B"));
        }

        /// <summary>後から作ったメニューは、前のメニューを変えない。</summary>
        [Test]
        public void MenusAreIndependent()
        {
            var first = new RecoveryMenu(_plain, 3, new[] { RecoveryAction.Retry, RecoveryAction.Remake }, Label);
            var before = Describe(first);
            var second = new RecoveryMenu(_other, 0, new[] { RecoveryAction.Reload }, Label);
            Assert.That(Describe(first), Is.EqualTo(before));
            Assert.That(first.FirstRecovery, Is.EqualTo(3));
            Assert.That(Describe(second), Is.EqualTo("外=None,-1 読み直し=Reload,-1 X=None,0 外=None,-1"));
        }

        [Test]
        public void WrongArgumentsAreRefused()
        {
            var none = Array.Empty<RecoveryAction>();
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new RecoveryMenu(_plain, -1, none, Label));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new RecoveryMenu(_plain, 4, none, Label));
            Assert.Throws<ArgumentNullException>(() => _ = new RecoveryMenu(null!, 0, none, Label));
            Assert.Throws<ArgumentNullException>(() => _ = new RecoveryMenu(_plain, 0, null!, Label));
            Assert.Throws<ArgumentNullException>(() => _ = new RecoveryMenu(_plain, 0, none, null!));
        }

        /// <summary>復旧の操作でない値は、混ざっていても断る。項目名は 1 つも求めない。</summary>
        [TestCase(RecoveryAction.None)]
        [TestCase((RecoveryAction)(-1))]
        [TestCase((RecoveryAction)4)]
        [TestCase((RecoveryAction)int.MaxValue)]
        [TestCase(RecoveryAction.None, RecoveryAction.Retry)]
        [TestCase(RecoveryAction.Retry, RecoveryAction.None)]
        [TestCase(RecoveryAction.Retry, (RecoveryAction)4, RecoveryAction.Remake)]
        public void NotARecoveryActionIsRefused(params RecoveryAction[] actions)
        {
            var labels = 0;
            var error = Assert.Throws<ArgumentException>(() => _ = new RecoveryMenu(_plain, 1, actions, _ =>
            {
                labels++;
                return "";
            }));
            Assert.That(error!.ParamName, Is.EqualTo("actions"));
            Assert.That(labels, Is.Zero);
        }

        /// <summary>記録の状態が変わった直後に作り直すと、選べる操作がそのまま項目になる。前に作ったメニューは古いまま。</summary>
        [Test]
        public void MenuFollowsTheRecordWhenRebuilt()
        {
            var store = new ProbeStore { WriteFailure = "書き込み不可" };
            var records = new TallyRecovery<Count>(
                new TallySave<Count>(store, default, Count.Encode, Count.Decode, Count.Merge));
            RecoveryMenu Build() => new(_plain, 1, records.Available(), Label);
            Assert.That(string.Join(" ", Build().Items), Is.EqualTo("A B C"));
            records.Record(new Count(1));
            var failed = Build();
            Assert.That(string.Join(" ", failed.Items), Is.EqualTo("A 再試行 B C"));
            store.WriteFailure = null;
            records.Retry();
            Assert.That(string.Join(" ", Build().Items), Is.EqualTo("A B C"));
            Assert.That((Build().ActionAt(1), Build().BaseIndexAt(1)), Is.EqualTo((RecoveryAction.None, 1)));
            Assert.That(failed.ActionAt(1), Is.EqualTo(RecoveryAction.Retry));

            // 古いメニューから届いた操作は、復旧の側が断る
            records.Retry();
            Assert.That(records.Result, Is.EqualTo(RecoveryResult.NotAttempted));
        }
    }
}
