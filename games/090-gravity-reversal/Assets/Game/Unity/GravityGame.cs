#nullable enable
using System;
using System.Collections.Generic;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// 090 重力反転アクション（TILTROOM）の統括。物理キーごとの押下・解放に発生時刻を付けて <see cref="GravityFlow"/> へ渡し、
    /// 部屋・カメラの回転・HUD・効果音を Flow の状態から描く。
    /// </summary>
    public sealed class GravityGame : MonoBehaviour
    {
        private static readonly (Key Key, FlowKey Flow)[] _bindings =
        {
            (Key.LeftArrow, FlowKey.Left), (Key.A, FlowKey.Left),
            (Key.RightArrow, FlowKey.Right), (Key.D, FlowKey.Right),
            (Key.UpArrow, FlowKey.Up), (Key.W, FlowKey.Up),
            (Key.DownArrow, FlowKey.Down), (Key.S, FlowKey.Down),
            (Key.Space, FlowKey.Jump), (Key.Z, FlowKey.Jump),
            (Key.Q, FlowKey.TurnLeft), (Key.E, FlowKey.TurnRight),
            (Key.R, FlowKey.Restart),
            (Key.Enter, FlowKey.Confirm), (Key.NumpadEnter, FlowKey.Confirm),
            (Key.Escape, FlowKey.Back),
        };

        [SerializeField] private GravitySettings? _settings;
        [SerializeField] private GravityStageView? _stage;
        [SerializeField] private PanelRenderer? _panel;
        [SerializeField] private GravityAudio? _audio;

        private readonly List<InputAction> _actions = new();
        private readonly Dictionary<int, GravityRun> _previews = new();

        private Font? _font;
        private bool _focusLost;
        private double _ignoreClicksUntil = double.NegativeInfinity;
        private double _focusRegainedAt = double.NegativeInfinity;
        private GravityFlow? _flow;
        private GravityHud? _hud;

        public GravityFlow? Flow => _flow;
        public GravitySettings? Settings => _settings;
        public GravityHud? Hud => _hud;
        public GravityStageView? Stage => _stage;
        public bool IsHudReady => _hud != null;

        /// <summary>最後に描いたカメラの角度（度）。</summary>
        public float CameraDegrees { get; private set; }

        /// <summary>撮影・テストが Tick を直接進めている間は、実時間と入力で進めない。</summary>
        public bool ExternalDriver { get; set; }

        /// <summary>フォーカスを取り戻してから、この秒数までに押したクリックは捨てる。</summary>
        public const double FocusClickGrace = 0.15;

        public const float MinHalfHeight = 7.5f;
        public const float MinHalfWidth = 7.5f * 16f / 9f;

        private void Awake()
        {
            if (_settings == null) { throw new InvalidOperationException("GravitySettings が設定されていません。"); }
            var error = _settings.Validate();
            if (error != null) { throw new InvalidOperationException(error); }
            var (rooms, _) = _settings.Load();
            _flow = new GravityFlow(rooms, _settings.Rules, _settings.Flow);
            _flow.Start(Time.realtimeSinceStartupAsDouble);

            _audio?.Initialize(_settings.Volume);
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo", "MS Gothic" }, 24);
            _panel?.RegisterUIReloadCallback(OnUiReload);

            if (_bindings.Length > GravityFlow.MaxKeySources) { throw new InvalidOperationException("キーの割り当てが Flow の上限を超えています。"); }

            // 物理キーごとに番号（割り当ての順）を付けて Flow に送る。同じ操作の別のキーの押下・解放を Flow が別々に数える。
            for (var i = 0; i < _bindings.Length; i++)
            {
                var (key, flowKey) = _bindings[i];
                var source = i;
                var action = new InputAction(key.ToString(), InputActionType.PassThrough, KeyPath(key));
                action.performed += ctx => OnKey(ctx, source, flowKey);
                action.canceled += ctx => OnKey(ctx, source, flowKey);
                action.Enable();
                _actions.Add(action);
            }

            var click = new InputAction("Click", InputActionType.PassThrough, "<Mouse>/leftButton");
            click.performed += OnClick;
            click.Enable();
            _actions.Add(click);
        }

        private void Start() => Draw();

        private void OnDestroy()
        {
            foreach (var action in _actions)
            {
                action.Disable();
                action.Dispose();
            }

            _actions.Clear();
            if (_font != null) { Destroy(_font); }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (EvidenceCapture.IsRunning || ExternalDriver || _flow == null) { return; }
            if (hasFocus)
            {
                if (!_focusLost) { return; }
                _focusLost = false;
                _flow.DropPendingClicks();
                _focusRegainedAt = Time.realtimeSinceStartupAsDouble;
                _ignoreClicksUntil = _focusRegainedAt + FocusClickGrace;
                return;
            }

            _focusLost = true;
            _flow.FocusLost();
        }

        private void Update()
        {
            if (_flow == null || ExternalDriver || EvidenceCapture.IsRunning) { return; }
            _flow.Advance(Time.realtimeSinceStartupAsDouble);
            _audio?.Play(_flow.TakeEvents());
            Draw();
        }

        /// <summary>撮影・テスト用：1 Tick 進めて描く。</summary>
        public void StepTick()
        {
            if (_flow == null) { return; }
            _flow.StepOneTick();
            _flow.TakeEvents();
            Draw();
        }

        /// <summary>縦 15・横 26.67（16:9）の範囲が必ず入る正投影の大きさ。</summary>
        public static float OrthographicSize(float aspect) =>
            Mathf.Max(MinHalfHeight, MinHalfWidth / Mathf.Max(aspect, 0.1f));

        /// <summary>
        /// カメラを <paramref name="degrees"/> 回したときの正投影の大きさ。回した盤（一辺 <see cref="GravityStageView.BoardSide"/>、中心が原点）の
        /// 縦の広がりが上下の HUD の帯に掛からないよう、回転の途中（45 度で最大）だけ引く。軸に沿った向きでは <see cref="OrthographicSize"/> のまま。
        /// </summary>
        public static float CameraSize(float aspect, float degrees)
        {
            var rad = degrees * Mathf.Deg2Rad;
            var extent = GravityStageView.BoardSide * 0.5f * (Mathf.Abs(Mathf.Cos(rad)) + Mathf.Abs(Mathf.Sin(rad)));
            var bar = Mathf.Max(GravityHud.TopBarHeight, GravityHud.BottomBarHeight) / (float)GravityHud.ReferenceHeight;
            return Mathf.Max(OrthographicSize(aspect), extent / (1f - (2f * bar)));
        }

        /// <summary>今の Flow の状態を描く。部屋を遊んでいない画面では、カーソルの部屋（タイトルは 1 部屋目）の始めを描く。</summary>
        public void Draw()
        {
            if (_flow == null) { return; }
            _hud?.Sync(_flow);
            var run = _flow.Run;
            Player player;
            Room room;
            var fallen = false;
            if (run != null && _flow.Screen is FlowScreen.Play or FlowScreen.Paused or FlowScreen.Result)
            {
                room = run.Room;
                player = run.Player;
                fallen = run.Status == RunStatus.Fallen;
            }
            else
            {
                var index = _flow.Screen == FlowScreen.Select ? _flow.Cursor : 0;
                if (!_previews.TryGetValue(index, out var preview))
                {
                    preview = new GravityRun(_flow.Rooms.Rooms[index], _flow.Config);
                    _previews[index] = preview;
                }

                room = preview.Room;
                player = preview.Player;
            }

            CameraDegrees = GravityCamera.Degrees(player, _settings!.Rules.TurnTicks);
            var camera = Camera.main;
            if (camera != null)
            {
                camera.orthographicSize = CameraSize(camera.aspect, CameraDegrees);
                camera.transform.rotation = Quaternion.Euler(0f, 0f, CameraDegrees);
            }

            _stage?.Show(room, player, fallen);
        }

        /// <summary>部屋の始めを描く（Prefab に焼くプレビュー用）。</summary>
        public static void ShowStart(GravityStageView stage, Room room)
        {
            if (stage == null || room == null) { throw new ArgumentNullException(nameof(stage)); }
            stage.Show(room, new GravityRun(room, new GravityConfig()).Player, false);
        }

        private void OnKey(InputAction.CallbackContext ctx, int source, FlowKey flowKey)
        {
            if (_flow == null || ExternalDriver || EvidenceCapture.IsRunning) { return; }
            var pressed = ctx.phase == InputActionPhase.Performed && ctx.ReadValueAsButton();

            // フォーカスを失っている間の押下と、その間に起きて復帰後に届いた押下は捨てる。解放は捨てない。
            if (pressed && (_focusLost || ctx.time < _focusRegainedAt)) { return; }
            _flow.Key(ctx.time, flowKey, pressed, source);
        }

        /// <summary>左ボタンの押下だけを拾う（離した時は見ない：画面が変わった後の離しで次の画面の項目を押さない）。</summary>
        private void OnClick(InputAction.CallbackContext ctx)
        {
            if (_flow == null || _hud == null || ExternalDriver || EvidenceCapture.IsRunning) { return; }
            if (!ctx.ReadValueAsButton() || ctx.control.device is not Mouse mouse) { return; }
            if (_focusLost || ctx.time <= _ignoreClicksUntil) { return; }
            var item = _hud.HitTest(mouse.position.ReadValue());
            if (item >= 0) { _flow.Click(ctx.time, _hud.ShownVersion, item); }
        }

        private void OnUiReload(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_flow == null) { return; }
            _hud = new GravityHud(root, _font, _flow.RoomCount);
            _hud.Sync(_flow);
        }

        private static string KeyPath(Key key) => key switch
        {
            Key.UpArrow => "<Keyboard>/upArrow",
            Key.DownArrow => "<Keyboard>/downArrow",
            Key.LeftArrow => "<Keyboard>/leftArrow",
            Key.RightArrow => "<Keyboard>/rightArrow",
            Key.NumpadEnter => "<Keyboard>/numpadEnter",
            _ => "<Keyboard>/" + key.ToString().ToLowerInvariant(),
        };
    }
}
