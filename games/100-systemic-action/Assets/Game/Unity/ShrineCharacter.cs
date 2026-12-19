using UnityEngine;

namespace Game.Unity
{
    [RequireComponent(typeof(Animator))]
    public sealed class ShrineCharacter : MonoBehaviour
    {
        private static readonly int Idle = Animator.StringToHash("Base Layer.Idle");
        private static readonly int Run = Animator.StringToHash("Base Layer.Run");
        private static readonly int Jump = Animator.StringToHash("Base Layer.Jump");
        private const float BlendDuration = 0.16f;
        private Animator _animator;
        private Transform _arm;
        private float _distance;
        private float _cast;
        private float _phase;
        private float _previousPhase;
        private float _blendRemaining;
        private int _state;
        private int _previousState;
        private Vector3 _facing = Vector3.right;

        public Vector3 Hand => _animator.GetBoneTransform(HumanBodyBones.RightHand).position;

        private void Awake()
        {
            _animator = GetComponent<Animator>();
            _arm = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            _animator.applyRootMotion = false;
            _animator.speed = 0f;
            ResetPose();
        }

        public void CastTowards(Vector3 point)
        {
            _cast = 0.28f;
            var direction = Vector3.ProjectOnPlane(point - transform.position, Vector3.up);
            if (direction.sqrMagnitude > 0.001f)
            {
                _facing = direction.normalized;
            }
        }

        public void Draw(Vector3 velocity, Vector3 moveIntent, bool grounded, float seconds)
        {
            var planar = Vector3.ProjectOnPlane(velocity, Vector3.up);
            var running = planar.sqrMagnitude > 0.16f || moveIntent.sqrMagnitude > 0f;
            if (running && _cast <= 0f)
            {
                _facing = (moveIntent.sqrMagnitude > 0f ? moveIntent : planar).normalized;
            }
            transform.rotation = Quaternion.LookRotation(_facing);
            _distance = Mathf.Repeat(_distance + planar.magnitude * seconds, 2.6f);
            var next = !grounded ? Jump : running ? Run : Idle;
            if (next != _state)
            {
                var reversing = _blendRemaining > 0f && next == _previousState;
                var nextPhase = reversing ? _previousPhase : next == Jump ? 0.1f : 0f;
                _previousState = _state;
                _previousPhase = _phase;
                _state = next;
                _phase = nextPhase;
                _blendRemaining = reversing ? BlendDuration - _blendRemaining : BlendDuration;
            }
            _phase = next == Run ? _distance / 2.6f : next == Jump
                // 跳躍クリップの終端には停止姿勢があるので、空中姿勢から直接着地先へ混ぜる。
                ? Mathf.Min(0.62f, _phase + seconds * 1.2f)
                : Mathf.Repeat(_phase + seconds * 0.5f, 1f);
            _blendRemaining = Mathf.Max(0f, _blendRemaining - seconds);
            if (_blendRemaining > 0f)
            {
                _animator.Play(_previousState, 0, _previousPhase);
                _animator.Update(0f);
                _animator.CrossFade(_state, 1f, 0, _phase, 1f - _blendRemaining / BlendDuration);
            }
            else
            {
                _animator.Play(_state, 0, _phase);
            }
            _animator.Update(0f);
            if (_cast > 0f && _arm != null)
            {
                var raise = Quaternion.FromToRotation(
                    _animator.GetBoneTransform(HumanBodyBones.RightLowerArm).position - _arm.position,
                    _facing + Vector3.up * 0.3f);
                _arm.rotation = Quaternion.Slerp(Quaternion.identity, raise,
                    Mathf.Clamp01(_cast / 0.16f)) * _arm.rotation;
            }
            _cast = Mathf.Max(0f, _cast - seconds);
        }

        public void ResetPose()
        {
            _cast = 0f;
            _distance = 0f;
            _phase = 0.1f;
            _state = Idle;
            _previousState = Idle;
            _blendRemaining = 0f;
            _facing = Vector3.right;
        }
    }
}
