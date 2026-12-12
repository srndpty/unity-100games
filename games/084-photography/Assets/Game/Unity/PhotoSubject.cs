using UnityEngine;

namespace Game.Unity
{
    public sealed class PhotoSubject : MonoBehaviour
    {
        [SerializeField] private Transform[] samples;
        [SerializeField] private Transform head;
        private Vector3 home;
        private Quaternion homeRotation;

        private Renderer[] renderers;

        public Transform[] Samples => samples;
        public Transform Head => head;

        public bool IsVisibleTo(Camera camera)
        {
            if (!isActiveAndEnabled)
            {
                return false;
            }

            renderers ??= GetComponentsInChildren<Renderer>(true);
            foreach (var item in renderers)
            {
                if (PhotoProjection.Renders(item, camera))
                {
                    return true;
                }
            }

            return false;
        }
        public bool Pose { get; private set; }
        public Vector3 Center => samples[1].position;

        public void Configure(Transform[] points, Transform animatedHead)
        {
            samples = points;
            head = animatedHead;
        }

        private void Awake()
        {
            home = transform.localPosition;
            homeRotation = transform.localRotation;
        }

        public void ApplyTick(int tick, int period, int species)
        {
            var phase = ((tick + species * 29L) % period) / (float)period;
            var wave = Mathf.Sin(phase * 2f * Mathf.PI);
            Pose = phase >= 0.25f && phase < 0.55f;
            transform.SetLocalPositionAndRotation(
                home + new Vector3(0.35f * wave, species == 2 ? 0.35f * wave : 0, 0.3f * wave),
                homeRotation * Quaternion.Euler(0, 18f * wave, 0));
            head.localRotation = Quaternion.Euler(Pose ? -22 : 5 * wave, 0, 8 * wave);
        }
    }
}
