using UnityEngine;

/// <summary>
/// 敵ごとの弱点の表（2026-11-18 夜）。どの AI を持っているかで決める。
/// ・属性の鎧の敵: 鎧が弱点を決める（二重に付けない）／ゴロツキ: 「殻が割れたら会心」なので弱点なし
/// ・魔法使い: 炎を使うなら氷、氷だけなら炎／ウォッチャー・バンジャ: 草／ボス（マジャク）: 氷／クモ: 炎
/// </summary>
public static class EnemyWeaknessRules
{
    /// <summary>false で全部の弱点を止める。</summary>
    public static bool Enabled = true;

    /// <summary>この敵の弱点。None = 弱点なし。</summary>
    public static ElementMask Resolve(GameObject enemyRoot)
    {
        if (enemyRoot == null)
            return ElementMask.None;

        if (Has<EnemyElementArmor>(enemyRoot))
            return ElementMask.None;
        if (Has<GorotsukiCombatAI>(enemyRoot) || Has<GorotsukiShellPlates>(enemyRoot))
            return ElementMask.None;

        if (Has<WizardCombatAI>(enemyRoot))
            return WizardWeakness(enemyRoot);
        if (Has<BeholderWatcherAI>(enemyRoot) || Has<BanjaCombatAI>(enemyRoot))
            return ElementMask.Grass;
        if (Has<MajakCombatSkills>(enemyRoot))
            return ElementMask.Ice;
        if (IsSpider(enemyRoot))
            return ElementMask.Fire;
        return ElementMask.None;
    }

    /// <summary>必要なら <see cref="EnemyElementWeakness"/> を付ける（Health の Awake から）。</summary>
    public static void EnsureOn(Health health)
    {
        if (!Application.isPlaying || health == null)
            return;
        if (health.CompareTag("Player") || health.GetComponentInParent<CompanionPartyMemberTag>() != null)
            return;
        if (health.GetComponent<EnemyElementWeakness>() != null)
            return;
        // 壺・宝箱・かかしなどに付けないよう、表に載る AI を持つ敵だけ
        if (!HasAnyKnownAi(health.gameObject))
            return;
        health.gameObject.AddComponent<EnemyElementWeakness>().MarkPending();
    }

    /// <summary>UI 用。鎧なら鎧の弱点、そうでなければ <see cref="EnemyElementWeakness"/>、無ければ None。</summary>
    public static ElementMask WeaknessOf(Health health)
    {
        if (health == null)
            return ElementMask.None;
        EnemyElementArmor armor = health.GetComponentInParent<EnemyElementArmor>();
        if (armor == null)
            armor = health.GetComponentInChildren<EnemyElementArmor>(true);
        if (armor != null)
            return EnemyElementArmor.MaskOf(EnemyElementArmor.WeaknessOf(armor.Element));
        EnemyElementWeakness w = health.GetComponent<EnemyElementWeakness>();
        return w != null && Enabled ? w.Weakness : ElementMask.None;
    }

    static bool HasAnyKnownAi(GameObject go) =>
        Has<EnemyElementArmor>(go) || Has<GorotsukiCombatAI>(go) || Has<GorotsukiShellPlates>(go)
        || Has<WizardCombatAI>(go) || Has<BeholderWatcherAI>(go) || Has<BanjaCombatAI>(go)
        || Has<MajakCombatSkills>(go) || IsSpider(go);

    static bool Has<T>(GameObject go) where T : Component =>
        go.GetComponentInParent<T>(true) != null || go.GetComponentInChildren<T>(true) != null;

    static bool IsSpider(GameObject go) =>
        go.name.IndexOf("Spider", System.StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>技の名前で決める（炎を使う → 氷／氷だけ → 炎）。技は子オブジェクトに付いている。</summary>
    static ElementMask WizardWeakness(GameObject go)
    {
        WizardAttackBase[] attacks = go.GetComponentsInChildren<WizardAttackBase>(true);
        bool fire = false, ice = false;
        for (int i = 0; i < attacks.Length; i++)
        {
            if (attacks[i] == null)
                continue;
            string n = attacks[i].name;
            if (n.IndexOf("Fire", System.StringComparison.OrdinalIgnoreCase) >= 0) fire = true;
            if (n.IndexOf("Ice", System.StringComparison.OrdinalIgnoreCase) >= 0) ice = true;
        }
        if (fire) return ElementMask.Ice;
        if (ice) return ElementMask.Fire;
        return ElementMask.None;
    }
}
