using UnityEngine;

/// <summary>
/// 体のタイプと高さの判定（2026-11-06 本人と決めたルール。設計: claude.ai の Project の design/ラン構成_奪った魔法を軸に_設計.md §1.2〜§1.3）。
/// <para>
/// ・効かないかどうかは「体のタイプ」で決まる。魔法を使えるだけでは守られない（業火のウィザードは炎タイプではない）<br/>
/// ・炎タイプの体: 炎の鎧の敵（<see cref="EnemyElementArmor"/> の Element が Fire）／焔晶石のバフ中のプレイヤー<br/>
/// ・浮いている体（低・中）: ウィザード・見張り。地面の炎は効かない
/// </para>
/// </summary>
public static class ElementTypeRules
{
    /// <summary>体が炎タイプか。試作では鎧が割れていても炎タイプのまま扱う（割れた後どうするかは未決）。</summary>
    public static bool IsFireBody(Health h)
    {
        if (h == null) return false;
        if (h.transform.root.CompareTag("Player"))
        {
            var buff = PlayerElementBuffController.FindOn(h.transform);
            return buff != null && buff.IsActive(ElementKind.Fire);
        }
        var armor = h.GetComponentInParent<EnemyElementArmor>();
        return armor != null && armor.Element == ArmorElement.Fire;
    }

    /// <summary>浮いている体か（高さの段階で「低」以上）。地面の炎が効かない。</summary>
    public static bool IsAirborne(Health h)
    {
        if (h == null) return false;
        return h.GetComponentInParent<WizardCombatAI>() != null
            || h.GetComponentInParent<BeholderWatcherAI>() != null;
    }

    /// <summary>地面の炎（燃える床）がこの体を焼くか。</summary>
    public static bool GroundFireBurns(Health h) => h != null && !h.IsDead && !IsFireBody(h) && !IsAirborne(h);
}

/// <summary>
/// プレイヤーが炎タイプ（焔晶石のバフ中）の間、炎の攻撃を受け付けない（2026-11-06）。
/// 炎の属性が付いたダメージ（燃える床・炎の属性の技）と、炎の突進の体当たりを弾く。
/// <para>未対応: 敵の火球（ダメージに炎の属性が付いていない）。必要なら敵の火球にも ElementMask.Fire を付ける。</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerFireTypeGuard : MonoBehaviour, IDamageIntakeGuard
{
    PlayerElementBuffController _buff;

    public bool ShouldBlockDamage(float amount, in DamageHitContext context)
    {
        if (_buff == null) _buff = PlayerElementBuffController.FindOn(transform);
        if (_buff == null || !_buff.IsActive(ElementKind.Fire)) return false;
        if ((context.Elements & ElementMask.Fire) != 0) return true;
        Transform src = context.DamageSource;
        if (src != null)
        {
            var rush = src.GetComponentInParent<EnemyTelegraphedSpinCharge>();
            if (rush != null && rush.RushElementKind == RushElement.Fire) return true;
        }
        return false;
    }

    public void OnDamageBlocked(float amount, in DamageHitContext context) { }
}
