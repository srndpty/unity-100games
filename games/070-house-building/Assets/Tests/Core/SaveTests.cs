using System;
using Game.Core;
using NUnit.Framework;
using SaveText;
using static Game.Core.Tests.Lab;

namespace Game.Core.Tests
{
    /// <summary>家の保存と再ロード：往復で同じ家・壊れたデータと規則に合わない配置を拒否。</summary>
    public sealed class SaveTests
    {
        private static Builder Saved()
        {
            var b = new Builder(HouseRules.Default, 0);
            Studio(b);

            // 番号に欠けを作る（撤去した家具の番号は使い回さない）。
            Ok(b, Command.PlaceFurniture(Kind("観葉植物"), V(7, 3), 0));
            Ok(b, Command.PlaceFurniture(Kind("照明スタンド"), V(9, 2), 0));
            Ok(b, Command.RemoveFurniture(7));
            Ok(b, Command.PaintFloor(V(6, 5), V(9, 7), FloorKind.Tile));
            return b;
        }

        [Test]
        public void RoundTripKeepsTheHouseAndDropsHistory()
        {
            var b = Saved();
            var text = HouseSaveCodec.Encode(b);
            Assert.That(HouseSaveCodec.TryDecode(b.Rules, text, out var loaded, out var error), Is.True, error?.Message);
            Assert.That(loaded!.HouseHash(), Is.EqualTo(b.HouseHash()));
            Assert.That(loaded.House.OccupancySnapshot(), Is.EqualTo(b.House.OccupancySnapshot()));
            Assert.That(loaded.House.NextId, Is.EqualTo(9));
            Assert.That(loaded.Spent, Is.EqualTo(b.Spent));
            Assert.That(loaded.BriefIndex, Is.EqualTo(0));
            Assert.That(loaded.UndoCount, Is.Zero);
            Assert.That(loaded.RedoCount, Is.Zero);
            Assert.That(HouseSaveCodec.Encode(loaded), Is.EqualTo(text));
            AssertInvariants(loaded);

            // 読み込んだ家も続けて編集でき、新しい家具は保存した次の番号から。
            Ok(loaded, Command.PlaceFurniture(Kind("観葉植物"), V(7, 3), 0));
            Assert.That(loaded.House.OccupantAt(V(7, 3)), Is.EqualTo(9));
        }

        [Test]
        public void EmptyHouseRoundTrips()
        {
            var b = new Builder(HouseRules.Default, 2);
            Assert.That(HouseSaveCodec.TryDecode(b.Rules, HouseSaveCodec.Encode(b), out var loaded, out _), Is.True);
            Assert.That(loaded!.HouseHash(), Is.EqualTo(b.HouseHash()));
            Assert.That(loaded.BriefIndex, Is.EqualTo(2));
        }

        [Test]
        public void EveryTruncationIsRefused()
        {
            var text = HouseSaveCodec.Encode(Saved());
            for (var cut = 0; cut < text.Length; cut++)
            {
                Assert.That(HouseSaveCodec.TryDecode(HouseRules.Default, text.Substring(0, cut), out var b, out var error), Is.False, $"{cut} 文字");
                Assert.That(b, Is.Null);
                Assert.That(error, Is.Not.Null);
            }
        }

        [Test]
        public void EverySingleCharacterChangeIsRefused()
        {
            var text = HouseSaveCodec.Encode(Saved());
            for (var i = 0; i < text.Length; i++)
            {
                var chars = text.ToCharArray();
                chars[i] = chars[i] == '1' ? '2' : '1';
                Assert.That(HouseSaveCodec.TryDecode(HouseRules.Default, new string(chars), out _, out _), Is.False, $"{i} 文字目");
            }
        }

        [Test]
        public void DifferentRulesAreRefused()
        {
            var text = HouseSaveCodec.Encode(Saved());
            var c = new HouseConfig { WallPrice = 21 };
            Assert.That(HouseSaveCodec.TryDecode(HouseRules.Create(c), text, out _, out var error), Is.False);
            Assert.That(error!.Kind, Is.EqualTo(SaveErrorKind.Fingerprint));
        }

        /// <summary>チェックサムを付け直した（中身は整った）データでも、規則に合わない配置は理由付きで拒否する。</summary>
        [Test]
        public void IllegalLayoutsAreRefusedEvenWithValidChecksum()
        {
            var good = HouseSaveCodec.Encode(Saved());
            AssertRefused(Resign(good, "piece.1=2,12,2,4,0", "piece.1=2,12,2,6,0"), SaveErrorKind.Invalid, "家具 #2");
            AssertRefused(Resign(good, "piece.1=2,12,2,4,0", "piece.1=2,12,3,4,0"), SaveErrorKind.Invalid, "家具 #2");
            AssertRefused(Resign(good, "spent=", "spent=1"), SaveErrorKind.Invalid, "使った額");
            AssertRefused(Resign(good, "next=9", "next=8"), SaveErrorKind.Invalid, "次の番号");
            AssertRefused(Resign(good, "brief=0", "brief=3"), SaveErrorKind.Invalid, "brief");
            AssertRefused(Resign(good, "pieces=7", "pieces=8"), SaveErrorKind.Invalid, "項目の数");
            AssertRefused(Resign(good, "piece.0=1,0,2,6,0", "piece.0=1,0,2,6"), SaveErrorKind.Syntax, "家具 1");
            AssertRefused(Resign(good, "piece.0=1,0,2,6,0", "piece.0=1,0,2,06,0"), SaveErrorKind.Syntax, "家具 1");
            AssertRefused(Resign(good, "piece.0=1,0,2,6,0", "piece.0=1,99,2,6,0"), SaveErrorKind.Invalid, "家具 #1");

            // 床の文字列の長さ・値。
            var floorAt = good.IndexOf("floor=", StringComparison.Ordinal) + 6;
            AssertRefused(Resign(good, "floor=", "floor=0"), SaveErrorKind.Invalid, "floor");
            var nine = good.Remove(floorAt, 1).Insert(floorAt, "9");
            AssertRefused(Resign(nine, "", ""), SaveErrorKind.Invalid, "floor");
        }

        [Test]
        public void PieceIdsStopAtTheLimitWithoutOverflow()
        {
            var good = HouseSaveCodec.Encode(Saved());
            var max = House.MaxPieceId;

            // 使い切ったセーブ（次の番号が上限 + 1）は読めるが、置く命令は家・費用・履歴・ハッシュを変えずに拒否する
            Assert.That(HouseSaveCodec.TryDecode(HouseRules.Default, Resign(good, "next=9", $"next={max + 1}"), out var full, out var error), Is.True, error?.Message);
            Assert.That(full!.House.NextId, Is.EqualTo(max + 1));
            AssertRejectedUnchanged(full, Command.PlaceFurniture(Kind("観葉植物"), V(7, 3), 0), Refusal.NoMoreIds);

            // 保存と読み込みの往復でも同じ
            Assert.That(HouseSaveCodec.TryDecode(HouseRules.Default, HouseSaveCodec.Encode(full), out var again, out error), Is.True, error?.Message);
            Assert.That((again!.House.NextId, again.HouseHash()), Is.EqualTo((max + 1, full.HouseHash())));

            // 上限ちょうどなら 1 つ置けて（番号は上限）、次は拒否。番号は重ならない
            Assert.That(HouseSaveCodec.TryDecode(HouseRules.Default, Resign(good, "next=9", $"next={max}"), out var last, out error), Is.True, error?.Message);
            Ok(last!, Command.PlaceFurniture(Kind("観葉植物"), V(7, 3), 0));
            Assert.That(last!.House.OccupantAt(V(7, 3)), Is.EqualTo(max));
            Assert.That(last.House.NextId, Is.EqualTo(max + 1));
            AssertRejectedUnchanged(last, Command.PlaceFurniture(Kind("照明スタンド"), V(9, 2), 0), Refusal.NoMoreIds);
            Assert.That(last.Undo(), Is.True);
            Assert.That(last.House.NextId, Is.EqualTo(max), "取り消すと番号も戻る");

            // 範囲の外の番号は読まない（桁あふれする int.MaxValue も）
            AssertRefused(Resign(good, "next=9", $"next={max + 2}"), SaveErrorKind.Invalid, "next");
            AssertRefused(Resign(good, "next=9", $"next={int.MaxValue}"), SaveErrorKind.Invalid, "next");
            AssertRefused(Resign(good, "piece.0=1,", $"piece.0={max + 1},"), SaveErrorKind.Invalid, "家具 1");
        }

        private static void AssertRefused(string text, SaveErrorKind kind, string mentions)
        {
            Assert.That(HouseSaveCodec.TryDecode(HouseRules.Default, text, out var b, out var error), Is.False, mentions);
            Assert.That(b, Is.Null);
            Assert.That(error!.Kind, Is.EqualTo(kind), error.Message);
            Assert.That(error.Message.Contains(mentions, StringComparison.Ordinal), Is.True, error.Message);
        }

        /// <summary>本文を書き換えてチェックサムを付け直す。</summary>
        private static string Resign(string text, string from, string to)
        {
            var body = text.Substring(0, text.LastIndexOf("checksum=", StringComparison.Ordinal));
            if (from.Length > 0)
            {
                var at = body.IndexOf(from, StringComparison.Ordinal);
                Assert.That(at, Is.GreaterThanOrEqualTo(0), from);
                body = body.Remove(at, from.Length).Insert(at, to);
            }

            return SaveLines.Sign(body);
        }
    }
}
