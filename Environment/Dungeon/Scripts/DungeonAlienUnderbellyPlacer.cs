using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ダンジョン下の <see cref="AlienWrithingCube"/> をシーン固定座標に置く。
    /// LayerRoot の外（ワールド Y 固定）に置き、生成後も動かさない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonAlienUnderbellyPlacer : MonoBehaviour
    {
        const string InstanceName = "AlienWrithingCube";

        [SerializeField] GameObject alienSpherePrefab;
        [SerializeField] Vector3 worldPosition = new Vector3(-21.95f, -340f, -6.3375f);
        [SerializeField] float uniformScale = 184.2f;

        Transform _instance;

        void Awake() => ApplyFixedPlacement();

        [ContextMenu("Apply Fixed Placement")]
        public void ApplyFixedPlacement()
        {
            Transform instance = EnsureInstance();
            if (instance == null)
                return;

            instance.SetParent(transform, false);
            instance.localRotation = Quaternion.identity;
            instance.localScale = Vector3.one * uniformScale;
            instance.position = worldPosition;
        }

        Transform EnsureInstance()
        {
            if (_instance != null)
                return _instance;

            Transform existing = transform.Find(InstanceName);
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            if (alienSpherePrefab == null)
                return null;

            GameObject go = Instantiate(alienSpherePrefab, transform);
            go.name = InstanceName;
            _instance = go.transform;
            return _instance;
        }
    }
}
