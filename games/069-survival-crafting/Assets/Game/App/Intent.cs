using System;
using System.Collections.Generic;
using Game.Core;

namespace Game.App
{
    public enum InputButton
    {
        Up,
        Right,
        Down,
        Left,

        /// <summary>採集（E）。メニューでは決定。</summary>
        Gather,

        /// <summary>決定（Enter）。</summary>
        Confirm,

        /// <summary>一時停止・戻る（Esc・Space）。</summary>
        Cancel,
    }

    public enum IntentKind
    {
        /// <summary>キーの押下・解放（<see cref="Intent.Button"/>・<see cref="Intent.Key"/>）。</summary>
        Button,

        /// <summary>レシピ <see cref="Intent.Index"/> を作る（数字キー・札のクリック）。</summary>
        Craft,

        /// <summary>枠 <see cref="Intent.Index"/> を使う（右クリックなら捨てる）。押したときに描いていた品目 <see cref="Intent.Item"/> を持つ。</summary>
        Slot,

        /// <summary>メニューの項目 <see cref="Intent.Index"/> をクリックで選ぶ。押したときの画面の版 <see cref="Intent.Version"/> を持つ。</summary>
        Menu,
    }

    /// <summary>
    /// 入力の意図。キーは物理キーごとに押下と解放を送る（035・037・042）。<see cref="Time"/> は入力が起きた時刻（秒、
    /// <see cref="SurvivalFlow.Advance"/> に渡す時計と同じ）。NaN なら当てはめた時点。
    /// </summary>
    public readonly struct Intent : IEquatable<Intent>
    {
        private Intent(IntentKind kind, InputButton button, bool pressed, int key, int index, ItemKind item, int version, double time)
        {
            Kind = kind;
            Button = button;
            Pressed = pressed;
            Key = key;
            Index = index;
            Item = item;
            Version = version;
            Time = time;
        }

        public IntentKind Kind { get; }
        public InputButton Button { get; }

        /// <summary>押下なら true（<see cref="IntentKind.Slot"/> では右クリック＝捨てるなら false）。</summary>
        public bool Pressed { get; }

        /// <summary>同じ操作に割り当てた別のキーを区別する番号。</summary>
        public int Key { get; }

        public int Index { get; }
        public ItemKind Item { get; }
        public int Version { get; }
        public double Time { get; }

        public bool Discard => Kind == IntentKind.Slot && !Pressed;

        public static Intent Press(InputButton button, int key = 0, double time = double.NaN) => new(IntentKind.Button, button, true, key, 0, ItemKind.None, 0, time);

        public static Intent Release(InputButton button, int key = 0, double time = double.NaN) => new(IntentKind.Button, button, false, key, 0, ItemKind.None, 0, time);

        public static Intent Craft(int recipe, double time = double.NaN) => new(IntentKind.Craft, InputButton.Gather, true, 0, recipe, ItemKind.None, 0, time);

        public static Intent Slot(int slot, ItemKind drawn, bool discard, double time = double.NaN) => new(IntentKind.Slot, InputButton.Gather, !discard, 0, slot, drawn, 0, time);

        public static Intent Menu(int index, int version, double time = double.NaN) => new(IntentKind.Menu, InputButton.Confirm, true, 0, index, ItemKind.None, version, time);

        public bool Equals(Intent other) => Kind == other.Kind && Button == other.Button && Pressed == other.Pressed && Key == other.Key
            && Index == other.Index && Item == other.Item && Version == other.Version && Time.Equals(other.Time);

        public override bool Equals(object? obj) => obj is Intent other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Kind, Button, Pressed, Key, Index, Item, Version, Time);

        public override string ToString() => Kind switch
        {
            IntentKind.Button => $"{(Pressed ? "押す" : "離す")} {Button}#{Key} @{Time}",
            IntentKind.Craft => $"クラフト {Index} @{Time}",
            IntentKind.Slot => $"{(Discard ? "捨てる" : "使う")} 枠{Index}（{Item}）@{Time}",
            _ => $"メニュー {Index} 版{Version} @{Time}",
        };

        public static bool operator ==(Intent left, Intent right) => left.Equals(right);

        public static bool operator !=(Intent left, Intent right) => !left.Equals(right);
    }

    /// <summary>効果音の合図。Flow が数を増やし、Unity 層は前回の描画との差だけ鳴らす（039）。</summary>
    public sealed class AudioCues
    {
        public int Cursor { get; internal set; }
        public int Choose { get; internal set; }
        public int Reject { get; internal set; }
        public int GatherStart { get; internal set; }
        public int Gathered { get; internal set; }
        public int Crafted { get; internal set; }
        public int FirePlaced { get; internal set; }
        public int Ate { get; internal set; }
        public int Fed { get; internal set; }
        public int TorchLit { get; internal set; }
        public int FireOut { get; internal set; }
        public int Hurt { get; internal set; }
        public int Dusk { get; internal set; }
        public int Night { get; internal set; }
        public int Dawn { get; internal set; }
        public int Won { get; internal set; }
        public int Lost { get; internal set; }
    }

    /// <summary>画面の流れの調整値。</summary>
    public sealed class FlowSettings
    {
        public const int TickRate = SurvivalConfig.TicksPerSecond;

        /// <summary>1 フレームで進める Tick の上限（入力の反映と時計の進行で分け合う。超えた区間は飛ばす）。</summary>
        public int MaxTicksPerFrame { get; set; } = 6;

        /// <summary>拒否の理由を出しておく Tick。</summary>
        public int NoticeTicks { get; set; } = 75;

        /// <summary>フォーカスが戻った前後のクリックを捨てる秒（010）。</summary>
        public double FocusGuardSeconds { get; set; } = 0.25;

        public FlowSettings Copy() => (FlowSettings)MemberwiseClone();

        public IReadOnlyList<string> Validate()
        {
            var e = new List<string>();
            if (MaxTicksPerFrame < 1 || MaxTicksPerFrame > 60) { e.Add($"{nameof(MaxTicksPerFrame)} は 1〜60（{MaxTicksPerFrame}）"); }
            if (NoticeTicks < 1 || NoticeTicks > 600) { e.Add($"{nameof(NoticeTicks)} は 1〜600（{NoticeTicks}）"); }
            if (!double.IsFinite(FocusGuardSeconds) || FocusGuardSeconds < 0 || FocusGuardSeconds > 2) { e.Add($"{nameof(FocusGuardSeconds)} は 0〜2（{FocusGuardSeconds}）"); }
            return e;
        }
    }
}
