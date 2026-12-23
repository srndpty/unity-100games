using System;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>Flow を実際の操作（キー）だけで進める補助。</summary>
    internal static class FlowLab
    {
        public static ShopFlow NewFlow(ISaveStore store, int seed = 7, ShopConfig? config = null) =>
            new(config ?? new ShopConfig(), store, seed, new FlowSettings { EnterTicks = 1, LeaveTicks = 1 });

        public static void Tap(ShopFlow flow, InputKey key)
        {
            flow.Enqueue(Intent.Press(key));
            flow.FlushIntents();
        }

        /// <summary>メニューの項目を選んで決定する。</summary>
        public static void Choose(ShopFlow flow, int item)
        {
            Select(flow, item);
            Tap(flow, InputKey.Confirm);
        }

        public static void Select(ShopFlow flow, int item)
        {
            for (var i = 0; flow.MenuCursor != item; i++)
            {
                Assert.That(i, Is.LessThan(8), "項目がない");
                Tap(flow, InputKey.Down);
            }
        }

        /// <summary>タイトルの「はじめから」。</summary>
        public static void Start(ShopFlow flow)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Title));
            Choose(flow, ShopFlow.TitleStart);
        }

        /// <summary>朝から、1 個仕入れて並べて開店し、来た客を全て断って夜まで進める。</summary>
        public static void PlayToNight(ShopFlow flow)
        {
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Morning));
            Tap(flow, InputKey.Buy);
            Tap(flow, InputKey.Shelve);
            Tap(flow, InputKey.Confirm);
            for (var i = 0; i < 1000 && flow.Screen != FlowScreen.Night; i++)
            {
                if (flow.Visit == Visit.Haggling) { Tap(flow, InputKey.Decline); }
                else { flow.StepTicks(1); }
            }

            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Night));
        }

        /// <summary>1 日を終えて次の画面（翌朝・最後の日なら結果）へ。</summary>
        public static void PlayDay(ShopFlow flow)
        {
            PlayToNight(flow);
            Tap(flow, InputKey.Confirm);
        }

        public static void PlayToResult(ShopFlow flow)
        {
            while (flow.Screen == FlowScreen.Morning) { PlayDay(flow); }
            Assert.That(flow.Screen, Is.EqualTo(FlowScreen.Result));
        }

        /// <summary>途中の朝まで進めた、読める正しいセーブ。</summary>
        public static string MorningSave(int seed = 11, int day = 3, ShopConfig? config = null)
        {
            var store = new MemorySaveStore();
            var flow = NewFlow(store, seed, config);
            Start(flow);
            while (flow.Run!.Day < day) { PlayDay(flow); }
            return store.Content!;
        }
    }
}
