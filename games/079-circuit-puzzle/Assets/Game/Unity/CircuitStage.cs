#nullable enable
using Game.App;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 2D 基板と単一チップ（TINY-16）・入出力ポート端子の背景ステージ。
    /// 配置は Prefab を正とし、トレース状態に応じてチップとポートのインジケータ色を変える。
    /// </summary>
    public sealed class CircuitStage : MonoBehaviour
    {
        [SerializeField] private SpriteRenderer? _boardRenderer;
        [SerializeField] private SpriteRenderer? _chipRenderer;
        [SerializeField] private SpriteRenderer? _in0Led;
        [SerializeField] private SpriteRenderer? _in1Led;
        [SerializeField] private SpriteRenderer? _outLed;

        private static readonly Color _idleLed = new(0.28f, 0.34f, 0.40f, 1f);
        private static readonly Color _activeIn = new(0.32f, 0.82f, 0.96f, 1f);
        private static readonly Color _activeOut = new(0.45f, 0.95f, 0.58f, 1f);
        private static readonly Color _faultLed = new(0.98f, 0.36f, 0.36f, 1f);
        private static readonly Color _chipNormal = Color.white;
        private static readonly Color _chipPass = new(0.82f, 1.00f, 0.88f, 1f);
        private static readonly Color _chipFail = new(1.00f, 0.78f, 0.78f, 1f);

        public string? Mismatch()
        {
            if (_boardRenderer == null || _boardRenderer.sprite == null) { return "基板スプライトが未設定です。"; }
            if (_chipRenderer == null || _chipRenderer.sprite == null) { return "チップスプライトが未設定です。"; }
            if (_in0Led == null || _in0Led.sprite == null) { return "in0 ポート LED が未設定です。"; }
            if (_in1Led == null || _in1Led.sprite == null) { return "in1 ポート LED が未設定です。"; }
            if (_outLed == null || _outLed.sprite == null) { return "out ポート LED が未設定です。"; }
            return null;
        }

        public void Render(CircuitFlow flow)
        {
            if (_chipRenderer == null || _in0Led == null || _in1Led == null || _outLed == null)
            {
                return;
            }

            if (flow.Screen != ScreenId.Trace || flow.ActiveTrace == null)
            {
                _chipRenderer.color = flow.Screen == ScreenId.Result
                    ? (flow.LastPassed ? _chipPass : _chipFail)
                    : _chipNormal;
                _in0Led.color = _idleLed;
                _in1Led.color = _idleLed;
                _outLed.color = _idleLed;
                return;
            }

            var trace = flow.ActiveTrace;
            var cursor = flow.TraceCursor;
            var state = flow.CurrentTraceState;

            _chipRenderer.color = state.Halt switch
            {
                HaltReason.Passed => _chipPass,
                HaltReason.None => _chipNormal,
                _ => _chipFail,
            };

            if (cursor > 0)
            {
                var step = trace.GetStep(cursor - 1);
                _in0Led.color = step.ReadIn0 ? _activeIn : _idleLed;
                _in1Led.color = step.ReadIn1 ? _activeIn : _idleLed;
                _outLed.color = step.WroteOut
                    ? (state.Halt == HaltReason.OutputMismatch ? _faultLed : _activeOut)
                    : _idleLed;
            }
            else
            {
                _in0Led.color = _idleLed;
                _in1Led.color = _idleLed;
                _outLed.color = _idleLed;
            }
        }
    }
}
