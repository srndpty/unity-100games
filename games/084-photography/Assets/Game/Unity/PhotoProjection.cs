using Game.Core;
using UnityEngine;

namespace Game.Unity
{
    public static class PhotoProjection
    {
        public static PhotoObservation Observe(Camera view, PhotoSubject subject, int species, int layers)
        {
            if (!subject.IsVisibleTo(view))
            {
                return new PhotoObservation(species, 0, 0, 0, 0, 0, false);
            }

            var origin = view.transform.position;
            var total = Vector2.zero;
            var visible = 0;
            foreach (var sample in subject.Samples)
            {
                var position = sample.position;
                var projected = view.WorldToViewportPoint(position);
                if (projected.z < view.nearClipPlane || projected.z > view.farClipPlane
                    || projected.x < 0 || projected.x > 1 || projected.y < 0 || projected.y > 1
                    || Occluded(view, origin, position, subject.transform, layers))
                {
                    continue;
                }

                visible++;
                total += new Vector2(projected.x, projected.y);
            }

            var center = visible == 0 ? Vector2.zero : total / visible;
            var direction = origin - subject.Center;
            var facing = Mathf.Clamp(Vector3.Dot(subject.transform.forward, direction.normalized), -1, 1);
            return new PhotoObservation(species, visible, center.x, center.y, direction.magnitude, facing, subject.Pose);
        }

        internal static bool Renders(Renderer item, Camera view)
            => item && item.enabled && !item.forceRenderingOff && item.gameObject.activeInHierarchy
                && (view.cullingMask & (1 << item.gameObject.layer)) != 0;

        private static bool Occluded(Camera view, Vector3 origin, Vector3 point, Transform subject, int layers)
        {
            var ray = point - origin;
            var length = ray.magnitude;
            // RaycastNonAlloc can omit hits when the buffer fills. The default scene's RaycastAll
            // provides every hit, so filtering the photographed animal cannot hide an occluder.
            foreach (var hit in Physics.RaycastAll(origin, ray / length, length, layers, QueryTriggerInteraction.Ignore))
            {
                if (!hit.collider.transform.IsChildOf(subject)
                    && hit.collider.gameObject.scene == view.gameObject.scene
                    && Renders(hit.collider.GetComponent<Renderer>(), view))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
