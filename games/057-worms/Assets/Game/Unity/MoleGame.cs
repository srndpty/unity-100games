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
    /// シーンの進行役。設定から <see cref="BattleFlow"/> を作り、物理キーごとの押下と解放を、起きた時刻つきの <see cref="Intent"/> にして渡す（035・037・056）。
    /// 毎フレーム、今の時刻で <see cref="BattleFlow.Advance"/> を呼ぶ。撮影中と実時間を止めたテストでは時計で進めない。
    /// タイトルでは飾りの世界（固定のシードの地形）を描く。
    /// </summary>
    public sealed class MoleGame : MonoBehaviour
    {
        /// <summary>タイトルの飾りの地形のシード。</summary>
        public const int TitleSeed = 57;

        private static int? _seedOverride;
        private static MoleSettings? _settingsOverride;

        [SerializeField] private MoleSettings? _settings;
        [SerializeField] private PanelRenderer? _hudRenderer;
        [SerializeField] private Camera? _camera;
        [SerializeField] private MoleStage? _stage;

        private readonly List<InputAction> _actions = new();
        private MoleAudio? _audio;
        private MoleHud? _hud;
        private Font? _font;
        private World? _titleWorld;
        private int _hudVersion = -1;
        private bool _quitCalled;

        public static double Now => Time.realtimeSinceStartupAsDouble;

        /// <summary>終了の処理（PlayMode テストでは差し替えてエディタを閉じない）。</summary>
        public static Action QuitHandler { get; set; } = Application.Quit;

        public BattleFlow Flow { get; private set; } = null!;

        public MoleSettings Settings => _settingsOverride ?? _settings!;

        public MoleHud? Hud => _hud;

        public MoleStage Stage => _stage!;

        public Camera ViewCamera => _camera!;

        /// <summary>今描いている世界（試合の世界か、タイトルの飾り）。</summary>
        public World ShownWorld => Flow.Battle?.World ?? _titleWorld!;

        public static void SetOverridesForTests(int? firstSeed, MoleSettings? settings)
        {
            _seedOverride = firstSeed;
            _settingsOverride = settings;
        }

        public void Reinitialize(int firstSeed)
        {
            Flow = CreateFlow(firstSeed);
            _audio?.SyncBaseline(Flow.Cues);
            Render();
        }

        private BattleFlow CreateFlow(int seed) => new(Settings.ToConfig(), Settings.ToCpu(), seed, Settings.ToFlowSettings());

        private void Awake()
        {
            if (_settings == null || _hudRenderer == null || _camera == null || _stage == null)
            {
                throw new InvalidOperationException("MoleGame の SerializeField が未設定です。");
            }

            Settings.Validate();
            var stageError = _stage.Mismatch();
            if (stageError != null) { throw new InvalidOperationException("Stage が合いません：" + stageError); }

            var seed = EvidenceCapture.IsRunning ? EvidenceCapture.Seed : _seedOverride ?? Environment.TickCount;
            Flow = CreateFlow(seed);
            _titleWorld = World.Generate(BattleRules.From(Settings.ToConfig()), TitleSeed);

            var source = GetComponent<AudioSource>();
            if (source == null) { source = gameObject.AddComponent<AudioSource>(); }
            _audio = new MoleAudio(source);
            _audio.SyncBaseline(Flow.Cues);

            Bind(InputButton.Left, "<Keyboard>/a", "<Keyboard>/leftArrow");
            Bind(InputButton.Right, "<Keyboard>/d", "<Keyboard>/rightArrow");
            Bind(InputButton.Up, "<Keyboard>/w", "<Keyboard>/upArrow");
            Bind(InputButton.Down, "<Keyboard>/s", "<Keyboard>/downArrow");
            Bind(InputButton.Confirm, "<Keyboard>/enter", "<Keyboard>/numpadEnter");
            Bind(InputButton.Fire, "<Keyboard>/space");
            Bind(InputButton.Weapon, "<Keyboard>/1", "<Keyboard>/2", "<Keyboard>/3", "<Keyboard>/4");
            Bind(InputButton.NextWeapon, "<Keyboard>/tab");
            Bind(InputButton.Skip, "<Keyboard>/backspace");
            Bind(InputButton.Cancel, "<Keyboard>/escape");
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
            Flow.OnFocusChanged(hasFocus);
        }

        private void Update()
        {
            if (!EvidenceCapture.IsRunning && Time.timeScale > 0f) { Flow.Advance(Now); }
            if (Flow.QuitRequested && !_quitCalled)
            {
                _quitCalled = true;
                QuitHandler();
            }

            Render();
        }

        public void Render()
        {
            if (Flow == null || _stage == null || _camera == null || _titleWorld == null) { return; }
            var aspect = _camera.aspect > 0.1f ? _camera.aspect : 16f / 9f;
            _camera.orthographicSize = FieldLayout.CameraSizeFor(aspect);
            _camera.transform.position = FieldLayout.CameraPosition;
            _stage.Show(ShownWorld, Flow);
            _hud?.Render(Flow, _camera);
            _audio?.PlayNew(Flow.Cues, Settings.Volume);
        }

        private void OnHudReloaded(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_hud != null && _hudVersion == version) { return; }
            _hudVersion = version;
            _hud = new MoleHud(root, _font);
            _hud.Render(Flow, _camera!);
        }

        private static double EventTime(InputAction.CallbackContext context) => Math.Min(context.time, Now);

        /// <summary>物理キーごとのアクション。押下と解放を、キーの番号と起きた時刻つきで送る（武器のキーは番号が武器）。</summary>
        private void Bind(InputButton button, params string[] paths)
        {
            for (var key = 0; key < paths.Length; key++)
            {
                var id = key;
                var action = new InputAction($"{button}_{paths[key]}", InputActionType.Button, paths[key]);
                action.performed += context =>
                {
                    if (Flow != null && !EvidenceCapture.IsRunning) { Flow.Press(button, id, EventTime(context)); }
                };
                action.canceled += context =>
                {
                    if (Flow != null && !EvidenceCapture.IsRunning) { Flow.Release(button, id, EventTime(context)); }
                };
                _actions.Add(action);
            }
        }
    }
}
