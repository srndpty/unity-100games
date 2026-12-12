using UnityEngine;

namespace Game.Unity
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlatformerMotor : MonoBehaviour
    {
        // 始点、通常移動、手動段差の3移動、最終接地プローブ。
        private readonly Vector3[] path = new Vector3[6];
        private int pathCount;
        private CharacterController controller;
        private float verticalSpeed;
        private Vector3 contactNormal;

        public bool Grounded { get; private set; }

        private void Awake() => controller = GetComponent<CharacterController>();

        public void ResetAt(Vector3 feet)
        {
            controller = GetComponent<CharacterController>();
            controller.enabled = false;
            transform.position = feet;
            controller.enabled = true;
            verticalSpeed = 0f;
            Grounded = false;
            BeginPath();
        }

        public void Move(Vector3 direction, bool jump, PlatformerSettings settings, float seconds)
        {
            BeginPath();
            controller.slopeLimit = settings.Slope;
            var normalLimit = Mathf.Cos(settings.Slope * Mathf.Deg2Rad);
            var supported = verticalSpeed <= 0f && (Grounded || HasGround(normalLimit));
            var jumping = supported && jump;
            controller.stepOffset = supported && !jumping ? settings.Step : 0f;
            if (supported)
            {
                verticalSpeed = jumping ? settings.JumpSpeed : -2f;
            }

            verticalSpeed -= settings.Gravity * seconds;
            var horizontal = direction * (settings.Speed * seconds);
            var vertical = Vector3.up * (verticalSpeed * seconds);
            var start = transform.position;
            CollisionFlags flags;
            if (verticalSpeed > 0f)
            {
                // 壁や段差の側面に接していても、上向きの移動を先に解決する。
                flags = MoveSegment(vertical);
                flags |= MoveSegment(horizontal);
            }
            else
            {
                flags = MoveSegment(horizontal + vertical);
                if (supported && (flags & CollisionFlags.Sides) != 0 && horizontal.sqrMagnitude > 0.000001f)
                {
                    var forward = horizontal.normalized;
                    var remaining = horizontal.magnitude
                        - Vector3.Dot(transform.position - start, forward);
                    if (remaining > 0.005f)
                    {
                        flags |= TryStep(forward, remaining, settings.Step, normalLimit);
                    }
                }
            }

            Grounded = false;
            if (verticalSpeed <= 0f)
            {
                Grounded = HasGround(normalLimit);
                if (!Grounded && ((flags & CollisionFlags.Below) != 0 || supported))
                {
                    contactNormal = Vector3.zero;
                    var final = MoveSegment(Vector3.down * controller.skinWidth);
                    Grounded = (final & CollisionFlags.Below) != 0
                        && (contactNormal.y >= normalLimit || HasLowerStepSupport(settings.Step, normalLimit));
                }
            }
            if ((flags & CollisionFlags.Above) != 0 && verticalSpeed > 0f)
            {
                verticalSpeed = 0f;
            }
        }

        public bool PassedWithin(Vector3 pointRelativeToFeet, float radius)
        {
            var radiusSquared = radius * radius;
            for (var index = 1; index < pathCount; index++)
            {
                var start = path[index - 1];
                var delta = path[index] - start;
                var squareLength = delta.sqrMagnitude;
                var progress = squareLength > 0f
                    ? Mathf.Clamp01(Vector3.Dot(pointRelativeToFeet - start, delta) / squareLength)
                    : 0f;
                if ((pointRelativeToFeet - (start + delta * progress)).sqrMagnitude < radiusSquared)
                {
                    return true;
                }
            }

            return false;
        }

        private void BeginPath()
        {
            path[0] = transform.position;
            pathCount = 1;
        }

        private CollisionFlags MoveSegment(Vector3 displacement)
        {
            var flags = controller.Move(displacement);
            path[pathCount++] = transform.position;
            return flags;
        }

        private bool HasGround(float normalLimit)
        {
            const float probeLift = 0.15f;
            var radius = controller.radius - controller.skinWidth;
            var center = transform.position + Vector3.up * (controller.radius + probeLift);
            var reach = probeLift + controller.skinWidth * 2f;
            return Physics.SphereCast(center, radius, Vector3.down, out var ground,
                reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && ground.normal.y >= normalLimit;
        }
        private bool HasLowerStepSupport(float step, float normalLimit)
        {
            // 段の角にカプセルが乗り上がったときは、真下に残る歩行可能な下段も確認する。
            var offset = Vector3.up * controller.skinWidth;
            return Physics.Raycast(transform.position + offset, Vector3.down, out var ground,
                step + controller.skinWidth, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && ground.normal.y >= normalLimit;
        }

        private CollisionFlags TryStep(Vector3 forward, float remaining, float step, float normalLimit)
        {
            var feet = transform.position;
            var clearance = controller.skinWidth * 2f;
            var probe = feet + forward * (controller.radius + remaining) + Vector3.up * (step + clearance);
            if (!Physics.Raycast(probe, Vector3.down, out var top, step + clearance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                || top.normal.y < normalLimit
                || top.point.y - feet.y <= 0.005f
                || top.point.y - feet.y > step)
            {
                return CollisionFlags.None;
            }

            // 自動の段差処理が斜め進入で止まった場合だけ、段の高さを確認して残りの移動を行う。
            controller.stepOffset = 0f;
            var rise = top.point.y - feet.y + clearance;
            var flags = MoveSegment(Vector3.up * rise);
            var achievedRise = Mathf.Max(0f, transform.position.y - feet.y);
            if ((flags & CollisionFlags.Above) == 0)
            {
                flags |= MoveSegment(forward * remaining);
            }

            return flags | MoveSegment(Vector3.down * achievedRise);
        }

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (hit.normal.y > contactNormal.y)
            {
                contactNormal = hit.normal;
            }
        }
    }
}
