using System;
using System.Collections.Generic;
using TileMotion;

namespace Game.Core
{
    public enum Material
    {
        Wood,
        Metal,
        Water,
        Stone,
    }

    public enum Effect
    {
        Fire,
        Water,
        Wind,
        Electric,
    }

    /// <summary>規則の数値。</summary>
    [Serializable]
    public sealed class SystemicConfig
    {
        public int BurnTicks = 180;
        public int MaxChainDepth = 8;
        public int MaxChainEvents = 128;
        public int MechanismCount = 5;

        public SystemicConfig Copy() => (SystemicConfig)MemberwiseClone();

        public void Validate()
        {
            Check(BurnTicks is >= 1 and <= 60 * 600, nameof(BurnTicks));
            Check(MaxChainDepth is >= 1 and <= 64, nameof(MaxChainDepth));
            Check(MaxChainEvents is >= 1 and <= 10000, nameof(MaxChainEvents));
            Check(MechanismCount == 5, nameof(MechanismCount));
        }

        public void MixInto(ref StateHash hash)
        {
            hash.Mix(BurnTicks);
            hash.Mix(MaxChainDepth);
            hash.Mix(MaxChainEvents);
            hash.Mix(MechanismCount);
        }

        private static void Check(bool ok, string name)
        {
            if (!ok)
            {
                throw new ArgumentOutOfRangeException(name);
            }
        }
    }

    /// <summary>素材の属性（ルール表）。</summary>
    public static class MaterialRules
    {
        public static bool Flammable(Material material) => material == Material.Wood;

        public static bool Conductive(Material material) =>
            material is Material.Metal or Material.Water;

        public static bool Floats(Material material) => material == Material.Wood;

        public static bool Light(Material material) => material == Material.Wood;
    }

    /// <summary>世界内の物。属性状態は Core が持ち、物理は Unity が持つ。</summary>
    public sealed class Entity
    {
        public Entity(int id, Material material, string name)
        {
            Id = id;
            Material = material;
            Name = name;
        }

        public int Id { get; }

        public Material Material { get; }

        public string Name { get; }

        public bool Burning { get; internal set; }

        public bool Wet { get; internal set; }

        public bool Electrified { get; internal set; }

        public bool Gone { get; internal set; }

        public bool Floating { get; internal set; }

        public bool MovedByWind { get; internal set; }

        internal int BurnLeft { get; set; }
    }

    /// <summary>
    /// 素材作用の世界。作用は優先順位付きイベントキューで連鎖し、
    /// 深さ・件数の上限で循環暴走を防ぐ。
    /// </summary>
    public sealed class SystemicWorld
    {
        private readonly SystemicConfig _config;
        private readonly Dictionary<int, Entity> _entities = new();
        private readonly Dictionary<int, List<int>> _links = new();
        private readonly List<string> _log = new();

        public SystemicWorld(SystemicConfig config)
        {
            config.Validate();
            _config = config.Copy();
        }

        public IReadOnlyList<string> Log => _log;

        public int LastChainEvents { get; private set; }

        public SystemicConfig Config => _config.Copy();

        public Entity Add(int id, Material material, string name)
        {
            var entity = new Entity(id, material, name);
            _entities[id] = entity;
            _links[id] = new List<int>();
            return entity;
        }

        public void Link(int a, int b)
        {
            if (!_links[a].Contains(b))
            {
                _links[a].Add(b);
            }

            if (!_links[b].Contains(a))
            {
                _links[b].Add(a);
            }
        }

        public Entity Get(int id) => _entities[id];

        public IEnumerable<Entity> Entities => _entities.Values;

        /// <summary>
        /// 作用を適用し連鎖を処理する。優先順位：水（消火）＞ 火（延焼）＞ 電気 ＞ 風。
        /// </summary>
        public void Apply(int entityId, Effect effect)
        {
            var queue = new List<(int Priority, int Depth, int Id, Effect Effect)>
            {
                (Priority(effect), 0, entityId, effect),
            };
            var processed = 0;
            var electrifiedThisTick = new HashSet<int>();
            while (queue.Count > 0 && processed < _config.MaxChainEvents)
            {
                queue.Sort((a, b) =>
                    a.Priority != b.Priority
                        ? a.Priority.CompareTo(b.Priority)
                        : a.Depth.CompareTo(b.Depth));
                var item = queue[0];
                queue.RemoveAt(0);
                if (item.Depth > _config.MaxChainDepth ||
                    !_entities.TryGetValue(item.Id, out var entity) || entity.Gone)
                {
                    continue;
                }

                processed++;
                ApplyOne(entity, item.Effect, item.Depth, queue, electrifiedThisTick);
            }

            LastChainEvents = processed;
        }

        public void Advance()
        {
            foreach (var entity in _entities.Values)
            {
                if (entity.Burning && --entity.BurnLeft <= 0)
                {
                    entity.Burning = false;
                    entity.Gone = true;
                    _log.Add($"{entity.Name} が燃え尽きた。");
                }
            }
        }

        public uint Hash()
        {
            var hash = StateHash.Start();
            _config.MixInto(ref hash);
            var ids = new List<int>(_entities.Keys);
            ids.Sort();
            foreach (var id in ids)
            {
                var entity = _entities[id];
                hash.Mix(id);
                hash.Mix((int)entity.Material);
                hash.Mix(entity.Burning ? 1 : 0);
                hash.Mix(entity.Wet ? 1 : 0);
                hash.Mix(entity.Electrified ? 1 : 0);
                hash.Mix(entity.Gone ? 1 : 0);
            }

            return hash.Value;
        }

        private static int Priority(Effect effect) => effect switch
        {
            Effect.Water => 0,
            Effect.Fire => 1,
            Effect.Electric => 2,
            _ => 3,
        };

        private void ApplyOne(
            Entity entity, Effect effect, int depth,
            List<(int Priority, int Depth, int Id, Effect Effect)> queue,
            HashSet<int> electrifiedThisTick)
        {
            switch (effect)
            {
                case Effect.Fire:
                    if (entity.Wet || entity.Material == Material.Water)
                    {
                        _log.Add($"{entity.Name} の火は消えた。");
                        return;
                    }

                    if (MaterialRules.Flammable(entity.Material) && !entity.Burning)
                    {
                        entity.Burning = true;
                        entity.BurnLeft = _config.BurnTicks;
                        _log.Add($"{entity.Name} が燃え始めた。");
                        Spread(entity, Effect.Fire, depth, queue);
                    }

                    break;
                case Effect.Water:
                    if (entity.Burning)
                    {
                        entity.Burning = false;
                        _log.Add($"{entity.Name} の火が消えた。");
                    }

                    entity.Wet = true;
                    if (MaterialRules.Floats(entity.Material))
                    {
                        entity.Floating = true;
                    }

                    break;
                case Effect.Electric:
                    if (MaterialRules.Conductive(entity.Material) &&
                        electrifiedThisTick.Add(entity.Id))
                    {
                        entity.Electrified = true;
                        _log.Add($"{entity.Name} に電気が流れた。");
                        Spread(entity, Effect.Electric, depth, queue);
                    }

                    break;
                case Effect.Wind:
                    if (entity.Burning)
                    {
                        Spread(entity, Effect.Fire, depth, queue);
                    }

                    if (MaterialRules.Light(entity.Material))
                    {
                        entity.MovedByWind = true;
                    }

                    break;
            }
        }

        private void Spread(
            Entity from, Effect effect, int depth,
            List<(int Priority, int Depth, int Id, Effect Effect)> queue)
        {
            foreach (var next in _links[from.Id])
            {
                queue.Add((Priority(effect), depth + 1, next, effect));
            }
        }
    }

    /// <summary>
    /// 祠の仕掛け 5 種。すべて同一の作用ルール系で判定する。
    /// 实体 ID は固定：0 木の橋、1 金属箱、2 接点、3 水路、4 木の板、
    /// 5 松明、6 金属の反射板、7 祭壇の扉。
    /// </summary>
    public sealed class Shrine
    {
        public const int Bridge = 0;
        public const int MetalBox = 1;
        public const int Contact = 2;
        public const int Channel = 3;
        public const int Plank = 4;
        public const int Torch = 5;
        public const int Reflector = 6;
        public const int AltarDoor = 7;

        public Shrine(SystemicConfig config)
        {
            World = new SystemicWorld(config);
            World.Add(Bridge, Material.Wood, "木の橋");
            World.Add(MetalBox, Material.Metal, "金属箱");
            World.Add(Contact, Material.Metal, "接点");
            World.Add(Channel, Material.Water, "水路");
            World.Add(Plank, Material.Wood, "木の板");
            World.Add(Torch, Material.Wood, "松明");
            World.Add(Reflector, Material.Metal, "反射板");
            World.Add(AltarDoor, Material.Metal, "祭壇の扉");
            World.Link(MetalBox, Contact);
            World.Link(Channel, Contact);
            World.Link(Plank, Channel);
            World.Link(Torch, Bridge);
            World.Link(Reflector, AltarDoor);
            World.Link(Contact, AltarDoor);
        }

        public SystemicWorld World { get; }

        /// <summary>①橋を渡れる（橋が残っている、または板が浮いている）。</summary>
        public bool CanCross =>
            !World.Get(Bridge).Gone || World.Get(Plank).Floating;

        /// <summary>②通電扉が開く（接点に電気が流れている）。</summary>
        public bool DoorPowered => World.Get(Contact).Electrified;

        /// <summary>③浮力リフト（板が浮いている、または風で動いた）。</summary>
        public bool LiftReady =>
            World.Get(Plank).Floating || World.Get(Plank).MovedByWind;

        /// <summary>④松明点火または反射板通電。</summary>
        public bool SignalLit =>
            World.Get(Torch).Burning || World.Get(Reflector).Electrified;

        /// <summary>⑤祭壇へ到達できる。</summary>
        public bool CanReachAltar =>
            CanCross && DoorPowered && (LiftReady || SignalLit);

        public bool Finished => CanReachAltar;
    }
}
