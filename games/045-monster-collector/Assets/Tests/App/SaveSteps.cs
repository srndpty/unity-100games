using System;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>保存のテストで使う操作と、保存先の中身。</summary>
    internal static class SaveSteps
    {
        public const string Locked = "ロックされています";
        public const string Full = "ディスクがいっぱいです";
        public const string BrokenSave = "THORNWILD-SAVE\nversion=1\nbroken\n";
        public const string BrokenSave2 = "別の壊れたデータ\n";
        public const string BrokenRecords = "THORNWILD-RECORDS\nbroken\n";
        public const string SaveItem = "記録する";
        public const string Cancel = "やめる";
        public const string Overwrite = "上書きする";
        public const string OverwriteMissing = "新しく 記録する";
        public const string Continue = "つづきから";
        public const string NewGame = "はじめから";
        public const string ToTitle = "タイトルへ";
        public const string Retry = "クリアの記録を 保存しなおす";
        public const string Remake = "クリアの記録を つくりなおす";
        public const string RemakeYes = "つくりなおす";

        public static KeeperFlow NewFlow(ISaveStore? save = null, ISaveStore? records = null, int seed = 1) =>
            new(AppLab.Data, save ?? new ProbeStore(), records ?? new ProbeStore(), seed);

        /// <summary>クリアの一歩手前の冒険のセーブ：トレーナー 2 人に勝ち、手持ちは最大のレベルの 3 匹。<paramref name="caught"/> 種を捕まえている。</summary>
        public static string Adventure(int seed = 1, long ticks = 5000, int caught = 1)
        {
            var w = World.New(AppLab.Data, seed);
            w.ChooseStarter(0);
            Boost(w);
            w.AddPlayTicks(ticks);
            w.WarpForTest("town", 10, 4, Direction.Up);
            var mask = w.Caught;
            for (int i = 0; Bits(mask) < caught; i++) { mask |= 1 << i; }
            SetCaught(w, mask);
            return Text(w);
        }

        /// <summary>捕まえた種類を足す。遊ぶコードに口を作らず、テストだけで書き換える。</summary>
        public static void SetCaught(World w, int mask)
        {
            typeof(World).GetProperty(nameof(World.Seen))!.SetValue(w, w.Seen | mask);
            typeof(World).GetProperty(nameof(World.Caught))!.SetValue(w, w.Caught | mask);
        }

        public static string Text(World w)
        {
            Assert.That(SaveCodec.TryEncode(w, out var text, out var error), Is.True, error?.ToString());
            return text;
        }

        public static Records Decode(string? content)
        {
            Assert.That(Records.TryDecode(content, AppLab.Data.Species.Count, out var r, out var reason), Is.True, reason);
            return r;
        }

        public static (int Clears, long Ticks, int Caught) Numbers(Records r) => (r.Clears, r.BestTicks, r.BestCaught);

        /// <summary>連打と見なされない間を置いてから押す。</summary>
        public static void Key(KeeperFlow f, InputButton button)
        {
            f.StepTicks(KeeperFlow.GuardTicks);
            Now(f, button);
        }

        /// <summary>間を置かずに押す。</summary>
        public static void Now(KeeperFlow f, InputButton button)
        {
            f.Tap(button);
            f.FlushIntents();
        }

        public static bool Has(KeeperFlow f, string label) => IndexOf(f, label) >= 0;

        public static int IndexOf(KeeperFlow f, string label)
        {
            for (int i = 0; i < f.Items.Count; i++)
            {
                if (string.Equals(f.Items[i].Label, label, StringComparison.Ordinal)) { return i; }
            }

            return -1;
        }

        public static void MoveTo(KeeperFlow f, string label)
        {
            var index = IndexOf(f, label);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"{f.Screen} に「{label}」がある");
            while (f.Cursor != index) { Now(f, InputButton.Down); }
        }

        public static void Choose(KeeperFlow f, string label)
        {
            MoveTo(f, label);
            Key(f, InputButton.Confirm);
        }

        public static void Read(KeeperFlow f)
        {
            for (int i = 0; i < 20 && f.InDialogue; i++) { Key(f, InputButton.Confirm); }
            Assert.That(f.InDialogue, Is.False);
        }

        /// <summary>フィールドから回復所のメニューを開く。</summary>
        public static void OpenCenter(KeeperFlow f)
        {
            Read(f);
            f.World!.WarpForTest("town", 10, 4, Direction.Up);
            Key(f, InputButton.Confirm);
            Read(f);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.CenterMenu));
        }

        /// <summary>「はじめから」遊び、回復所のメニューを開いた所。</summary>
        public static KeeperFlow AtCenter(ISaveStore? save = null, ISaveStore? records = null, int seed = 1)
        {
            var f = NewFlow(save, records, seed);
            StartNew(f);
            OpenCenter(f);
            return f;
        }

        public static void StartNew(KeeperFlow f)
        {
            Choose(f, NewGame);
            Key(f, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.Field));
        }

        /// <summary>「記録する」を選び、確認が既定の「やめる」で開くことを確かめる。</summary>
        public static void AskOverwrite(KeeperFlow f)
        {
            Choose(f, SaveItem);
            Assert.That(f.Screen, Is.EqualTo(FlowScreen.SaveOverwriteConfirm), f.Dialogue);
            Assert.That(f.Items[f.Cursor].Label, Is.EqualTo(Cancel), "既定はやめる");
        }

        /// <summary>今の冒険を操縦役で結果画面まで進める。</summary>
        public static void Finish(KeeperFlow f) => AppLab.RunUntil(f, new Autopilot(), x => x.Screen == FlowScreen.Result, AutopilotTests.MaxTicks);

        /// <summary>「はじめから」の冒険を、クリアの一歩手前にしてから終わらせる。</summary>
        public static void QuickClear(KeeperFlow f, long extraTicks = 0)
        {
            if (f.Screen == FlowScreen.Result) { Choose(f, ToTitle); }
            StartNew(f);
            Read(f);
            Boost(f.World!);
            f.World!.AddPlayTicks(extraTicks);
            Finish(f);
        }

        /// <summary>残りのトレーナーを 1 人にし、最大のレベルの手持ちを 3 匹そろえる（操縦役は 3 匹いないと挑まない）。</summary>
        public static void Boost(World w)
        {
            w.DefeatTrainerForTest(0);
            w.DefeatTrainerForTest(1);
            var first = w.Roster.Party[0];
            first.GainExp(AppLab.Data.Rules, 100_000);
            while (w.Roster.Party.Count < 3) { w.Roster.Receive(first.Clone()); }
        }

        /// <summary>保存先に置いたクリア間近の冒険を「つづきから」遊んで終わらせる。</summary>
        public static void ClearFrom(KeeperFlow f, ProbeStore save, string adventure)
        {
            if (f.Screen == FlowScreen.Result) { Choose(f, ToTitle); }
            save.Content = adventure;
            f.RefreshTitle();
            Choose(f, Continue);
            Finish(f);
        }

        private static int Bits(int v)
        {
            var n = 0;
            for (; v != 0; v &= v - 1) { n++; }
            return n;
        }
    }
}
