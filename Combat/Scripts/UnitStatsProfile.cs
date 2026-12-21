using UnityEngine;

/// <summary>
/// 種別ごとの基準ステータス。
///
/// **レベルは廃止済み。** 以前は Lv で倍率を掛けていたが、
/// プレイヤー・敵・仲間のどこにもレベルが無くなったので、ここの値がそのまま実効値になる。
/// 強さを変えたいときはこの数値を直接いじること。
/// </summary>
[CreateAssetMenu(menuName = "Combat/Unit Stats Profile", fileName = "UnitStatsProfile")]
public class UnitStatsProfile : ScriptableObject
{
    [Header("基準ステータス")]
    [SerializeField, Min(1f)] float baseMaxHp = 100f;
    [SerializeField] float baseAttack = 10f;
    [SerializeField] float baseDefense = 0f;
    [SerializeField, Min(0f)] float baseMoveSpeed = 4f;
    [SerializeField, Min(1f)] float baseMaxStamina = 100f;

    public float BaseMaxHp => baseMaxHp;
    public float BaseAttack => baseAttack;
    public float BaseDefense => baseDefense;
    public float BaseMoveSpeed => baseMoveSpeed;
    public float BaseMaxStamina => baseMaxStamina;
}
