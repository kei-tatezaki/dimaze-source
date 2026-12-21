/// <summary>
/// 宝物庫の松明が見分ける「魔法の種類」（2026-11-04）。属性ではなく、魔法そのもの（形）で見分ける。
/// 弾は撃った技の種類を覚えて飛ぶ（<see cref="PlayerSwordQiProjectile.vaultSpell"/>）。
/// </summary>
public enum VaultSpell
{
    None = 0,
    Fireball = 1,
    IceSpear = 2,
    Beam = 3,
}
