using System;
using System.Collections.Generic;
using System.Linq;
using TileMotion;

namespace Game.Core
{
    public enum Phase
    {
        Action,
        Meeting,
        Voting,
        Finished,
    }

    public enum TaskKind
    {
        Wiring,
        Watering,
        Code,
    }

    /// <summary>規則の数値。</summary>
    [Serializable]
    public sealed class DeductionConfig
    {
        public int PlayerCount = 4;
        public int RoomCount = 6;
        public int TasksPerCrew = 3;
        public int KillCooldownTicks = 60 * 20;
        public int MeetingTicks = 60 * 30;
        public int VotingTicks = 60 * 20;

        public DeductionConfig Copy() => (DeductionConfig)MemberwiseClone();

        public void Validate()
        {
            Check(PlayerCount == 4, nameof(PlayerCount));
            Check(RoomCount == 6, nameof(RoomCount));
            Check(TasksPerCrew is >= 1 and <= 6, nameof(TasksPerCrew));
            Check(KillCooldownTicks is >= 60 and <= 60 * 300, nameof(KillCooldownTicks));
            Check(MeetingTicks is >= 60 and <= 60 * 600, nameof(MeetingTicks));
            Check(VotingTicks is >= 60 and <= 60 * 600, nameof(VotingTicks));
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(PlayerCount);
            hash.Mix(RoomCount);
            hash.Mix(TasksPerCrew);
            hash.Mix(KillCooldownTicks);
            hash.Mix(MeetingTicks);
            hash.Mix(VotingTicks);
        }

        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }
    }

    public enum ActionKind
    {
        Move,
        DoTask,
        Kill,
        Report,
        Emergency,
        Say,
        Vote,
        Heartbeat,
    }

    /// <summary>プレイヤーの操作要求。連番で重複を弾く。</summary>
    public readonly struct PlayerAction
    {
        public PlayerAction(int player, long sequence, ActionKind kind, int arg)
        {
            Player = player;
            Sequence = sequence;
            Kind = kind;
            Arg = arg;
        }

        public int Player { get; }

        public long Sequence { get; }

        public ActionKind Kind { get; }

        public int Arg { get; }
    }

    /// <summary>公開情報（全員に見える）。</summary>
    public sealed class PublicPlayer
    {
        public int Id { get; set; }
        public int Room { get; set; }
        public bool Alive { get; set; }
        public bool HasBody { get; set; }
    }

    /// <summary>自分のタスク。</summary>
    public sealed class TaskInfo
    {
        public TaskKind Kind { get; set; }
        public int Room { get; set; }
        public int Progress { get; set; }
        public int Required { get; set; }
        public bool Done => Progress >= Required;
    }

    /// <summary>
    /// プレイヤー別ビュー。自分の役職だけを含み、他人の役職は決して含めない。
    /// この構造体だけがネットワークを渡る。
    /// </summary>
    public sealed class PlayerView
    {
        public int Me { get; set; }
        public bool IAmImpostor { get; set; }
        public Phase Phase { get; set; }
        public int PhaseTicksLeft { get; set; }
        public PublicPlayer[] Players { get; set; } = Array.Empty<PublicPlayer>();
        public TaskInfo[] MyTasks { get; set; } = Array.Empty<TaskInfo>();
        public int TasksDoneTotal { get; set; }
        public int TasksTotal { get; set; }
        public int KillCooldownLeft { get; set; }
        public bool IHaveVoted { get; set; }
        public int VotesCast { get; set; }
        public List<string> Log { get; set; } = new();
        public bool Finished { get; set; }
        public bool CrewWon { get; set; }
        public int ImpostorId { get; set; } = -1;
    }

    /// <summary>Host 権威の状態。役職はここだけが知る。</summary>
    public sealed class DeductionSession
    {
        public const int MaxLogEntries = 24;

        private readonly DeductionConfig _config;
        private readonly int _impostor;
        private readonly int[] _rooms;
        private readonly bool[] _alive;
        private readonly bool[] _hasBody;
        private readonly TaskInfo[][] _tasks;
        private readonly HashSet<(int Player, long Sequence)> _seen = new();
        private readonly Dictionary<int, int> _votes = new();
        private readonly List<string> _log = new();
        private int _killCooldownLeft;
        private readonly bool[] _emergencyUsed = new bool[4];

        public DeductionSession(DeductionConfig config, int seed)
        {
            config.Validate();
            _config = config.Copy();
            var random = new XorShift(seed);
            _impostor = random.Next(config.PlayerCount);
            _rooms = new int[config.PlayerCount];
            _alive = new bool[config.PlayerCount];
            _hasBody = new bool[config.PlayerCount];
            _tasks = new TaskInfo[config.PlayerCount][];
            for (var player = 0; player < config.PlayerCount; player++)
            {
                _alive[player] = true;
                _tasks[player] = new TaskInfo[config.TasksPerCrew];
                for (var i = 0; i < config.TasksPerCrew; i++)
                {
                    var kind = (TaskKind)((player + i) % 3);
                    _tasks[player][i] = new TaskInfo
                    {
                        Kind = kind,
                        Room = random.Next(config.RoomCount),
                        Required = kind switch
                        {
                            TaskKind.Wiring => 4,
                            TaskKind.Watering => 5,
                            _ => 3,
                        },
                    };
                }
            }

            _killCooldownLeft = config.KillCooldownTicks / 2;
            PhaseTicksLeft = 0;
        }

        public Phase Phase { get; private set; } = Phase.Action;

        public int PhaseTicksLeft { get; private set; }

        public long Tick { get; private set; }

        public bool Finished => Phase == Phase.Finished;

        public bool CrewWon { get; private set; }

        public DeductionConfig Config => _config.Copy();

        public void Advance()
        {
            if (Finished)
            {
                return;
            }

            Tick++;
            if (_killCooldownLeft > 0)
            {
                _killCooldownLeft--;
            }

            if (Phase is Phase.Meeting or Phase.Voting)
            {
                PhaseTicksLeft--;
                if (PhaseTicksLeft <= 0)
                {
                    if (Phase == Phase.Meeting)
                    {
                        Phase = Phase.Voting;
                        PhaseTicksLeft = _config.VotingTicks;
                        AddLog("投票の時間だ。");
                    }
                    else
                    {
                        ResolveVotes();
                    }
                }
            }
        }

        public bool Apply(PlayerAction action)
        {
            if (action.Player is < 0 or >= 4 || Finished)
            {
                return false;
            }

            if (!_seen.Add((action.Player, action.Sequence)))
            {
                return false;
            }

            if (!_alive[action.Player] && action.Kind != ActionKind.Heartbeat)
            {
                return false;
            }

            return action.Kind switch
            {
                ActionKind.Heartbeat => true,
                ActionKind.Move => Move(action),
                ActionKind.DoTask => DoTask(action),
                ActionKind.Kill => Kill(action),
                ActionKind.Report => Report(action),
                ActionKind.Emergency => Emergency(action),
                ActionKind.Say => Say(action),
                ActionKind.Vote => Vote(action),
                _ => false,
            };
        }

        public PlayerView ViewFor(int player)
        {
            var players = new PublicPlayer[_config.PlayerCount];
            for (var i = 0; i < players.Length; i++)
            {
                players[i] = new PublicPlayer
                {
                    Id = i,
                    Room = _rooms[i],
                    Alive = _alive[i],
                    HasBody = _hasBody[i],
                };
            }

            var (tasksDone, tasksTotal) = CountLivingCrewTasks();

            return new PlayerView
            {
                Me = player,
                IAmImpostor = player == _impostor,
                Phase = Phase,
                PhaseTicksLeft = PhaseTicksLeft,
                Players = players,
                MyTasks = CloneTasks(_tasks[player]),
                TasksDoneTotal = tasksDone,
                TasksTotal = tasksTotal,
                KillCooldownLeft = player == _impostor ? _killCooldownLeft : 0,
                IHaveVoted = _votes.ContainsKey(player),
                VotesCast = _votes.Count,
                Log = new List<string>(_log),
                Finished = Finished,
                CrewWon = CrewWon,
                ImpostorId = Finished ? _impostor : -1,
            };
        }

        private (int Done, int Total) CountLivingCrewTasks()
        {
            var tasksDone = 0;
            var tasksTotal = 0;
            for (var i = 0; i < _config.PlayerCount; i++)
            {
                if (i == _impostor || !_alive[i])
                {
                    continue;
                }

                foreach (var task in _tasks[i])
                {
                    tasksTotal++;
                    if (task.Done)
                    {
                        tasksDone++;
                    }
                }
            }

            return (tasksDone, tasksTotal);
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            hash.Mix(Tick);
            hash.Mix((int)Phase);
            hash.Mix(PhaseTicksLeft);
            hash.Mix(_impostor);
            hash.Mix(_killCooldownLeft);
            hash.Mix(CrewWon);
            for (var i = 0; i < _config.PlayerCount; i++)
            {
                hash.Mix(_rooms[i]);
                hash.Mix(_alive[i]);
                hash.Mix(_hasBody[i]);
                hash.Mix(_emergencyUsed[i]);
                hash.Mix(_votes.TryGetValue(i, out var target) ? target : -2);
                foreach (var task in _tasks[i])
                {
                    hash.Mix((int)task.Kind);
                    hash.Mix(task.Room);
                    hash.Mix(task.Progress);
                    hash.Mix(task.Required);
                }
            }

            hash.Mix(_seen.Count);
            foreach (var (player, sequence) in _seen.OrderBy(action => action.Player)
                         .ThenBy(action => action.Sequence))
            {
                hash.Mix(player);
                hash.Mix(sequence);
            }

            hash.Mix(_log.Count);
            foreach (var entry in _log)
            {
                hash.Mix(entry.Length);
                foreach (var character in entry)
                {
                    hash.Mix(character);
                }
            }

            return hash.Value;
        }

        private bool Move(PlayerAction action)
        {
            if (Phase != Phase.Action || action.Arg is < 0 or >= 6)
            {
                return false;
            }

            _rooms[action.Player] = action.Arg;
            return true;
        }

        private bool DoTask(PlayerAction action)
        {
            if (Phase != Phase.Action || action.Player == _impostor)
            {
                return false;
            }

            foreach (var task in _tasks[action.Player])
            {
                if (!task.Done && task.Room == _rooms[action.Player])
                {
                    task.Progress++;
                    if (task.Done)
                    {
                        AddLog($"P{action.Player + 1} がタスクを終えた。");
                        CheckCrewTaskWin();
                    }

                    return true;
                }
            }

            return false;
        }

        private bool Kill(PlayerAction action)
        {
            if (Phase != Phase.Action || action.Player != _impostor ||
                _killCooldownLeft > 0 || action.Arg is < 0 or >= 4 ||
                action.Arg == action.Player || !_alive[action.Arg] ||
                _rooms[action.Arg] != _rooms[action.Player])
            {
                return false;
            }

            _alive[action.Arg] = false;
            _hasBody[action.Arg] = true;
            _killCooldownLeft = _config.KillCooldownTicks;
            CheckSurvivorWins();
            return true;
        }

        private bool Report(PlayerAction action)
        {
            if (Phase != Phase.Action)
            {
                return false;
            }

            for (var i = 0; i < _config.PlayerCount; i++)
            {
                if (_hasBody[i] && _rooms[i] == _rooms[action.Player])
                {
                    StartMeeting($"P{action.Player + 1} が死体を発見した！");
                    return true;
                }
            }

            return false;
        }

        private bool Emergency(PlayerAction action)
        {
            if (Phase != Phase.Action || _emergencyUsed[action.Player])
            {
                return false;
            }

            _emergencyUsed[action.Player] = true;
            StartMeeting($"P{action.Player + 1} が緊急ボタンを押した！");
            return true;
        }

        private bool Say(PlayerAction action)
        {
            if (Phase != Phase.Meeting)
            {
                return false;
            }

            var target = action.Arg;
            AddLog(target is >= 0 and < 4
                ? $"P{action.Player + 1}「P{target + 1} が怪しい」"
                : $"P{action.Player + 1}「タスクしてた」");
            return true;
        }

        private bool Vote(PlayerAction action)
        {
            if (Phase != Phase.Voting || _votes.ContainsKey(action.Player))
            {
                return false;
            }

            if (action.Arg is < -1 or >= 4 ||
                (action.Arg >= 0 && !_alive[action.Arg]))
            {
                return false;
            }

            _votes[action.Player] = action.Arg;
            if (_votes.Count >= AliveCount())
            {
                ResolveVotes();
            }

            return true;
        }

        private void StartMeeting(string reason)
        {
            Phase = Phase.Meeting;
            PhaseTicksLeft = _config.MeetingTicks;
            _votes.Clear();
            for (var i = 0; i < _config.PlayerCount; i++)
            {
                _hasBody[i] = false;
                if (_alive[i])
                {
                    _rooms[i] = 0;
                }
            }

            AddLog(reason);
        }

        private void ResolveVotes()
        {
            var counts = new int[_config.PlayerCount];
            foreach (var vote in _votes.Values)
            {
                if (vote >= 0)
                {
                    counts[vote]++;
                }
            }

            var max = 0;
            var ejected = -1;
            var tied = false;
            for (var i = 0; i < counts.Length; i++)
            {
                if (counts[i] > max)
                {
                    max = counts[i];
                    ejected = i;
                    tied = false;
                }
                else if (counts[i] == max && max > 0)
                {
                    tied = true;
                }
            }

            if (ejected >= 0 && !tied)
            {
                _alive[ejected] = false;
                AddLog($"P{ejected + 1} が追放された。");
                if (ejected == _impostor)
                {
                    Finish(crewWon: true);
                    return;
                }
            }
            else
            {
                AddLog("同点のため誰も追放されなかった。");
            }

            _votes.Clear();
            if (!CheckSurvivorWins())
            {
                Phase = Phase.Action;
                PhaseTicksLeft = 0;
            }
        }

        private void CheckCrewTaskWin()
        {
            var (done, total) = CountLivingCrewTasks();
            if (done == total)
            {
                Finish(crewWon: true);
            }
        }

        private bool CheckSurvivorWins()
        {
            // キル・追放で人数が並んだ場合は妨害者勝利を優先する。
            if (!CheckImpostorWin())
            {
                CheckCrewTaskWin();
            }

            return Finished;
        }

        private void AddLog(string entry)
        {
            if (_log.Count == MaxLogEntries)
            {
                _log.RemoveAt(0);
            }

            _log.Add(entry);
        }

        private bool CheckImpostorWin()
        {
            var aliveCrew = 0;
            for (var i = 0; i < _config.PlayerCount; i++)
            {
                if (i != _impostor && _alive[i])
                {
                    aliveCrew++;
                }
            }

            if (_alive[_impostor] && aliveCrew <= 1)
            {
                Finish(crewWon: false);
                return true;
            }

            return false;
        }

        private int AliveCount()
        {
            var count = 0;
            foreach (var alive in _alive)
            {
                if (alive)
                {
                    count++;
                }
            }

            return count;
        }

        private void Finish(bool crewWon)
        {
            Phase = Phase.Finished;
            CrewWon = crewWon;
            AddLog(crewWon ? "クルーの勝利！" : "妨害者の勝利！");
        }

        private static TaskInfo[] CloneTasks(TaskInfo[] tasks)
        {
            var clone = new TaskInfo[tasks.Length];
            for (var i = 0; i < tasks.Length; i++)
            {
                clone[i] = new TaskInfo
                {
                    Kind = tasks[i].Kind,
                    Room = tasks[i].Room,
                    Progress = tasks[i].Progress,
                    Required = tasks[i].Required,
                };
            }

            return clone;
        }

        private struct XorShift
        {
            private uint _state;

            public XorShift(int seed) => _state = (uint)(seed * 2654435761u) | 1u;

            public int Next(int count)
            {
                var x = _state;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                _state = x;
                return (int)(x % (uint)count);
            }
        }
    }
}
