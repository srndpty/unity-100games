using System;
using System.Collections.Generic;
using NUnit.Framework;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>保存の成功・失敗・例外・保留と、途中のタイトル経由の再開で、夏休みの進み（日・選択・乱数・ED）が変わらない。</summary>
    public sealed class SaveIndependenceTests
    {
        private static List<string> Trace(ProbeStore store, PilotPolicy policy, int seed, int reloadEvery = 0)
        {
            var f = SaveSteps.Open(store, seed);
            var pilot = new Autopilot(AppLab.Book, policy, seed);
            var trace = new List<string>();
            var errors = 0;
            var loadedDay = 0;
            for (int i = 0; i < 5000 && f.Screen != FlowScreen.Result; i++)
            {
                if (reloadEvery > 0 && f.InSummer && f.View == PlayView.Morning && f.Day % reloadEvery == 0 && f.Day != loadedDay)
                {
                    loadedDay = f.Day;
                    SaveSteps.Leave(f);
                    SaveSteps.Continue(f);
                }

                try
                {
                    pilot.Drive(f);
                    f.StepTicks(1);
                }
                catch (Exception e) when (ReferenceEquals(e, store.LastInjected)) { errors++; }

                trace.Add($"{f.Screen} {f.View} {f.Day} {f.Commands >= 0} {f.SummerHash:X8} {f.EndingIndex} {f.FullText}");
            }

            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Result));
            Assert.That(errors, Is.EqualTo(store.WriteThrows ? store.WriteCalls : 0));
            return trace;
        }

        [TestCase(PilotPolicy.Sumi)]
        [TestCase(PilotPolicy.Shiori)]
        [TestCase(PilotPolicy.Drift)]
        public void EverySummerIsTheSame_WhateverHappensToTheSave(PilotPolicy policy)
        {
            var endings = new HashSet<string>();
            for (int seed = 1; seed <= 6; seed++)
            {
                var expected = Trace(new ProbeStore(), policy, seed);
                endings.Add(expected[expected.Count - 1]);
                Assert.That(Trace(new ProbeStore { WriteFailure = "容量" }, policy, seed), Is.EqualTo(expected), "失敗");
                Assert.That(Trace(new ProbeStore { WriteThrows = true }, policy, seed), Is.EqualTo(expected), "例外");
                var held = new ProbeStore();
                held.BeforeWrite = () => held.WriteFailure = "容量";
                held.WriteFailure = "容量";
                Assert.That(Trace(held, policy, seed), Is.EqualTo(expected), "はじめから書けない");
                Assert.That(Trace(new ProbeStore(), policy, seed, reloadEvery: 4), Is.EqualTo(expected), "タイトルを経由した再開");
            }

            Assert.That(endings, Is.Not.Empty);
        }
    }
}
