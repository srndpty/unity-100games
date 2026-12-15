using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TileMotion;

namespace Game.Core
{
    /// <summary>
    /// 部屋のデータ（Data/Rooms.txt）。部屋ごとに
    /// <c>room 名前</c>・<c>hint 案内</c>（省略可）・<c>gravity down|up|left|right</c>（始めの重力）・<c>map</c> … <c>end</c> を並べる。
    /// 地図は上の行から書き、1 文字が 1 マスの正方形。
    /// </summary>
    /// <remarks>
    /// 凡例：<c>.</c> 空き・<c>#</c> 壁・<c>x</c> 灰色の床（固体。立っている間は切り替えられない）・<c>^</c> トゲ・
    /// <c>G</c> ゴール・<c>S</c> 自機の始め（空き。始めの重力の側の面に足を着けて置く）。
    /// </remarks>
    public sealed class RoomBook
    {
        public const int MinSize = 4;
        public const int MaxSize = 20;
        public const int MaxRooms = 10;
        public const int MaxNameLength = 24;
        public const int MaxHintLength = 80;

        private RoomBook(Room[] rooms)
        {
            Rooms = Array.AsReadOnly(rooms);
        }

        public ReadOnlyCollection<Room> Rooms { get; }

        public int Count => Rooms.Count;

        public static ParseResult<RoomBook> Parse(string text)
        {
            if (text == null) { throw new ArgumentNullException(nameof(text)); }

            var errors = new List<DataError>();
            var drafts = new List<Draft>();
            Draft? current = null;
            var lines = DataText.Lines(text);
            var i = 0;
            while (i < lines.Length)
            {
                var line = lines[i].Trim();
                var lineNo = i + 1;
                i++;
                if (DataText.IsBlankOrComment(line)) { continue; }

                var words = DataText.SplitWords(line);
                switch (words[0])
                {
                    case "room":
                        current = new Draft(lineNo, line.Substring(4).Trim());
                        drafts.Add(current);
                        if (current.Name.Length == 0 || current.Name.Length > MaxNameLength)
                        {
                            errors.Add(new DataError(lineNo, $"部屋の名前は 1〜{MaxNameLength} 文字にします。"));
                        }

                        break;
                    case "hint":
                        if (current == null) { errors.Add(new DataError(lineNo, "hint は room の後に書きます。")); break; }
                        if (current.Hint != null) { errors.Add(new DataError(lineNo, "hint は 1 部屋に 1 つです。")); }
                        current.Hint = line.Substring(4).Trim();
                        if (current.Hint.Length > MaxHintLength) { errors.Add(new DataError(lineNo, $"hint は {MaxHintLength} 文字までです。")); }
                        break;
                    case "gravity":
                        if (current == null) { errors.Add(new DataError(lineNo, "gravity は room の後に書きます。")); break; }
                        if (current.Gravity != null) { errors.Add(new DataError(lineNo, "gravity は 1 部屋に 1 つです。")); }
                        if (words.Length != 2 || !TryGravity(words[1], out var gravity))
                        {
                            errors.Add(new DataError(lineNo, "gravity は down・up・left・right のどれかです。"));
                            break;
                        }

                        current.Gravity = gravity;
                        break;
                    case "map":
                        if (current == null) { errors.Add(new DataError(lineNo, "map は room の後に書きます。")); break; }
                        if (current.Rows != null) { errors.Add(new DataError(lineNo, "map は 1 部屋に 1 つです。")); }
                        current.MapLine = lineNo;
                        current.Rows = new List<string>();
                        while (i < lines.Length && lines[i].Trim() != "end")
                        {
                            current.Rows.Add(lines[i].Trim());
                            i++;
                        }

                        if (i >= lines.Length) { errors.Add(new DataError(lineNo, "map の終わりの end がありません。")); }
                        i++;
                        break;
                    default:
                        errors.Add(new DataError(lineNo, $"未知の行です: {line}"));
                        break;
                }
            }

            if (drafts.Count == 0) { errors.Add(new DataError(1, "部屋が 1 つもありません。")); }
            if (drafts.Count > MaxRooms) { errors.Add(new DataError(drafts[MaxRooms].Line, $"部屋は {MaxRooms} までです。")); }

            var rooms = new List<Room>();
            foreach (var draft in drafts)
            {
                var room = Build(rooms.Count, draft, errors);
                if (room != null) { rooms.Add(room); }
            }

            return errors.Count == 0 ? ParseResult<RoomBook>.Success(new RoomBook(rooms.ToArray())) : ParseResult<RoomBook>.Failure(errors);
        }

        public static string GravityWord(Gravity gravity) => gravity switch
        {
            Gravity.Down => "down",
            Gravity.Up => "up",
            Gravity.Left => "left",
            Gravity.Right => "right",
            _ => throw new ArgumentOutOfRangeException(nameof(gravity), gravity, null),
        };

        private static bool TryGravity(string word, out Gravity gravity)
        {
            for (var g = 0; g < GravityFrame.Count; g++)
            {
                if (GravityWord((Gravity)g) == word)
                {
                    gravity = (Gravity)g;
                    return true;
                }
            }

            gravity = Gravity.Down;
            return false;
        }

        private static Room? Build(int index, Draft draft, List<DataError> errors)
        {
            var before = errors.Count;
            var rows = draft.Rows;
            if (rows == null)
            {
                errors.Add(new DataError(draft.Line, $"部屋「{draft.Name}」に map がありません。"));
                return null;
            }

            if (draft.Gravity == null)
            {
                errors.Add(new DataError(draft.Line, $"部屋「{draft.Name}」に gravity がありません。"));
                return null;
            }

            var size = rows.Count;
            if (size < MinSize || size > MaxSize)
            {
                errors.Add(new DataError(draft.MapLine, $"地図は一辺 {MinSize}〜{MaxSize} マスの正方形にします（高さ {size}）。"));
                return null;
            }

            var tiles = new TileKind[size * size];
            var starts = new List<(int Col, int Row)>();
            var goals = 0;
            for (var r = 0; r < size; r++)
            {
                var text = rows[r];
                var lineNo = draft.MapLine + 1 + r;
                if (text.Length != size)
                {
                    errors.Add(new DataError(lineNo, $"地図は正方形にします（この行を {size} 文字に）。"));
                    continue;
                }

                var row = size - 1 - r;
                for (var col = 0; col < size; col++)
                {
                    var c = text[col];
                    TileKind kind;
                    switch (c)
                    {
                        case '.': kind = TileKind.Empty; break;
                        case '#': kind = TileKind.Wall; break;
                        case 'x': kind = TileKind.Lock; break;
                        case '^': kind = TileKind.Spike; break;
                        case 'G': kind = TileKind.Goal; goals++; break;
                        case 'S': kind = TileKind.Empty; starts.Add((col, row)); break;
                        default:
                            errors.Add(new DataError(lineNo, $"未知の文字です: {c}"));
                            kind = TileKind.Empty;
                            break;
                    }

                    tiles[(row * size) + col] = kind;
                }
            }

            if (starts.Count != 1) { errors.Add(new DataError(draft.MapLine, $"自機の始め S はちょうど 1 つ置きます（{starts.Count} 個）。")); }
            if (goals == 0) { errors.Add(new DataError(draft.MapLine, "ゴール G がありません。")); }
            if (errors.Count != before) { return null; }

            var (sc, sr) = starts[0];
            var room = new Room(index, draft.Name, draft.Hint ?? string.Empty, size, tiles, sc, sr, draft.Gravity.Value);
            if (SolidQuery.Overlaps(room, room.StartBox) || room.Touches(room.StartBox, TileKind.Spike))
            {
                errors.Add(new DataError(draft.MapLine, "自機の始めの箱が固体かトゲに重なります。"));
                return null;
            }

            return room;
        }

        private sealed class Draft
        {
            public Draft(int line, string name)
            {
                Line = line;
                Name = name;
            }

            public int Line { get; }
            public string Name { get; }
            public string? Hint { get; set; }
            public Gravity? Gravity { get; set; }
            public int MapLine { get; set; }
            public List<string>? Rows { get; set; }
        }
    }
}
