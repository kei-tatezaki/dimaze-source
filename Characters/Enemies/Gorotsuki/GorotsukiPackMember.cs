using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 子ゴロツキの群れ。部屋の親分（普通のゴロツキ）の周りに固まって出て、
/// 親分か近くの仲間が戦い始めたら、群れごと一斉に向かってくる。
/// 本人（2026-11-06）「子ごろつきがごろつきから離れ過ぎてて、全然気持ちよく倒せない」
/// </summary>
[DisallowMultipleComponent]
public sealed class GorotsukiPackMember : MonoBehaviour
{
    static readonly List<GorotsukiPackMember> s_live = new List<GorotsukiPackMember>();

    [Tooltip("仲間が戦い始めたのを感じ取る距離（m）")]
    [SerializeField, Min(1f)] float alertRadius = 9f;

    [Tooltip("出現のとき、親分から離れる最大の距離の目安（m）。スポーンの側が使う")]
    [SerializeField, Min(1f)] float clusterRadius = 5f;

    GorotsukiCombatAI _ai;
    GorotsukiCombatAI _leader;
    float _nextCheck;

    public float ClusterRadius => clusterRadius;
    public GorotsukiCombatAI Leader => _leader;

    public void SetLeader(GorotsukiCombatAI leader) => _leader = leader;

    void Awake() => _ai = GetComponent<GorotsukiCombatAI>();
    void OnEnable() => s_live.Add(this);
    void OnDisable() => s_live.Remove(this);

    void Update()
    {
        if (_ai == null || _ai.IsEngagedWithPlayer || Time.time < _nextCheck)
            return;
        _nextCheck = Time.time + 0.2f + Random.value * 0.1f;

        if (_leader != null && _leader.isActiveAndEnabled && _leader.IsEngagedWithPlayer
            && (_leader.transform.position - transform.position).sqrMagnitude <= alertRadius * alertRadius * 4f)
        {
            _ai.EngageFromPack();
            return;
        }

        float sq = alertRadius * alertRadius;
        Vector3 me = transform.position;
        for (int i = 0; i < s_live.Count; i++)
        {
            GorotsukiPackMember o = s_live[i];
            if (o == null || o == this || o._ai == null || !o._ai.IsEngagedWithPlayer)
                continue;
            if ((o.transform.position - me).sqrMagnitude > sq)
                continue;
            _ai.EngageFromPack();
            return;
        }
    }
}
