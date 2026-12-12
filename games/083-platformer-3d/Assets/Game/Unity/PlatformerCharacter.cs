using UnityEngine;

namespace Game.Unity
{
    public sealed class PlatformerCharacter : MonoBehaviour
    {
        private static readonly int Idle = Animator.StringToHash("Base Layer.Idle");
        private static readonly int Run = Animator.StringToHash("Base Layer.Run");
        private static readonly int Jump = Animator.StringToHash("Base Layer.Jump");

        [SerializeField] private Animator animator;
        private Vector3 facing = Vector3.forward;
        private float distance;
        private float phase;
        private int state;
        private int previousState;
        private float previousPhase;
        private float blendSeconds;
        private const float BlendDuration = 0.16f;

        public void Configure(Animator model) => animator = model;

        public void ResetPose()
        {
            facing = Vector3.forward;
            distance = 0f;
            phase = 0f;
            state = Idle;
            previousState = 0;
            blendSeconds = 0f;
        }

        public void RecordMotion(Vector3 displacement, Vector3 intent, bool grounded, float seconds)
        {
            displacement.y = 0f;
            if (intent.sqrMagnitude > 0.001f)
            {
                facing = intent;
            }

            var outgoingState = state;
            var outgoingPhase = phase;
            if (!grounded)
            {
                phase = state == Jump ? Mathf.Min(0.86f, phase + seconds) : 0.16f;
                state = Jump;
            }
            else if (displacement.sqrMagnitude > 0.00001f)
            {
                distance = Mathf.Repeat(distance + displacement.magnitude, 2.6f);
                phase = distance / 2.6f;
                state = Run;
            }
            else
            {
                phase = state == Idle ? Mathf.Repeat(phase + seconds * 0.5f, 1f) : 0f;
                state = Idle;
            }

            if (outgoingState != state)
            {
                var reversing = blendSeconds > 0f && state == previousState;
                if (reversing)
                {
                    phase = previousPhase;
                }

                previousState = outgoingState;
                previousPhase = outgoingPhase;
                blendSeconds = reversing ? BlendDuration - blendSeconds : BlendDuration;
            }
            else
            {
                blendSeconds = Mathf.Max(0f, blendSeconds - seconds);
            }
        }

        public void DrawPose()
        {
            transform.rotation = Quaternion.LookRotation(facing);
            animator.speed = 0f;
            if (blendSeconds > 0f)
            {
                // 描画フレームによらず、Tick で決めた進捗を直接サンプリングする。
                animator.Play(previousState, 0, previousPhase);
                animator.Update(0f);
                animator.CrossFade(state, 1f, 0, phase, 1f - blendSeconds / BlendDuration);
            }
            else
            {
                animator.Play(state, 0, phase);
            }
            animator.Update(0f);
        }
    }
}
