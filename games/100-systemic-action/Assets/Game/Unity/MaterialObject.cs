using UnityEngine;

namespace Game.Unity
{
    /// <summary>シーン上の素材と Core の実体 ID を対応させる。</summary>
    public sealed class MaterialObject : MonoBehaviour
    {
        [SerializeField] private int entityId;

        public int EntityId => entityId;

        public void Configure(int id) => entityId = id;
    }
}
