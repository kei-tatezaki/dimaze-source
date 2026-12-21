using UnityEngine;

/// <summary>
/// 装備武器専用アウトライン（Rendering Layer 3 + 専用 Outline エントリ）。
/// プレイヤー本体の Outline 設定とは別エントリを使い、width の干渉を防ぐ。
/// </summary>
[DisallowMultipleComponent]
public sealed class WeaponCharacterOutline : CharacterMeshOutline
{
    const uint WeaponOutlineRenderingLayerMask = 4u;

    protected override int OutlineEntryIndex => 1;

    protected override uint ActiveRendererLayerMask =>
        DefaultRenderingLayerMask | WeaponOutlineRenderingLayerMask;

    protected override bool ManagesSharedOutlineStyle => true;

    /// <summary>
    /// 武器ルートへ <see cref="WeaponCharacterOutline"/> を付けて反映する。
    /// <paramref name="rarity"/> を渡すとレア度色で縁取る（Common はやや暗い灰色）。
    ///
    /// 注意: 色と太さはエントリ[1]の共有設定なので、この縁取りを使うオブジェクトが
    /// 同時に複数あると最後に Refresh した方の色になる。現状の利用者は
    /// プレイヤーの装備武器と仲間NPCの装備武器だけで、仲間は既定で武器を持たない。
    /// 仲間にも武器を持たせるなら、敵と同じ <see cref="EnemyRarityOutline"/>（レア度別エントリ）
    /// へ移すか、専用エントリを追加すること。
    /// </summary>
    public static WeaponCharacterOutline EnsureOnWeapon(
        GameObject weaponRoot,
        ItemRarity rarity = ItemRarity.Common)
    {
        if (weaponRoot == null)
            return null;

        WeaponCharacterOutline outline = weaponRoot.GetComponent<WeaponCharacterOutline>();
        if (outline == null)
            outline = weaponRoot.AddComponent<WeaponCharacterOutline>();

        outline.outlineWidth = 1f;
        outline.outlineColor = ItemRarityPalette.GetAccentColor(rarity);

        outline.Refresh();
        return outline;
    }

    protected override bool ShouldIncludeRenderer(Renderer renderer)
    {
        if (!base.ShouldIncludeRenderer(renderer))
            return false;

        if (!renderer.gameObject.activeInHierarchy)
            return false;

        string objectName = renderer.gameObject.name ?? string.Empty;
        if (objectName.IndexOf("Trail", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return false;
        if (objectName.IndexOf("Ghost", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return false;

        if (renderer is MeshRenderer meshRenderer)
        {
            MeshFilter meshFilter = meshRenderer.GetComponent<MeshFilter>();
            if (meshFilter == null || meshFilter.sharedMesh == null)
                return false;
        }

        return true;
    }
}
