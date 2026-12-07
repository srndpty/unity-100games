using System;
using System.Collections;
using System.Collections.Generic;
using IntGeometry;
using TileMotion;

namespace Game.Core
{
    /// <summary>見えている敵。</summary>
    public readonly struct EnemyView
    {
        public EnemyView(int id, EnemyKind kind, Vec2i position, int facing, EnemyMode mode)
        {
            Id = id;
            Kind = kind;
            Position = position;
            Facing = facing;
            Mode = mode;
        }

        public int Id { get; }

        public EnemyKind Kind { get; }

        public Vec2i Position { get; }

        public int Facing { get; }

        public EnemyMode Mode { get; }
    }

    /// <summary>見つけた（まだ拾っていない）品。</summary>
    public readonly struct ItemView
    {
        public ItemView(int id, Cell cell, ItemKind kind, int amount, KeyKind key)
        {
            Id = id;
            Cell = cell;
            Kind = kind;
            Amount = amount;
            Key = key;
        }

        public int Id { get; }

        public Cell Cell { get; }

        public ItemKind Kind { get; }

        public int Amount { get; }

        public KeyKind Key { get; }
    }

    /// <summary>聞こえた音。位置ではなく、プレイヤーから見た向きだけが分かる。</summary>
    public readonly struct HeardSound
    {
        public HeardSound(SoundKind kind, int angle)
        {
            Kind = kind;
            Angle = angle;
        }

        public SoundKind Kind { get; }

        /// <summary>プレイヤーの中心から音源のマスの中心への向き（<see cref="Trig"/> の角度）。</summary>
        public int Angle { get; }
    }

    /// <summary>撃った弾の軌跡（描画用）。</summary>
    public readonly struct ShotView
    {
        public ShotView(long tick, Vec2i from, Vec2i to, bool hit)
        {
            Tick = tick;
            From = from;
            To = to;
            Hit = hit;
        }

        /// <summary>撃った Tick（1 から数える）。</summary>
        public long Tick { get; }

        public Vec2i From { get; }

        /// <summary>弾が止まった位置（当たった敵の箱の縁・壁・射程の端）。</summary>
        public Vec2i To { get; }

        public bool Hit { get; }
    }

    /// <summary>件数が変わる読み取り専用の一覧（毎 Tick 中身を書き換える。番号で回すと割り当てがない）。</summary>
    public sealed class ViewList<T> : IReadOnlyList<T>
    {
        private readonly T[] _items;

        internal ViewList(int capacity)
        {
            _items = new T[capacity];
        }

        public int Count { get; private set; }

        public T this[int index]
        {
            get
            {
                if (index < 0 || index >= Count) { throw new ArgumentOutOfRangeException(nameof(index), index, "番号が範囲外です。"); }
                return _items[index];
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) { yield return _items[i]; }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        internal void Clear() => Count = 0;

        internal void Add(T item) => _items[Count++] = item;
    }

    /// <summary>
    /// プレイヤーに見えるものだけを写す窓口。画面（Unity）と操縦役はこれだけを読む。
    /// 敵は視界（懐中電灯の扇と周りの全周、どちらも壁と閉じた扉で遮る）の中にいる間だけ出る。扉と品は最後に見た状態を覚える
    /// （遠くで追跡者が開けた扉は、見るまで閉じたまま）。敵の足音と扉の音は、届いたら向きだけが分かる。
    /// 視界の外の状態だけが違う 2 つの試合では、この窓口の全ての答えが同じになる（<see cref="Digest"/> で確かめる）。
    /// </summary>
    public sealed class PlayerView
    {
        /// <summary><see cref="Digest"/> で数える懐中電灯の光線の本数（描画の既定と同じ）。</summary>
        public const int DigestLightRays = 64;

        /// <summary><see cref="Digest"/> で数える周りの光線の本数（描画の既定と同じ）。</summary>
        public const int DigestAmbientRays = 48;

        private readonly MansionRun _run;

        internal PlayerView(MansionRun run)
        {
            _run = run;
        }

        public Mansion Mansion => _run.Mansion;

        public MansionMap Map => _run.Mansion.Map;

        public long Ticks => _run.Ticks;

        /// <summary>制限時間の残り Tick 数。</summary>
        public long RemainingTicks => Math.Max(0, _run.TimeLimit - _run.Ticks);

        public MatchStatus Status => _run.Status;

        public Vec2i Center => _run.Player.Center;

        public Box Body => _run.Player.Body;

        public Cell Cell => _run.Player.Cell;

        /// <summary>今いる部屋（扉の上なら -1）。</summary>
        public int Room => Map.RoomOf(Cell);

        public int Facing => _run.Player.Facing;

        public bool Running => _run.Player.Running;

        /// <summary>ノックバックの残り Tick 数（0 なら操作で動ける）。</summary>
        public int KnockLeft => _run.Player.KnockLeft;

        /// <summary>次の発砲までの残り Tick 数（0 なら撃てる）。</summary>
        public int FireCooldown => _run.Player.FireCooldown;

        /// <summary>装填の残り Tick 数（装填していなければ 0）。</summary>
        public int ReloadLeft => _run.Player.ReloadLeft;

        public int Magazine => _run.Player.Magazine;

        public int Reserve => _run.Player.Reserve;

        public int Health => _run.Player.Health;

        public int MaxHealth => _run.MaxHealth;

        public int Invulnerable => _run.Player.Invulnerable;

        public int Herbs => _run.Player.Herbs;

        public int KeysOf(KeyKind kind) => _run.Player.KeysOf(kind);

        /// <summary>最後に見た扉の状態。</summary>
        public DoorState KnownDoor(int index) => _run.KnownDoor(index);

        /// <summary>見つけて、まだ残っている品。</summary>
        public IReadOnlyList<ItemView> Items => _run.KnownItems;

        /// <summary>今見えている敵。</summary>
        public IReadOnlyList<EnemyView> Enemies => _run.VisibleEnemies;

        /// <summary>この Tick に聞こえた敵の音。</summary>
        public IReadOnlyList<HeardSound> Heard => _run.HeardSounds;

        /// <summary>最後に撃った弾（まだなければ null）。</summary>
        public ShotView? LastShot => _run.LastShot;

        /// <summary>直前の Tick の操作の結果（扉 → 回復 → 装填 → 撃つ → 拾う の順）。</summary>
        public IReadOnlyList<ActionResult> Actions => _run.Actions;

        /// <summary>直前の Tick に <paramref name="action"/> を拒否した理由（拒否していなければ <see cref="Notice.None"/>。拾うは最初の拒否）。</summary>
        public Notice RefusalOf(ActionKind action)
        {
            var actions = _run.Actions;
            for (var i = 0; i < actions.Count; i++)
            {
                if (actions[i].Action == action && actions[i].Outcome == ActionOutcome.Refused) { return actions[i].Reason; }
            }

            return Notice.None;
        }

        public ResourceLedger Ledger => _run.Ledger;

        /// <summary>懐中電灯の視界。</summary>
        public VisionSpec Light => _run.Light;

        /// <summary>周りの視界（全周）。</summary>
        public VisionSpec Ambient => _run.Ambient;

        /// <summary>
        /// 懐中電灯の扇の <paramref name="index"/> 本目（全 <paramref name="count"/> 本）の光線が見通せる距離。視界を描くのに使う。
        /// 敵が見えるかの判定と同じ関数（<see cref="Vision.Reach"/>）なので、描いた明かりと見える範囲が食い違わない。
        /// </summary>
        public int LightReach(int index, int count) => Vision.Reach(_run.Sight, Center, Vision.FanAngle(Facing, Light.HalfAngle, index, count), Light.Range);

        /// <summary>周りの全周の <paramref name="index"/> 本目（全 <paramref name="count"/> 本）の光線が見通せる距離。</summary>
        public int AmbientReach(int index, int count)
        {
            if (count < 1) { throw new ArgumentOutOfRangeException(nameof(count), count, "光線は 1 本以上にしてください。"); }
            if (index < 0 || index >= count) { throw new ArgumentOutOfRangeException(nameof(index), index, "光線の番号が範囲外です。"); }
            return Vision.Reach(_run.Sight, Center, (int)((long)Trig.FullTurn * index / count), Ambient.Range);
        }

        /// <summary>
        /// 窓口の答えのハッシュ（観測同値性のテストに使う）。全ての値と一覧を混ぜる。視界の距離は連続な関数なので、
        /// 描画の既定と同じ本数（懐中電灯 <see cref="DigestLightRays"/> 本・周り <see cref="DigestAmbientRays"/> 本）で数える。
        /// </summary>
        public uint Digest()
        {
            var hash = StateHash.Start();
            hash.Mix(Ticks);
            hash.Mix((int)Status);
            hash.Mix(Body.X);
            hash.Mix(Body.Y);
            hash.Mix(Facing);
            hash.Mix(Running);
            hash.Mix(KnockLeft);
            hash.Mix(FireCooldown);
            hash.Mix(ReloadLeft);
            hash.Mix(Magazine);
            hash.Mix(Reserve);
            hash.Mix(Health);
            hash.Mix(Invulnerable);
            hash.Mix(Herbs);
            foreach (KeyKind kind in Enum.GetValues(typeof(KeyKind))) { hash.Mix(KeysOf(kind)); }
            for (var i = 0; i < Map.Doors.Count; i++) { hash.Mix((int)KnownDoor(i)); }
            hash.Mix(Items.Count);
            for (var i = 0; i < Items.Count; i++)
            {
                var item = Items[i];
                hash.Mix(item.Id);
                hash.Mix(item.Amount);
            }

            hash.Mix(Enemies.Count);
            for (var i = 0; i < Enemies.Count; i++)
            {
                var enemy = Enemies[i];
                hash.Mix(enemy.Id);
                hash.Mix((int)enemy.Kind);
                hash.Mix(enemy.Position.X);
                hash.Mix(enemy.Position.Y);
                hash.Mix(enemy.Facing);
                hash.Mix((int)enemy.Mode);
            }

            hash.Mix(Heard.Count);
            for (var i = 0; i < Heard.Count; i++)
            {
                hash.Mix((int)Heard[i].Kind);
                hash.Mix(Heard[i].Angle);
            }

            var shot = LastShot;
            hash.Mix(shot != null);
            if (shot != null)
            {
                hash.Mix(shot.Value.Tick);
                hash.Mix(shot.Value.From.X);
                hash.Mix(shot.Value.From.Y);
                hash.Mix(shot.Value.To.X);
                hash.Mix(shot.Value.To.Y);
                hash.Mix(shot.Value.Hit);
            }

            hash.Mix(Actions.Count);
            for (var i = 0; i < Actions.Count; i++)
            {
                var action = Actions[i];
                hash.Mix(action.Tick);
                hash.Mix((int)action.Action);
                hash.Mix((int)action.Outcome);
                hash.Mix((int)action.Reason);
                hash.Mix(action.Target);
                hash.Mix((int)action.Door);
            }

            Ledger.MixInto(ref hash);
            hash.Mix(Light.Range);
            hash.Mix(Light.HalfAngle);
            hash.Mix(Ambient.Range);
            hash.Mix(Ambient.HalfAngle);

            // 描く視界（壁と、本当の扉の状態で決まる）も見えているものなので含める。
            for (var i = 0; i < DigestLightRays; i++) { hash.Mix(LightReach(i, DigestLightRays)); }
            for (var i = 0; i < DigestAmbientRays; i++) { hash.Mix(AmbientReach(i, DigestAmbientRays)); }

            return hash.Value;
        }
    }
}
