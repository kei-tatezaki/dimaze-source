using UnityEngine;

/// <summary>
/// 種別から <see cref="PlayerStatusAilmentDefinition"/> を引く一覧。
/// </summary>
[CreateAssetMenu(fileName = "PlayerStatusAilmentCatalog", menuName = "Combat/Player Status Ailment Catalog")]
public class PlayerStatusAilmentCatalog : ScriptableObject
{
    [SerializeField] PlayerStatusAilmentDefinition burn;
    [SerializeField] PlayerStatusAilmentDefinition poison;

    public PlayerStatusAilmentDefinition Resolve(PlayerStatusAilmentKind kind)
    {
        return kind switch
        {
            PlayerStatusAilmentKind.Burn => burn,
            PlayerStatusAilmentKind.Poison => poison,
            _ => null,
        };
    }
}
