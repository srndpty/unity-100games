using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）の設定と接続先もここに置く。</summary>
    public sealed class DeductionSettings : ScriptableObject
    {
        [SerializeField] private DeductionConfig rules = new();
        [SerializeField, Range(0, 1)] private float volume = 0.5f;
        [SerializeField] private string hostAddress = "127.0.0.1";
        [SerializeField, Range(30, 600)] private int aiCrewTaskIntervalTicks = 180;
        [SerializeField] private int port = 7777;

        public DeductionConfig Rules => rules.Copy();

        public float Volume => volume;

        public string HostAddress => hostAddress;

        public int Port => port;

        public FlowSettings Flow => new() { AiCrewTaskIntervalTicks = aiCrewTaskIntervalTicks };

        public void Validate()
        {
            rules.Validate();
            Flow.Validate();
            if (!float.IsFinite(volume) || volume < 0 || volume > 1)
            {
                throw new InvalidOperationException("音量は 0〜1 にしてください。");
            }

            if (string.IsNullOrWhiteSpace(hostAddress) || port is < 1024 or > 65535)
            {
                throw new InvalidOperationException("接続先 IP とポート（1024〜65535）を指定してください。");
            }
        }

        internal void SetRules(DeductionConfig value) => rules = value.Copy();
    }
}
