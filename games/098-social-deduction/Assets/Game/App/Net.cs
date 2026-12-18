using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Core;

namespace Game.App
{
    /// <summary>UDP パケット形式。操作要求とプレイヤー別ビューだけを運ぶ。</summary>
    public static class PacketCodec
    {
        private const int MaxPacketBytes = 8192;

        public static byte[] EncodeAction(PlayerAction action) => Encoding.UTF8.GetBytes(
            string.Join(
                "|",
                "ACT",
                action.Player.ToString(CultureInfo.InvariantCulture),
                action.Sequence.ToString(CultureInfo.InvariantCulture),
                ((int)action.Kind).ToString(CultureInfo.InvariantCulture),
                action.Arg.ToString(CultureInfo.InvariantCulture)));

        public static bool TryDecodeAction(byte[] packet, out PlayerAction action)
        {
            action = default;
            if (!TrySplit(packet, out var parts) || parts.Length != 5 || parts[0] != "ACT" ||
                !Int(parts[1], out var player) || player is < 0 or >= 4 ||
                !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seq) ||
                !Int(parts[3], out var kind) || kind is < 0 or > 7 ||
                !Int(parts[4], out var arg))
            {
                return false;
            }

            action = new PlayerAction(player, seq, (ActionKind)kind, arg);
            return true;
        }

        public static byte[] EncodeView(PlayerView view)
        {
            var players = new List<string>();
            foreach (var player in view.Players)
            {
                players.Add(string.Join(
                    ",",
                    player.Room.ToString(CultureInfo.InvariantCulture),
                    player.Alive ? "1" : "0",
                    player.HasBody ? "1" : "0"));
            }

            var tasks = new List<string>();
            foreach (var task in view.MyTasks)
            {
                tasks.Add(string.Join(
                    ",",
                    ((int)task.Kind).ToString(CultureInfo.InvariantCulture),
                    task.Room.ToString(CultureInfo.InvariantCulture),
                    task.Progress.ToString(CultureInfo.InvariantCulture),
                    task.Required.ToString(CultureInfo.InvariantCulture)));
            }

            return Encoding.UTF8.GetBytes(string.Join(
                "|",
                "VIEW",
                view.Me.ToString(CultureInfo.InvariantCulture),
                view.IAmImpostor ? "1" : "0",
                ((int)view.Phase).ToString(CultureInfo.InvariantCulture),
                view.PhaseTicksLeft.ToString(CultureInfo.InvariantCulture),
                string.Join(";", players),
                string.Join(";", tasks),
                view.TasksDoneTotal.ToString(CultureInfo.InvariantCulture),
                view.TasksTotal.ToString(CultureInfo.InvariantCulture),
                view.KillCooldownLeft.ToString(CultureInfo.InvariantCulture),
                view.IHaveVoted ? "1" : "0",
                view.VotesCast.ToString(CultureInfo.InvariantCulture),
                view.Finished ? "1" : "0",
                view.CrewWon ? "1" : "0",
                view.ImpostorId.ToString(CultureInfo.InvariantCulture),
                string.Join("\n", view.Log)));
        }

        public static bool TryDecodeView(byte[] packet, out PlayerView view)
        {
            view = new PlayerView();
            if (!TrySplit(packet, out var parts) || parts.Length != 16 || parts[0] != "VIEW")
            {
                return false;
            }

            var numbers = new int[16];
            for (var i = 1; i < parts.Length; i++)
            {
                if (i is 5 or 6 or 15)
                {
                    continue;
                }

                if (!Int(parts[i], out numbers[i]))
                {
                    return false;
                }
            }

            var playerParts = parts[5].Split(';');
            if (playerParts.Length != 4)
            {
                return false;
            }

            var players = new PublicPlayer[4];
            for (var i = 0; i < 4; i++)
            {
                var fields = playerParts[i].Split(',');
                if (fields.Length != 3 ||
                    !Int(fields[0], out var room) || !Int(fields[1], out var alive) ||
                    !Int(fields[2], out var body))
                {
                    return false;
                }

                players[i] = new PublicPlayer
                {
                    Id = i,
                    Room = room,
                    Alive = alive != 0,
                    HasBody = body != 0,
                };
            }

            var tasks = new List<TaskInfo>();
            if (parts[6].Length > 0)
            {
                foreach (var taskPart in parts[6].Split(';'))
                {
                    var fields = taskPart.Split(',');
                    if (fields.Length != 4 ||
                        !Int(fields[0], out var kind) || !Int(fields[1], out var room) ||
                        !Int(fields[2], out var progress) || !Int(fields[3], out var required))
                    {
                        return false;
                    }

                    tasks.Add(new TaskInfo
                    {
                        Kind = (TaskKind)kind,
                        Room = room,
                        Progress = progress,
                        Required = required,
                    });
                }
            }

            view = new PlayerView
            {
                Me = numbers[1],
                IAmImpostor = numbers[2] != 0,
                Phase = (Phase)numbers[3],
                PhaseTicksLeft = numbers[4],
                Players = players,
                MyTasks = tasks.ToArray(),
                TasksDoneTotal = numbers[7],
                TasksTotal = numbers[8],
                KillCooldownLeft = numbers[9],
                IHaveVoted = numbers[10] != 0,
                VotesCast = numbers[11],
                Finished = numbers[12] != 0,
                CrewWon = numbers[13] != 0,
                ImpostorId = numbers[14],
                Log = parts[15].Length == 0
                    ? new List<string>()
                    : new List<string>(parts[15].Split('\n')),
            };
            return true;
        }

        private static bool TrySplit(byte[] packet, out string[] parts)
        {
            parts = Array.Empty<string>();
            if (packet == null || packet.Length == 0 || packet.Length > MaxPacketBytes)
            {
                return false;
            }

            parts = Encoding.UTF8.GetString(packet).Split('|');
            return true;
        }

        private static bool Int(string text, out int value) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
