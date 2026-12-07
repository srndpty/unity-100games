using Game.Core;
using Game.Unity.Editor;
using NUnit.Framework;
using UnityEditor.Build;

namespace Game.Unity.EditorTests
{
    /// <summary>ビルド前の検証：設定アセットと Stage Prefab で通り、遊べない設定ならビルドを止める。</summary>
    public sealed class MansionBuildCheckTests
    {
        [TearDown]
        public void TearDown() => MansionBuildCheck.RulesOverride = null;

        [Test]
        public void ShippedSettingsAndPrefabPass()
        {
            Assert.That(MansionBuildCheck.Check(), Is.Null);
            Assert.DoesNotThrow(() => new MansionBuildCheck().OnPreprocessBuild(null));
        }

        [Test]
        public void EnoughAmmoForEveryWandererStopsTheBuild()
        {
            // 予備の弾を上限まで持たせると、全ての徘徊者を倒せてしまう（資源が足りない緊張がなくなる）。
            MansionBuildCheck.RulesOverride = () => new HorrorConfig { StartReserve = 24 };
            var e = Assert.Throws<BuildFailedException>(() => new MansionBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message, Does.Contain("遊べるかの検証"));
        }

        [Test]
        public void InvalidRulesStopTheBuildWithTheReason()
        {
            MansionBuildCheck.RulesOverride = () =>
            {
                var rules = new HorrorConfig();
                rules.Stalker.Health = 1;
                return rules;
            };
            var e = Assert.Throws<BuildFailedException>(() => new MansionBuildCheck().OnPreprocessBuild(null));
            Assert.That(e.Message, Does.Contain("追跡者は倒せない"));
        }
    }
}
