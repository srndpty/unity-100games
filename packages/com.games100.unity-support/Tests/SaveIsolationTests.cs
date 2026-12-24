using System;
using System.IO;
using Game.Unity;
using Game.Unity.Evidence;
using NUnit.Framework;
using UnityEngine;

namespace Games100.UnitySupport.Tests
{
    /// <summary>保存先の隔離の判定。作品の Awake が実際に使った保存先は、作品の PlayMode テストと撮影で確かめる。</summary>
    public sealed class SaveIsolationTests
    {
        [TestCase(false, false, "通常")]
        [TestCase(true, false, "隔離")]
        [TestCase(false, true, "隔離")]
        [TestCase(true, true, "隔離")]
        public void CaptureOrBatchModeIsolates(bool capturing, bool batchMode, string expected)
        {
            Assert.That(SaveIsolation.Choose(null, Create, capturing, batchMode), Is.EqualTo(expected));
        }

        /// <summary>差し替えがあるときは、通常の保存先も隔離した保存先も作らない。</summary>
        [Test]
        public void TestStoreAlwaysWins([Values] bool capturing, [Values] bool batchMode)
        {
            var store = SaveIsolation.Choose("テスト用", _ => throw new InvalidOperationException("作ってはいけない"), capturing, batchMode);
            Assert.That(store, Is.EqualTo("テスト用"));
        }

        /// <summary>公開の口が、実際の撮影・バッチ実行の状態を渡している。</summary>
        [Test]
        public void ChooseReadsTheRunningState()
        {
            var isolated = Application.isBatchMode || EvidenceCapture.IsRunning;
            Assert.That(SaveIsolation.Choose(null, Create), Is.EqualTo(isolated ? "隔離" : "通常"));
            Assert.That(SaveIsolation.Choose("テスト用", Create), Is.EqualTo("テスト用"));
        }

        [Test]
        public void VerifyCaptureFailsOnlyWhenNotIsolatedAndRecordsTheCheck()
        {
            var manifest = new CaptureManifest();
            var capture = new CaptureContext(Path.GetTempPath(), manifest);
            Assert.That(() => SaveIsolation.VerifyCapture(capture, isolated: false), Throws.InvalidOperationException);
            Assert.That(manifest.Info.Exists(e => e.Key == "firstSaveStore"), Is.False);

            SaveIsolation.VerifyCapture(capture, isolated: true);
            Assert.That(manifest.Info.Find(e => e.Key == "firstSaveStore").Value, Is.EqualTo("isolated"));
        }

        private static string Create(bool isolated) => isolated ? "隔離" : "通常";
    }
}
