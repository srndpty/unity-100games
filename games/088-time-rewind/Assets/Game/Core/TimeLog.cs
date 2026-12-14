using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>1 Tick（または操作）の種類。</summary>
    public enum TickKind : byte
    {
        /// <summary>時間が進んだ。</summary>
        Forward,

        /// <summary>巻き戻した（最古の時点で止まっていても免疫の時刻は進む）。</summary>
        Rewind,

        /// <summary>倒れて待っている。何も変わらない。</summary>
        Wait,

        /// <summary>問題をやり直した（Tick ではない）。</summary>
        Restart,

        /// <summary>クリアの後の Tick。受け付けず、何も変わらない。</summary>
        Ignored,
    }

    /// <summary>ログの 1 行：何をして、その後どうなったか。</summary>
    public readonly struct LogEntry
    {
        public LogEntry(TickKind kind, PlayerInput input, long worldTick, long immuneTick, uint timedHash, uint immuneHash, int pressedMask)
        {
            Kind = kind;
            Input = input;
            WorldTick = worldTick;
            ImmuneTick = immuneTick;
            TimedHash = timedHash;
            ImmuneHash = immuneHash;
            PressedMask = pressedMask;
        }

        public TickKind Kind { get; }

        /// <summary>進んだ Tick の入力（それ以外は <see cref="PlayerInput.None"/>）。</summary>
        public PlayerInput Input { get; }

        public long WorldTick { get; }
        public long ImmuneTick { get; }

        /// <summary>後の時限の状態（写しの単位）のハッシュ。</summary>
        public uint TimedHash { get; }

        /// <summary>後の免疫の状態のハッシュ。</summary>
        public uint ImmuneHash { get; }

        /// <summary>この Tick に押された緑のスイッチ（ビットの添字がスイッチの番号）。</summary>
        public int PressedMask { get; }

        public LogEntry With(TickKind? kind = null, PlayerInput? input = null, uint? timedHash = null, uint? immuneHash = null, int? pressedMask = null) =>
            new(kind ?? Kind, input ?? Input, WorldTick, ImmuneTick, timedHash ?? TimedHash, immuneHash ?? ImmuneHash, pressedMask ?? PressedMask);

        public override string ToString() =>
            $"{Kind} {Input} w={WorldTick} i={ImmuneTick} t={TimedHash:X8} m={ImmuneHash:X8} p={PressedMask}";
    }

    /// <summary>
    /// 状態の整合性を証明するためのイベントログ。見出し（形式の版・問題の指紋・設定の指紋）を一度だけ持ち、
    /// 最初の行は始めの状態（<see cref="TickKind.Restart"/>）。
    /// 行数が上限に届いたら、以後は記録せず <see cref="Overflowed"/> にする（検算はできなくなる）。
    /// </summary>
    public sealed class TimeLog
    {
        /// <summary>行数の上限（1 時間ぶん）。</summary>
        public const int DefaultLimit = 60 * 60 * 60;

        /// <summary>ログの形式の版。行や見出しの意味を変えたら上げる。</summary>
        public const int CurrentSchema = 1;

        private readonly List<LogEntry> _entries = new();

        public TimeLog(int limit = DefaultLimit)
        {
            if (limit < 1) { throw new ArgumentOutOfRangeException(nameof(limit)); }
            Limit = limit;
        }

        public int Limit { get; }

        /// <summary>形式の版（見出しがまだなければ 0）。</summary>
        public int Schema { get; private set; }

        /// <summary>記録した問題の <see cref="Level.Fingerprint"/>。</summary>
        public uint LevelFingerprint { get; private set; }

        /// <summary>記録した設定の <see cref="RewindConfig.Fingerprint"/>。</summary>
        public uint ConfigFingerprint { get; private set; }

        /// <summary>見出しを書く（進行を作るときに一度だけ）。違う問題・設定の進行で同じログを使い回したら例外。</summary>
        internal void Begin(uint level, uint config)
        {
            if (Schema != 0)
            {
                if (LevelFingerprint != level || ConfigFingerprint != config) { throw new InvalidOperationException("違う問題・設定の進行でログを使い回しています。"); }
                return;
            }

            Schema = CurrentSchema;
            LevelFingerprint = level;
            ConfigFingerprint = config;
        }

        /// <summary>見出しを書き換えた複製（違う問題・設定・版のログを拒否できるかのテスト用）。</summary>
        public TimeLog WithHeader(int? schema = null, uint? level = null, uint? config = null)
        {
            var copy = Copy();
            copy.Schema = schema ?? Schema;
            copy.LevelFingerprint = level ?? LevelFingerprint;
            copy.ConfigFingerprint = config ?? ConfigFingerprint;
            return copy;
        }

        public int Count => _entries.Count;

        public bool Overflowed { get; private set; }

        public LogEntry this[int index] => _entries[index];

        internal void Add(LogEntry entry)
        {
            if (_entries.Count >= Limit)
            {
                Overflowed = true;
                return;
            }

            _entries.Add(entry);
        }

        /// <summary>行を書き換えた複製（改変を検出できるかのテスト用）。</summary>
        public TimeLog WithEntry(int index, LogEntry entry)
        {
            var copy = Copy();
            copy._entries[index] = entry;
            return copy;
        }

        public TimeLog Copy()
        {
            var copy = new TimeLog(Limit)
            {
                Overflowed = Overflowed,
                Schema = Schema,
                LevelFingerprint = LevelFingerprint,
                ConfigFingerprint = ConfigFingerprint,
            };
            copy._entries.AddRange(_entries);
            return copy;
        }
    }
}
