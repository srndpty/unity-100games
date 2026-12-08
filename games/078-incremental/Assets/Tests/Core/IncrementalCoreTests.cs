using System;
using System.Text;
using Game.Core;
using NUnit.Framework;
using SaveText;
using TileMotion;

namespace Game.Core.Tests
{
    public sealed class IncrementalCoreTests
    {
        private const long BaseUtc = 1_700_000_000;

        [Test]
        public void DefaultConfigIsValidAndHasFiveFacilitiesAndTenUpgrades()
        {
            var config = IncrementalConfig.CreateDefault();
            Assert.DoesNotThrow(() => config.Validate());
            Assert.That(config.Facilities.Length, Is.EqualTo(5));
            Assert.That(config.Upgrades.Length, Is.EqualTo(10));
            Assert.That(config.ComputeFingerprint(), Is.Not.EqualTo(0u));
        }

        [Test]
        public void InvalidConfigIsRejected()
        {
            var badGoal = IncrementalConfig.CreateDefault();
            badGoal.GoalAmount = 0m;
            Assert.Throws<ArgumentException>(() => badGoal.Validate());

            var badFacilityCount = IncrementalConfig.CreateDefault();
            badFacilityCount.Facilities = new FacilityDef[4];
            Assert.Throws<ArgumentException>(() => badFacilityCount.Validate());

            var badDecimalFrac = IncrementalConfig.CreateDefault();
            badDecimalFrac.BaseClickPower = 1.5m;
            Assert.Throws<ArgumentException>(() => badDecimalFrac.Validate());

            var badOffline = IncrementalConfig.CreateDefault();
            badOffline.MaxOfflineSeconds = 0;
            Assert.Throws<ArgumentException>(() => badOffline.Validate());
        }

        [Test]
        public void PurchaseFacilityChecksBalanceBeforeDeducting()
        {
            var config = IncrementalConfig.CreateDefault();
            for (var i = 0; i < IncrementalConfig.FacilityCount; i++)
            {
                var game = new IncrementalGame(config, BaseUtc);
                var cost = game.FacilityCost(i);
                EarnExact(game, cost - 1m);
                var hashBefore = game.ComputeHash();

                Assert.That(game.CanBuyFacility(i), Is.EqualTo(RefusalReason.InsufficientFunds));
                Assert.That(game.BuyFacility(i), Is.EqualTo(RefusalReason.InsufficientFunds));
                Assert.That(game.Balance, Is.EqualTo(cost - 1m));
                Assert.That(game.OwnedCount(i), Is.EqualTo(0));
                Assert.That(game.ComputeHash(), Is.EqualTo(hashBefore));

                EarnExact(game, 1m);
                Assert.That(game.BuyFacility(i), Is.EqualTo(RefusalReason.None));
                Assert.That(game.Balance, Is.EqualTo(0m));
                Assert.That(game.OwnedCount(i), Is.EqualTo(1));
                Assert.That(game.FacilityCost(i), Is.GreaterThan(cost));
            }
        }

        [Test]
        public void PurchaseUpgradeChecksUnlockDuplicateAndBalance()
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 10_000_000m;
            for (var i = 0; i < IncrementalConfig.UpgradeCount; i++)
            {
                var game = new IncrementalGame(config, BaseUtc);
                var def = config.Upgrades[i];

                if (def.RequiredFacilityOwned > 0 && def.TargetFacilityIndex >= 0)
                {
                    EarnExact(game, def.Cost);
                    var lockedHash = game.ComputeHash();
                    Assert.That(game.BuyUpgrade(i), Is.EqualTo(RefusalReason.LockedUpgrade));
                    Assert.That(game.ComputeHash(), Is.EqualTo(lockedHash));

                    // 必要施設を購入して解放
                    var target = def.TargetFacilityIndex;
                    for (var k = 0; k < def.RequiredFacilityOwned; k++)
                    {
                        EarnExact(game, game.FacilityCost(target));
                        Assert.That(game.BuyFacility(target), Is.EqualTo(RefusalReason.None));
                    }
                }

                // 残高を Cost - 1 に合わせる
                var gameExact = game.Clone();
                var needed = def.Cost - 1m - gameExact.Balance;
                if (needed > 0m) { EarnExact(gameExact, needed); }

                if (gameExact.Balance == def.Cost - 1m)
                {
                    var hashBefore = gameExact.ComputeHash();
                    Assert.That(gameExact.BuyUpgrade(i), Is.EqualTo(RefusalReason.InsufficientFunds));
                    Assert.That(gameExact.ComputeHash(), Is.EqualTo(hashBefore));
                    EarnExact(gameExact, 1m);
                }

                Assert.That(gameExact.BuyUpgrade(i), Is.EqualTo(RefusalReason.None));
                Assert.That(gameExact.IsUpgradePurchased(i), Is.True);

                // 二重購入は拒否
                EarnExact(gameExact, def.Cost);
                var dupHash = gameExact.ComputeHash();
                Assert.That(gameExact.BuyUpgrade(i), Is.EqualTo(RefusalReason.AlreadyPurchased));
                Assert.That(gameExact.ComputeHash(), Is.EqualTo(dupHash));
            }
        }

        [Test]
        public void NegativeElapsedTimeIsRejectedWithoutChangingStateOrTimestamp()
        {
            var config = IncrementalConfig.CreateDefault();
            var game = new IncrementalGame(config, BaseUtc + 1_000);
            EarnExact(game, 15m);
            Assert.That(game.BuyFacility(0), Is.EqualTo(RefusalReason.None));

            var hashBefore = game.ComputeHash();
            var negativeOne = game.ApplyOffline(BaseUtc + 999);
            Assert.That(negativeOne.Status, Is.EqualTo(OfflineStatus.RejectedNegative));
            Assert.That(negativeOne.RawElapsedSeconds, Is.EqualTo(-1));
            Assert.That(negativeOne.AppliedSeconds, Is.EqualTo(0));
            Assert.That(negativeOne.Produced, Is.EqualTo(0m));
            Assert.That(game.LastSavedUtcSeconds, Is.EqualTo(BaseUtc + 1_000));
            Assert.That(game.ComputeHash(), Is.EqualTo(hashBefore));

            var negativeHour = game.ApplyOffline(BaseUtc - 2_600);
            Assert.That(negativeHour.Status, Is.EqualTo(OfflineStatus.RejectedNegative));
            Assert.That(game.LastSavedUtcSeconds, Is.EqualTo(BaseUtc + 1_000));
            Assert.That(game.ComputeHash(), Is.EqualTo(hashBefore));

            // 過去時刻のスタンプも拒否
            Assert.That(game.TryStampSavedTime(BaseUtc + 999), Is.False);
            Assert.That(game.LastSavedUtcSeconds, Is.EqualTo(BaseUtc + 1_000));
        }

        [Test]
        public void ApplyOfflineDoesNotDoubleCountSamePeriod()
        {
            var config = IncrementalConfig.CreateDefault();
            var game = new IncrementalGame(config, BaseUtc);
            EarnExact(game, 15m);
            Assert.That(game.BuyFacility(0), Is.EqualTo(RefusalReason.None));

            var first = game.ApplyOffline(BaseUtc + 600);
            Assert.That(first.Status, Is.EqualTo(OfflineStatus.Applied));
            Assert.That(first.AppliedSeconds, Is.EqualTo(600));
            Assert.That(first.Produced, Is.EqualTo(600m));
            Assert.That(game.Balance, Is.EqualTo(600m));
            Assert.That(game.LastSavedUtcSeconds, Is.EqualTo(BaseUtc + 600));

            var hashAfterFirst = game.ComputeHash();
            var second = game.ApplyOffline(BaseUtc + 600);
            Assert.That(second.Status, Is.EqualTo(OfflineStatus.NoElapsed));
            Assert.That(second.Produced, Is.EqualTo(0m));
            Assert.That(game.ComputeHash(), Is.EqualTo(hashAfterFirst));
        }

        [Test]
        public void OfflineProgressClampsAtMaxOfflineSecondsAndCanReachGoal()
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 500m;
            config.MaxOfflineSeconds = 1_000;

            var game = new IncrementalGame(config, BaseUtc);
            EarnExact(game, 15m);
            Assert.That(game.BuyFacility(0), Is.EqualTo(RefusalReason.None));

            var result = game.ApplyOffline(BaseUtc + 5_000);
            Assert.That(result.Status, Is.EqualTo(OfflineStatus.AppliedClamped));
            Assert.That(result.RawElapsedSeconds, Is.EqualTo(5_000));
            Assert.That(result.AppliedSeconds, Is.EqualTo(1_000));
            Assert.That(result.Produced, Is.EqualTo(1_000m));
            Assert.That(result.ReachedGoal, Is.True);
            Assert.That(game.IsGoalReached, Is.True);

            // 目標達成後はクリック・購入・オフライン加算をすべて拒否/無視
            var goalHash = game.ComputeHash();
            Assert.That(game.Click(out _), Is.EqualTo(RefusalReason.GoalAlreadyReached));
            Assert.That(game.BuyFacility(0), Is.EqualTo(RefusalReason.GoalAlreadyReached));
            Assert.That(game.BuyUpgrade(0), Is.EqualTo(RefusalReason.GoalAlreadyReached));
            Assert.That(game.StepTick(), Is.EqualTo(0m));
            Assert.That(game.ApplyOffline(BaseUtc + 10_000).Status, Is.EqualTo(OfflineStatus.NoElapsed));
            Assert.That(game.ComputeHash(), Is.EqualTo(goalHash));
        }

        [Test]
        public void OnlineSixtySecondsMatchesOfflineSixtySecondsExactly()
        {
            var config = IncrementalConfig.CreateDefault();
            var online = new IncrementalGame(config, BaseUtc);
            EarnExact(online, 15m);
            Assert.That(online.BuyFacility(0), Is.EqualTo(RefusalReason.None));
            EarnExact(online, 120m);
            Assert.That(online.BuyFacility(1), Is.EqualTo(RefusalReason.None));
            // 毎秒 9 生産（60 で割り切れない）

            var offline = online.Clone();

            for (var t = 0; t < 60 * IncrementalConfig.TickRate; t++)
            {
                online.StepTick();
            }

            offline.ApplyOffline(BaseUtc + 60);

            Assert.That(online.Balance, Is.EqualTo(offline.Balance));
            Assert.That(online.TotalProduced, Is.EqualTo(offline.TotalProduced));
            Assert.That(online.ProductionRemainder, Is.EqualTo(0m));
        }

        [Test]
        public void DecimalMathNormalizationSaturationAndFormattingWork()
        {
            // 10.00m と 10m が同じハッシュ・同じ文字列になる
            var h1 = StateHash.Start();
            var h2 = StateHash.Start();
            DecimalMath.Mix(ref h1, 10m);
            DecimalMath.Mix(ref h2, 10.00m);
            Assert.That(h1.Value, Is.EqualTo(h2.Value));
            Assert.That(DecimalMath.FormatExact(10.00m), Is.EqualTo("10"));

            // 厳密パースは別表記を拒否
            Assert.That(DecimalMath.TryParseExact("0", out var zero), Is.True);
            Assert.That(zero, Is.EqualTo(0m));
            Assert.That(DecimalMath.TryParseExact("00", out _), Is.False);
            Assert.That(DecimalMath.TryParseExact("+10", out _), Is.False);
            Assert.That(DecimalMath.TryParseExact("-1", out _), Is.False);
            Assert.That(DecimalMath.TryParseExact("10.0", out _), Is.False);
            Assert.That(DecimalMath.TryParseExact(" 10", out _), Is.False);

            // 飽和加算・乗算は MaxAmount で止まり例外を出さない
            Assert.That(DecimalMath.SaturatingAdd(DecimalMath.MaxAmount - 5m, 100m, DecimalMath.MaxAmount), Is.EqualTo(DecimalMath.MaxAmount));
            Assert.That(DecimalMath.SaturatingMultiply(DecimalMath.MaxAmount / 2m, 10m, DecimalMath.MaxAmount), Is.EqualTo(DecimalMath.MaxAmount));

            // 切り捨て短縮表示
            Assert.That(DecimalMath.FormatShort(999m), Is.EqualTo("999"));
            Assert.That(DecimalMath.FormatShort(1_999m), Is.EqualTo("1.99K"));
            Assert.That(DecimalMath.FormatShort(1_000_000m), Is.EqualTo("1.00M"));
            Assert.That(DecimalMath.FormatShort(1_234_567_890m), Is.EqualTo("1.23B"));
        }

        [Test]
        public void SaveCodecRoundTripAndRejectsCorruptionAndInvariants()
        {
            var config = IncrementalConfig.CreateDefault();
            var game = new IncrementalGame(config, BaseUtc);
            EarnExact(game, 250m);
            Assert.That(game.BuyFacility(0), Is.EqualTo(RefusalReason.None));
            Assert.That(game.BuyUpgrade(0), Is.EqualTo(RefusalReason.None));
            Assert.That(game.BuyUpgrade(2), Is.EqualTo(RefusalReason.None));
            for (var i = 0; i < 37; i++) { game.StepTick(); }
            game.ApplyOffline(BaseUtc + 123);

            var raw = IncrementalSaveCodec.Encode(game);
            Assert.That(IncrementalSaveCodec.TryDecode(config, raw, out var loaded, out var err), Is.True, err?.Message);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.ComputeHash(), Is.EqualTo(game.ComputeHash()));

            // すべての切り位置を拒否
            for (var len = 0; len < raw.Length; len++)
            {
                Assert.That(IncrementalSaveCodec.TryDecode(config, raw.Substring(0, len), out _, out var cutErr), Is.False, $"len={len}");
                Assert.That(cutErr, Is.Not.Null);
            }

            // 1 文字改変を拒否
            for (var idx = 0; idx < raw.Length; idx++)
            {
                if (raw[idx] == '\n') { continue; }
                var chars = raw.ToCharArray();
                chars[idx] = chars[idx] == '0' ? '1' : '0';
                var tampered = new string(chars);
                Assert.That(IncrementalSaveCodec.TryDecode(config, tampered, out _, out var tamErr), Is.False, $"idx={idx}");
                Assert.That(tamErr, Is.Not.Null);
            }

            // 指紋違いを拒否
            var otherConfig = IncrementalConfig.CreateDefault();
            otherConfig.GoalAmount = 2_000_000m;
            Assert.That(IncrementalSaveCodec.TryDecode(otherConfig, raw, out _, out var fpErr), Is.False);
            Assert.That(fpErr!.Kind, Is.EqualTo(SaveErrorKind.Fingerprint));

            // チェックサムを再計算しても不変条件違反（balance > total_produced）は拒否
            var badBody = new StringBuilder();
            badBody.Append(SaveLines.Header(IncrementalSaveCodec.Kind, IncrementalSaveCodec.Version, config.ComputeFingerprint()));
            badBody.Append(SaveLines.Line("balance", "100"));
            badBody.Append(SaveLines.Line("total_produced", "50"));
            badBody.Append(SaveLines.Line("prod_rem", "0"));
            badBody.Append(SaveLines.Line("online_ticks", "0"));
            badBody.Append(SaveLines.Line("offline_seconds", "0"));
            badBody.Append(SaveLines.Line("clicks", "0"));
            badBody.Append(SaveLines.Line("last_saved_utc", SaveLines.Num(BaseUtc)));
            badBody.Append(SaveLines.Line("goal_reached", "0"));
            badBody.Append(SaveLines.Line("owned", "0,0,0,0,0"));
            badBody.Append(SaveLines.Line("upgrades", "0000000000"));
            var badSigned = SaveLines.Sign(badBody.ToString());
            Assert.That(IncrementalSaveCodec.TryDecode(config, badSigned, out _, out var invErr), Is.False);
            Assert.That(invErr!.Kind, Is.EqualTo(SaveErrorKind.Invalid));
        }

        [Test]
        public void MultipliersAndGlobalBonusesCombineDeterministically()
        {
            var config = IncrementalConfig.CreateDefault();
            config.GoalAmount = 100_000_000m;
            var game = new IncrementalGame(config, BaseUtc);
            EarnExact(game, 500_000m);

            Assert.That(game.ClickPower(), Is.EqualTo(1m));
            Assert.That(game.BuyUpgrade(0), Is.EqualTo(RefusalReason.None)); // ×2
            Assert.That(game.BuyUpgrade(1), Is.EqualTo(RefusalReason.None)); // ×3
            Assert.That(game.ClickPower(), Is.EqualTo(6m));

            Assert.That(game.BuyFacility(1), Is.EqualTo(RefusalReason.None)); // 8/s
            Assert.That(game.CurrentRatePerSecond(), Is.EqualTo(8m));
            Assert.That(game.BuyUpgrade(3), Is.EqualTo(RefusalReason.None)); // 施設1 ×2 -> 16/s
            Assert.That(game.CurrentRatePerSecond(), Is.EqualTo(16m));
            Assert.That(game.BuyUpgrade(7), Is.EqualTo(RefusalReason.None)); // +25% -> 20/s
            Assert.That(game.CurrentRatePerSecond(), Is.EqualTo(20m));
            Assert.That(game.BuyUpgrade(8), Is.EqualTo(RefusalReason.None)); // +50% (計+75%) -> 28/s
            Assert.That(game.CurrentRatePerSecond(), Is.EqualTo(28m));
            Assert.That(game.BuyUpgrade(9), Is.EqualTo(RefusalReason.None)); // ×2 -> 56/s
            Assert.That(game.CurrentRatePerSecond(), Is.EqualTo(56m));
        }

        [Test]
        public void InvalidIndicesAndMaxOwnedAreRejected()
        {
            var config = IncrementalConfig.CreateDefault();
            config.MaxOwned = 2;
            var game = new IncrementalGame(config, BaseUtc);
            EarnExact(game, 500m);

            Assert.That(game.BuyFacility(-1), Is.EqualTo(RefusalReason.InvalidIndex));
            Assert.That(game.BuyFacility(IncrementalConfig.FacilityCount), Is.EqualTo(RefusalReason.InvalidIndex));
            Assert.That(game.BuyUpgrade(-1), Is.EqualTo(RefusalReason.InvalidIndex));
            Assert.That(game.BuyUpgrade(IncrementalConfig.UpgradeCount), Is.EqualTo(RefusalReason.InvalidIndex));

            Assert.That(game.BuyFacility(0), Is.EqualTo(RefusalReason.None));
            Assert.That(game.BuyFacility(0), Is.EqualTo(RefusalReason.None));
            var hashBefore = game.ComputeHash();
            Assert.That(game.BuyFacility(0), Is.EqualTo(RefusalReason.MaxOwnedReached));
            Assert.That(game.ComputeHash(), Is.EqualTo(hashBefore));
        }

        [Test]
        public void FixedSequenceProducesDeterministicHash()
        {
            var config = IncrementalConfig.CreateDefault();
            var a = RunFixedScenario(config);
            var b = RunFixedScenario(config);
            Assert.That(a.ComputeHash(), Is.EqualTo(b.ComputeHash()));
            Assert.That(a.TotalProduced, Is.EqualTo(395m));
        }

        private static IncrementalGame RunFixedScenario(IncrementalConfig config)
        {
            var g = new IncrementalGame(config, BaseUtc);
            for (var i = 0; i < 65; i++) { g.Click(out _); }
            Assert.That(g.BuyFacility(0), Is.EqualTo(RefusalReason.None));
            Assert.That(g.BuyUpgrade(0), Is.EqualTo(RefusalReason.None));
            for (var i = 0; i < 600; i++) { g.StepTick(); }
            g.ApplyOffline(BaseUtc + 300);
            Assert.That(g.BuyFacility(1), Is.EqualTo(RefusalReason.None));
            Assert.That(g.BuyUpgrade(2), Is.EqualTo(RefusalReason.None));
            for (var i = 0; i < 120; i++) { g.StepTick(); }
            return g;
        }

        private static void EarnExact(IncrementalGame game, decimal amount)
        {
            var target = game.Balance + amount;
            while (game.Balance < target)
            {
                var r = game.Click(out _);
                Assert.That(r, Is.EqualTo(RefusalReason.None));
            }

            Assert.That(game.Balance, Is.EqualTo(target));
        }
    }
}
