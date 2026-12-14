#nullable enable
using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 1 種のミニゲームの描画。部品は Stage Prefab の子（名前で探す）で、Prefab に置いた位置・大きさ・色を基準に、
    /// <see cref="StageMoment"/> から毎回動きを決める（前のフレームの状態を持たない）。
    /// </summary>
    public abstract class MinigameView : MonoBehaviour
    {
        private readonly Dictionary<string, Part> _parts = new();

        public abstract GameKind Kind { get; }

        /// <summary>この描画が使う子の名前（Prefab の検査に使う）。</summary>
        public abstract IReadOnlyList<string> PartNames { get; }

        /// <summary>見つからない部品の名前。</summary>
        public List<string> Missing()
        {
            var missing = new List<string>();
            foreach (var name in PartNames)
            {
                if (transform.Find(name) == null) { missing.Add(name); }
            }

            return missing;
        }

        public abstract void Show(in StageMoment moment);

        /// <summary>出来事からの経過 <paramref name="age"/> 秒で 1 → 0 に減る値（範囲外は 0）。</summary>
        protected static float Pulse(float age, float length) => age < 0f || age > length ? 0f : 1f - (age / length);

        protected static string[] Numbered(string prefix, int count)
        {
            var names = new string[count];
            for (var i = 0; i < count; i++) { names[i] = prefix + i; }
            return names;
        }

        protected Part P(string name)
        {
            if (_parts.TryGetValue(name, out var part)) { return part; }
            var t = transform.Find(name) ?? throw new InvalidOperationException($"{Kind} の部品 {name} がありません。");
            part = new Part(t);
            _parts[name] = part;
            return part;
        }

        /// <summary>部品と、Prefab に置かれた基準の値。</summary>
        protected sealed class Part
        {
            public Part(Transform transform)
            {
                Transform = transform;
                Renderer = transform.GetComponent<SpriteRenderer>();
                BasePosition = transform.localPosition;
                BaseScale = transform.localScale;
                BaseRotation = transform.localEulerAngles.z;
                BaseColor = Renderer != null ? Renderer.color : Color.white;
            }

            public Transform Transform { get; }
            public SpriteRenderer? Renderer { get; }
            public Vector3 BasePosition { get; }
            public Vector3 BaseScale { get; }
            public float BaseRotation { get; }
            public Color BaseColor { get; }

            public void Place(Vector2 offset, float scaleX = 1f, float scaleY = 1f, float rotation = 0f)
            {
                Transform.localPosition = BasePosition + (Vector3)offset;
                Transform.localScale = new Vector3(BaseScale.x * scaleX, BaseScale.y * scaleY, BaseScale.z);
                Transform.localEulerAngles = new Vector3(0, 0, BaseRotation + rotation);
            }

            public void Reset() => Place(Vector2.zero);

            public void Tint(Color color)
            {
                if (Renderer != null) { Renderer.color = color; }
            }

            public void Visible(bool visible)
            {
                if (Renderer != null) { Renderer.enabled = visible; }
            }
        }
    }
}
