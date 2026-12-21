using UnityEngine;

/// <summary>
/// 層上昇演出の「石の塔」を組む部品。ダンジョンと同じ石材のメッシュと、
/// 演出専用のライティング（<c>DIMAZE/LayerAscentKitLit</c>）を当てたマテリアル。
/// <para>Resources/LayerAscent/LayerAscentKit に置く。無ければ従来の岩の塔に戻る。</para>
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/Layer Ascent Kit", fileName = "LayerAscentKit")]
public sealed class LayerAscentKit : ScriptableObject
{
    [Header("メッシュ（ダンジョンの部品）")]
    [Tooltip("壁 1 枚。幅 2.04m・高さ 4m・底が原点、+Z が表。")]
    public Mesh wallMesh;
    [Tooltip("柱。高さ 4m・底が原点。")]
    public Mesh pillarMesh;
    [Tooltip("壁掛けの松明。")]
    public Mesh torchMesh;
    [Tooltip("床タイル（4m 四方）。各層の張り出し（庇）に使う。")]
    public Mesh ledgeMesh;

    [Header("マテリアル（LayerAscentKitLit）")]
    public Material wallMaterial;
    [Tooltip("ボス層の壁。苔むした別の石で、ほかの層と見分けが付くようにする。")]
    public Material bossWallMaterial;
    [Tooltip("層ごとに混ぜる別の石壁（ボス層以外）。全層が同じ模様だと上の層ほどコピーに見える。")]
    public Material[] wallVariantMaterials;
    public Material pillarMaterial;
    public Material torchMaterial;
    public Material ledgeMaterial;

    [Header("塔の足元（浮島）")]
    [Tooltip("足元の広場の石畳。")]
    public Material groundMaterial;
    [Tooltip("浮島の岩肌と岩塊。")]
    public Material rockMaterial;
    [Tooltip("広場の篝火の台（スタート部屋の火鉢 SR_Brazier）。")]
    public Mesh brazierMesh;
    public Material brazierMaterial;
    [Tooltip("岩塊に使うメッシュ（1m 前後の割れた石）。")]
    public Mesh[] boulderMeshes;

    [Header("外の景色")]
    [Tooltip("壁の裂け目から見える外の世界（M_CrackOutside）。塔の周りの空はこれと同じ世界にする。"
             + "ダンジョンの中から見えていた景色の中を昇るので、ここを変えると物語の地続きが切れる。")]
    public Material outsideSkyMaterial;

    [Header("炎・窓（LayerAscentKitFlame）")]
    public Material flameMaterial;
    public Material windowMaterial;
}
