using System;
using TileMotion;

namespace Game.Core
{
    public enum RunStatus
    {
        Playing,

        /// <summary>倒れて、部屋の始めに戻るのを待っている（入力は受けない）。</summary>
        Fallen,

        /// <summary>ゴールした。以後の Tick は受け付けない。</summary>
        Cleared,
    }

    [Flags]
    public enum RunEvents
    {
        None = 0,
        Jumped = 1 << 0,
        Turned = 1 << 1,

        /// <summary>重力の切り替えを押したが、受け付けなかった（理由は <see cref="GravityRun.LastRefusal"/>）。</summary>
        TurnRefused = 1 << 2,
        Landed = 1 << 3,
        Fell = 1 << 4,

        /// <summary>倒れた後、部屋の始めに戻った。</summary>
        Respawned = 1 << 5,
        Restarted = 1 << 6,
        Cleared = 1 << 7,
    }

    /// <summary>
    /// 1 部屋の進行。乱数は使わないので、部屋・設定と入力の列だけで結果が決まる。
    /// 1 Tick の順序：自機（重力の切り替え → ジャンプ → ローカルの横 → 縦）→ 接触（トゲ・部屋の外で倒れる。倒れなければゴール）。
    /// </summary>
    public sealed class GravityRun
    {
        private readonly GravityConfig _config;
        private Player _player;
        private RunEvents _events;
        private int _respawn;

        public GravityRun(Room room, GravityConfig config)
        {
            Room = room ?? throw new ArgumentNullException(nameof(room));
            if (config == null) { throw new ArgumentNullException(nameof(config)); }
            config.Validate();
            _config = config.Copy();
            _player = NewPlayer();
        }

        private GravityRun(GravityRun source)
        {
            Room = source.Room;
            _config = source._config;
            _player = source._player.Clone();
            _respawn = source._respawn;
            Status = source.Status;
            Ticks = source.Ticks;
            Falls = source.Falls;
            Turns = source.Turns;
            Restarts = source.Restarts;
            LastRefusal = source.LastRefusal;
        }

        public Room Room { get; }

        /// <summary>規則の設定の複製。</summary>
        public GravityConfig Config => _config.Copy();

        public RunStatus Status { get; private set; }

        /// <summary>今の自機。描画はこれをそのまま読む（動かす口は公開しない）。</summary>
        public Player Player => _player;

        /// <summary>部屋に入ってから進めた Tick の数（倒れて待つ間も数える。クリアの後は止まる）。</summary>
        public long Ticks { get; private set; }

        public int Falls { get; private set; }

        /// <summary>重力を切り替えた回数。</summary>
        public int Turns { get; private set; }

        public int Restarts { get; private set; }

        /// <summary>最後に受け付けなかった切り替えの理由。</summary>
        public TurnOutcome LastRefusal { get; private set; }

        /// <summary>倒れてから戻るまでの残り Tick（倒れていなければ 0）。</summary>
        public int RespawnRemaining => _respawn;

        /// <summary>同じ状態の複製（取り出していない出来事は写さない）。</summary>
        public GravityRun Clone() => new(this);

        /// <summary>1 Tick 進める。クリアの後は何もせず false。</summary>
        public bool Tick(PlayerInput input)
        {
            if (Status == RunStatus.Cleared) { return false; }
            Ticks++;
            if (Status == RunStatus.Fallen)
            {
                _respawn--;
                if (_respawn <= 0)
                {
                    // 倒れる前から押していた移動で同じ危険へ歩き戻らないよう、移動を一度離すまで横に動かさない。
                    _player = NewPlayer(blockMove: true);
                    Status = RunStatus.Playing;
                    _events |= RunEvents.Respawned;
                }

                return true;
            }

            var wasGrounded = _player.Grounded;
            var (jumped, turn) = _player.Step(Room, _config, input);
            if (jumped) { _events |= RunEvents.Jumped; }
            if (turn == TurnOutcome.Turned)
            {
                Turns++;
                _events |= RunEvents.Turned;
            }
            else if (turn != TurnOutcome.None)
            {
                LastRefusal = turn;
                _events |= RunEvents.TurnRefused;
            }

            if (!wasGrounded && _player.Grounded && turn != TurnOutcome.Turned) { _events |= RunEvents.Landed; }
            Contact();
            return true;
        }

        /// <summary>部屋を始めからやり直す。クリアの後は受け付けない。</summary>
        public bool Restart()
        {
            if (Status == RunStatus.Cleared) { return false; }
            _player = NewPlayer();
            _respawn = 0;
            Status = RunStatus.Playing;
            Restarts++;
            _events |= RunEvents.Restarted;
            return true;
        }

        public RunEvents TakeEvents()
        {
            var events = _events;
            _events = RunEvents.None;
            return events;
        }

        /// <summary>状態のハッシュ。以後を決めるもの（部屋・設定・自機・状態・数）を全て含む。</summary>
        public uint Hash()
        {
            var hash = StateHash.Start();
            hash.Mix(Room.Index);
            hash.Mix(Room.Fingerprint);
            _config.MixInto(ref hash);
            hash.Mix((int)Status);
            hash.Mix(_respawn);
            hash.Mix(Ticks);
            hash.Mix(Falls);
            hash.Mix(Turns);
            hash.Mix(Restarts);
            hash.Mix((int)LastRefusal);
            _player.MixInto(ref hash);
            return hash.Value;
        }

        private Player NewPlayer(bool blockMove = false) => new(Room.StartGravity, Room.StartBox, _config.TurnTicks, blockMove);

        private void Contact()
        {
            var motion = _player.LastMotion;
            var lateral = motion.LateralSweep;
            var vertical = motion.VerticalSweep;
            var outside = !Room.Contains(motion.Corner) || !Room.Contains(motion.End);
            if (outside || Room.Touches(lateral, TileKind.Spike) || Room.Touches(vertical, TileKind.Spike))
            {
                Status = RunStatus.Fallen;
                _respawn = _config.RespawnTicks;
                Falls++;
                _events |= RunEvents.Fell;
                return;
            }

            if (Room.Touches(lateral, TileKind.Goal) || Room.Touches(vertical, TileKind.Goal))
            {
                Status = RunStatus.Cleared;
                _events |= RunEvents.Cleared;
            }
        }
    }
}
