#nullable enable
using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// 2D 工房ステージ。中央の大歯車と周囲の施設 5 種の SpriteRenderer を管理する。
    /// 撮影時は補間せず、その Tick の状態から決定論的な角度・表示を描く。
    /// </summary>
    public sealed class WorkshopStage : MonoBehaviour
    {
        [SerializeField] private SpriteRenderer? _backdrop;
        [SerializeField] private Transform? _mainGear;
        [SerializeField] private SpriteRenderer? _mainGearRenderer;
        [SerializeField] private SpriteRenderer[] _facilitySlots = new SpriteRenderer[IncrementalConfig.FacilityCount];

        private float _clickPulse;

        public Transform? MainGear => _mainGear;
        public SpriteRenderer? MainGearRenderer => _mainGearRenderer;
        public SpriteRenderer[] FacilitySlots => _facilitySlots;

        public string? Mismatch()
        {
            if (_backdrop == null) { return "_backdrop が未設定です。"; }
            if (_mainGear == null || _mainGearRenderer == null) { return "_mainGear が未設定です。"; }
            if (_facilitySlots == null || _facilitySlots.Length != IncrementalConfig.FacilityCount)
            {
                return $"_facilitySlots は {IncrementalConfig.FacilityCount} 個必要です。";
            }

            for (var i = 0; i < _facilitySlots.Length; i++)
            {
                if (_facilitySlots[i] == null) { return $"_facilitySlots[{i}] が未設定です。"; }
            }

            return null;
        }

        public void TriggerClickPulse()
        {
            _clickPulse = 1f;
        }

        public void Render(IncrementalGame? game, float deltaSeconds, bool deterministic)
        {
            if (_mainGear == null) { return; }

            if (deterministic)
            {
                _clickPulse = 0f;
            }
            else if (_clickPulse > 0f)
            {
                _clickPulse = Mathf.Max(0f, _clickPulse - deltaSeconds * 6f);
            }

            var scale = 1f + _clickPulse * 0.12f;
            _mainGear.localScale = new Vector3(scale, scale, 1f);

            if (game == null)
            {
                _mainGear.localRotation = Quaternion.identity;
                for (var i = 0; i < _facilitySlots.Length; i++)
                {
                    SetFacilityVisual(i, 0, 0f);
                }

                return;
            }

            // 決定論的な回転角（OnlineTicks と TotalClicks から算出）
            var angle = -((game.OnlineTicks * 0.6f) + (game.TotalClicks * 12f)) % 360f;
            _mainGear.localRotation = Quaternion.Euler(0f, 0f, angle);

            for (var i = 0; i < _facilitySlots.Length; i++)
            {
                var owned = game.OwnedCount(i);
                var slotAngle = owned > 0 ? ((game.OnlineTicks * (0.8f + i * 0.35f)) % 360f) : 0f;
                SetFacilityVisual(i, owned, slotAngle);
            }
        }

        public bool IsPointOnMainGear(Camera cam, Vector2 screenPos)
        {
            if (_mainGearRenderer == null || cam == null) { return false; }
            var world = cam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -cam.transform.position.z));
            world.z = _mainGearRenderer.bounds.center.z;
            return _mainGearRenderer.bounds.Contains(world);
        }

        private void SetFacilityVisual(int index, int owned, float angle)
        {
            var sr = _facilitySlots[index];
            if (sr == null) { return; }
            sr.color = owned > 0 ? Color.white : new Color(0.45f, 0.45f, 0.48f, 0.35f);
            sr.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
            var s = owned > 0 ? Mathf.Min(1.25f, 0.92f + Mathf.Log(owned + 1f, 2f) * 0.08f) : 0.80f;
            sr.transform.localScale = new Vector3(s, s, 1f);
        }
    }
}
