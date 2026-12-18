using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    /// <summary>疑似回線の注入量。</summary>
    public sealed class LinkSettings
    {
        public int DelayTicks { get; set; } = 6;
        public int JitterTicks { get; set; } = 3;
        public int LossPermille { get; set; } = 100;
        public int ReorderPermille { get; set; } = 100;

        public LinkSettings Copy() => (LinkSettings)MemberwiseClone();

        public void Validate()
        {
            if (DelayTicks is < 0 or > 120 || JitterTicks is < 0 or > 60 ||
                LossPermille is < 0 or > 1000 || ReorderPermille is < 0 or > 1000)
            {
                throw new ArgumentOutOfRangeException(nameof(DelayTicks));
            }
        }
    }

    /// <summary>入力パケット。直近の入力を冗長に載せる。</summary>
    public sealed class InputPacket
    {
        public long SessionId { get; set; }
        public long JoinId { get; set; }
        public PacketKind Kind { get; set; }
        public long FinishTick { get; set; } = -1;
        public uint FinishHash { get; set; }
        public int Seed { get; set; }
        public List<(long Tick, int Input)> Inputs { get; } = new();
        public long HashTick { get; set; } = -1;
        public uint Hash { get; set; }
    }

    public enum PacketKind
    {
        Input,
        Join,
        Offer,
    }

    /// <summary>パケットのバイト列化（UDP 用）。</summary>
    public static class PacketCodec
    {
        private const byte Magic0 = (byte)'R';
        private const byte Magic1 = (byte)'R';
        private const byte Version = 2;
        public const int InputLimit = 16;
        private const int HeaderSize = 49;

        public static byte[] Encode(InputPacket packet)
        {
            if (packet.Inputs.Count > InputLimit)
            {
                throw new ArgumentException("入力パケットの件数が上限を越えています。", nameof(packet));
            }

            var bytes = new List<byte> { Magic0, Magic1, Version, (byte)packet.Kind };
            WriteLong(bytes, packet.SessionId);
            WriteLong(bytes, packet.JoinId);
            WriteLong(bytes, packet.FinishTick);
            WriteInt(bytes, unchecked((int)packet.FinishHash));
            WriteInt(bytes, packet.Seed);
            WriteLong(bytes, packet.HashTick);
            WriteInt(bytes, unchecked((int)packet.Hash));
            bytes.Add((byte)packet.Inputs.Count);
            foreach (var (tick, input) in packet.Inputs)
            {
                WriteLong(bytes, tick);
                bytes.Add(unchecked((byte)(sbyte)PongInput.Clamp(input)));
            }

            return bytes.ToArray();
        }

        public static bool TryDecode(byte[]? data, out InputPacket? packet)
        {
            packet = null;
            if (data == null || data.Length < HeaderSize ||
                data[0] != Magic0 || data[1] != Magic1 || data[2] != Version)
            {
                return false;
            }

            var kind = (PacketKind)data[3];
            if (kind > PacketKind.Offer)
            {
                return false;
            }

            var offset = 4;
            var result = new InputPacket
            {
                Kind = kind,
                SessionId = ReadLong(data, ref offset),
                JoinId = ReadLong(data, ref offset),
                FinishTick = ReadLong(data, ref offset),
                FinishHash = unchecked((uint)ReadInt(data, ref offset)),
                Seed = ReadInt(data, ref offset),
                HashTick = ReadLong(data, ref offset),
                Hash = unchecked((uint)ReadInt(data, ref offset)),
            };
            var count = data[offset++];
            if (count > InputLimit || data.Length != offset + (count * 9) ||
                (kind != PacketKind.Input && (count != 0 || result.HashTick != -1 || result.FinishTick != -1)) ||
                result.FinishTick is < -1 or > 100000001 || result.HashTick is < -1 or > 100000001)
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                var tick = ReadLong(data, ref offset);
                var input = (sbyte)data[offset++];
                if (tick < 0 || tick > 100000000 || input != PongInput.Clamp(input))
                {
                    return false;
                }

                result.Inputs.Add((tick, PongInput.Clamp(input)));
            }

            packet = result;
            return true;
        }

        private static void WriteInt(List<byte> bytes, int value)
        {
            bytes.Add((byte)value);
            bytes.Add((byte)(value >> 8));
            bytes.Add((byte)(value >> 16));
            bytes.Add((byte)(value >> 24));
        }

        private static void WriteLong(List<byte> bytes, long value)
        {
            WriteInt(bytes, unchecked((int)value));
            WriteInt(bytes, unchecked((int)(value >> 32)));
        }

        private static int ReadInt(byte[] data, ref int offset)
        {
            var value = data[offset] | (data[offset + 1] << 8) |
                (data[offset + 2] << 16) | (data[offset + 3] << 24);
            offset += 4;
            return value;
        }

        private static long ReadLong(byte[] data, ref int offset)
        {
            var low = unchecked((uint)ReadInt(data, ref offset));
            var high = ReadInt(data, ref offset);
            return ((long)high << 32) | low;
        }
    }

    /// <summary>
    /// 遅延・ジッタ・欠損・順序入替を注入する疑似回線。
    /// 乱数は決定的で、同じシードなら同じ届き方をする。
    /// </summary>
    public sealed class SimulatedLink
    {
        private readonly LinkSettings _settings;
        private readonly List<(long DeliverAt, InputPacket Packet)> _queue = new();
        private uint _random;

        public SimulatedLink(LinkSettings settings, int seed)
        {
            settings.Validate();
            _settings = settings.Copy();
            _random = (uint)(seed * 2246822519u) | 1u;
        }

        public int Dropped { get; private set; }

        public void Send(long nowTick, InputPacket packet)
        {
            if (NextPermille() < _settings.LossPermille)
            {
                Dropped++;
                return;
            }

            var delay = _settings.DelayTicks;
            if (_settings.JitterTicks > 0)
            {
                delay += (int)(NextUInt() % (uint)(_settings.JitterTicks + 1));
            }

            if (NextPermille() < _settings.ReorderPermille)
            {
                delay += 5;
            }

            _queue.Add((nowTick + delay, packet));
        }

        public List<InputPacket> Poll(long nowTick)
        {
            var delivered = new List<InputPacket>();
            for (var i = _queue.Count - 1; i >= 0; i--)
            {
                if (_queue[i].DeliverAt <= nowTick)
                {
                    delivered.Add(_queue[i].Packet);
                    _queue.RemoveAt(i);
                }
            }

            delivered.Reverse();
            return delivered;
        }

        private uint NextUInt()
        {
            var x = _random;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _random = x;
            return x;
        }

        private int NextPermille() => (int)(NextUInt() % 1000);
    }

    /// <summary>仮想相手。ボールを追うが、反応が鈍く狙いもずれる。</summary>
    public static class VirtualOpponent
    {
        public static int Decide(PongState state, int player, int skillPermille)
        {
            var paddleY = player == 0 ? state.LeftY : state.RightY;
            var towardMe = player == 0 ? state.BallVx < 0 : state.BallVx > 0;
            var target = towardMe
                ? state.BallY + ((state.Tick % 37 < 12) ? (6 - skillPermille / 200) * PongMatch.Scale : 0)
                : PongMatch.FieldHeight / 2;
            var deadZone = PongMatch.Scale * (skillPermille >= 800 ? 1 : 4);
            if (target > paddleY + deadZone)
            {
                return 1;
            }

            return target < paddleY - deadZone ? -1 : 0;
        }
    }
}
