using System;
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>遊んで決める値。規則（Core）の設定と接続先もここに置く。</summary>
    public sealed class RallySettings : ScriptableObject
    {
        [SerializeField] private PongConfig rules = new();
        [SerializeField, Range(0, 1)] private float volume = 0.5f;
        [SerializeField, Range(0, 0.15f)] private float opponentHalfLife = 0.035f;
        [SerializeField] private string hostAddress = "127.0.0.1";
        [SerializeField] private int port = 7777;

        public PongConfig Rules => rules.Copy();

        public float Volume => volume;

        public float OpponentHalfLife => opponentHalfLife;

        public string HostAddress => hostAddress;

        public int Port => port;

        public FlowSettings Flow => new();

        public void Validate()
        {
            rules.Validate();
            Flow.Validate();
            if (!float.IsFinite(volume) || volume < 0 || volume > 1)
            {
                throw new InvalidOperationException("音量は 0〜1 にしてください。");
            }

            if (!float.IsFinite(opponentHalfLife) || opponentHalfLife < 0 || opponentHalfLife > 0.15f)
            {
                throw new InvalidOperationException("相手パドルの表示補正は 0〜0.15 秒にしてください。");
            }

            if (string.IsNullOrWhiteSpace(hostAddress) || port is < 1024 or > 65535)
            {
                throw new InvalidOperationException("接続先 IP とポート（1024〜65535）を指定してください。");
            }
        }

        internal void SetRules(PongConfig value) => rules = value.Copy();
    }
}
