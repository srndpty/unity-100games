using System;
using System.IO;
using System.Reflection;
using Game.Unity;
using Game.Unity.Editor;
using Game.Unity.Evidence;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Scripting;

namespace Games100.UnitySupport.Tests
{
    /// <summary>
    /// 抽出した共通補助の既存動作。消音方針、Editor での終了回避の除外、Runtime の保持、csproj への Nullable 挿入を固定する。
    /// </summary>
    public sealed class UnitySupportTests
    {
        [Test]
        public void AudioPolicy_ShouldMute_FollowsBatchModeAndCapture()
        {
            Assert.That(AudioPolicy.ShouldMute, Is.EqualTo(Application.isBatchMode || EvidenceCapture.IsRunning));
            if (Application.isBatchMode)
            {
                Assert.That(AudioPolicy.ShouldMute, Is.True);
            }
        }

        [Test]
        public void WindowsQuitWorkaround_IsExcludedFromEditor()
        {
            var type = typeof(AudioPolicy).Assembly.GetType("Game.Unity.WindowsQuitWorkaround");
            Assert.That(type, Is.Null);
        }

        [Test]
        public void RuntimeAssembly_AlwaysLinkAssembly_IsPresent()
        {
            var attributes = typeof(AudioPolicy).Assembly.GetCustomAttributes(typeof(AlwaysLinkAssemblyAttribute), false);
            Assert.That(attributes.Length, Is.EqualTo(1));
        }

        [Test]
        public void CsprojNullableSync_InsertsNullableOnceWhenRspEnablesIt()
        {
            var directory = Path.Combine(Path.GetTempPath(), "games100-nullable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllText(Path.Combine(directory, "csc.rsp"), "-nullable:enable\n");
                var path = Path.Combine(directory, "Game.Core.csproj");
                var content = "<Project>\n    <None Include=\"csc.rsp\" />\n    <LangVersion>9.0</LangVersion>\n</Project>\n";
                var once = InvokeSync(path, content);
                Assert.That(once.Contains("<Nullable>enable</Nullable>", StringComparison.Ordinal), Is.True);
                Assert.That(CountOccurrences(once, "<Nullable>enable</Nullable>"), Is.EqualTo(1));

                var twice = InvokeSync(path, once);
                Assert.That(CountOccurrences(twice, "<Nullable>enable</Nullable>"), Is.EqualTo(1));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void CsprojNullableSync_LeavesProjectsWithoutNullableRspUnchanged()
        {
            var directory = Path.Combine(Path.GetTempPath(), "games100-nullable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllText(Path.Combine(directory, "csc.rsp"), "-langversion:9.0\n");
                var path = Path.Combine(directory, "Game.Unity.csproj");
                var content = "<Project>\n    <None Include=\"csc.rsp\" />\n    <LangVersion>9.0</LangVersion>\n</Project>\n";
                Assert.That(InvokeSync(path, content), Is.EqualTo(content));

                var noRsp = "<Project>\n    <LangVersion>9.0</LangVersion>\n</Project>\n";
                Assert.That(InvokeSync(path, noRsp), Is.EqualTo(noRsp));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static string InvokeSync(string path, string content)
        {
            var method = typeof(CsprojNullableSync).GetMethod(
                "OnGeneratedCSProject", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(method, Is.Not.Null);
            return (string)method!.Invoke(null, new object[] { path, content })!;
        }

        private static int CountOccurrences(string text, string value)
        {
            var count = 0;
            for (var index = 0; (index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0; index += value.Length)
            {
                count++;
            }

            return count;
        }
    }
}
