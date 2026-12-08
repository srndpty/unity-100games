namespace Game.Core
{
    /// <summary>プレー状態（FSM）。</summary>
    public enum BallPhase
    {
        /// <summary>投手が球種とコースを決めるのを待つ。</summary>
        PitchSelect,

        /// <summary>ワインドアップ：ゲージが動き、リリースを待つ（上限で自動）。</summary>
        Windup,

        /// <summary>球が飛んでいる：打者はカーソルを動かしスイングできる。通過 ＋ 窓で判定。</summary>
        InFlight,

        /// <summary>1 球の判定（ストライク・ボール・ファウル）を見せる。</summary>
        PitchResult,

        /// <summary>打球が飛び、野手と走者が動く（ファウルも打球を見せる）。</summary>
        InPlay,

        /// <summary>打席の結果を見せる。</summary>
        PlateResult,

        /// <summary>攻守交代を見せる。</summary>
        Change,

        /// <summary>試合が終わった。</summary>
        GameOver,
    }

    public enum HalfInning
    {
        Top,
        Bottom,
    }

    /// <summary>試合の結末。</summary>
    public enum GameWinner
    {
        None,
        Visitors,
        Home,
        Draw,
    }

    /// <summary>1 球の判定。</summary>
    public enum PitchCall
    {
        None,
        CalledStrike,
        Ball,
        SwingingStrike,
        Foul,
        InPlay,
    }

    /// <summary>命令の結果。<see cref="Ok"/> 以外は拒否で、状態・乱数・出来事・ハッシュを変えない。</summary>
    public enum Refusal
    {
        Ok,

        /// <summary>試合が終わっている。</summary>
        Finished,

        /// <summary>今のプレー状態では受け付けない。</summary>
        WrongPhase,

        /// <summary>もうスイングした（2 回目・スイングの後のカーソル操作）。</summary>
        AlreadySwung,

        /// <summary>値が範囲外（球種・コース・向き・カーソルの狙い）。</summary>
        OutOfRange,
    }

    /// <summary>出来事の種類。</summary>
    public enum GameEventKind
    {
        /// <summary>打席が始まった（Value ＝ 攻撃のチーム、Extra ＝ 打順）。</summary>
        PlateStarted,

        /// <summary>ワインドアップを始めた（Value ＝ <see cref="PitchKind"/>）。</summary>
        WindupStarted,

        /// <summary>球を離した（Value ＝ ゲージの値、Extra ＝ ぶれの半径）。</summary>
        Released,

        Swung,

        /// <summary>1 球の判定（Value ＝ <see cref="PitchCall"/>）。</summary>
        Called,

        /// <summary>打った（Value ＝ <see cref="BattedKind"/>、Extra ＝ 当たりのよさ）。</summary>
        Contact,

        /// <summary>空中で捕った（Value ＝ <see cref="Fielder"/>）。</summary>
        Caught,

        /// <summary>地面の球を捕った・拾った（Value ＝ <see cref="Fielder"/>）。</summary>
        Fielded,

        /// <summary>打席が終わった（Value ＝ <see cref="PlateResult"/>）。</summary>
        PlateEnded,

        /// <summary>アウト（Value ＝ アウトの数）。</summary>
        Out,

        /// <summary>得点（Value ＝ 攻撃のチーム、Extra ＝ 走者の Id）。</summary>
        Scored,

        /// <summary>サヨナラで打ち切り、数えなかった得点（Value ＝ 数）。3 アウト目のゴロアウトで数えなかった得点も（Extra ＝ 1）。</summary>
        RunsCancelled,

        /// <summary>攻守交代（Value ＝ 次のイニング、Extra ＝ 次の表裏）。</summary>
        HalfEnded,

        /// <summary>試合の終わり（Value ＝ <see cref="GameWinner"/>）。</summary>
        GameEnded,
    }

    public readonly struct GameEvent
    {
        public GameEvent(GameEventKind kind, int value = 0, int extra = 0)
        {
            Kind = kind;
            Value = value;
            Extra = extra;
        }

        public GameEventKind Kind { get; }

        public int Value { get; }

        public int Extra { get; }

        public override string ToString() => $"{Kind}({Value}, {Extra})";
    }
}
