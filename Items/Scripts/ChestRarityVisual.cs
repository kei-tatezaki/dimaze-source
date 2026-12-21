using System;
using UnityEngine;

/// <summary>
/// 宝箱の見た目をレア度で差し替える。
///
/// プレハブは 1 つだけにして、レア度はデータで持つ。
/// レア度ごとにプレハブを作ると、蓋アニメやドロップ表を直すたびに 5 箇所直す羽目になる。
///
/// 差し替えるのは 3 つ:
///   ・本体の材質（焼いたベースマップ。鉄 / 銀 / 金 の 3 系統）
///   ・輪郭線の材質（反転ハル。色だけ違う）
///   ・<see cref="WorldChestBeacon"/> の光と粒子の色
///
/// 材質は <c>DIMAZE > Art > Bake Chest Textures</c> が作る
/// <c>Items/Materials/M_Chest_*.mat</c> / <c>M_ChestOutline_*.mat</c>。
/// </summary>
[DisallowMultipleComponent]
[ExecuteAlways]
public sealed class ChestRarityVisual : MonoBehaviour
{
    [Serializable]
    public class Entry
    {
        public ItemRarity rarity = ItemRarity.Common;

        [Tooltip("本体。DIMAZE/Character（2階調セル）")]
        public Material body;

        [Tooltip("輪郭線。RogueAI/OutlineInvertedHull。マテリアルスロットの 2 番目に入る")]
        public Material outline;
    }

    [Header("レア度ごとの材質")]
    [SerializeField] Entry[] entries = Array.Empty<Entry>();

    [Header("塗る対象")]
    [Tooltip("未設定なら、名前に chest_ を含む MeshRenderer を子から拾う")]
    [SerializeField] MeshRenderer[] shellRenderers = Array.Empty<MeshRenderer>();

    [Header("プレビュー")]
    [Tooltip("エディタでこの値を変えると、Play せずに見た目が切り替わる")]
    [SerializeField] ItemRarity previewRarity = ItemRarity.Common;

    WorldChestBeacon _beacon;

    public ItemRarity Rarity { get; private set; } = ItemRarity.Common;

    void Awake() => ResolveRenderers();

    void OnValidate()
    {
        ResolveRenderers();
        ApplyRarity(previewRarity);
    }

    void ResolveRenderers()
    {
        if (shellRenderers != null && shellRenderers.Length > 0 && shellRenderers[0] != null)
            return;

        var found = new System.Collections.Generic.List<MeshRenderer>(2);
        foreach (MeshRenderer r in GetComponentsInChildren<MeshRenderer>(true))
        {
            if (r == null || r.gameObject == gameObject)
                continue;
            if (r.gameObject.name.Contains("chest_"))
                found.Add(r);
        }

        shellRenderers = found.ToArray();
    }

    /// <summary>レア度を当てる。見つからないレア度は表の先頭で代用する。</summary>
    public void ApplyRarity(ItemRarity rarity)
    {
        Rarity = ChestRarityRules.Clamp(rarity);
        previewRarity = Rarity;

        Entry entry = FindEntry(Rarity);
        if (entry == null || entry.body == null)
            return;

        Material[] slots = entry.outline != null
            ? new[] { entry.body, entry.outline }
            : new[] { entry.body };

        if (shellRenderers != null)
        {
            for (int i = 0; i < shellRenderers.Length; i++)
            {
                if (shellRenderers[i] == null)
                    continue;

                // 既に同じものが入っているなら書かない。
                // sharedMaterials は代入するだけでシーンが「変更あり」になるので、
                // OnValidate から毎回書くとシーンを開いただけで差分が出る
                if (SameMaterials(shellRenderers[i].sharedMaterials, slots))
                    continue;

                shellRenderers[i].sharedMaterials = slots;
            }
        }

        if (_beacon == null)
            _beacon = GetComponent<WorldChestBeacon>();

        if (_beacon != null)
            _beacon.ApplyRarityTint(
                ChestRarityRules.GetAccentColor(Rarity),
                ChestRarityRules.GetBeaconStrength(Rarity));
    }

    /// <summary>宝箱の本体を見せる・隠す。素材箱（別の形の木箱を被せる）で隠すのに使う。</summary>
    public void SetShellVisible(bool visible)
    {
        ResolveRenderers();
        if (shellRenderers == null)
            return;
        for (int i = 0; i < shellRenderers.Length; i++)
            if (shellRenderers[i] != null)
                shellRenderers[i].enabled = visible;
    }

    static bool SameMaterials(Material[] a, Material[] b)
    {
        if (a == null || b == null || a.Length != b.Length)
            return false;

        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i])
                return false;

        return true;
    }

    Entry FindEntry(ItemRarity rarity)
    {
        if (entries == null || entries.Length == 0)
            return null;

        for (int i = 0; i < entries.Length; i++)
            if (entries[i] != null && entries[i].rarity == rarity)
                return entries[i];

        return entries[0];
    }
}
