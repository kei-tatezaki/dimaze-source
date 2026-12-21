/// <summary>
/// 戦闘用の数値（HP 上限・攻防・移動など）。<see cref="UnitStats"/> または <see cref="EnemyCombatVitality"/> が実装する。
/// </summary>
public interface IUnitCombatStats
{
    float MaxHp { get; }
    float Attack { get; }
    float Defense { get; }
    float MoveSpeed { get; }

    /// <summary>攻撃側の貫通力。相手の防御をこの値だけ無視する。装備由来。</summary>
    float Penetration { get; }

    float GetDamageAfterDefense(float incomingDamage);

    /// <summary>実効防御 = max(0, Defense - penetration) で軽減する。penetration=0 なら 1 引数版と同じ。</summary>
    float GetDamageAfterDefense(float incomingDamage, float penetration);

    void AddAttackBonus(float delta);
    void AddMaxHpBonus(float delta);
    void AddDefenseBonus(float delta);
    void AddMoveSpeedBonus(float delta);
}
