using UnityEngine;

namespace AutoNets
{
    /// <summary>直下の子をHierarchy順の設置位置として持つ</summary>
    public sealed class AutoNetAnchorGroup : MonoBehaviour
    {
        [SerializeField] private AutoNetView _prefab;
        public AutoNetView Prefab => _prefab;
    }
}
