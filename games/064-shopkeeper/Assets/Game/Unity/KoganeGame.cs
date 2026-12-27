#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>
    /// シーンの進行役。設定から <see cref="ShopFlow"/> を作り、キーの押下とマウスの左クリックを、起きた時刻つきの <see cref="Intent"/> にして渡す（022）。
    /// クリックは HUD のボタン・メニューの行をパネルの座標で照合する（046）。毎フレーム、今の時刻で <see cref="ShopFlow.Advance"/> を呼ぶ。
    /// Stage・HUD・効果音はその Tick の状態を写すだけ。撮影中は実時間でも入力でも進めず、台本が Tick を進める。
    /// </summary>
    public sealed class KoganeGame : MonoBehaviour
    {
        public const string SaveFileName = "kogane_save.txt";

        private static int? _seedOverride;
        private static KoganeSettings? _settingsOverride;
        private static ISaveStore? _storeOverride;

        [SerializeField] private KoganeSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private KoganeStage? _stage;

        private readonly List<InputAction> _actions = new();
        private KoganeAudio? _audio;
        private KoganeHud? _hud;
        private Font? _font;
        private int _hudVersion = -1;
        private bool _quitCalled;

        /// <summary>入力の時刻と Flow の時計（<see cref="InputAction.CallbackContext.time"/> と同じ時計）。</summary>
        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public ShopFlow Flow { get; private set; } = null!;

        public KoganeSettings Settings => _settingsOverride ?? _settings!;

        public ISaveStore Store { get; private set; } = null!;

        /// <summary>Awake が最初に使った保存先（隔離の確認用。後の差し替えでは変わらない）。</summary>
        public ISaveStore FirstStore { get; private set; } = null!;

        public KoganeHud? Hud => _hud;

        public KoganeStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>PlayMode テスト用：シーンを読み直しても同じ最初のシード・設定・保存領域を使う。</summary>
        public static void SetOverridesForTests(int? firstSeed, KoganeSettings? settings, ISaveStore? store)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
            _storeOverride = store;
        }

        /// <summary>Domain Reload を切ったエディタでは静的な値が残る。中断したテストの差し替えを、次に遊ぶときへ持ち越さない。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearOverrides() => SetOverridesForTests(null, null, null);

        /// <summary>
        /// 最初の保存先。ふだんは persistentDataPath。通常プレイのセーブを汚さないよう、撮影中はメモリ、バッチ実行は一時フォルダを使い、終了時に消す。
        /// </summary>
        public static ISaveStore CreateStore(bool isolated)
        {
            if (isolated && EvidenceCapture.IsRunning) { return new MemorySaveStore(); }
            var folder = isolated ? IsolatedSaveFolder.Current : Application.persistentDataPath;
            return new FileSaveStore(Path.Combine(folder, SaveFileName), ShopSaveCodec.MaxFileBytes);
        }

        /// <summary>最初のシードと保存領域を差し替えて Flow を作り直す（撮影・テスト）。</summary>
        public void Reinitialize(int firstSeed, ISaveStore? store = null)
        {
            if (store != null) { Store = store; }
            Flow = CreateFlow(firstSeed);
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private ShopFlow CreateFlow(int seed) => new(Settings.ToConfig(), Store, seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("KoganeGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            // 撮影中は固定のシードとメモリ上のセーブ（遊んでいるセーブに触れない）。ふだんは起動時の値から試合ごとに進める（010）。
            Store = FirstStore = SaveIsolation.Choose(_storeOverride, CreateStore);
            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new KoganeAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputKey.Up, "<Keyboard>/upArrow", "<Keyboard>/w");
            Bind(InputKey.Down, "<Keyboard>/downArrow", "<Keyboard>/s");
            Bind(InputKey.Left, "<Keyboard>/leftArrow", "<Keyboard>/a");
            Bind(InputKey.Right, "<Keyboard>/rightArrow", "<Keyboard>/d");
            Bind(InputKey.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter", "<Keyboard>/space");
            Bind(InputKey.Cancel, "<Keyboard>/escape");
            Bind(InputKey.Buy, "<Keyboard>/z");
            Bind(InputKey.Shelve, "<Keyboard>/x");
            Bind(InputKey.Unshelve, "<Keyboard>/c");
            Bind(InputKey.Accept, "<Keyboard>/y");
            Bind(InputKey.Decline, "<Keyboard>/n", "<Keyboard>/backspace");
            BindMouse();
            foreach (var a in _actions) { a.Enable(); }

            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic", "Arial" }, 32);
            _hudRenderer.RegisterUIReloadCallback(OnHudReloaded);
            Render();
        }

        private void OnDestroy()
        {
            foreach (var a in _actions) { a.Dispose(); }
            _actions.Clear();
            _audio?.Dispose();
            if (_font != null)
            {
                Destroy(_font);
                _font = null;
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // 撮影中はフォーカスで止めない（038）。
            if (Flow == null || EvidenceCapture.IsRunning) { return; }
            Flow.OnFocusChanged(hasFocus, Now);
        }

        private void Update()
        {
            // 撮影中とテストで実時間を止めた間（timeScale 0）は時計で進めない（台本とテストが Tick を進める）
            if (!EvidenceCapture.IsRunning && Time.timeScale > 0f) { Flow.Advance(Now); }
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
            if (Flow == null || _stage == null || _camera == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = KoganeLayout.CameraSizeFor(aspect);
            _camera.transform.position = KoganeLayout.CameraPosition;
            _stage.Show(Flow);
            _hud?.Render(Flow);
            if (_hud != null) { Flow.MarkConfirmationDrawn(Now); }
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new KoganeHud(root, _font);

            // 作った直後に一度描き、UXML の初期状態を見せない。
            _hud.Render(Flow);
            Flow.MarkConfirmationDrawn(Now);
        }

        /// <summary>画面の点をパネルの座標にする（y を反転、046）。</summary>
        public Vector2? PanelPoint(Vector2 screen)
        {
            var panel = _hud?.Root.panel;
            return panel == null ? (Vector2?)null : RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
        }

        /// <summary>パネルの点の画面の点（テストと撮影でクリックする位置）。</summary>
        public Vector2? ScreenOfPanel(Vector2 panelPoint)
        {
            var panel = _hud?.Root.panel;
            if (panel == null) { return null; }

            // ScreenToPanel の逆：画面の 2 点から縮尺と原点を求める
            var a = RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero);
            var b = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(100f, 100f));
            var scale = (b - a) / 100f;
            var flipped = new Vector2((panelPoint.x - a.x) / scale.x, (panelPoint.y - a.y) / scale.y);
            return new Vector2(flipped.x, Screen.height - flipped.y);
        }

        /// <summary>左クリック：HUD のボタンとメニューの行を照合して意図にする。何もない所は何もしない。</summary>
        public void PressAt(Vector2 screen, double time)
        {
            if (Flow == null || _hud == null || PanelPoint(screen) is not { } p) { return; }
            if (_hud.HitTest(p, Flow) is { } intent) { Flow.Enqueue(intent.At(time)); }
        }

        /// <summary>入力イベントが起きた時刻。今より後にはしない。</summary>
        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>物理キーごとのアクション。押した瞬間だけ、時刻を付けて意図にする。</summary>
        private void Bind(InputKey key, params string[] paths)
        {
            foreach (var path in paths)
            {
                var action = new InputAction($"{key}_{path}", InputActionType.Button, path);
                action.performed += context =>
                {
                    if (Flow != null && !EvidenceCapture.IsRunning) { Flow.Enqueue(Intent.Press(key, EventTime(context))); }
                };
                _actions.Add(action);
            }
        }

        private void BindMouse()
        {
            var action = new InputAction("Mouse_left", InputActionType.Button, "<Mouse>/leftButton");
            action.performed += context =>
            {
                if (Flow == null || EvidenceCapture.IsRunning || context.control.device is not Mouse mouse) { return; }
                PressAt(mouse.position.ReadValue(), EventTime(context));
            };
            _actions.Add(action);
        }
    }
}
