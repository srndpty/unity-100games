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
        public const string Broken = "version=1\nbroken\n";
        public const string Broken2 = "別の壊れたデータ\n";

        public static readonly GameData Data = DefaultGameData.Create();

        public static QuestFlow NewFlow(ISaveStore? store = null, int seed = 1) => new(Data, store ?? new ProbeStore(), seed, eventDurationTicks: 2);

        /// <summary>移す前からの規則どおり、神父の前で書いたセーブ。</summary>
        public static string Adventure(int seed, int gold = 0, long ticks = 5000)
        {
            var w = World.CreateNew(Data, seed);
            w.AddGold(gold);
            w.AdvancePlayTicks(ticks);
            w.Explorer.WarpTo("town", 14, 5, Direction.Up);
            return Text(w);
        }

        public static string Text(World w)
        {
            Assert.That(SaveCodec.TryEncodeAtChurch(w, out var text, out var error), Is.True, error?.ToString());
            return text;
        }

        /// <summary>1 項目だけ替えて、チェックサムを付け直す。</summary>
        public static string With(string save, string key, string value)
        {
            var body = save.Substring(0, save.IndexOf("checksum=", StringComparison.Ordinal));
            var from = ("\n" + body).IndexOf("\n" + key + "=", StringComparison.Ordinal);
            var to = body.IndexOf('\n', from);
            return SaveCodec.SignBody(body.Substring(0, from) + key + "=" + value + body.Substring(to));
        }

        /// <summary>復号を拒否するセーブ。</summary>
        public static string Rejected(string kind)
        {
            var valid = Adventure(7);
            return kind switch
            {
                "壊れた" => Broken,
                "空" => "",
                "途中で切れた" => valid.Substring(0, valid.Length / 2),
                "版違い" => With(valid, "version", "2"),
                "指紋違い" => With(valid, "fingerprint", "00000001"),
                "未知の ID" => With(valid, "map", "nowhere"),
                _ => With(valid, "gold", "-1"),
            };
        }

        /// <summary>連打と見なされない間を置いてから押す。</summary>
        public static void Key(QuestFlow f, InputButton button)
        {
            f.StepTicks(QuestFlow.GuardTicks);
            f.TapButton(button);
        }

        public static void ToChurch(QuestFlow f)
        {
            f.World!.Explorer.WarpTo("town", 14, 5, Direction.Up);
            Key(f, InputButton.Confirm);
            Assert.That((f.Screen, f.ChurchMode, f.ChurchRootCursor), Is.EqualTo((QuestScreen.Church, ChurchSubMode.Root, 0)));
        }

        /// <summary>「はじめから」遊び、教会のメニューを開いた所。</summary>
        public static QuestFlow AtChurch(ISaveStore? store = null, int seed = 1)
        {
            var f = NewFlow(store, seed);
            Start(f, TitleOptionKind.NewGame);
            ToChurch(f);
            return f;
        }

        public static bool Has(QuestFlow f, TitleOptionKind option)
        {
            foreach (var x in f.TitleOptions)
            {
                if (x == option) { return true; }
            }

            return false;
        }

        public static void MoveTo(QuestFlow f, TitleOptionKind option)
        {
            Assert.That(f.Screen == QuestScreen.Title && Has(f, option), Is.True, option.ToString());
            while (f.TitleOptions[f.TitleCursor] != option) { f.TapButton(InputButton.Down); }
        }

        public static void Start(QuestFlow f, TitleOptionKind option)
        {
            MoveTo(f, option);
            Key(f, InputButton.Confirm);
        }

        /// <summary>一時停止のメニューからタイトルへ戻る。</summary>
        public static void ToTitle(QuestFlow f)
        {
            if (f.Screen == QuestScreen.Church) { Key(f, InputButton.Cancel); }
            Key(f, InputButton.Pause);
            f.TapButton(InputButton.Down);
            Key(f, InputButton.Confirm);
            Assert.That(f.Screen, Is.EqualTo(QuestScreen.Title));
        }

        /// <summary>「いのる」を選ぶ。</summary>
        public static void Pray(QuestFlow f)
        {
            Assert.That((f.ChurchMode, f.ChurchRootCursor), Is.EqualTo((ChurchSubMode.Root, 0)));
            Key(f, InputButton.Confirm);
        }

        /// <summary>「いのる」を選び、確認が既定の「やめる」で開くことを確かめる。</summary>
        public static void Ask(QuestFlow f)
        {
            Pray(f);
            Assert.That(f.ChurchMode, Is.EqualTo(ChurchSubMode.OverwriteConfirm), f.MenuFeedback);
            Assert.That(f.OverwriteLabels[f.OverwriteCursor], Is.EqualTo("やめる"), "既定はやめる");
        }

        /// <summary>確認で上書きする方を選んで決める。</summary>
        public static void Agree(QuestFlow f)
        {
            f.TapButton(InputButton.Down);
            Key(f, InputButton.Confirm);
        }

        /// <summary>確認が開いたままで、まだ書いていない。</summary>
        public static void AssertStillAsking(QuestFlow f, ProbeStore store, string? content, int writes = 0) =>
            Assert.That((f.ChurchMode, store.Content, store.WriteCalls), Is.EqualTo((ChurchSubMode.OverwriteConfirm, content, writes)));

        /// <summary>メニューのままで、保存が一度も成功していない。</summary>
        public static void AssertNotSaved(QuestFlow f, ProbeStore store, string? content, int writes = 0)
        {
            Assert.That((f.Screen, f.ChurchMode, f.AudioCues.Save), Is.EqualTo((QuestScreen.Church, ChurchSubMode.Root, 0)));
            Assert.That((store.Content, store.WriteCalls, store.DeleteCalls), Is.EqualTo((content, writes, 0)));
        }
    }
}
