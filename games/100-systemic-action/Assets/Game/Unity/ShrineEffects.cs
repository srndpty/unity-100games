using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using Object = UnityEngine.Object;
using Material = UnityEngine.Material;

namespace Game.Unity
{
    internal sealed class ShrineEffects : IDisposable
    {
        private const int Segments = 16;
        private const int MaxPulses = 48;
        private readonly List<LineRenderer> _lines = new();
        private readonly List<Pulse> _pulses = new();
        private readonly Material _material = new(Shader.Find("Sprites/Default"));
        private readonly Transform _root;
        private int _used;
        private float _time;
        private static readonly AnimationCurve Uniform = AnimationCurve.Constant(0, 1, 1);
        private static readonly AnimationCurve Taper = AnimationCurve.Linear(0, 1, 1, 0);
        private readonly struct Pulse
        {
            public Pulse(Effect effect, Vector3 from, Vector3 to, float start, bool rejected)
            {
                Effect = effect;
                From = from;
                To = to;
                Start = start;
                Rejected = rejected;
            }

            public Effect Effect { get; }
            public Vector3 From { get; }
            public Vector3 To { get; }
            public float Start { get; }
            public bool Rejected { get; }
        }

        public ShrineEffects(Transform parent)
        {
            _root = new GameObject("Element effects").transform;
            _root.SetParent(parent);
        }

        public int ActivePulses => _pulses.Count;

        public static Color Tint(Effect effect) => effect switch
        {
            Effect.Fire => new Color(1f, 0.43f, 0.16f),
            Effect.Water => new Color(0.18f, 0.77f, 1f),
            Effect.Wind => new Color(0.58f, 1f, 0.8f),
            _ => new Color(1f, 0.92f, 0.32f),
        };

        public void Add(Effect effect, Vector3 from, Vector3 to, bool rejected = false, int depth = 0)
        {
            if (_pulses.Count == MaxPulses)
            {
                _pulses.RemoveAt(0);
            }
            _pulses.Add(new Pulse(effect, from, to, _time + Mathf.Min(0.32f, depth * 0.065f), rejected));
        }

        public void Clear() => _pulses.Clear();

        public void Begin(float seconds)
        {
            _time += seconds;
            _used = 0;
            _pulses.RemoveAll(pulse => _time - pulse.Start >= 0.55f);
            foreach (var pulse in _pulses)
            {
                if (_time >= pulse.Start)
                {
                    DrawPulse(pulse);
                }
            }
        }

        public void End()
        {
            for (var i = _used; i < _lines.Count; i++)
            {
                _lines[i].enabled = false;
            }
        }

        public void Flame(Bounds bounds)
        {
            for (var i = 0; i < 7; i++)
            {
                var seed = 1.9f * i;
                var bottom = new Vector3(bounds.center.x + Mathf.Sin(seed) * bounds.extents.x * 0.82f,
                    bounds.max.y, bounds.center.z + Mathf.Cos(seed) * bounds.extents.z * 0.8f);
                var line = Line(7, Tint(Effect.Fire), 0.15f);
                line.widthCurve = Taper;
                for (var j = 0; j < 7; j++)
                {
                    var t = j / 6f;
                    line.SetPosition(j, bottom + new Vector3(
                        0.16f * t * Mathf.Sin(seed + t * 5f + _time * 12f),
                        t * (0.45f + 0.22f * Mathf.Sin(seed + _time * 7f)), 0));
                }
            }
        }

        public void Outline(Bounds bounds, Color color)
        {
            var low = bounds.min - Vector3.one * 0.04f;
            var high = bounds.max + Vector3.one * 0.04f;
            for (var i = 0; i < 4; i++)
            {
                var x = (i & 1) == 0 ? low.x : high.x;
                var z = (i & 2) == 0 ? low.z : high.z;
                Segment(new Vector3(x, low.y, z), new Vector3(x, high.y, z), color, 0.032f);
                var y = (i & 1) == 0 ? low.y : high.y;
                Segment(new Vector3(low.x, y, z), new Vector3(high.x, y, z), color, 0.032f);
                Segment(new Vector3(x, y, low.z), new Vector3(x, y, high.z), color, 0.032f);
            }
        }

        public void Altar(Vector3 center)
        {
            var color = new Color(1f, 0.82f, 0.42f, 0.72f);
            var ring = Line(Segments + 1, color, 0.05f);
            for (var i = 0; i <= Segments; i++)
            {
                var angle = i * Mathf.PI * 2f / Segments;
                ring.SetPosition(i, center + new Vector3(Mathf.Cos(angle) * 1.1f, 0f, Mathf.Sin(angle) * 1.1f));
            }
            var beam = Line(3, color, 0.08f);
            beam.SetPosition(0, center);
            beam.SetPosition(1, center + Vector3.up * 1.2f);
            beam.SetPosition(2, center + Vector3.up * 2.4f);
            beam.endColor = new Color(color.r, color.g, color.b, 0f);
        }

        private void DrawPulse(Pulse pulse)
        {
            var age = _time - pulse.Start;
            var t = Mathf.Clamp01((age + 0.08f) / 0.55f);
            var color = pulse.Rejected ? new Color(0.9f, 0.92f, 0.95f) : Tint(pulse.Effect);
            color.a = 1f - t * 0.8f;
            if (!pulse.Rejected && (pulse.To - pulse.From).sqrMagnitude > 0.05f)
            {
                var ribbon = Line(Segments + 1, color, pulse.Effect == Effect.Electric ? 0.12f : 0.075f);
                for (var i = 0; i <= Segments; i++)
                {
                    var u = i / (float)Segments;
                    var envelope = Mathf.Sin(u * Mathf.PI);
                    var wiggle = pulse.Effect == Effect.Electric
                        ? ((i & 1) == 0 ? 0.18f : -0.18f)
                        : 0.16f * Mathf.Sin((u * 4f - t * 2f) * Mathf.PI);
                    ribbon.SetPosition(i, Vector3.Lerp(pulse.From, pulse.To, u) + Vector3.up * (envelope * wiggle));
                }
            }
            var ring = Line(Segments + 1, color, pulse.Rejected ? 0.025f : 0.08f);
            for (var i = 0; i <= Segments; i++)
            {
                var angle = i * Mathf.PI * 2f / Segments;
                var radius = (0.16f + t * 1.2f) * (pulse.Rejected ? 0.4f : 1f);
                var rise = pulse.Effect == Effect.Fire ? t * 0.9f :
                    pulse.Effect == Effect.Wind ? i * 0.035f : Mathf.Sin(angle * 4f) * 0.09f;
                ring.SetPosition(i, pulse.To + new Vector3(Mathf.Cos(angle) * radius, rise, Mathf.Sin(angle) * radius));
            }
        }

        private void Segment(Vector3 a, Vector3 b, Color color, float width)
        {
            var line = Line(2, color, width);
            line.SetPosition(0, a);
            line.SetPosition(1, b);
        }

        private LineRenderer Line(int points, Color color, float width)
        {
            if (_used == _lines.Count)
            {
                var instance = new GameObject("Element trail").AddComponent<LineRenderer>();
                instance.transform.SetParent(_root);
                instance.sharedMaterial = _material;
                instance.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                instance.receiveShadows = false;
                _lines.Add(instance);
            }
            var line = _lines[_used++];
            line.enabled = true;
            line.positionCount = points;
            line.startColor = color;
            line.endColor = color;
            line.widthMultiplier = width;
            line.widthCurve = Uniform;
            return line;
        }

        public void Dispose()
        {
            Object.Destroy(_root.gameObject);
            Object.Destroy(_material);
        }
    }
}
