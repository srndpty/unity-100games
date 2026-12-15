#nullable enable
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 音声の DSP 時計。<c>AudioSettings.dspTime</c> はミキサーのバッファごとに飛んで進むので、最後に変わった時点からの実時間で補い、
    /// 戻らないようにする。入力の時刻（<c>realtimeSinceStartup</c> と同じ時計）も同じ対応で DSP 時刻へ直す。
    /// 音声の再初期化で DSP 時計が大きく戻ったら、基準を作り直して <see cref="TakeRestarted"/> で知らせる。
    /// </summary>
    public sealed class DspClock
    {
        private readonly DspEstimator _estimator = new();

        /// <summary>今の DSP 時刻（補った値）。フレームの始めに 1 回呼ぶ。</summary>
        public double Now() => _estimator.Next(AudioSettings.dspTime, Time.realtimeSinceStartupAsDouble, BufferSeconds);

        /// <summary>DSP 時計が戻って基準を作り直したか（読むと消える）。</summary>
        public bool TakeRestarted() => _estimator.TakeRestarted();

        /// <summary>音声の構成が変わった：基準を作り直す。</summary>
        public void Reset() => _estimator.Reset();

        /// <summary>入力の時刻（実時間）を DSP 時刻へ直す。</summary>
        public double FromRealtime(double realtime) => Now() + (realtime - Time.realtimeSinceStartupAsDouble);

        /// <summary>予約した音が聞こえるまでの遅れ（出力のバッファの合計）。</summary>
        public static double OutputLatency
        {
            get
            {
                AudioSettings.GetDSPBufferSize(out var length, out var count);
                return (double)length * count / AudioSettings.outputSampleRate;
            }
        }

        private static double BufferSeconds
        {
            get
            {
                AudioSettings.GetDSPBufferSize(out var length, out _);
                return (double)length / AudioSettings.outputSampleRate;
            }
        }
    }

    /// <summary>
    /// DSP 時刻の補い方（Unity の時計を読まない部分。テストで値を直接渡す）。
    /// DSP 時刻がバッファ 1 つぶんより大きく戻ったら、再初期化とみなして基準と「戻らない」の下限を作り直す。
    /// </summary>
    public sealed class DspEstimator
    {
        private double _dsp = double.NaN;
        private double _real;
        private double _last = double.NegativeInfinity;
        private bool _restarted;

        public double Next(double dsp, double real, double buffer)
        {
            if (!double.IsNaN(_dsp) && dsp < _dsp - buffer)
            {
                Reset();
                _restarted = true;
            }

            if (double.IsNaN(_dsp) || dsp != _dsp)
            {
                _dsp = dsp;
                _real = real;
            }

            // バッファ 1 つぶんより先へは補わない（DSP が止まっている＝一時停止・フォーカス喪失の間）。
            var estimate = _dsp + System.Math.Min(real - _real, buffer);
            if (estimate < _last) { estimate = _last; }
            _last = estimate;
            return estimate;
        }

        public bool TakeRestarted()
        {
            var restarted = _restarted;
            _restarted = false;
            return restarted;
        }

        public void Reset()
        {
            _dsp = double.NaN;
            _last = double.NegativeInfinity;
        }
    }
}
