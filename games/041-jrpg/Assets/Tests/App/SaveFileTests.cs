using System;
using System.IO;
using System.Linq;
using System.Text;
using Game.Core;
using NUnit.Framework;
using SaveText;

namespace Game.App.Tests
{
    /// <summary>専用の一時フォルダの実ファイルで確かめる：文字コード・改行・サイズの上限・ロック。</summary>
    public sealed class SaveFileTests
    {
        private string _dir = "";

        private string SavePath => Path.Combine(_dir, "save_slot1.txt");

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "emberlock_app_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        private QuestFlow Open() => SaveSteps.NewFlow(new FileSaveStore(SavePath, QuestFlow.MaxSaveFileBytes));

        /// <summary>
        /// 書けるセーブの最大：全員が最大のレベル、最も長い ID の装備、全ての品を上限まで、全てのフラグ、数値は型と規則の上限。
        /// 所持数の上限は装備中の分も数えるので、装備している品は 1 個ずつ少なくなる。
        /// </summary>
        internal static string Largest()
        {
            var data = SaveSteps.Data;
            var w = World.CreateNew(data, int.MinValue);
            w.AddGold(int.MaxValue);
            w.AdvancePlayTicks(long.MaxValue);
            for (var i = 0; i < w.Party.Count; i++)
            {
                w.Party[i].AddExp(i, 1_000_000);
                w.Party[i].FullRestore();
                foreach (var slot in new[] { EquipSlot.Weapon, EquipSlot.Armor })
                {
                    w.Party[i].Equip(data.Equips.Where(e => e.Slot == slot && e.CanEquip(w.Party[i].Class.Id)).OrderByDescending(e => e.Id.Length).First());
                }
            }

            foreach (var id in data.Items.Select(x => x.Id).Concat(data.Equips.Select(x => x.Id)))
            {
                while (w.Inventory.CanAdd(w.Party, id)) { w.Inventory.Add(id); }
            }

            foreach (var flag in data.KnownFlags) { w.Flags.Set(flag); }
            w.Explorer.WarpTo("town", 14, 5, Direction.Up);
            var text = SaveSteps.Text(w);
            foreach (var key in new[] { "battles", "steps_since_enc", "total_steps" }) { text = SaveSteps.With(text, key, "2147483647"); }
            return text;
        }

        /// <summary>書く文字列は移す前と同じ（末尾のチェックサムが本文全体を代表する。値は移す前のコードで作った）。</summary>
        [Test]
        public void SavedTextIsTheSameAsBeforeMigration()
        {
            Assert.That(SaveSteps.Adventure(7, gold: 77), Does.EndWith("\nchecksum=57BBACF9\n"));
            Assert.That(Largest(), Does.EndWith("\nchecksum=60BD4228\n"));
        }

        private static byte[] Bytes(string text, string encoding)
        {
            Encoding e = encoding switch
            {
                "UTF-8" => new UTF8Encoding(false),
                "UTF-8 BOM" => new UTF8Encoding(true),
                "UTF-16" => new UnicodeEncoding(false, true),
                _ => new UTF32Encoding(false, true),
            };
            return e.GetPreamble().Concat(e.GetBytes(text)).ToArray();
        }

        /// <summary>移す前と同じく、BOM・改行の違うファイルも読む。最も大きいセーブを最も大きい書き方にしても上限に余裕があり、読むだけでは変えない。</summary>
        [Test]
        public void LargestSaveInEveryAcceptedEncodingIsRead(
            [Values("UTF-8", "UTF-8 BOM", "UTF-16", "UTF-32")] string encoding, [Values("\n", "\r\n")] string newline)
        {
            var text = Largest();
            var bytes = Bytes(text.Replace("\n", newline, StringComparison.Ordinal), encoding);
            TestContext.WriteLine($"{text.Length} 文字・{bytes.Length} バイト");
            Assert.That(bytes.Length * 4, Is.LessThan(QuestFlow.MaxSaveFileBytes));
            File.WriteAllBytes(SavePath, bytes);
            var f = Open();
            Assert.That(f.CorruptSaveNotice, Is.Empty);
            SaveSteps.Start(f, TitleOptionKind.Continue);
            Assert.That(SaveSteps.Text(f.World!), Is.EqualTo(text));
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(bytes));
            f.TapButton(InputButton.Confirm);
            SaveSteps.Pray(f);
            Assert.That(File.ReadAllBytes(SavePath), Is.EqualTo(Bytes(SaveSteps.Text(f.World!), "UTF-8")), "書くときは BOM なしの UTF-8");
        }

        /// <summary>
        /// 復号は数の先頭のゼロを受け付けるので、中身が正しいまま限りなく大きいファイルも作れる（書く側は作らない）。
        /// 上限までは今までどおり読み、超えたら「無い」でも「壊れた」でもなく、読めないセーブとして守る。
        /// </summary>
        [Test]
        public void HandMadeZeroPaddedSave_IsReadUpToTheLimit_AndProtectedBeyond([Values(0, 1)] int over)
        {
            var valid = SaveSteps.Adventure(7);
            var padded = SaveSteps.With(valid, "seed", new string('0', QuestFlow.MaxSaveFileBytes - valid.Length + over) + "7");
            Assert.That(padded.Length, Is.EqualTo(QuestFlow.MaxSaveFileBytes + over));
            File.WriteAllText(SavePath, padded);
            var f = Open();
            Assert.That(f.HasValidSave, Is.EqualTo(over == 0));
            if (over == 0) { return; }
            Assert.That(f.CorruptSaveNotice, Does.StartWith("セーブファイルを読み込めません"));
            SaveSteps.Start(f, TitleOptionKind.NewGame);
            SaveSteps.ToChurch(f);
            SaveSteps.Pray(f);
            Assert.That((f.ChurchMode, f.AudioCues.Save, new FileInfo(SavePath).Length), Is.EqualTo((ChurchSubMode.Root, 0, (long)padded.Length)));
        }

        [Test]
        public void LockedFileIsKept_AndOverwrittenOnlyAfterTheQuestion()
        {
            var old = SaveSteps.Adventure(7);
            File.WriteAllText(SavePath, old);
            QuestFlow f;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                f = Open();
                SaveSteps.Start(f, TitleOptionKind.NewGame);
                SaveSteps.ToChurch(f);
                SaveSteps.Pray(f);
                Assert.That((f.ChurchMode, f.AudioCues.Save), Is.EqualTo((ChurchSubMode.Root, 0)));
            }

            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(old));
            SaveSteps.Ask(f);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(old));
            SaveSteps.Agree(f);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(SaveSteps.Text(f.World!)));
            Assert.That(Directory.GetFiles(_dir).Length, Is.EqualTo(1), "一時ファイルを残さない");
        }

        /// <summary>読めるが置き換えられない間は、確かめても書けない。許可は使い切り、次も確かめる。</summary>
        [Test]
        public void ReadableButUnreplaceableFile_IsKept_AndAskedAgain()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) { Assert.Ignore("開いているファイルも置き換えられる OS"); }
            var old = SaveSteps.Adventure(7);
            File.WriteAllText(SavePath, old);
            QuestFlow f;
            using (new FileStream(SavePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                f = Open();
                SaveSteps.Start(f, TitleOptionKind.NewGame);
                SaveSteps.ToChurch(f);
            }

            SaveSteps.Ask(f);
            using (new FileStream(SavePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                SaveSteps.Agree(f);
                Assert.That(f.AudioCues.Save, Is.Zero, "読めるが置き換えられない");
            }

            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(old));
            Assert.That(Directory.GetFiles(_dir).Length, Is.EqualTo(1), "失敗した一時ファイルを残さない");
            SaveSteps.Ask(f);
            SaveSteps.Agree(f);
            Assert.That(File.ReadAllText(SavePath), Is.EqualTo(SaveSteps.Text(f.World!)));
        }
    }
}
