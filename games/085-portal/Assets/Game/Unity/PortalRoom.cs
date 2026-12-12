using UnityEngine;

namespace Game.Unity
{
    public sealed class PortalRoom : MonoBehaviour
    {
        [SerializeField] private string roomName;
        [SerializeField] private string hint;
        [SerializeField] private Transform spawn;
        [SerializeField] private BoxCollider goal;
        [SerializeField] private Transform crate;
        [SerializeField] private Transform gate;
        [SerializeField] private BoxCollider pad;
        [SerializeField] private float resetHeight;

        public string RoomName => roomName;
        public string Hint => hint;
        public Transform Spawn => spawn;
        public BoxCollider Goal => goal;
        public Transform Crate => crate;
        public Transform Gate => gate;
        public BoxCollider Pad => pad;
        public float ResetHeight => resetHeight;

        public void Configure(string title, string help, Transform start, BoxCollider finish, Transform box,
            Transform door, BoxCollider sensor, float lowest)
        {
            roomName = title;
            hint = help;
            spawn = start;
            goal = finish;
            crate = box;
            gate = door;
            pad = sensor;
            resetHeight = lowest;
        }
    }
}
