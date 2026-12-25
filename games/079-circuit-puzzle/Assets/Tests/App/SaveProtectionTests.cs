using System;
using System.Linq;
using NUnit.Framework;
using SaveText;
using SaveText.TestSupport;

namespace Game.App.Tests
{
    /// <summary>読めなかった・壊れた・消えた・後から現れたセーブを、確かめずに失わない（F20）。書いていないことは呼び出しの回数でも確かめる。</summary>
    public sealed class SaveProtectionTests
    {
        private static readonly string _saved = SaveLab.Compose(solved: true, "# 前から持っているセーブ");
        private static readonly string _blank = SaveLab.Compose(solved: false, "");
        private static readonly string _third = SaveLab.Compose(solved: true, "# 3 つ目のセーブ C");
        private static readonly string _workA = SaveLab.Compose(solved: true, "# 今の下書き A");

        private static SaveLab LockedStart(out ProbeStore store, string? content)
        {
            store = new ProbeStore(content) { ReadFailure = SaveLab.Locked };
            return new SaveLab(store);
        }

        private static void Untouched(ProbeStore store, string? content)
        {
            Assert.That(store.Content, Is.EqualTo(content));
            Assert.That(store.WriteCalls, Is.Zero, "書いていない");
            Assert.That(store.DeleteCalls, Is.Zero, "消していない");
        }

        /// <summary>セーブが無い状態で始めて、下書きを書いたところで別のセーブが現れる。</summary>
        private static SaveLab WorkingWhenAnotherAppears(out ProbeStore store, string draft = "# 今の下書き")
        {
            store = new ProbeStore();
            var lab = new SaveLab(store);
            Assert.That(lab.Start() && lab.Open() && lab.Edit(draft), Is.True);
            store.Content = _saved;
            return lab;
        }

        private static void OpenReset(SaveLab lab)
        {
            Assert.That(lab.Reset(), Is.True);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.SaveConfirm));
        }

        // ① 正常なセーブをロックして起動
        [Test]
        public void ALockedSaveAtTheStart_StopsTheGameAndIsNotTouched()
        {
            var lab = LockedStart(out var store, _saved);
            Assert.That(lab.Protected, Is.True);
            Assert.That(lab.Message, Does.Contain(SaveLab.Locked));
            Assert.That(lab.Start(), Is.False);
            Assert.That(lab.Reload(), Is.False);
            Assert.That(lab.Retry(), Is.False);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.Title));
            Untouched(store, _saved);
        }

        // ② ロック解除後に初期化
        [Test]
        public void ResetAfterTheLockIsGone_RestoresTheSaveInsteadOfWriting()
        {
            var lab = LockedStart(out var store, _saved);
            store.ReadFailure = null;
            Assert.That(lab.Reset(), Is.True);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(lab.Protected, Is.False);
            Assert.That(lab.Current, Is.EqualTo(_saved));
            Untouched(store, _saved);

            // 以後は自分のセーブとして、確かめずに保存できる
            Assert.That(lab.Start() && lab.Open() && lab.Edit("# 続き") && lab.Back(), Is.True);
            Assert.That(store.Content, Is.EqualTo(SaveLab.Compose(solved: true, "# 続き")));
        }

        // ③ ロックされたまま初期化
        [Test]
        public void ResetWhileStillLocked_IsRefused()
        {
            var lab = LockedStart(out var store, _saved);
            Assert.That(lab.Reset(), Is.False);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(lab.Replace(), Is.False);
            Assert.That(lab.Start(), Is.False);
            Untouched(store, _saved);
        }

        // ④ 読めなかった後に消える
        [Test]
        public void AnUnreadableSaveThatVanished_IsAskedBeforeStartingOver()
        {
            var lab = LockedStart(out var store, _saved);
            (store.ReadFailure, store.Content) = (null, null);
            Assert.That(lab.Reload(), Is.False, "読み直すだけでは始めない");
            Assert.That(lab.Start(), Is.False);
            OpenReset(lab);
            Assert.That(lab.Cancel(), Is.True);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(lab.Protected, Is.True);
            Untouched(store, null);

            OpenReset(lab);
            lab.Wait();
            Assert.That(lab.Replace(), Is.True);
            Assert.That(store.Content, Is.EqualTo(_blank));
            Assert.That(lab.Protected || lab.Failure, Is.False);
            Assert.That(lab.Start(), Is.True);
        }

        // ⑤⑥⑦ 確認中に、正常なセーブへ復旧・別の破損・消失
        [TestCase("復旧")]
        [TestCase("別の破損")]
        [TestCase("消失")]
        [TestCase("また読めない")]
        public void AChangeDuringTheConfirmation_IsNotOverwritten(string change)
        {
            var store = new ProbeStore(SaveLab.Broken);
            var lab = new SaveLab(store);
            OpenReset(lab);
            lab.Wait();
            var after = change == "復旧" ? _saved : change == "別の破損" ? SaveLab.Broken2 : change == "消失" ? null : SaveLab.Broken;
            store.Content = after;
            if (change == "また読めない") { store.ReadFailure = SaveLab.Locked; }
            Assert.That(lab.Replace(), Is.False);
            Untouched(store, after);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(lab.Protected, Is.True);
            Assert.That(lab.Message, Is.Not.Empty);

            // 前の確認の許可は残らない
            Assert.That(lab.Replace(), Is.False);
            Untouched(store, after);
            store.ReadFailure = null;
            if (change == "復旧")
            {
                Assert.That(lab.Reset(), Is.True);
                Assert.That(lab.Current, Is.EqualTo(_saved));
                Untouched(store, _saved);
                return;
            }

            // 今の相手をもう一度確かめれば作り直せる
            OpenReset(lab);
            lab.Wait();
            Assert.That(lab.Replace(), Is.True);
            Assert.That(store.Content, Is.EqualTo(_blank));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        // ⑧⑨ 初期化の書き込み失敗と、その後の再試行
        [TestCase(false)]
        [TestCase(true)]
        public void AFailedReset_KeepsTheFileAndNeedsANewConfirmation(bool throws)
        {
            var store = new ProbeStore(SaveLab.Broken) { WriteFailure = throws ? null : "容量不足", WriteThrows = throws };
            var lab = new SaveLab(store);
            OpenReset(lab);
            lab.Wait();
            var version = lab.Version;
            if (throws) { Assert.That(() => lab.Replace(), Throws.Exception.SameAs(store.LastInjected).Or.TypeOf<NotSupportedException>()); }
            else { Assert.That(lab.Replace(), Is.False); }
            Assert.That(store.Content, Is.EqualTo(SaveLab.Broken));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(lab.Protected && lab.Failure, Is.True, "初期化済みとして進めない");
            Assert.That(lab.Message, Is.Not.Empty);
            Assert.That(lab.Start(), Is.False);

            // 失敗の原因がなくなっても、前の許可では書けない
            (store.WriteFailure, store.WriteThrows) = (null, false);
            Assert.That(lab.Replace(version), Is.False);
            Assert.That(store.WriteCalls, Is.EqualTo(1));

            // 失敗した後に復旧したセーブは、上書きせずに使う
            store.Content = _saved;
            Assert.That(lab.Reset(), Is.True);
            Assert.That(lab.Current, Is.EqualTo(_saved));
            Assert.That(store.WriteCalls, Is.EqualTo(1));
            Assert.That(lab.Failure, Is.False);
        }

        [Test]
        public void AfterAFailedReset_AskingAgainWrites()
        {
            var store = new ProbeStore(SaveLab.Broken) { WriteFailure = "容量不足" };
            var lab = new SaveLab(store);
            OpenReset(lab);
            lab.Wait();
            Assert.That(lab.Replace(), Is.False);
            store.WriteFailure = null;
            OpenReset(lab);
            Assert.That(lab.Replace(), Is.False, "開き直した確認も、すぐには決まらない");
            lab.Wait();
            Assert.That(lab.Replace(), Is.True);
            Assert.That(store.Content, Is.EqualTo(_blank));
            Assert.That(store.WriteCalls, Is.EqualTo(2));
        }

        // ⑩ 起動時に無かったセーブが後から現れる
        [Test]
        public void ASaveThatAppearedLater_IsNotReplacedByLeavingTheBench()
        {
            var lab = WorkingWhenAnotherAppears(out var store);
            var work = lab.Current;
            Assert.That(lab.Back(), Is.False);
            Assert.That(lab.Back(), Is.False, "2 回目も書かずに抜けない");
            Assert.That(lab.Screen, Is.EqualTo(SaveLab.Bench));
            Assert.That(lab.Failure && lab.Protected, Is.True);
            Assert.That(lab.Edit("# さらに編集"), Is.True, "保存できない間も編集できる");
            Assert.That(lab.Current, Is.Not.EqualTo(work));
            Untouched(store, _saved);
        }

        [TestCase("使う")]
        [TestCase("上書き")]
        [TestCase("やめる")]
        public void ASaveThatAppearedLater_IsChosenByThePlayer(string choice)
        {
            var lab = WorkingWhenAnotherAppears(out var store);
            var work = lab.Current;
            Assert.That(lab.Back(), Is.False);
            Assert.That(lab.Retry(), Is.True);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.SaveConfirm));
            Assert.That(lab.Found, Is.True);
            Assert.That(lab.Current, Is.EqualTo(work), "見つけただけでは今の進行を替えない");
            Assert.That(lab.ConfirmBody, Does.Contain("クリア 1 /").And.Contain("クリア 0 /"));
            Untouched(store, _saved);
            lab.Wait();
            switch (choice)
            {
                case "使う":
                    Assert.That(lab.UseFound(), Is.True);
                    Assert.That(lab.Screen, Is.EqualTo(ScreenId.Title));
                    Assert.That(lab.Current, Is.EqualTo(_saved));
                    Assert.That(lab.Protected || lab.Failure || lab.Unsaved, Is.False);
                    Untouched(store, _saved);
                    Assert.That(lab.Start() && lab.Open() && lab.Back(), Is.True);
                    Assert.That(store.Content, Is.EqualTo(_saved), "開いた問題は、読み込んだ下書きから始まる");
                    break;
                case "上書き":
                    Assert.That(lab.Replace(), Is.True);
                    Assert.That(lab.Screen, Is.EqualTo(SaveLab.Bench));
                    Assert.That(store.Content, Is.EqualTo(work));
                    Assert.That(lab.Protected || lab.Failure || lab.Unsaved, Is.False);
                    Assert.That(store.WriteCalls, Is.EqualTo(1));
                    break;
                default:
                    Assert.That(lab.Cancel(), Is.True);
                    Assert.That(lab.Screen, Is.EqualTo(SaveLab.Bench));
                    Assert.That(lab.Current, Is.EqualTo(work));
                    Assert.That(lab.Back(), Is.False);
                    Untouched(store, _saved);
                    break;
            }
        }

        [Test]
        public void ClearingAPuzzle_ShowsTheResultEvenWhenTheSaveIsBlocked()
        {
            var lab = WorkingWhenAnotherAppears(out var store);
            Assert.That(lab.Solve(), Is.True);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.Result));
            Assert.That(lab.Solved, Is.EqualTo(1));
            Assert.That(lab.Failure, Is.True);
            Untouched(store, _saved);

            // 見つかったセーブが無くなれば、守るものがないので再試行で保存する
            store.Content = null;
            Assert.That(lab.Retry(), Is.True);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.Result));
            Assert.That(store.Content, Is.EqualTo(SaveLab.Compose(solved: true, SaveLab.Answer)));
            Assert.That(lab.Failure, Is.False);
        }

        /// <summary>判定と画面は、保存の成功・失敗・例外で変わらない。</summary>
        [Test]
        public void TheOutcomeOfARun_DoesNotDependOnTheSave()
        {
            var expected = SaveLab.Compose(solved: true, SaveLab.Answer);
            foreach (var kind in new[] { "成功", "失敗", "例外" })
            {
                var store = new ProbeStore { WriteFailure = kind == "失敗" ? "容量不足" : null, WriteThrows = kind == "例外" };
                var lab = new SaveLab(store);
                Assert.That(lab.Start() && lab.Open(), Is.True);
                if (kind == "例外") { Assert.That(() => lab.Solve(), Throws.TypeOf<NotSupportedException>()); }
                else { Assert.That(lab.Solve(), Is.True); }
                Assert.That(lab.Screen, Is.EqualTo(ScreenId.Result), kind);
                Assert.That(lab.Current, Is.EqualTo(expected), kind);
                Assert.That(lab.Failure, Is.EqualTo(kind != "成功"), kind);
                Assert.That(lab.Unsaved, Is.EqualTo(kind != "成功"), kind);
                (store.WriteFailure, store.WriteThrows) = (null, false);
                if (kind != "成功") { Assert.That(lab.Retry(), Is.True, kind); }
                Assert.That(store.Content, Is.EqualTo(expected), kind);
                Assert.That(lab.Failure, Is.False, kind);
            }
        }

        // ⑪ 編集した後に別のセーブが見つかる（タイトルまで戻ってから読み直す）
        [TestCase(false)]
        [TestCase(true)]
        public void ReloadingWithUnsavedWork_AsksInsteadOfDroppingIt(bool reset)
        {
            var store = new ProbeStore();
            var lab = new SaveLab(store);
            Assert.That(lab.Start() && lab.Open(), Is.True);
            store.ReadFailure = SaveLab.Locked;
            store.Content = _saved;
            Assert.That(lab.Edit("# 消えてはいけない下書き"), Is.True);
            var solve = lab.Solve();
            Assert.That(solve, Is.True);
            var work = lab.Current;
            Assert.That(lab.ToTitle(), Is.True);
            Assert.That(lab.Protected && lab.Unsaved && lab.CanStart, Is.True, "今の進行があれば、続きは遊べる");
            Assert.That(reset ? lab.Reset() : lab.Reload(), Is.False, "まだ読めない");
            Assert.That(lab.Current, Is.EqualTo(work));

            store.ReadFailure = null;
            Assert.That(reset ? lab.Reset() : lab.Reload(), Is.True);
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.SaveConfirm), "読めても、黙って差し替えない");
            Assert.That(lab.Current, Is.EqualTo(work));
            Assert.That(lab.Cancel(), Is.True);
            Assert.That(lab.Current, Is.EqualTo(work));
            Assert.That(lab.Start() && lab.Open(), Is.True);
            Untouched(store, _saved);
        }

        [TestCase("別のセーブ")]
        [TestCase("破損")]
        [TestCase("消失")]
        [TestCase("読めない")]
        public void TheFoundSaveChangedWhileAsking_KeepsTheCurrentWork(string change)
        {
            var lab = WorkingWhenAnotherAppears(out var store);
            var work = lab.Current;
            Assert.That(lab.Back(), Is.False);
            Assert.That(lab.Retry(), Is.True);
            lab.Wait();
            store.Content = change == "別のセーブ" ? SaveLab.Compose(solved: false, "# 3 つ目") : change == "破損" ? SaveLab.Broken : change == "消失" ? null : _saved;
            store.ReadFailure = change == "読めない" ? SaveLab.Locked : null;
            var content = store.Content;
            Assert.That(lab.UseFound(), Is.False);
            Assert.That(lab.Screen, Is.EqualTo(SaveLab.Bench));
            Assert.That(lab.Current, Is.EqualTo(work));
            Assert.That(lab.Failure, Is.True);
            Assert.That(lab.Message, Is.Not.Empty);
            Untouched(store, content);
        }

        /// <summary>1 問目を解いて下書きも変えた今の進行 A（未保存）の途中で B が現れ、「使う」を決められるところまで。</summary>
        private static SaveLab AskingToUseB(out ProbeStore store, out ScriptedReadStore reads, out MemorySaveStore disk)
        {
            disk = new MemorySaveStore();
            reads = new ScriptedReadStore(disk);
            store = new ProbeStore(reads);
            var lab = new SaveLab(store);
            Assert.That(lab.Start() && lab.Open(), Is.True);
            disk.Content = _saved;
            Assert.That(lab.Solve() && lab.Again() && lab.Edit("# 今の下書き A"), Is.True);
            Assert.That(lab.Current, Is.EqualTo(_workA));
            Assert.That(lab.Retry(), Is.True);
            Assert.That(lab.Found, Is.True);
            lab.Wait();

            // 以後の保存先は C。決定の後の読み込みは、テストが順に決める
            disk.Content = _third;
            return lab;
        }

        private static ScriptedRead Then(string kind) => kind switch
        {
            "別のセーブ" => ScriptedRead.Loaded(_third),
            "破損" => ScriptedRead.Loaded(SaveLab.Broken),
            "消失" => ScriptedRead.Missing,
            _ => ScriptedRead.Failed(SaveLab.Locked),
        };

        /// <summary>照合に使った読み込みの後で保存先が変わっても、引き継ぐのは確かめた B だけ（照合の後に読み直さない）。</summary>
        [TestCase("別のセーブ")]
        [TestCase("破損")]
        [TestCase("消失")]
        [TestCase("読めない")]
        [TestCase("例外")]
        public void UsingTheFoundSave_TakesTheOneThatWasCompared(string second)
        {
            var lab = AskingToUseB(out var store, out var reads, out var disk);
            var before = store.ReadCalls;
            reads.Script(ScriptedRead.Loaded(_saved), Then(second));
            if (second == "例外") { store.ThrowAtRead = 2; }
            Assert.That(lab.UseFound(), Is.True);
            Assert.That(lab.Current, Is.EqualTo(_saved), "確かめたセーブだけを引き継ぐ");
            Assert.That((store.ReadCalls - before, reads.Remaining), Is.EqualTo((1, 1)), "比べた値をそのまま引き継ぐ");
            Assert.That((store.WriteCalls, store.DeleteCalls, disk.Content), Is.EqualTo((0, 0, _third)));
        }

        /// <summary>決定の時に B でなければ、今の進行 A を残し、見つけた C を守り続ける。確かめ直せば C を引き継げる。</summary>
        [TestCase("別のセーブ")]
        [TestCase("破損")]
        [TestCase("消失")]
        [TestCase("読めない")]
        [TestCase("例外")]
        public void UsingAnotherSaveThanTheConfirmedOne_NeedsANewConfirmation(string first)
        {
            var lab = AskingToUseB(out var store, out var reads, out var disk);
            var version = lab.Version;
            var c = ScriptedRead.Loaded(_third);
            reads.Script(first == "例外" ? new[] { c, c, c } : new[] { Then(first), c, c, c });
            if (first == "例外")
            {
                store.ThrowAtRead = 1;
                Assert.That(() => lab.UseFound(), Throws.TypeOf<NotSupportedException>());
            }
            else { Assert.That(lab.UseFound(), Is.False); }

            Assert.That(lab.Current, Is.EqualTo(_workA), "下書き・最良の解・クリアを失わない");
            Assert.That(lab.Unsaved && lab.Failure, Is.True);
            Assert.That(lab.Message, Is.Not.Empty);
            Assert.That(lab.UseFound(version) || lab.Replace(version), Is.False, "前の確認は使えない");

            // 保存し直しても、C を自分のセーブとして上書きしない
            Assert.That(lab.Back(), Is.False);
            Assert.That(lab.Protected && lab.Found, Is.True);
            Assert.That(lab.Current, Is.EqualTo(_workA));
            Assert.That((store.WriteCalls, store.DeleteCalls, disk.Content), Is.EqualTo((0, 0, _third)));

            Assert.That(lab.Retry(), Is.True);
            lab.Wait();
            Assert.That(lab.UseFound(), Is.True);
            Assert.That(lab.Current, Is.EqualTo(_third));
            Assert.That(reads.Remaining, Is.Zero);
            Assert.That((store.WriteCalls, store.DeleteCalls, disk.Content), Is.EqualTo((0, 0, _third)));

            // 引き継いだ後は自分のセーブとして保存できる
            Assert.That(lab.Start() && lab.Open() && lab.Edit("# 続き") && lab.Back(), Is.True);
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        // ⑫ 読み込みごとに異なる結果
        [Test]
        public void ReadsThatDifferEveryTime_NeverLeadToAWrite()
        {
            var scripted = new ScriptedReadStore(new MemorySaveStore { Content = _saved });
            var store = new ProbeStore(scripted);
            scripted.Script(
                ScriptedRead.Failed(SaveLab.Locked),  // 起動
                ScriptedRead.Loaded(SaveLab.Broken),  // 作り直しを選ぶ → 確認
                ScriptedRead.Missing,                 // 決定 → 消えている
                ScriptedRead.Loaded(SaveLab.Broken2), // 作り直しを選ぶ → 確認
                ScriptedRead.Failed(SaveLab.Locked),  // 決定 → 読めない
                ScriptedRead.Failed(SaveLab.Locked),  // 作り直しを選ぶ → 断る
                ScriptedRead.Missing,                 // 作り直しを選ぶ → 確認
                ScriptedRead.Loaded(_saved),          // 決定 → 復旧している
                ScriptedRead.Loaded(_saved),          // 作り直しを選ぶ
                ScriptedRead.Loaded(_saved));         // 引き継ぐ
            var lab = new SaveLab(store);
            for (int i = 0; i < 2; i++)
            {
                OpenReset(lab);
                lab.Wait();
                Assert.That(lab.Replace(), Is.False);
            }

            Assert.That(lab.Reset(), Is.False);
            OpenReset(lab);
            lab.Wait();
            Assert.That(lab.Replace(), Is.False);
            Assert.That(lab.Reset(), Is.True);
            Assert.That(lab.Current, Is.EqualTo(_saved));
            Assert.That(scripted.Remaining, Is.Zero);
            Assert.That(store.WriteCalls + store.DeleteCalls, Is.Zero);
        }

        /// <summary>読み込みは、必要な時だけ。起動は 1 回、自分のセーブへの保存では読まない。</summary>
        [Test]
        public void OrdinaryPlay_ReadsOnceAndWritesOncePerSave()
        {
            var store = new ProbeStore(_saved);
            var lab = new SaveLab(store);
            Assert.That(lab.Start() && lab.Open() && lab.Edit("# 1") && lab.Back(), Is.True);
            Assert.That(lab.Open() && lab.Solve(), Is.True);
            Assert.That((store.ReadCalls, store.WriteCalls, store.DeleteCalls), Is.EqualTo((1, 2, 0)));
        }

        // ⑬ 読み込み・書き込みの各地点で例外
        [Test]
        public void AnExceptionAtAnyCall_KeepsTheFileAndTheWork([Values("読む", "書く")] string where, [Range(1, 4)] int at)
        {
            var store = new ProbeStore(SaveLab.Broken) { WriteFailure = null };
            var lab = new SaveLab(store);
            if (where == "読む") { store.ThrowAtRead = at; } else { store.ThrowAtWrite = at; }
            var thrown = 0;

            // 例外になった操作の後も画面は有効で、同じ手順をやり直せば必ず終わる
            bool Try(Func<bool> action)
            {
                var (content, work) = (store.Content, lab.Current);
                try { return action(); }
                catch (NotSupportedException error)
                {
                    thrown++;
                    Assert.That(error, Is.SameAs(store.LastInjected), "例外を差し替えない");
                    Assert.That(store.Content, Is.EqualTo(content));
                    Assert.That(lab.Failure || lab.Protected, Is.True, "保存できていないと分かる");
                    Assert.That(lab.Message, Is.Not.Empty);
                    Assert.That(lab.Solved == 0 || lab.Current.Length >= work.Length, Is.True);
                    return false;
                }
            }

            for (int i = 0; i < 40 && store.Content != SaveLab.Compose(solved: true, "# 最後"); i++)
            {
                if (lab.Screen == ScreenId.Title && lab.Protected) { Try(lab.Reset); }
                else if (lab.Screen == ScreenId.Title) { Try(lab.Start); }
                else if (lab.Screen == ScreenId.SaveConfirm) { lab.Wait(); Try(() => lab.Replace()); }
                else if (lab.Screen == ScreenId.Select) { Try(lab.Open); }
                else if (lab.Screen == ScreenId.Result) { if (lab.Failure) { Try(lab.Retry); } else { Try(lab.Again); } }
                else if (lab.Solved == 0) { Try(lab.Solve); }
                else { Assert.That(lab.Edit("# 最後"), Is.True); Try(lab.Back); }
            }

            Assert.That(store.Content, Is.EqualTo(SaveLab.Compose(solved: true, "# 最後")));
            Assert.That(store.DeleteCalls, Is.Zero);
            var calls = where == "読む" ? store.ReadCalls - 1 : store.WriteCalls;
            Assert.That(thrown, Is.EqualTo(calls >= at ? 1 : 0));
        }

        [Test]
        public void AnExceptionWhileUsingTheFoundSave_KeepsTheCurrentWork()
        {
            var lab = WorkingWhenAnotherAppears(out var store);
            var work = lab.Current;
            Assert.That(lab.Back(), Is.False);
            Assert.That(lab.Retry(), Is.True);
            lab.Wait();
            store.ThrowAtRead = 1;
            Assert.That(() => lab.UseFound(), Throws.TypeOf<NotSupportedException>());
            Assert.That(lab.Screen, Is.EqualTo(SaveLab.Bench));
            Assert.That(lab.Current, Is.EqualTo(work));
            Assert.That(lab.Failure && lab.Protected, Is.True);
            Untouched(store, _saved);
            Assert.That(lab.Retry(), Is.True);
            lab.Wait();
            Assert.That(lab.UseFound(), Is.True);
            Assert.That(lab.Current, Is.EqualTo(_saved));
        }

        [Test]
        public void TheConfirmation_IgnoresTheInputThatOpenedIt()
        {
            var store = new ProbeStore(SaveLab.Broken);
            var lab = new SaveLab(store);
            OpenReset(lab);
            Assert.That(lab.Reset(), Is.False, "連打しても開き直さない");
            Assert.That(lab.Replace(), Is.False);
            lab.Hitch();
            Assert.That(lab.Replace(), Is.False, "処理落ちした 1 フレームで待ちが終わらない");
            Assert.That(lab.Cancel(), Is.True, "やめるはすぐ効く");

            OpenReset(lab);
            lab.AlmostWait();
            Assert.That(lab.Replace(), Is.False);
            lab.Wait();
            Assert.That(lab.Replace(lab.Version - 1), Is.False, "前に描いた確認への操作");
            Assert.That(lab.Cancel(lab.Version - 1), Is.False);
            Assert.That(lab.UseFound(), Is.False, "見つかったセーブはない");
            Assert.That(lab.Start() || lab.ToTitle() || lab.HowTo() || lab.Retry() || lab.Reload() || lab.Back(), Is.False, "ほかの操作は通さない");
            Untouched(store, SaveLab.Broken);
            Assert.That(lab.Replace(), Is.True);
            Assert.That(lab.Replace(), Is.False, "2 回目の決定");
            Assert.That(store.WriteCalls, Is.EqualTo(1));
        }

        [Test]
        public void LosingFocus_ClosesTheConfirmation()
        {
            var store = new ProbeStore(SaveLab.Broken);
            var lab = new SaveLab(store);
            OpenReset(lab);
            lab.Wait();
            var version = lab.Version;
            lab.Flow.OnFocusLost();
            Assert.That(lab.Screen, Is.EqualTo(ScreenId.Title));
            Assert.That(lab.Replace(version), Is.False);
            Untouched(store, SaveLab.Broken);
        }

        [Test]
        public void ALongReason_IsShortened()
        {
            var store = new ProbeStore(_saved) { ReadFailure = "先頭" + string.Concat(Enumerable.Repeat("C:\\とても長いフォルダ\\", 200)) };
            var lab = new SaveLab(store);
            Assert.That(lab.Message, Does.Contain("先頭"));
            Assert.That(lab.Message.Length, Is.LessThan(260));
        }
    }
}
