using System;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// 操縦役：人間の文明を AI（<see cref="AiPlayer"/>、人間に見えている <see cref="MatchFlow.View"/> だけを読む）で動かし、
    /// その命令を盤のクリックと HUD のボタンの意図に変えて Flow に送る（撮影・テスト用）。実際のプレイと同じ入力の経路を通す。
    /// Tick ごとに 1 回 <see cref="Drive"/> を呼び、1 回に意図を 1 つだけ送る（送った時点の画面の版で照合される）。
    /// </summary>
    public sealed class Pilot
    {
        private readonly AiSettings _settings;
        private AiPlayer _ai;
        private int _serial = -1;
        private Command? _command;
        private bool _awaiting;
        private int _rejects;
        private int _clicks;

        public Pilot(AiSettings settings)
        {
            _settings = settings?.Copy() ?? throw new ArgumentNullException(nameof(settings));
            _ai = new AiPlayer(_settings);
        }

        /// <summary>今の命令（表示・テスト用）。</summary>
        public Command? Current => _command;

        public void Drive(MatchFlow flow, Action<Intent> send)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            if (send == null) { throw new ArgumentNullException(nameof(send)); }
            if (flow.MatchSerial != _serial)
            {
                _serial = flow.MatchSerial;
                _ai = new AiPlayer(_settings);
                _command = null;
                _awaiting = false;
            }

            if (!flow.IsHumanTurn)
            {
                _command = null;
                _awaiting = false;
                return;
            }

            // 前の命令の最後の意図を当てた後：拒否の音が増えていれば AI に伝える
            if (_awaiting)
            {
                if (flow.Cues.Reject > _rejects && _command is { } done) { _ai.Rejected(done); }
                _command = null;
                _awaiting = false;
            }

            if (_command == null)
            {
                _command = _ai.Next(flow.View!);
                _rejects = flow.Cues.Reject;
                _clicks = 0;
            }

            var cmd = _command.Value;
            var match = flow.Match!;
            switch (cmd.Kind)
            {
                case CommandKind.Research:
                    Final(send, Intent.Ui(UiAction.Research, flow.Version, tech: cmd.Tech));
                    break;
                case CommandKind.EndTurn:
                    Final(send, Intent.Ui(UiAction.EndTurn, flow.Version));
                    break;
                case CommandKind.Produce:
                    if (flow.SelectedCity != cmd.City)
                    {
                        if (!SelectStep(flow, send, match.FindCity(cmd.City)?.Tile ?? -1)) { GiveUp(); }
                        return;
                    }

                    Final(send, Intent.Ui(UiAction.Produce, flow.Version, item: cmd.Item));
                    break;
                case CommandKind.Found:
                case CommandKind.Move:
                case CommandKind.Attack:
                    if (flow.SelectedUnit != cmd.Unit)
                    {
                        if (!SelectStep(flow, send, match.FindUnit(cmd.Unit)?.Tile ?? -1)) { GiveUp(); }
                        return;
                    }

                    Final(send, cmd.Kind == CommandKind.Found ? Intent.Ui(UiAction.Found, flow.Version) : Intent.Click(cmd.Tile, flow.Version));
                    break;
            }
        }

        /// <summary>選ぶためにマスをクリックする（部隊と都市が重なっていれば 2 回目で都市）。3 回で選べなければ諦める。</summary>
        private bool SelectStep(MatchFlow flow, Action<Intent> send, int tile)
        {
            if (tile < 0 || ++_clicks > 3) { return false; }
            send(Intent.Click(tile, flow.Version));
            return true;
        }

        private void GiveUp()
        {
            if (_command is { } c) { _ai.Rejected(c); }
            _command = null;
        }

        private void Final(Action<Intent> send, Intent intent)
        {
            send(intent);
            _awaiting = true;
        }
    }
}
