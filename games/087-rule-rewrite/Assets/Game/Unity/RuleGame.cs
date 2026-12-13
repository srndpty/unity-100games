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
    /// 087 ルール書換パズル（RULEWRIGHT）の統括。物理キーごとの押下・解放に発生時刻を付けて <see cref="RuleFlow"/> へ渡し、
    /// 盤・HUD・効果音を Flow の状態から描く。
    /// </summary>
    public sealed class RuleGame : MonoBehaviour
    {
        private static readonly (Key Key, FlowKey Flow)[] _bindings =
        {
            (Key.UpArrow, FlowKey.Up), (Key.W, FlowKey.Up),
            (Key.DownArrow, FlowKey.Down), (Key.S, FlowKey.Down),
            (Key.LeftArrow, FlowKey.Left), (Key.A, FlowKey.Left),
            (Key.RightArrow, FlowKey.Right), (Key.D, FlowKey.Right),
            (Key.Z, FlowKey.Undo), (Key.Backspace, FlowKey.Undo),
            (Key.R, FlowKey.Restart),
            (Key.Enter, FlowKey.Confirm), (Key.NumpadEnter, FlowKey.Confirm), (Key.Space, FlowKey.Confirm),
            (Key.Escape, FlowKey.Back),
        };

        [SerializeField] private RuleSettings? _settings;
        [SerializeField] private RuleStageView? _stage;
        [SerializeField] private PanelRenderer? _panel;
        [SerializeField] private RuleAudio? _audio;

        private readonly List<InputAction> _actions = new();

        // 同じ操作に割り当てた物理キーのうち、押しているもの。全て離れたときだけ解放を送る。
        private readonly HashSet<Key>[] _down = new HashSet<Key>[8];
        private Font? _font;
        private RuleFlow? _flow;
        private RuleHud? _hud;

        public RuleFlow? Flow => _flow;
        public RuleSettings? Settings => _settings;
        public RuleHud? Hud => _hud;
        public RuleStageView? Stage => _stage;
        public bool IsHudReady => _hud != null;

        /// <summary>撮影・テストが Tick を直接進めている間は、実時間と入力で進めない。</summary>
        public bool ExternalDriver { get; set; }

        /// <summary>描画が使う時刻。null なら Tick の境目（撮影は補間しない）。</summary>
        public double? DrawTime { get; private set; }

        private void Awake()
        {
            if (_settings == null) { throw new InvalidOperationException("RuleSettings が設定されていません。"); }
            string? error = _settings.Validate();
            if (error != null) { throw new InvalidOperationException(error); }
            var (words, levels, _) = _settings.Load();
            _flow = new RuleFlow(levels, words, _settings.Flow);
            _flow.Start(Time.realtimeSinceStartupAsDouble);
            for (int i = 0; i < _down.Length; i++) { _down[i] = new HashSet<Key>(); }

            _audio?.Initialize(_settings.Volume);
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo", "MS Gothic" }, 24);
            _panel?.RegisterUIReloadCallback(OnUiReload);

            foreach (var (key, flowKey) in _bindings)
            {
                var action = new InputAction(key.ToString(), InputActionType.PassThrough, KeyPath(key));
                action.performed += ctx => OnKey(ctx, key, flowKey);
                action.canceled += ctx => OnKey(ctx, key, flowKey);
                action.Enable();
                _actions.Add(action);
            }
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
            if (hasFocus || EvidenceCapture.IsRunning || ExternalDriver || _flow == null) { return; }
            _flow.FocusLost();
            foreach (var set in _down) { set.Clear(); }
        }

        private void Update()
        {
            if (_flow == null || ExternalDriver || EvidenceCapture.IsRunning) { return; }
            double now = Time.realtimeSinceStartupAsDouble;
            _flow.Advance(now);
            _audio?.Play(_flow.TakeEvents());
            DrawTime = now;
            Draw();
        }

        /// <summary>撮影・テスト用：1 Tick 進め、補間なしで描く。</summary>
        public void StepTick()
        {
            if (_flow == null) { return; }
            _flow.StepOneTick();
            _flow.TakeEvents();
            DrawTime = null;
            Draw();
        }

        /// <summary>今の Flow の状態を描く。問題を遊んでいない画面では、カーソルの問題（タイトルは 1 問目）の始めの盤を描く。</summary>
        public void Draw()
        {
            if (_flow == null) { return; }
            _hud?.Sync(_flow);
            if (_stage == null) { return; }
            var puzzle = _flow.Puzzle;
            if (puzzle != null && _flow.Screen is FlowScreen.Play or FlowScreen.Paused or FlowScreen.Result)
            {
                _stage.Show(puzzle.Board, _flow.PreviousBoard, _flow.SlideProgress(DrawTime), puzzle.Rules, puzzle.Resolution, _flow.Words);
                return;
            }

            int index = _flow.Screen == FlowScreen.Select ? _flow.Cursor : 0;
            ShowStart(_stage, _flow.Levels.Levels[index], _flow.Words);
        }

        /// <summary>問題の始めの盤を描く（タイトル・一覧の表示と、Prefab に焼くプレビューで共有）。</summary>
        public static void ShowStart(RuleStageView stage, Level level, WordBook words)
        {
            if (stage == null || level == null) { throw new ArgumentNullException(nameof(stage)); }
            var start = RuleEngine.Settle(level.Start, words);
            stage.Show(level.Start, null, 1f, start.Rules, start.Resolution, words);
        }

        private void OnKey(InputAction.CallbackContext ctx, Key key, FlowKey flowKey)
        {
            if (_flow == null || ExternalDriver || EvidenceCapture.IsRunning) { return; }
            // 取り消し（デバイスが外れた・無効にした）は値を読まずに離したとみなす。
            bool pressed = ctx.phase == InputActionPhase.Performed && ctx.ReadValueAsButton();
            var set = _down[(int)flowKey];
            if (pressed)
            {
                if (set.Add(key) && set.Count == 1) { _flow.Key(ctx.time, flowKey, true); }
            }
            else if (set.Remove(key) && set.Count == 0)
            {
                _flow.Key(ctx.time, flowKey, false);
            }
        }

        private void OnUiReload(PanelRenderer renderer, VisualElement root, int version)
        {
            if (_flow == null) { return; }
            _hud = new RuleHud(root, _font, _flow.Levels.Count);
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
