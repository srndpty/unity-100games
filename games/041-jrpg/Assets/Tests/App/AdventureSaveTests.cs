using System;
using Game.Core;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>教会での保存と「つづきから」：今の冒険のものと分からないセーブは、確かめずに上書きしない。</summary>
    public sealed class AdventureSaveTests
    {
        private static readonly string _old = SaveSteps.Adventure(7, gold: 77);
        private static readonly string _other = SaveSteps.Adventure(8, gold: 88);

        // ---- 守る ----

        [Test]
        public void LockedSave_IsKept_AndOverwrittenOnlyAfterTheQuestion()
        {
            var store = new ProbeStore(_old) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.NewFlow(store);
            Assert.That(f.CorruptSaveNotice.Contains(SaveSteps.Locked, StringComparison.Ordinal), Is.True);
            Assert.That(SaveSteps.Has(f, TitleOptionKind.Continue), Is.False);
            SaveSteps.Start(f, TitleOptionKind.NewGame);
            SaveSteps.ToChurch(f);
            var hash = f.World!.Hash();
            for (var i = 0; i < 3; i++) { f.TapButton(InputButton.Confirm); }
            SaveSteps.AssertNotSaved(f, store, _old);
            Assert.That(f.MenuFeedback.Contains(SaveSteps.Locked, StringComparison.Ordinal), Is.True, f.MenuFeedback);
            Assert.That((f.AudioCues.Reject, f.World.Hash()), Is.EqualTo((3, hash)));

            store.ReadFailure = null;
            SaveSteps.Ask(f);
            Assert.That(f.OverwriteQuestion.Contains("今の冒険とは別のセーブ", StringComparison.Ordinal), Is.True, f.OverwriteQuestion);
            Assert.That(string.Join("・", f.OverwriteLabels), Is.EqualTo("やめる・上書きする"));
            SaveSteps.Key(f, InputButton.Confirm);
            SaveSteps.AssertNotSaved(f, store, _old);
            Assert.That(f.ChurchRootCursor, Is.Zero, "教会のメニューの元の項目へ戻る");
            SaveSteps.Ask(f);
            SaveSteps.Key(f, InputButton.Cancel);
            SaveSteps.AssertNotSaved(f, store, _old);

            SaveSteps.Ask(f);
            SaveSteps.Agree(f);
            Assert.That((store.WriteCalls, f.AudioCues.Save, f.ChurchMode, store.Content), Is.EqualTo((1, 1, ChurchSubMode.Root, SaveSteps.Text(f.World))));
            f.World.AddGold(1);
            SaveSteps.Pray(f);
            Assert.That((store.WriteCalls, store.Content), Is.EqualTo((2, SaveSteps.Text(f.World))), "自分で書いた後は確かめない");
        }

        [Test]
        public void RejectedSave_IsKeptUntilConfirmed([Values("壊れた", "空", "途中で切れた", "版違い", "指紋違い", "未知の ID", "範囲外")] string kind, [Values] bool appearsLater)
        {
            var text = SaveSteps.Rejected(kind);
            var store = new ProbeStore(appearsLater ? null : text);
            var f = SaveSteps.AtChurch(store);
            store.Content = text;
            SaveSteps.Ask(f);
            Assert.That(f.OverwriteQuestion.Contains("読み込めません", StringComparison.Ordinal), Is.True, f.OverwriteQuestion);
            Assert.That((store.Content, store.WriteCalls), Is.EqualTo((text, 0)));
            SaveSteps.Agree(f);
            Assert.That((store.WriteCalls, store.Content), Is.EqualTo((1, SaveSteps.Text(f.World!))));
        }

        [Test]
        public void UnreadableThenMissing_AsksBeforeCreating([Values(false, true)] bool broken)
        {
            var store = new ProbeStore(broken ? SaveSteps.Broken : _old) { ReadFailure = broken ? null : SaveSteps.Locked };
            var f = SaveSteps.AtChurch(store);
            (store.ReadFailure, store.Content) = (null, null);
            SaveSteps.Ask(f);
            Assert.That(f.OverwriteQuestion.Contains("見つからなくなりました", StringComparison.Ordinal), Is.True, f.OverwriteQuestion);
            Assert.That(f.OverwriteLabels[1], Is.EqualTo("新しく刻む"));
            SaveSteps.Key(f, InputButton.Confirm);
            SaveSteps.AssertNotSaved(f, store, null);
            SaveSteps.Ask(f);
            SaveSteps.Agree(f);
            Assert.That((store.WriteCalls, store.Content), Is.EqualTo((1, SaveSteps.Text(f.World!))));
        }

        [Test]
        public void SaveThatAppearsLater_IsNotOverwrittenWithoutAsking()
        {
            var store = new ProbeStore();
            var f = SaveSteps.AtChurch(store);
            store.Content = _old;
            SaveSteps.Ask(f);
            Assert.That((store.Content, store.WriteCalls), Is.EqualTo((_old, 0)));
        }

        /// <summary>移す前からの仕様：無いとき・起動の時から読めていたとき・つづきからの後は、確かめずに書く。</summary>
        [Test]
        public void NothingToProtect_SavesWithoutAsking([Values("無い", "読めていた", "つづきから")] string state)
        {
            var store = new ProbeStore(state == "無い" ? null : _old);
            var f = SaveSteps.NewFlow(store);
            SaveSteps.Start(f, state == "つづきから" ? TitleOptionKind.Continue : TitleOptionKind.NewGame);
            SaveSteps.ToChurch(f);
            SaveSteps.Pray(f);
            Assert.That((store.WriteCalls, f.AudioCues.Save, store.Content), Is.EqualTo((1, 1, SaveSteps.Text(f.World!))));
            Assert.That(f.MenuFeedback, Is.EqualTo("冒険の記録を灯に刻んだ！（セーブ完了）"));
        }

        /// <summary>読めていたセーブが、選ぶまでの間に変わった。</summary>
        [Test]
        public void OwnSaveThatTurnedUnreadable_IsProtected([Values("壊れた", "ロック")] string change)
        {
            var store = new ProbeStore(_old);
            var f = SaveSteps.AtChurch(store);
            if (change == "ロック")
            {
                store.ReadFailure = SaveSteps.Locked;
                SaveSteps.Pray(f);
                SaveSteps.AssertNotSaved(f, store, _old);
                return;
            }

            store.Content = SaveSteps.Broken;
            SaveSteps.Ask(f);
            Assert.That(store.WriteCalls, Is.Zero);
        }

        // ---- 確かめている間 ----

        [Test]
        public void TargetChangedWhileAsking_IsNotOverwritten(
            [Values("壊れた", "見つかった", "消えた")] string asked, [Values("正常", "別の壊れ方", "消失", "ロック", "例外")] string change)
        {
            if (asked == "消えた" && change == "消失") { return; } // 変化がない
            var store = new ProbeStore(asked == "壊れた" ? SaveSteps.Broken : _old) { ReadFailure = asked == "壊れた" ? null : SaveSteps.Locked };
            var f = SaveSteps.AtChurch(store);
            store.ReadFailure = null;
            if (asked == "消えた") { store.Content = null; }
            SaveSteps.Ask(f);
            var hash = f.World!.Hash();
            var next = change switch { "正常" => _other, "別の壊れ方" => SaveSteps.Broken2, "消失" => null, _ => store.Content };
            store.Content = next;
            store.ReadFailure = change == "ロック" ? SaveSteps.Locked : null;
            store.ReadThrows = change == "例外";
            f.TapButton(InputButton.Down);
            if (change == "例外") { Assert.That(Assert.Throws<NotSupportedException>(() => SaveSteps.Key(f, InputButton.Confirm)), Is.SameAs(store.LastInjected)); }
            else { SaveSteps.Key(f, InputButton.Confirm); }
            SaveSteps.AssertNotSaved(f, store, next);
            Assert.That((f.AudioCues.Reject, f.World.Hash()), Is.EqualTo((1, hash)));

            // 直っても、次もまた確かめる
            (store.ReadFailure, store.ReadThrows) = (null, false);
            if (asked == "見つかった" && change == "消失")
            {
                // 一度は読めたセーブが無くなったなら、もう守るものがない（共通版の契約）
                SaveSteps.Pray(f);
                Assert.That((store.WriteCalls, f.AudioCues.Save), Is.EqualTo((1, 1)));
                return;
            }

            SaveSteps.Ask(f);
            SaveSteps.AssertStillAsking(f, store, next);
        }

        [Test]
        public void FailedConfirmedWrite_KeepsTheWorld_AndAsksAgain([Values] bool throws)
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.AtChurch(store);
            SaveSteps.Ask(f);
            (store.WriteFailure, store.WriteThrows) = (throws ? null : SaveSteps.Full, throws);
            var (world, hash) = (f.World, f.World!.Hash());
            f.TapButton(InputButton.Down);
            if (throws) { Assert.That(Assert.Throws<NotSupportedException>(() => SaveSteps.Key(f, InputButton.Confirm)), Is.SameAs(store.LastInjected)); }
            else { SaveSteps.Key(f, InputButton.Confirm); }
            SaveSteps.AssertNotSaved(f, store, SaveSteps.Broken, writes: 1);
            Assert.That((f.AudioCues.Reject, ReferenceEquals(f.World, world), f.World!.Hash()), Is.EqualTo((1, true, hash)));
            Assert.That(f.MenuFeedback, Does.StartWith("記録を刻めなかった"));

            (store.WriteFailure, store.WriteThrows) = (null, false);
            SaveSteps.Ask(f);
            SaveSteps.AssertStillAsking(f, store, SaveSteps.Broken, writes: 1);
            SaveSteps.Agree(f);
            Assert.That((store.WriteCalls, f.AudioCues.Save), Is.EqualTo((2, 1)));
            SaveSteps.Key(f, InputButton.Cancel);
            Assert.That(f.Screen, Is.EqualTo(QuestScreen.Field), "冒険を続けられる");
        }

        // ---- 教会の条件 ----

        [Test]
        public void AwayFromThePriest_NothingIsReadOrWritten([Values] bool whileAsking)
        {
            var store = new ProbeStore(whileAsking ? SaveSteps.Broken : null);
            var f = SaveSteps.AtChurch(store);
            if (whileAsking) { SaveSteps.Ask(f); }
            f.World!.Explorer.WarpTo("town", 7, 3, Direction.Up);
            var reads = store.ReadCalls;
            if (whileAsking) { SaveSteps.Agree(f); }
            else { SaveSteps.Pray(f); }
            SaveSteps.AssertNotSaved(f, store, whileAsking ? SaveSteps.Broken : null);
            Assert.That((store.ReadCalls, f.AudioCues.Reject), Is.EqualTo((reads, 1)));
        }

        [Test]
        public void NothingAdvancesWhileAsking()
        {
            var f = SaveSteps.AtChurch(new ProbeStore(SaveSteps.Broken));
            SaveSteps.Ask(f);
            var (hash, seconds) = (f.World!.Hash(), f.UnscaledPlaySeconds);
            f.TapButton(InputButton.Pause);
            f.SendButton(InputButton.Down, pressed: true);
            f.StepTicks(200);
            f.UpdateFrame(1, 0);
            f.UpdateFrame(1.1, 0.1);
            f.OnFocusChanged(false);
            f.OnFocusChanged(true);
            f.UpdateFrame(2, 0.1);
            Assert.That((f.World.Hash(), f.UnscaledPlaySeconds, f.IsPaused, f.ChurchMode), Is.EqualTo((hash, seconds, false, ChurchSubMode.OverwriteConfirm)));
        }

        [Test]
        public void SavingNeverChangesReviveGoldOrTheParty()
        {
            var store = new ProbeStore(SaveSteps.Broken);
            var f = SaveSteps.AtChurch(store);
            var w = f.World!;
            w.AddGold(500);
            w.Party[1].TakeDamage(10_000);
            var hash = w.Hash();
            void Same(string at) => Assert.That((f.Screen, f.World!.Hash(), f.AudioCues.Heal), Is.EqualTo((QuestScreen.Church, hash, 0)), at);
            for (var round = 0; round < 3; round++)
            {
                // 確認を開く・やめる・上書きする の前後で決定を連打する
                for (var i = 0; i < 10; i++) { f.TapButton(InputButton.Confirm); }
                Same("開く");
                Assert.That(f.ChurchMode, Is.EqualTo(ChurchSubMode.OverwriteConfirm));
                f.StepTicks(QuestFlow.GuardTicks);
                if (round == 2) { f.TapButton(InputButton.Down); }
                for (var i = 0; i < 10; i++) { f.TapButton(InputButton.Confirm); }
                Same("閉じる");
                Assert.That((f.ChurchMode, f.ChurchRootCursor), Is.EqualTo((ChurchSubMode.Root, 0)));
                hash = AfterGuard(f);
            }

            Assert.That((store.WriteCalls, w.Party[1].IsAlive), Is.EqualTo((1, false)));

            // 蘇生は選んだときだけ、1 回ぶんの代金で効く
            var gold = w.Gold;
            f.TapButton(InputButton.Down);
            f.TapButton(InputButton.Confirm);
            Assert.That((f.ChurchMode, w.Gold), Is.EqualTo((ChurchSubMode.ReviveTarget, gold)));
            f.TapButton(InputButton.Confirm);
            Assert.That((w.Party[1].IsAlive, w.Gold, store.WriteCalls), Is.EqualTo((true, gold - SaveSteps.Data.Rules.ReviveCostPerLevel, 1)));
        }

        private static uint AfterGuard(QuestFlow f)
        {
            f.StepTicks(QuestFlow.GuardTicks);
            return f.World!.Hash();
        }

        // ---- つづきから ----

        [Test]
        public void ContinueUsesTheLatestSave_NotTheOneTheTitleSaw([Values("別の正常", "壊れた", "消失", "ロック", "例外")] string change)
        {
            var store = new ProbeStore(_old);
            var f = SaveSteps.NewFlow(store);
            SaveSteps.MoveTo(f, TitleOptionKind.Continue);
            store.Content = change switch { "別の正常" => _other, "壊れた" => SaveSteps.Broken, "消失" => null, _ => _old };
            store.ReadFailure = change == "ロック" ? SaveSteps.Locked : null;
            store.ReadThrows = change == "例外";
            if (change == "例外") { Assert.That(Assert.Throws<NotSupportedException>(() => f.TapButton(InputButton.Confirm)), Is.SameAs(store.LastInjected)); }
            else { f.TapButton(InputButton.Confirm); }
            Assert.That(store.WriteCalls + store.DeleteCalls, Is.Zero);
            if (change == "別の正常")
            {
                Assert.That((f.Screen, SaveSteps.Text(f.World!)), Is.EqualTo((QuestScreen.Field, _other)));
                return;
            }

            Assert.That((f.Screen, f.World == null, f.AudioCues.Reject), Is.EqualTo((QuestScreen.Title, true, 1)));
            Assert.That(f.TitleOptions, Is.EqualTo(new[] { TitleOptionKind.NewGame, TitleOptionKind.HowTo }));
            Assert.That((f.TitleCursor, f.HasValidSave, f.CorruptSaveNotice.Length > 0), Is.EqualTo((0, false, change != "消失")));

            // 失敗した直後の連打で、新しい冒険を始めない
            for (var i = 0; i < 10; i++) { f.TapButton(InputButton.Confirm); }
            Assert.That(f.Screen, Is.EqualTo(QuestScreen.Title));

            // 一時的な失敗なら、新しく始めなくてもやり直せる
            if (change is "壊れた" or "消失") { return; }
            (store.ReadFailure, store.ReadThrows) = (null, false);
            SaveSteps.Start(f, TitleOptionKind.HowTo);
            f.TapButton(InputButton.Cancel);
            Assert.That((f.CorruptSaveNotice, f.HasValidSave), Is.EqualTo(("", true)));
            SaveSteps.Start(f, TitleOptionKind.Continue);
            Assert.That(SaveSteps.Text(f.World!), Is.EqualTo(_old));
        }

        /// <summary>読むたびに結果が変わる保存先。見つけたセーブは引き継ぐ直前にも読むので、画面は最後の結果に合わせる。</summary>
        [Test]
        public void ContinueShowsTheVeryLastRead([Values("別の正常", "壊れた", "消失", "ロック")] string last)
        {
            var script = new ScriptedReadStore(new MemorySaveStore());
            script.Script(ScriptedRead.Failed("起動"), ScriptedRead.Loaded(_old), ScriptedRead.Loaded(_old), last switch
            {
                "別の正常" => ScriptedRead.Loaded(_other),
                "壊れた" => ScriptedRead.Loaded(SaveSteps.Broken),
                "消失" => ScriptedRead.Missing,
                _ => ScriptedRead.Failed("最後"),
            });
            var store = new ProbeStore(script);
            var f = SaveSteps.NewFlow(store);
            f.RefreshTitleState();
            SaveSteps.Start(f, TitleOptionKind.Continue);
            Assert.That((script.Remaining, store.WriteCalls), Is.EqualTo((0, 0)));
            if (last == "別の正常")
            {
                Assert.That(SaveSteps.Text(f.World!), Is.EqualTo(_other));
                return;
            }

            Assert.That((f.Screen, f.HasValidSave, f.CorruptSaveNotice.Length > 0), Is.EqualTo((QuestScreen.Title, false, last != "消失")));
            Assert.That(f.CorruptSaveNotice.Contains("最後", StringComparison.Ordinal), Is.EqualTo(last == "ロック"));
        }

        [Test]
        public void TitleReadsOnlyWhenItOpensOrContinues()
        {
            var store = new ProbeStore(_old);
            var f = SaveSteps.NewFlow(store);
            Assert.That(store.ReadCalls, Is.EqualTo(1));
            for (var i = 0; i < 5; i++) { f.TapButton(InputButton.Down); }
            SaveSteps.Start(f, TitleOptionKind.HowTo);
            f.TapButton(InputButton.Cancel);
            f.StepTicks(100);
            Assert.That(store.ReadCalls, Is.EqualTo(1));
            SaveSteps.Start(f, TitleOptionKind.Continue);
            Assert.That(store.ReadCalls, Is.EqualTo(2));
            f.StepTicks(100);
            SaveSteps.ToTitle(f);
            Assert.That((store.ReadCalls, store.WriteCalls), Is.EqualTo((3, 0)));
        }

        /// <summary>引き継いだ後の World は、同じセーブからもう一度つづけた World とも、保存側とも分かれている。</summary>
        [Test]
        public void ContinuedWorldsAreIndependent()
        {
            var store = new ProbeStore(_old);
            var f = SaveSteps.NewFlow(store);
            SaveSteps.Start(f, TitleOptionKind.Continue);
            var first = f.World!;
            Assert.That(f.UnscaledPlaySeconds, Is.EqualTo(5000.0 / SaveSteps.Data.Rules.TickRate));
            first.AddGold(1000);
            first.Party[0].TakeDamage(5);
            SaveSteps.ToTitle(f);
            SaveSteps.Start(f, TitleOptionKind.Continue);
            Assert.That((ReferenceEquals(first, f.World), SaveSteps.Text(f.World!)), Is.EqualTo((false, _old)));
        }

        /// <summary>セーブの状態・失敗した「つづきから」で、「はじめから」の種が変わらない。</summary>
        [Test]
        public void NewGameSeedDoesNotDependOnTheSave([Values("無い", "正常", "壊れた", "失敗したつづきから")] string state)
        {
            var store = new ProbeStore(state switch { "無い" => null, "壊れた" => SaveSteps.Broken, _ => _old });
            var f = SaveSteps.NewFlow(store, seed: 5);
            if (state == "失敗したつづきから")
            {
                store.ReadFailure = SaveSteps.Locked;
                SaveSteps.Start(f, TitleOptionKind.Continue);
            }

            SaveSteps.Start(f, TitleOptionKind.NewGame);
            var reference = SaveSteps.NewFlow(seed: 5);
            SaveSteps.Start(reference, TitleOptionKind.NewGame);
            Assert.That(f.World!.Hash(), Is.EqualTo(reference.World!.Hash()));
        }

        /// <summary>前の冒険の確認・保護の許可を、次の冒険へ持ち越さない。</summary>
        [Test]
        public void ProtectionSurvivesReturningToTheTitle()
        {
            var store = new ProbeStore(_old) { ReadFailure = SaveSteps.Locked };
            var f = SaveSteps.AtChurch(store);
            store.ReadFailure = null;
            SaveSteps.Ask(f);
            SaveSteps.Key(f, InputButton.Cancel);
            SaveSteps.ToTitle(f);
            SaveSteps.Start(f, TitleOptionKind.NewGame);
            SaveSteps.ToChurch(f);
            SaveSteps.Ask(f);
            Assert.That((store.Content, store.WriteCalls), Is.EqualTo((_old, 0)));
        }
    }
}
