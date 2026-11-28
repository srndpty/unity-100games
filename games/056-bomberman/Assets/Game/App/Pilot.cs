using System;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役：人間の席（座席 0）を CPU と同じ判断で動かし、キーの押下・解放の意図に変えて Flow に送る（撮影・テスト用）。
    /// 実際のプレイと同じ入力の経路（押している移動キー・爆弾の押下）を通す。Tick ごとに 1 回 <see cref="Drive"/> を呼ぶ。
    /// </summary>
    public sealed class Pilot
    {
        private readonly CpuProfile _profile;
        private CpuBrain? _brain;
        private int _serial = -1;
        private InputButton? _holding;

        public Pilot(CpuProfile profile)
        {
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        }

        /// <summary>試合が動いていれば、次の Tick の入力を意図にして送る。試合が替わったら判断を作り直す（023）。</summary>
        public void Drive(BombFlow flow, Action<Intent> send)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (send == null) { throw new ArgumentNullException(nameof(send)); }
            if (flow.MatchSerial != _serial)
            {
                _serial = flow.MatchSerial;
                _brain = new CpuBrain(BombFlow.HumanSeat, _profile, flow.MatchSeed);
                _holding = null;
            }

            if (!flow.IsRunning || !flow.Match!.Fighters[BombFlow.HumanSeat].Alive) { return; }
            var input = _brain!.Decide(flow.Match);
            InputButton? want = input.Move switch
            {
                Dir.Up => InputButton.Up,
                Dir.Down => InputButton.Down,
                Dir.Left => InputButton.Left,
                Dir.Right => InputButton.Right,
                _ => null,
            };

            if (want != _holding || (want != null && flow.HeldDir == Dir.None))
            {
                if (_holding != null) { send(Intent.Release(_holding.Value)); }
                if (want != null) { send(Intent.Press(want.Value)); }
                _holding = want;
            }

            if (input.Bomb) { send(Intent.Press(InputButton.Bomb)); }
        }
    }
}
