using UnityEngine;

/// <summary>
/// 「この判定・弾・魔法陣は、どのキャラクターのものか」を決める唯一の場所（2026-10-16）。
///
/// <b>敵に対して <c>transform.root</c> を使わないこと。</b>
/// 敵は部屋やダンジョンの親（LayerEnemies_0 など）の下に置かれるので、root は「敵を何体も抱えた入れ物」になる。
/// そこから探すと、1 体のつもりで部屋じゅうの敵に効いてしまう（吸収で全員が反応した不具合）。
///
///   敵        … EnemyCombatVitality（なければプレイヤー以外の Health）が付いた所 = 敵 1 体の本体
///   それ以外  … transform.root（プレイヤーはシーンの一番上にいる）
/// </summary>
public static class CombatRoot
{
    /// <summary>キャラクターの本体。敵なら敵 1 体、それ以外は transform.root。</summary>
    public static Transform Of(Transform t)
    {
        if (t == null)
            return null;
        Transform enemy = EnemyBodyOrNull(t);
        return enemy != null ? enemy : t.root;
    }

    /// <summary>敵 1 体の本体。敵の一部でなければ null。</summary>
    public static Transform EnemyBodyOrNull(Transform t)
    {
        if (t == null)
            return null;
        // ?? は使わない（エディタの「偽の null」で親を探しに行かなくなる）。GetComponentInParent は自分も含む。
        EnemyCombatVitality vitality = t.GetComponentInParent<EnemyCombatVitality>(true);
        if (vitality != null)
            return vitality.transform;
        Health health = t.GetComponentInParent<Health>(true);
        if (health != null && !health.CompareTag("Player"))
            return health.transform;
        return null;
    }

    /// <summary>敵を 2 体以上抱えた入れ物（部屋・ダンジョンの親）か。キャラクター扱いしてはいけない。</summary>
    public static bool IsContainerOfEnemies(Transform t)
    {
        if (t == null || t.GetComponent<EnemyCombatVitality>() != null)
            return false;
        return t.GetComponentsInChildren<EnemyCombatVitality>(true).Length > 1;
    }

    /// <summary>2 つが同じキャラクターのものか（自分の判定を拾わない、などに使う）。</summary>
    public static bool Same(Transform a, Transform b)
    {
        if (a == null || b == null)
            return false;
        return Of(a) == Of(b);
    }
}
