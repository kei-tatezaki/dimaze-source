using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 天井からこぼれる砂と小石。モジュールのプレハブに付けておく（実行時には足さない）。
    /// 主人公（AudioListener）がこの部屋にいる間、4〜13m 先の天井から P_CeilingDust（砂と小石＋CeilingDustFall＋音）を落とす。
    /// 間隔は 静か 16〜34 秒 ／ 緊張（GameBgmController.DungeonIntensity01 が高い）6〜14 秒。主人公の真上には落とさない。
    ///
    /// 2026-10-02: SSD 破損で失われたため、設計メモ（dungeon_ambience_0930.md）から作り直した版。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonCeilingDust : MonoBehaviour
    {
        [SerializeField] GameObject dustPrefab;
        [SerializeField] Vector2 quietInterval = new Vector2(16f, 34f);
        [SerializeField] Vector2 tenseInterval = new Vector2(6f, 14f);
        [SerializeField, Range(0f, 1f)] float tenseThreshold = 0.45f;
        [SerializeField] Vector2 distanceFromListener = new Vector2(4f, 13f);
        [SerializeField, Min(2f)] float maxCeilingHeight = 25f;

        readonly List<Bounds> _floors = new List<Bounds>(8);
        DungeonModule _module;
        float _next;
        static AudioListener s_listener;

        void Start()
        {
            _module = GetComponent<DungeonModule>();
            if (_module != null)
                _module.CollectFloorFootprints(_floors);
            ScheduleNext();
        }

        void Update()
        {
            if (dustPrefab == null || _floors.Count == 0 || Time.time < _next)
                return;
            ScheduleNext();

            if (s_listener == null || !s_listener.isActiveAndEnabled)
                s_listener = FindFirstObjectByType<AudioListener>();
            if (s_listener == null)
                return;
            Vector3 lp = s_listener.transform.position;
            if (!Inside(lp))
                return;

            for (int attempt = 0; attempt < 12; attempt++)
            {
                Bounds f = _floors[Random.Range(0, _floors.Count)];
                Vector3 p = new Vector3(Random.Range(f.min.x, f.max.x), f.max.y + 0.3f, Random.Range(f.min.z, f.max.z));
                Vector3 d = p - lp; d.y = 0f;
                float dist = d.magnitude;
                if (dist < distanceFromListener.x || dist > distanceFromListener.y)
                    continue;
                if (!Physics.Raycast(p, Vector3.up, out RaycastHit hit, maxCeilingHeight, ~0, QueryTriggerInteraction.Ignore))
                    continue; // 天井なし
                Instantiate(dustPrefab, hit.point - Vector3.up * 0.05f, Quaternion.identity);
                return;
            }
        }

        void ScheduleNext()
        {
            bool tense = GameBgmController.Instance != null && GameBgmController.Instance.DungeonIntensity01 >= tenseThreshold;
            Vector2 r = tense ? tenseInterval : quietInterval;
            _next = Time.time + Random.Range(r.x, r.y);
        }

        bool Inside(Vector3 p)
        {
            for (int i = 0; i < _floors.Count; i++)
            {
                Bounds b = _floors[i];
                if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z && p.y > b.min.y - 1f && p.y < b.max.y + 6f)
                    return true;
            }
            return false;
        }
    }
}
