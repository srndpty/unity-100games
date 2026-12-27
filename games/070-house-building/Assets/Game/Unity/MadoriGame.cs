#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using IntGeometry;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// シーンの進行役。設定から <see cref="BuildFlow"/> を作り、キーの押下とマウスの押す・離す・右クリック・ホイールを、起きた時刻つきの
    /// <see cref="Intent"/> にして 1 本の列で渡す（012・065）。クリックは押した位置をパネルの座標で HUD の要素と照合し（046）、
    /// HUD の外なら敷地の点（<see cref="LotPoint"/>）にする。毎フレーム Flow に意図を当て、家とマウスの下のプレビューを描く。
    /// 撮影中は人の入力を受けず、台本が意図を送る。
    /// </summary>
    public sealed class MadoriGame : MonoBehaviour
    {
        public const string SaveFile = "house.sav";

        private static MadoriSettings? _settingsOverride;
        private static ISaveStore? _storeOverride;

        [SerializeField] private MadoriSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private MadoriStage? _stage;

        private readonly List<InputAction> _actions = new();
        private MadoriAudio? _audio;
        private MadoriHud? _hud;
        private MadoriIcons? _icons;
        private Font? _font;
        private Builder? _titleHouse;
        private int _hudVersion = -1;
        private bool _quitCalled;
        private (int Flow, int House, int Serial, Vec2i Point, bool Has) _previewKey;
        private PreviewInfo? _preview;
        private (int Flow, int House, int Serial, Command Command, Refusal Refusal, bool Has, bool Title) _drawn;

        /// <summary>入力の時刻（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public BuildFlow Flow { get; private set; } = null!;

        public MadoriSettings Settings => _settingsOverride ?? _settings!;

        public MadoriHud? Hud => _hud;

        public MadoriStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>保存先（テストと撮影では差し替える）。</summary>
        public ISaveStore Store { get; private set; } = null!;

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        public ISaveStore FirstStore { get; private set; } = null!;

        /// <summary>マウスの代わりに使う敷地の点（撮影とテスト）。null ならマウスの位置。</summary>
        public Vec2i? HoverOverride { get; set; }

        /// <summary>マウスの代わりに使うパネルの点（撮影とテストで要件の行を指す）。null ならマウスの位置。</summary>
        public Vector2? PanelHoverOverride { get; set; }

        /// <summary>今描いているプレビュー（離したら送る命令と見積もり）。</summary>
        public PreviewInfo? Preview => _preview;

        /// <summary>タイトル・依頼選び・遊び方で描く家（ふたり暮らしの設計図を建てたもの）。</summary>
        public Builder TitleView => _titleHouse!;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ設定・保存先を使う。</summary>
        public static void SetOverridesForTests(MadoriSettings? settings, ISaveStore? store)
        {
            _settingsOverride = settings;
            _storeOverride = store;
        }

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearOverrides() => SetOverridesForTests(null, null);

        /// <summary>最初の保存先。撮影・バッチ実行（差し替えを忘れたテストも）ではファイルを使わず、遊ぶ人のセーブを読みも書きもしない（097）。</summary>
        public static ISaveStore CreateStore(bool isolated) => isolated
            ? new MemorySaveStore()
            : new FileSaveStore(Path.Combine(Application.persistentDataPath, SaveFile), HouseSaveCodec.MaxFileBytes);

        /// <summary>タイトルの家：設計図の命令を Core に直接当てる（描画と Prefab の焼き込みが同じ関数を使う）。</summary>
        public static Builder TitleHouse(HouseRules rules)
        {
            const int brief = 1;
            var b = new Builder(rules, brief);
            foreach (var c in Blueprints.For(rules, brief))
            {
                var r = b.Apply(c);
                if (r != Refusal.None) { throw new InvalidOperationException($"タイトルの家を建てられません：{c} → {r}"); }
            }

            return b;
        }

        /// <summary>Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize()
        {
            Flow = new BuildFlow(Settings.ToConfig(), Store, Settings.ToFlowSettings());
            _titleHouse = TitleHouse(Flow.Rules);
            _audio?.SyncBaseline(Flow.Cues);
            _drawn = default;
            _previewKey = default;
            Render();
        }

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("MadoriGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            Store = FirstStore = SaveIsolation.Choose(_storeOverride, CreateStore);
            Flow = new BuildFlow(Settings.ToConfig(), Store, Settings.ToFlowSettings());
            _titleHouse = TitleHouse(Flow.Rules);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new MadoriAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            BindKey(InputKey.Up, "<Keyboard>/w", "<Keyboard>/upArrow");
            BindKey(InputKey.Down, "<Keyboard>/s", "<Keyboard>/downArrow");
            BindKey(InputKey.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            BindKey(InputKey.Back, "<Keyboard>/escape", "<Keyboard>/space");
            BindKey(InputKey.Rotate, "<Keyboard>/r");
            var tools = new[] { InputKey.ToolFloor, InputKey.ToolWall, InputKey.ToolDoor, InputKey.ToolWindow, InputKey.ToolFurniture, InputKey.ToolRemove };
            for (var i = 0; i < tools.Length; i++) { BindKey(tools[i], $"<Keyboard>/{i + 1}", $"<Keyboard>/numpad{i + 1}"); }
            BindUndo();
            BindMouse();
            foreach (var a in _actions) { a.Enable(); }

            var atlas = _stage.Floors.Renderer.sharedMaterial.mainTexture as Texture2D;
            if (atlas == null) { throw new InvalidOperationException("タイル帳のテクスチャがありません。"); }
            _icons = new MadoriIcons(atlas);
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic", "Arial" }, 32);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            Render();
        }

        private void OnDestroy()
        {
            foreach (var a in _actions) { a.Dispose(); }
            _actions.Clear();
            _audio?.Dispose();
            _icons?.Dispose();
            if (_font != null)
            {
                Destroy(_font);
                _font = null;
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // 撮影中はフォーカスで止めない（038）
            if (Flow == null || EvidenceCapture.IsRunning) { return; }
            Flow.OnFocusChanged(hasFocus, Now);
        }

        private void Update()
        {
            Flow.Advance();
            if (Flow.QuitRequested && !_quitCalled)
            {
                _quitCalled = true;
                QuitHandler();
            }

            Render();
        }

        /// <summary>今の Flow の状態を Stage・HUD・音・カメラへ反映する。</summary>
        public void Render()
        {
            if (Flow == null || _stage == null || _camera == null || _titleHouse == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = MadoriLayout.CameraSizeFor(aspect);
            _camera.transform.position = MadoriLayout.CameraPositionFor(aspect);
            UpdatePreview();
            var b = Flow.Builder;
            var title = b == null;
            var house = b ?? _titleHouse;
            var drawn = (Flow.Version, house.Version, Flow.Serial, _preview?.Command ?? default, _preview?.Plan.Refusal ?? Refusal.None, _preview.HasValue, title);
            if (drawn != _drawn)
            {
                _drawn = drawn;
                _stage.Show(house, _preview);
            }

            if (_hud != null)
            {
                _hud.Hover = PanelHoverOverride ?? (!EvidenceCapture.IsRunning && Mouse.current is { } m ? PanelPoint(m.position.ReadValue()) : null);
                _hud.Render(Flow, _preview);
                Flow.MarkConfirmationDrawn(Now);
            }

            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        /// <summary>マウスの下（か <see cref="HoverOverride"/>）で離したら送る命令の見積もり。点・Flow・家が変わったときだけ求め直す。</summary>
        private void UpdatePreview()
        {
            var b = Flow.Builder;
            Vec2i? point = null;
            if (Flow.Screen == FlowScreen.Editing && b != null)
            {
                if (HoverOverride is { } over) { point = over; }
                else if (!EvidenceCapture.IsRunning && Mouse.current is { } mouse && LotPointAt(mouse.position.ReadValue()) is { } p) { point = p; }
            }

            var key = (Flow.Version, b?.Version ?? -1, Flow.Serial, point ?? default, point.HasValue);
            if (key == _previewKey) { return; }
            _previewKey = key;
            _preview = point is { } at ? Flow.PreviewAt(at) : null;
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new MadoriHud(root, _font, _icons!, Flow.Rules);

            // 作った直後に一度描き、UXML の初期状態を見せない
            _hud.Render(Flow, _preview);
            Flow.MarkConfirmationDrawn(Now);
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, UnityEngine.Screen.height - screen.y));
        }

        /// <summary>パネルの点の画面の点（テストと撮影でクリックする位置）。</summary>
        public Vector2? ScreenOfPanel(Vector2 panelPoint)
        {
            var panel = _hud?.Root.panel;
            if (panel == null) { return null; }
            var a = RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero);
            var b = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(100f, 100f));
            var scale = (b - a) / 100f;
            var flipped = new Vector2((panelPoint.x - a.x) / scale.x, (panelPoint.y - a.y) / scale.y);
            return new Vector2(flipped.x, UnityEngine.Screen.height - flipped.y);
        }

        /// <summary>敷地の点の画面の点（テストと撮影でドラッグする位置）。</summary>
        public Vector2 ScreenOfLot(Vec2i point)
        {
            var w = MadoriLayout.ToWorld(point);
            var s = _camera!.WorldToScreenPoint(new Vector3(w.x, w.y, 0f));
            return new Vector2(s.x, s.y);
        }

        /// <summary>画面の点が HUD の上でなければ、その敷地の点（敷地の外も含む）。HUD がまだなければ null。</summary>
        public Vec2i? LotPointAt(Vector2 screen)
        {
            if (_hud == null || PanelPoint(screen) is not { } p || _hud.Covers(p, Flow)) { return null; }
            var w = _camera!.ScreenToWorldPoint(new Vector3(screen.x, screen.y, -_camera.transform.position.z));
            return MadoriLayout.ToLot(new Vector2(w.x, w.y));
        }

        /// <summary>左ボタンを押した：HUD の上ならボタン・札・メニューの意図、敷地の上なら押す意図（フォーカスが戻った前後は捨てる、010）。</summary>
        public void PressAt(Vector2 screen, double time)
        {
            if (Flow == null || _hud == null || !Flow.AcceptsPointerAt(time) || PanelPoint(screen) is not { } p) { return; }
            if (_hud.Covers(p, Flow))
            {
                if (_hud.HitTest(p, Flow) is { } hit) { Flow.Enqueue(Intent.Pick(hit.Target, hit.Value, hit.Version, time)); }
                return;
            }

            if (LotPointAt(screen) is { } at) { Flow.Enqueue(Intent.Press(at, Flow.PickVersion, time)); }
        }

        /// <summary>左ボタンを離した：敷地の上なら離す意図（押したときの道具で 1 つの命令）、HUD の上ならドラッグの取り消し。</summary>
        public void ReleaseAt(Vector2 screen, double time)
        {
            if (Flow == null || _hud == null) { return; }
            if (LotPointAt(screen) is { } at) { Flow.Enqueue(Intent.Release(at, Flow.PickVersion, time)); }
            else { Flow.Enqueue(Intent.CancelDrag(time)); }
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        private void BindKey(InputKey key, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"{key}_{path}", InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning) { return; }

                    // Ctrl を押しながらの R・数字は別の操作に使わないので、そのまま通す
                    Flow.Enqueue(Intent.KeyPress(key, EventTime(context)));
                };
                _actions.Add(action);
            }
        }

        /// <summary>Ctrl+Z で戻す、Ctrl+Y と Ctrl+Shift+Z でやり直す（押した瞬間の Ctrl・Shift を読む）。</summary>
        private void BindUndo()
        {
            foreach (var path in new[] { "<Keyboard>/z", "<Keyboard>/y" })
            {
                var redoKey = path.EndsWith("y", StringComparison.Ordinal);
                var action = new InputAction("Undo_" + path, InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Keyboard keyboard || !keyboard.ctrlKey.isPressed) { return; }
                    var redo = redoKey || keyboard.shiftKey.isPressed;
                    Flow.Enqueue(Intent.KeyPress(redo ? InputKey.Redo : InputKey.Undo, EventTime(context)));
                };
                _actions.Add(action);
            }
        }

        private void BindMouse()
        {
            var left = new InputAction("Mouse_Left", InputActionType.Button, "<Mouse>/leftButton");
            left.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse { added: true } mouse) { return; }
                PressAt(mouse.position.ReadValue(), EventTime(context));
            };
            left.canceled += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse { added: true } mouse) { return; }
                ReleaseAt(mouse.position.ReadValue(), EventTime(context));
            };
            _actions.Add(left);

            var right = new InputAction("Mouse_Right", InputActionType.Button, "<Mouse>/rightButton");
            right.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning) { return; }
                Flow.Enqueue(Intent.CancelDrag(EventTime(context)));
            };
            _actions.Add(right);

            var wheel = new InputAction("Mouse_Wheel", InputActionType.Value, "<Mouse>/scroll/y");
            wheel.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || Flow.Screen != FlowScreen.Editing || Mathf.Abs(context.ReadValue<float>()) < 0.01f) { return; }
                Flow.Enqueue(Intent.KeyPress(InputKey.Rotate, EventTime(context)));
            };
            _actions.Add(wheel);
        }
    }
}
