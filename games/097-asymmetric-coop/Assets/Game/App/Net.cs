using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Game.Core;

namespace Game.App
{
    /// <summary>
    /// UDP パケット形式。Guest→Host は RPC、Host→Guest は役割別ビュー。
    /// ビューには答えが含まれないので、そのまま送ってよい。
    /// </summary>
    public static class PacketCodec
    {
        public static byte[] EncodeLink(Guid match, Guid guest, long sequence, byte[] payload) =>
            Encoding.UTF8.GetBytes(
                $"LINK|{match:N}|{guest:N}|{sequence.ToString(CultureInfo.InvariantCulture)}|{Encoding.UTF8.GetString(payload)}");

        public static bool TryDecodeLink(
            byte[] data, out Guid match, out Guid guest, out long sequence, out byte[] payload)
        {
            match = Guid.Empty;
            guest = Guid.Empty;
            sequence = 0;
            payload = Array.Empty<byte>();
            if (data.Length == 0 || data.Length > 4096)
            {
                return false;
            }

            var parts = Encoding.UTF8.GetString(data).Split('|', 5);
            if (parts.Length != 5 || parts[0] != "LINK" ||
                !Guid.TryParseExact(parts[1], "N", out match) ||
                !Guid.TryParseExact(parts[2], "N", out guest) || guest == Guid.Empty ||
                !long.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out sequence))
            {
                return false;
            }

            payload = Encoding.UTF8.GetBytes(parts[4]);
            return true;
        }

        public static byte[] EncodeRpc(Rpc rpc) => Encoding.UTF8.GetBytes(
            $"RPC|{(int)rpc.From}|{rpc.Sequence}|{(int)rpc.Kind}|{rpc.Arg}|{rpc.Delta}");

        public static bool TryDecodeRpc(byte[]? data, out Rpc rpc)
        {
            rpc = default;
            if (data == null || data.Length == 0 || data.Length > 256)
            {
                return false;
            }

            var parts = Encoding.UTF8.GetString(data).Split('|');
            if (parts.Length != 6 || parts[0] != "RPC" ||
                !int.TryParse(parts[1], out var from) || from is < 0 or > 1 ||
                !long.TryParse(parts[2], out var sequence) || sequence < 0 ||
                !int.TryParse(parts[3], out var kind) || kind is < 0 or > 4 ||
                !int.TryParse(parts[4], out var arg) ||
                !int.TryParse(parts[5], out var delta))
            {
                return false;
            }

            rpc = new Rpc((Role)from, sequence, (RpcKind)kind, arg, delta);
            return true;
        }

        public static byte[] EncodeView(RoleView view)
        {
            var builder = new StringBuilder();
            builder.Append("VIEW");
            Append(builder, (int)view.Role);
            Append(builder, view.Puzzle);
            Append(builder, view.RemainingTicks);
            Append(builder, view.Finished ? 1 : 0);
            Append(builder, view.Won ? 1 : 0);
            Append(builder, view.PartnerConnected ? 1 : 0);
            Append(builder, view.SymbolProgress);
            AppendList(builder, view.SymbolOrder);
            AppendList(builder, view.DialCurrent);
            AppendList(builder, view.DialTarget);
            Append(builder, view.MyConfirm ? 1 : 0);
            Append(builder, view.PartnerConfirm ? 1 : 0);
            AppendList(builder, view.MySwitchOrder);
            Append(builder, view.MySwitchProgress);
            Append(builder, view.PartnerSwitchProgress);
            builder.Append('|').Append(view.Message.Replace('|', ' '));
            return Encoding.UTF8.GetBytes(builder.ToString());
        }

        public static bool TryDecodeView(byte[]? data, out RoleView? view)
        {
            view = null;
            if (data == null || data.Length == 0 || data.Length > 4096)
            {
                return false;
            }

            var parts = Encoding.UTF8.GetString(data).Split('|');
            if (parts.Length != 17 || parts[0] != "VIEW")
            {
                return false;
            }

            var numbers = new int[parts.Length];
            for (var i = 1; i < parts.Length - 1; i++)
            {
                if (i is 8 or 9 or 10 or 13)
                {
                    continue;
                }

                if (!int.TryParse(parts[i], out numbers[i]))
                {
                    return false;
                }
            }

            view = new RoleView
            {
                Role = (Role)Math.Clamp(numbers[1], 0, 1),
                Puzzle = numbers[2],
                RemainingTicks = numbers[3],
                Finished = numbers[4] == 1,
                Won = numbers[5] == 1,
                PartnerConnected = numbers[6] == 1,
                SymbolProgress = numbers[7],
                SymbolOrder = ParseList(parts[8]),
                DialCurrent = ParseList(parts[9]),
                DialTarget = ParseList(parts[10]),
                MyConfirm = numbers[11] == 1,
                PartnerConfirm = numbers[12] == 1,
                MySwitchOrder = ParseList(parts[13]),
                MySwitchProgress = numbers[14],
                PartnerSwitchProgress = numbers[15],
                Message = parts[16],
            };
            if (view.DialCurrent.Length != 3 || view.DialTarget.Length != 3)
            {
                view = null;
                return false;
            }

            view.DoorsOpen = new[] { view.Puzzle > 0, view.Puzzle > 1, view.Puzzle > 2 };
            return true;
        }

        private static void Append(StringBuilder builder, int value) =>
            builder.Append('|').Append(value);

        private static void AppendList(StringBuilder builder, int[] values) =>
            builder.Append('|').Append(string.Join(",", values));

        private static int[] ParseList(string text)
        {
            if (text.Length == 0)
            {
                return Array.Empty<int>();
            }

            var parts = text.Split(',');
            var values = new List<int>();
            foreach (var part in parts)
            {
                values.Add(int.TryParse(part, out var value) ? value : 0);
            }

            return values.ToArray();
        }
    }
}
