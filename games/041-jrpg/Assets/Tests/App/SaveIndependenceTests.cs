using System;
using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using SaveText.TestSupport;
using TileMotion;

namespace Game.App.Tests
{
    /// <summary>保存・確認・つづきからは、遭遇の乱数・戦闘・進行を変えない。</summary>
    public sealed class SaveIndependenceTests
    {
        /// <summary>移す前のコードで作った、シード 1 を教会から始めてクリアするまでの全 Tick の状態。</summary>
        private const uint TraceBeforeMigration = 0x2DCEBD19;

        /// <summary>保存の成功・失敗・例外・保留（確認してやめる・上書き）で、クリアまでの毎 Tick の画面・状態が同じ。</summary>
        [Test]
        public void TheAdventureIsTheSame_WhateverTheStoreDoes([Values(1, 2, 3)] int seed)
        {
            var expected = Trace(AtChurch(new ProbeStore(), seed));
            void Same(QuestFlow f, string how) => Assert.That(Trace(f), Is.EqualTo(expected), how);
            var f = AtChurch(new ProbeStore(), seed);
            SaveHere(f, InputButton.Confirm);
            Assert.That(f.AudioCues.Save, Is.EqualTo(1));
            Same(f, "成功");
            f = AtChurch(new ProbeStore { WriteFailure = SaveSteps.Full }, seed);
            SaveHere(f, InputButton.Confirm);
            Same(f, "失敗");
            f = AtChurch(new ProbeStore { WriteThrows = true }, seed);
            Assert.Throws<NotSupportedException>(() => f.TapButton(InputButton.Confirm));
            Same(f, "書くと例外");
            var store = new ProbeStore(SaveSteps.Broken);
            f = AtChurch(store, seed);
            store.ReadThrows = true;
            Assert.Throws<NotSupportedException>(() => f.TapButton(InputButton.Confirm));
            Same(f, "読むと例外");
            f = AtChurch(new ProbeStore(SaveSteps.Broken), seed);
            SaveHere(f, InputButton.Confirm, InputButton.Cancel);
            Same(f, "確認してやめる");
            f = AtChurch(new ProbeStore(SaveSteps.Broken), seed);
            SaveHere(f, InputButton.Confirm, InputButton.Down, InputButton.Confirm);
            Assert.That(f.AudioCues.Save, Is.EqualTo(1));
            Same(f, "確認して上書き");
        }

        /// <summary>保存した冒険と、それを「つづきから」遊んだ冒険が、クリアまで毎 Tick 同じ。旧版の固定値とも一致する。</summary>
        [Test]
        public void ContinuedAdventurePlaysExactlyLikeTheOriginal([Values(1, 2, 3)] int seed)
        {
            var store = new ProbeStore();
            var original = AtChurch(store, seed);
            SaveHere(original, InputButton.Confirm);
            var continued = SaveSteps.NewFlow(store, seed: 99);
            continued.TapButton(InputButton.Confirm);
            original.TapButton(InputButton.Cancel);
            Assert.That((original.Screen, continued.Screen, continued.World!.Hash()), Is.EqualTo((QuestScreen.Field, QuestScreen.Field, original.World!.Hash())));
            var trace = Trace(original);
            Assert.That(Trace(continued), Is.EqualTo(trace));
            Assert.That(continued.World!.BattleCount, Is.GreaterThan(3));
            var hash = StateHash.Start();
            foreach (var x in trace) { hash.Mix(x); }
            TestContext.WriteLine($"シード {seed}: 0x{hash.Value:X8}");
            if (seed == 1) { Assert.That(hash.Value, Is.EqualTo(TraceBeforeMigration)); }
        }

        private static QuestFlow AtChurch(ProbeStore store, int seed)
        {
            var f = SaveSteps.NewFlow(store);
            f.StartNewGameWithSeed(seed);
            f.World!.Explorer.WarpTo("town", 14, 5, Direction.Up);
            f.TapButton(InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(QuestScreen.Church));
            return f;
        }

        private static void SaveHere(QuestFlow f, params InputButton[] keys)
        {
            foreach (var key in keys) { f.TapButton(key); }
            Assert.That(f.ChurchMode, Is.EqualTo(ChurchSubMode.Root));
        }

        /// <summary>教会を出て、操縦役で結果の画面まで。</summary>
        private static List<uint> Trace(QuestFlow f)
        {
            var trace = new List<uint>();
            if (f.Screen == QuestScreen.Church) { f.TapButton(InputButton.Cancel); }
            for (var i = 0; f.Screen != QuestScreen.Result; i++)
            {
                Assert.That(i, Is.LessThan(120_000));
                Autopilot.Step(f);
                trace.Add(unchecked((f.World!.Hash() * 31) + (uint)f.Screen));
            }

            return trace;
        }
    }
}
