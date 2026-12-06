using System;
using System.Text;
using Game.App;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// HUD（PanelRenderer）。試合中は残り時間・体力・弾・回復の品・鍵・構え・部屋の名前・短い知らせ、
    /// それ以外の画面（タイトル・操作説明・一時停止・結果）は中央の板に文を出す。文は App の <see cref="Texts"/> から作る。
    /// 表示を決める値が変わったときだけ書き換える。
    /// </summary>
    public sealed class YoiyamiHud
    {
        private readonly VisualElement _root;
        private readonly Label _time;
        private readonly Label _health;
        private readonly Label _ammo;
        private readonly Label _herbs;
        private readonly Label _keys;
        private readonly Label _stance;
        private readonly Label _room;
        private readonly Label _toast;
        private readonly VisualElement _stats;
        private readonly VisualElement _overlay;
        private readonly Label _headline;
        private readonly Label _subtitle;
        private readonly Label _body;
        private readonly Label _prompt;
        private readonly StringBuilder _text = new();
        private HudState _shown;
        private bool _drawn;

        public YoiyamiHud(VisualElement root, Font font)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            root.Clear();
            root.style.unityFont = font;
            root.style.position = Position.Absolute;
            root.style.left = 0;
            root.style.right = 0;
            root.style.top = 0;
            root.style.bottom = 0;
            root.pickingMode = PickingMode.Ignore;

            _stats = Box(root, "stats");
            _stats.style.position = Position.Absolute;
            _stats.style.left = 28;
            _stats.style.top = 24;
            _stats.style.paddingLeft = 18;
            _stats.style.paddingRight = 18;
            _stats.style.paddingTop = 12;
            _stats.style.paddingBottom = 12;
            _stats.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            _time = Text(_stats, "time", 34, new Color(0.95f, 0.85f, 0.7f));
            _health = Text(_stats, "health", 28, new Color(0.95f, 0.45f, 0.4f));
            _ammo = Text(_stats, "ammo", 28, new Color(0.9f, 0.9f, 0.85f));
            _herbs = Text(_stats, "herbs", 24, new Color(0.6f, 0.9f, 0.6f));
            _keys = Text(_stats, "keys", 24, new Color(0.95f, 0.8f, 0.5f));
            _stance = Text(_stats, "stance", 24, new Color(0.7f, 0.8f, 1f));

            _room = Text(root, "room", 30, new Color(0.85f, 0.8f, 0.75f));
            _room.style.position = Position.Absolute;
            _room.style.top = 24;
            _room.style.left = 0;
            _room.style.right = 0;
            _room.style.unityTextAlign = TextAnchor.UpperCenter;

            _toast = Text(root, "toast", 32, new Color(1f, 0.92f, 0.75f));
            _toast.style.position = Position.Absolute;
            _toast.style.bottom = 60;
            _toast.style.left = 0;
            _toast.style.right = 0;
            _toast.style.unityTextAlign = TextAnchor.MiddleCenter;

            _overlay = Box(root, "overlay");
            _overlay.style.position = Position.Absolute;
            _overlay.style.left = 0;
            _overlay.style.right = 0;
            _overlay.style.top = 0;
            _overlay.style.bottom = 0;
            _overlay.style.justifyContent = Justify.Center;
            _overlay.style.alignItems = Align.Center;
            _overlay.style.backgroundColor = new Color(0f, 0f, 0.02f, 0.72f);
            _headline = Text(_overlay, "headline", 96, new Color(0.92f, 0.82f, 0.68f));
            _subtitle = Text(_overlay, "subtitle", 34, new Color(0.75f, 0.7f, 0.65f));
            _subtitle.style.marginBottom = 36;
            _body = Text(_overlay, "body", 30, new Color(0.88f, 0.86f, 0.82f));
            _body.style.marginBottom = 40;
            _prompt = Text(_overlay, "prompt", 30, new Color(1f, 0.85f, 0.55f));
            foreach (var label in new[] { _headline, _subtitle, _body, _prompt }) { label.style.unityTextAlign = TextAnchor.MiddleCenter; }
        }

        public VisualElement Root => _root;

        /// <summary>今の画面と窓口を描く。<paramref name="toast"/> は短い知らせ（空なら出さない）。</summary>
        public void Render(HorrorFlow flow, string toast)
        {
            if (flow == null) { throw new ArgumentNullException(nameof(flow)); }
            var view = flow.View;
            var state = new HudState(flow.Screen, flow.MatchNumber, view, toast ?? string.Empty);
            if (_drawn && state.Equals(_shown)) { return; }
            _drawn = true;
            _shown = state;

            var playing = flow.Screen == AppScreen.Playing;
            var inMatch = view != null && (playing || flow.Screen == AppScreen.Paused);
            _stats.style.display = inMatch ? DisplayStyle.Flex : DisplayStyle.None;
            _room.style.display = inMatch ? DisplayStyle.Flex : DisplayStyle.None;
            _toast.style.display = playing && state.Toast.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _toast.text = state.Toast;
            if (inMatch) { RenderStats(view); }
            RenderOverlay(flow.Screen, view);
        }

        private void RenderStats(PlayerView view)
        {
            _time.text = "残り " + Texts.Clock(view.RemainingTicks);
            _text.Clear().Append("体力 ");
            for (var i = 0; i < view.MaxHealth; i++) { _text.Append(i < view.Health ? '■' : '□'); }
            _health.text = _text.ToString();
            _ammo.text = view.ReloadLeft > 0 ? $"弾 {view.Magazine} / 予備 {view.Reserve}　装填中" : $"弾 {view.Magazine} / 予備 {view.Reserve}";
            _herbs.text = $"回復の品 {view.Herbs}";
            _text.Clear().Append("鍵 ");
            var any = false;
            for (var i = 0; Enum.IsDefined(typeof(KeyKind), i); i++)
            {
                var kind = (KeyKind)i;
                if (view.KeysOf(kind) <= 0) { continue; }
                if (any) { _text.Append('　'); }
                _text.Append(Texts.KeyName(kind));
                any = true;
            }

            if (!any) { _text.Append("なし"); }
            _keys.text = _text.ToString();
            _stance.text = !view.Aiming ? string.Empty : view.AimReady ? "構え（撃てる）" : "構え…";
            _stance.style.display = view.Aiming ? DisplayStyle.Flex : DisplayStyle.None;
            _room.text = view.Room >= 0 ? view.Mansion.RoomName(view.Room) : string.Empty;
        }

        private void RenderOverlay(AppScreen screen, PlayerView view)
        {
            _overlay.style.display = screen == AppScreen.Playing ? DisplayStyle.None : DisplayStyle.Flex;
            switch (screen)
            {
                case AppScreen.Title:
                    Set(Texts.Title, Texts.Subtitle, string.Empty, Texts.TitlePrompt);
                    break;
                case AppScreen.Briefing:
                    Set("操作と目的", string.Empty, string.Join("\n", Texts.Briefing), Texts.BriefingPrompt);
                    break;
                case AppScreen.Paused:
                    Set("一時停止", string.Empty, string.Empty, Texts.PausePrompt);
                    break;
                case AppScreen.Result:
                    Set(view == null ? string.Empty : Texts.ResultHeadline(view.Status), string.Empty, view == null ? string.Empty : string.Join("\n", Texts.LedgerLines(view)), Texts.ResultPrompt);
                    break;
                default:
                    break;
            }
        }

        private void Set(string headline, string subtitle, string body, string prompt)
        {
            _headline.text = headline;
            _subtitle.text = subtitle;
            _subtitle.style.display = subtitle.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _body.text = body;
            _body.style.display = body.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _prompt.text = prompt;
        }

        private static VisualElement Box(VisualElement parent, string name)
        {
            var box = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            parent.Add(box);
            return box;
        }

        private static Label Text(VisualElement parent, string name, int size, Color color)
        {
            var label = new Label { name = name, pickingMode = PickingMode.Ignore };
            label.style.fontSize = size;
            label.style.color = color;
            label.style.whiteSpace = WhiteSpace.Normal;
            parent.Add(label);
            return label;
        }

        /// <summary>
        /// 表示を決める値。変わったときだけ書き換える（032：見た目を決める状態で決める）。
        /// 結果の収支は決着した後に変わらないので、画面と試合の番号の変化で書き換わる。
        /// </summary>
        private readonly struct HudState : IEquatable<HudState>
        {
            public HudState(AppScreen screen, int match, PlayerView view, string toast)
            {
                Screen = screen;
                Match = match;
                Toast = toast;
                if (view == null)
                {
                    Status = MatchStatus.Playing;
                    Seconds = Health = Magazine = Reserve = Herbs = Keys = Stance = Room = Reload = 0;
                    return;
                }

                Status = view.Status;
                Seconds = (view.RemainingTicks + 59) / 60;
                Health = view.Health;
                Magazine = view.Magazine;
                Reserve = view.Reserve;
                Herbs = view.Herbs;
                Keys = (view.KeysOf(KeyKind.Copper) * 100) + view.KeysOf(KeyKind.Silver);
                Stance = !view.Aiming ? 0 : view.AimReady ? 2 : 1;
                Room = view.Room;
                Reload = view.ReloadLeft > 0 ? 1 : 0;
            }

            public AppScreen Screen { get; }

            public int Match { get; }

            public string Toast { get; }

            public MatchStatus Status { get; }

            public long Seconds { get; }

            public int Health { get; }

            public int Magazine { get; }

            public int Reserve { get; }

            public int Herbs { get; }

            public int Keys { get; }

            public int Stance { get; }

            public int Room { get; }

            public int Reload { get; }

            public bool Equals(HudState other) =>
                Screen == other.Screen && Match == other.Match && Toast == other.Toast && Status == other.Status && Seconds == other.Seconds
                && Health == other.Health && Magazine == other.Magazine && Reserve == other.Reserve && Herbs == other.Herbs && Keys == other.Keys
                && Stance == other.Stance && Room == other.Room && Reload == other.Reload;

            public override bool Equals(object obj) => obj is HudState other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(Screen, Match, Seconds, Health, Magazine, Reserve, Toast);
        }
    }
}
