using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    [CreateAssetMenu(menuName = "Game/Cinder Lanes Settings")]
    public sealed class CinderLanesSettings : ScriptableObject
    {
        /// <summary>
        /// 試合の設定（自機の動き・障害物の大きさ・難度曲線・チャンクの並べ方）。チャンクの表はコード（<see cref="ChunkLibrary"/>）に持つ。
        /// シーン生成スクリプトはこのアセットを上書きしないので、コードの既定値を変えたらアセットも直す（024 の知見）。
        /// </summary>
        public RunConfig Rules = new();

        [Range(0, 1)] public float Volume = .12f;

        /// <summary>ぶつかってから、ジャンプと兼用の Space での「もう一度」を受け付けない Tick 数（60 Tick = 1 秒）。Enter・R・ボタンは待たせない。</summary>
        [Range(0, RunnerFlow.MaxResultGuardTicks)] public int ResultGuardTicks = RunnerFlow.DefaultResultGuardTicks;

        public void Validate()
        {
            if (Rules == null) { throw new ArgumentNullException(nameof(Rules)); }
            Rules.Validate();
            if (!float.IsFinite(Volume) || Volume < 0 || Volume > 1) { throw new ArgumentOutOfRangeException(nameof(Volume), Volume, "0〜1 で指定してください。"); }
            if (ResultGuardTicks < 0 || ResultGuardTicks > RunnerFlow.MaxResultGuardTicks)
            {
                throw new ArgumentOutOfRangeException(nameof(ResultGuardTicks), ResultGuardTicks, $"0〜{RunnerFlow.MaxResultGuardTicks} で指定してください。");
            }
        }

        /// <summary>設定と既定のチャンクを検証して組にする（到達性の検査を含む。重いので起動時に 1 回）。</summary>
        public RunRules BuildRules()
        {
            Validate();
            return RunRules.Build(Rules, ChunkLibrary.Default());
        }
    }
}
