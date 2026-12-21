using UnityEngine;



namespace DungeonGen

{

    /// <summary>

    /// 部屋／廊下 Prefab 内に手置きする敵スポーン候補。

    /// 生成後にモジュールごと weight 付きランダム抽選される。

    /// </summary>

    [DisallowMultipleComponent]

    public sealed class DungeonEnemySpawnPoint : MonoBehaviour

    {

        [SerializeField, Min(0)] int weight = 1;

        [SerializeField] bool excludeFromRandomPick;



        public int Weight => excludeFromRandomPick ? 0 : Mathf.Max(0, weight);



        public Vector3 WorldPosition => transform.position;



        public Quaternion WorldRotation => transform.rotation;



#if UNITY_EDITOR

        void OnDrawGizmos()

        {

            Gizmos.color = excludeFromRandomPick

                ? new Color(1f, 0.35f, 0.2f, 0.85f)

                : new Color(1f, 0.85f, 0.15f, 0.85f);

            Gizmos.DrawSphere(transform.position, 0.35f);

            Gizmos.DrawRay(transform.position, transform.forward * 0.8f);

        }

#endif

    }

}


