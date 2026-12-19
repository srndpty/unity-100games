using System;
using System.Collections.Generic;
using System.IO;
using Game.App;
using Game.Core;
using Game.Unity.Evidence;
using SaveText;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Game.Unity
{
    /// <summary>素材オブジェクトの目印。Core の实体 ID と対応する。</summary>
    public sealed class MaterialObject : MonoBehaviour
    {
        [SerializeField] private int entityId;

        public int EntityId => entityId;

        public void Configure(int id) => entityId = id;
    }

    /// <summary>
    /// 祠の物理オブジェクトと属性状態の同期。作用・連鎖は Core、
    /// 位置・浮力などの物理は PhysX が持つ。
    /// </summary>
    [ExecuteAlways]
    public sealed class ShrineGame : MonoBehaviour
    {
        internal const string FontFamily = "BIZ UDPGothic";

        [SerializeField] private ShrineSettings settings;
        [SerializeField] private Camera view;
        [SerializeField] private PanelRenderer panel;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private Rigidbody player;
        [SerializeField] private MaterialObject[] objects = Array.Empty<MaterialObject>();

        private ShrineFlow _flow;
        private ShrineHud _hud;
        private FontAsset _font;
        private AudioClip _tone;
        private bool _focused = true;
        private int _ignoreUntilFrame;
        private float _yaw;
        private float _pitch = 18f;
        private readonly Dictionary<int, Color> _baseColors = new();

        internal ShrineFlow Flow => _flow;

        internal ShrineHud Hud => _hud;

        internal ShrineSettings Settings => settings;

        internal AudioClip Tone => _tone;

        internal bool Manual { get; set; }

        public void Configure(
            ShrineSettings tuning, Camera camera, PanelRenderer renderer,
            AudioSource sound, Rigidbody playerBody, MaterialObject[] materialObjects)
        {
            settings = tuning;
            view = camera;
            panel = renderer;
            audioSource = sound;
            player = playerBody;
            objects = materialObjects;
        }

        public void ValidateConfiguration()
        {
            if (!settings || !view || !panel || !panel.panelSettings ||
                !panel.visualTreeAsset || !audioSource || !player ||
                objects.Length != 8)
            {
                throw new InvalidOperationException("ELEMENT SHRINE のシーン参照が不足しています。");
            }

            settings.Validate();
        }

        internal void ReinitializeForCaptureOrTests(ISaveStore store)
        {
            Manual = true;
            _flow = new ShrineFlow(settings.Rules, settings.Flow, store);
            _flow.Start(0);
            SyncVisuals();
            Render();
        }

        internal void Render()
        {
            if (_flow == null)
            {
                return;
            }

            foreach (var flowEvent in _flow.TakeEvents())
            {
                PlayEvent(flowEvent);
            }

            SyncVisuals();
            _hud?.Show(_flow);
        }

        /// <summary>属性状態を見た目と物理へ反映する（不整合防止の同期規則）。</summary>
        internal void SyncVisuals()
        {
            if (_flow == null)
            {
                return;
            }

            foreach (var materialObject in objects)
            {
                if (materialObject == null)
                {
                    continue;
                }

                var entity = _flow.Session.World.Get(materialObject.EntityId);
                materialObject.gameObject.SetActive(!entity.Gone);
                var renderer = materialObject.GetComponent<MeshRenderer>();
                if (renderer == null)
                {
                    continue;
                }

                if (!_baseColors.TryGetValue(entity.Id, out var baseColor))
                {
                    baseColor = renderer.sharedMaterial.color;
                    _baseColors[entity.Id] = baseColor;
                }

                var color = entity.Burning
                    ? new Color(0.95f, 0.45f, 0.15f)
                    : entity.Electrified
                        ? new Color(0.95f, 0.90f, 0.35f)
                        : entity.Wet
                            ? baseColor * 0.6f
                            : baseColor;
                if (renderer.material.color != color)
                {
                    renderer.material.color = color;
                }
            }
        }

        public void OnApplicationFocus(bool value)
        {
            if (!Application.isPlaying || EvidenceCapture.IsRunning || Manual)
            {
                return;
            }

            _focused = value;
            _ignoreUntilFrame = Time.frameCount + 1;
            if (!value)
            {
                _flow?.FocusLost();
            }
        }

        private void Awake()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            ValidateConfiguration();
            _flow = new ShrineFlow(
                settings.Rules, settings.Flow,
                new FileSaveStore(Path.Combine(
                    Application.persistentDataPath, "element-shrine-save.txt")));
            _flow.Start(Time.timeAsDouble);
            SetupHud();
            SetupAudio();
        }

        private void OnEnable()
        {
            if (Application.isPlaying && panel != null)
            {
                SetupHud();
            }
        }

        private void Update()
        {
            if (!Application.isPlaying || _flow == null)
            {
                return;
            }

            if (!Manual && !EvidenceCapture.IsRunning)
            {
                ReadInput();
                _flow.Advance(Time.timeAsDouble);
            }

            UpdateCamera();
            Render();
        }

        private void FixedUpdate()
        {
            if (!Application.isPlaying || _flow == null ||
                _flow.Screen != FlowScreen.Play || Manual ||
                EvidenceCapture.IsRunning)
            {
                return;
            }

            MovePlayer();
        }

        private void ReadInput()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null)
            {
                return;
            }

            var now = Time.timeAsDouble;
            ReadKey(keyboard.upArrowKey, FlowKey.Up, 0, now);
            ReadKey(keyboard.wKey, FlowKey.Up, 1, now, menuOnly: true);
            ReadKey(keyboard.downArrowKey, FlowKey.Down, 2, now);
            ReadKey(keyboard.sKey, FlowKey.Down, 3, now, menuOnly: true);
            ReadKey(keyboard.enterKey, FlowKey.Confirm, 4, now);
            ReadKey(keyboard.escapeKey, FlowKey.Back, 5, now);

            if (_flow.Screen != FlowScreen.Play || !_focused ||
                Time.frameCount <= _ignoreUntilFrame)
            {
                return;
            }

            if (keyboard.digit1Key.wasPressedThisFrame)
            {
                _flow.SelectEffect(Effect.Fire);
            }
            else if (keyboard.digit2Key.wasPressedThisFrame)
            {
                _flow.SelectEffect(Effect.Water);
            }
            else if (keyboard.digit3Key.wasPressedThisFrame)
            {
                _flow.SelectEffect(Effect.Wind);
            }
            else if (keyboard.digit4Key.wasPressedThisFrame)
            {
                _flow.SelectEffect(Effect.Electric);
            }

            if (keyboard.eKey.wasPressedThisFrame)
            {
                ApplyToNearest();
            }

            if (mouse != null)
            {
                var delta = mouse.delta.ReadValue();
                _yaw += delta.x * 0.12f;
                _pitch = Mathf.Clamp(_pitch - (delta.y * 0.12f), -20f, 60f);
            }
        }

        private void ReadKey(
            UnityEngine.InputSystem.Controls.KeyControl key, FlowKey flowKey,
            int source, double now, bool menuOnly = false)
        {
            if (menuOnly && _flow.Screen == FlowScreen.Play)
            {
                return;
            }

            if (key.wasPressedThisFrame)
            {
                _flow.Key(now, flowKey, true, source);
            }

            if (key.wasReleasedThisFrame)
            {
                _flow.Key(now, flowKey, false, source);
            }
        }

        private void ApplyToNearest()
        {
            MaterialObject nearest = null;
            var nearestDistance = float.MaxValue;
            foreach (var materialObject in objects)
            {
                if (materialObject == null || !materialObject.gameObject.activeSelf)
                {
                    continue;
                }

                var distance = Vector3.Distance(
                    player.position, materialObject.transform.position);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = materialObject;
                }
            }

            if (nearest != null && nearestDistance < 6f)
            {
                _flow.ApplyEffect(nearest.EntityId);
            }
        }

        private void MovePlayer()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            var forward = Quaternion.Euler(0, _yaw, 0) * Vector3.forward;
            var right = Quaternion.Euler(0, _yaw, 0) * Vector3.right;
            var move = Vector3.zero;
            if (keyboard.wKey.isPressed)
            {
                move += forward;
            }

            if (keyboard.sKey.isPressed)
            {
                move -= forward;
            }

            if (keyboard.dKey.isPressed)
            {
                move += right;
            }

            if (keyboard.aKey.isPressed)
            {
                move -= right;
            }

            player.AddForce(move.normalized * settings.MoveForce, ForceMode.Force);
            if (keyboard.spaceKey.wasPressedThisFrame &&
                Physics.Raycast(player.position, Vector3.down, 1.4f))
            {
                player.AddForce(Vector3.up * 6f, ForceMode.Impulse);
            }
        }

        private void UpdateCamera()
        {
            if (view == null || player == null)
            {
                return;
            }

            var rotation = Quaternion.Euler(_pitch, _yaw, 0);
            view.transform.position = player.position -
                (rotation * Vector3.forward * 10f) + Vector3.up * 2f;
            view.transform.LookAt(player.position + Vector3.up);
        }

        private void SetupHud()
        {
            if (_hud != null || panel == null)
            {
                return;
            }

            var root = panel.GetComponent<UIDocument>()?.rootVisualElement;
            if (root == null)
            {
                return;
            }

            _font = FontAsset.CreateFontAsset(
                Font.CreateDynamicFontFromOSFont(FontFamily, 32));
            root.style.unityFontDefinition = new StyleFontDefinition(_font);
            _hud = new ShrineHud(root, index =>
            {
                if (!Manual && !EvidenceCapture.IsRunning)
                {
                    _flow.MenuClick(Time.timeAsDouble, index);
                }
            });
        }

        private void SetupAudio()
        {
            const int sampleRate = 44100;
            var samples = new float[sampleRate / 4];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)sampleRate;
                samples[i] = Mathf.Sin(2f * Mathf.PI * 660f * t) *
                    Mathf.Exp(-t * 8f) * 0.4f;
            }

            _tone = AudioClip.Create("tone", samples.Length, 1, sampleRate, false);
            _tone.SetData(samples, 0);
        }

        private void PlayEvent(FlowEvent flowEvent)
        {
            if (AudioPolicy.ShouldMute || audioSource == null || _tone == null)
            {
                return;
            }

            audioSource.volume = settings.Volume;
            audioSource.PlayOneShot(_tone, flowEvent == FlowEvent.Goal ? 1.5f : 1f);
        }

        private void OnDestroy()
        {
            if (_tone != null)
            {
                Destroy(_tone);
            }

            if (_font != null)
            {
                Destroy(_font);
            }
        }
    }
}
