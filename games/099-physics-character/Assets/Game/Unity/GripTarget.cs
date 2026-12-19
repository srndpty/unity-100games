using UnityEngine;

namespace Game.Unity
{
    /// <summary>掴める対象の目印。</summary>
    public sealed class GripTarget : MonoBehaviour
    {
        [SerializeField] private int id;

        public int Id => id;

        public void Configure(int targetId) => id = targetId;
    }
}
