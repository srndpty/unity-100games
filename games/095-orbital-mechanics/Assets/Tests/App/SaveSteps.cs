using System;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>保存のテストで使う、キー入力だけの操作と、実際の判定を通した達成。</summary>
    internal static class SaveSteps
    {
        public const string Locked = "別のプログラムが使用中です。";
        public const string Broken = "garbage";

        /// <summary><see cref="Broken"/> と違う中身で、拒否の理由は同じ。</summary>
        public const string Broken2 = "rubbish";

        public const int PauseSave = 1;
        public const int PauseSaveAndTitle = 2;
        public const int PauseTitle = 3;

        public static OrbitFlow NewFlow(ISaveStore store)
        {
            var flow = new OrbitFlow(new OrbitConfig(), new FlowSettings { LapTicks = 60 }, store);
            flow.Start(0);
            return flow;
        }

        public static void Tap(OrbitFlow flow, FlowKey key)
        {
            var time = flow.TimeOf(flow.Tick) + 0.001;
            flow.Key(time, key, true, (int)key + 1);
            flow.Key(time, key, false, (int)key + 1);
            flow.StepOneTick();
        }

        /// <summary>メニューの項目を選ぶ。</summary>
        public static void Pick(OrbitFlow flow, string item)
        {
            var index = Array.IndexOf(flow.CurrentItems, item);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{flow.Screen} に「{item}」がない：{string.Join("・", flow.CurrentItems)}");
            Pick(flow, index);
        }

        public static void Pick(OrbitFlow flow, int index)
        {
            while (flow.Cursor != index)
            {
                Tap(flow, FlowKey.Down);
            }

            Tap(flow, FlowKey.Confirm);
        }

        public static void StartNew(OrbitFlow flow)
        {
            Pick(flow, Texts.NewGame);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Flight));
        }

        /// <summary>飛行中なら一時停止を開いて項目を選ぶ。</summary>
        public static void Pause(OrbitFlow flow, int item)
        {
            if (flow.Screen == FlowScreen.Flight)
            {
                Tap(flow, FlowKey.Back);
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Paused));
            Pick(flow, item);
        }

        public static void Resume(OrbitFlow flow)
        {
            Tap(flow, FlowKey.Back);
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Flight));
        }

        public static void Yes(OrbitFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, 1);
        }

        public static void No(OrbitFlow flow)
        {
            AssertAsking(flow);
            Pick(flow, 0);
        }

        public static void AssertAsking(OrbitFlow flow)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.OverwriteConfirm).Or.EqualTo(FlowScreen.DiscardConfirm));
            Assert.That(flow.Cursor, Is.Zero, "最初に選ばれているのは「やめる」");
        }

        /// <summary>発進し、条件を満たす軌道に機体を置いて、5 秒の維持から達成までを実際の判定で通す（周回の演出の始めで止まる）。</summary>
        public static void Achieve(OrbitFlow flow)
        {
            Launch(flow);
            var (y, vx) = flow.Mission switch { 0 => (150.0, 25.0), 1 => (150.0, 29.0), _ => (200.0, 22.135) };
            var orbit = Spacecraft.Restore(
                flow.Config, 0, (long)(y * Spacecraft.Scale), (long)(vx * Spacecraft.Scale), 0, 0, 1000 + flow.Mission, flow.Ship.Tick);
            typeof(OrbitFlow).GetProperty(nameof(OrbitFlow.Ship))!.SetValue(flow, orbit);
            Tap(flow, FlowKey.Warp3);
            for (var i = 0; i < 20 && flow.Screen == FlowScreen.Flight; i++)
            {
                flow.StepOneTick();
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Victory));
        }

        /// <summary>1 周待って次のミッションか結果へ進む。</summary>
        public static void Next(OrbitFlow flow)
        {
            while (!flow.Lap!.Complete)
            {
                flow.StepOneTick();
            }

            Tap(flow, FlowKey.Confirm);
        }

        public static void AchieveAndNext(OrbitFlow flow)
        {
            Achieve(flow);
            Next(flow);
        }

        /// <summary>短く噴射して、発射台から少し浮く。</summary>
        public static void Launch(OrbitFlow flow)
        {
            if (flow.Ship.Stopped || flow.Ship.Tick > 0)
            {
                Tap(flow, FlowKey.Retry);
            }

            Tap(flow, FlowKey.ThrustToggle);
            Tap(flow, FlowKey.ThrustToggle);
            Assert.That(flow.Ship.Tick, Is.GreaterThan(0));
        }

        /// <summary><paramref name="missions"/> 個を達成したセーブ。次の発射台か、<paramref name="flying"/> なら少し飛んだところ。</summary>
        public static string Cleared(int missions, bool flying = false)
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store);
            StartNew(flow);
            for (var i = 0; i < missions; i++)
            {
                AchieveAndNext(flow);
            }

            if (flying)
            {
                Launch(flow);
            }

            Assert.That(flow.SaveNow(), Is.True);
            return store.Content!;
        }

        /// <summary>別の起動としてセーブを読み、続きから始める。</summary>
        public static OrbitFlow Restart(ISaveStore store)
        {
            var flow = NewFlow(store);
            Pick(flow, Texts.Continue);
            Assert.That(flow.Screen, Is.EqualTo(flow.AllCleared ? FlowScreen.Result : FlowScreen.Flight));
            return flow;
        }

        /// <summary>達成・機体・ミッション・合計時間を、項目ごとに比べる。</summary>
        public static void AssertSameWorld(OrbitFlow actual, OrbitFlow expected)
        {
            Assert.That((actual.Mission, actual.TotalFlightTicks), Is.EqualTo((expected.Mission, expected.TotalFlightTicks)));
            AssertSameShip(actual.Ship, expected.Ship);
            for (var i = 0; i < expected.MissionCount; i++)
            {
                AssertSameShip(actual.RecordAt(i), expected.RecordAt(i));
            }
        }

        private static void AssertSameShip(Spacecraft? actual, Spacecraft? expected)
        {
            Assert.That(Fields(actual), Is.EqualTo(Fields(expected)));
        }

        private static string Fields(Spacecraft? s) => s == null
            ? "なし"
            : $"{s.X},{s.Y},{s.Vx},{s.Vy},{s.Heading},{s.Fuel},{s.Tick},{s.Crashed},{s.LimitReached}";

        /// <summary>読み書きの回数を数える保存先。</summary>
        public sealed class ProbeStore : ISaveStore
        {
            public ProbeStore(string? content = null) => Memory = new MemorySaveStore { Content = content };

            public MemorySaveStore Memory { get; }

            public int Reads { get; private set; }

            public int Writes { get; private set; }

            public int Deletes { get; private set; }

            public SaveReadStatus TryRead(out string content, out string failure)
            {
                Reads++;
                return Memory.TryRead(out content, out failure);
            }

            public bool TryWrite(string content, out string failure)
            {
                Writes++;
                return Memory.TryWrite(content, out failure);
            }

            public bool TryDelete(out string failure)
            {
                Deletes++;
                return Memory.TryDelete(out failure);
            }
        }
    }
}
