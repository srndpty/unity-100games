using System;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>1 区画の Prefab。部品の並びは Core の定義と同じ順で、位置と大きさも定義から決める。</summary>
    public sealed class RoomView : MonoBehaviour
    {
        [SerializeField] private string roomId = "";
        [SerializeField] private Transform[] solids = Array.Empty<Transform>();
        [SerializeField] private Transform[] boxes = Array.Empty<Transform>();
        [SerializeField] private Transform[] plates = Array.Empty<Transform>();
        [SerializeField] private Transform[] doors = Array.Empty<Transform>();
        [SerializeField] private Transform exit;

        public string RoomId => roomId;

        internal Transform Box(int index) => boxes[index];

        internal Transform Door(int index) => doors[index];

        internal int BoxCount => boxes.Length;

        internal void Configure(string id, Transform[] solidParts, Transform[] boxParts, Transform[] plateParts,
            Transform[] doorParts, Transform exitMarker)
        {
            roomId = id;
            solids = solidParts;
            boxes = boxParts;
            plates = plateParts;
            doors = doorParts;
            exit = exitMarker;
        }

        /// <summary>Prefab の部品が定義と一致しなければ理由を返す（一致すれば null）。</summary>
        internal string Mismatch(RoomDefinition definition)
        {
            if (roomId != definition.Id)
            {
                return $"区画の ID が {roomId}（{definition.Id} を期待）";
            }

            if (!exit || !RoomLayout.Matches(exit, definition.Exit))
            {
                return "出口の位置が定義と違う";
            }

            return Compare("地形", solids, definition.Solids.Count, i => definition.Solids[i])
                ?? Compare("箱", boxes, definition.Boxes.Count, i => definition.Boxes[i].Box)
                ?? Compare("扉", doors, definition.Doors.Count, i => definition.Doors[i].Box)
                ?? ComparePlates(definition);
        }

        private static string Compare(string kind, Transform[] parts, int count, Func<int, Box3i> box)
        {
            if (parts == null || parts.Length != count)
            {
                return $"{kind}の数が {parts?.Length ?? 0}（{count} を期待）";
            }

            for (var i = 0; i < count; i++)
            {
                if (!parts[i] || !RoomLayout.Matches(parts[i], box(i)))
                {
                    return $"{kind} {i} の位置か大きさが定義と違う";
                }
            }

            return null;
        }

        private string ComparePlates(RoomDefinition definition)
        {
            if (plates == null || plates.Length != definition.Plates.Count)
            {
                return $"受け皿の数が {plates?.Length ?? 0}（{definition.Plates.Count} を期待）";
            }

            for (var i = 0; i < plates.Length; i++)
            {
                var (center, size) = RoomLayout.Plate(definition.Plates[i]);
                if (!plates[i] || !RoomLayout.Near(plates[i].localPosition, center) ||
                    !RoomLayout.Near(plates[i].localScale, size))
                {
                    return $"受け皿 {i} の位置か大きさが定義と違う";
                }
            }

            return null;
        }
    }
}
