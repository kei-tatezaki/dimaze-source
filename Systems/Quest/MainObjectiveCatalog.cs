using UnityEngine;

/// <summary>
/// どの場面でどの並びを使うか。<c>Resources/MainObjectiveCatalog</c> に 1 つ置く。
/// 無い・欄が空のときは <see cref="MainObjectives"/> のコード既定値を使う。
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/目標/メイン目標の一覧", fileName = "MainObjectiveCatalog")]
public sealed class MainObjectiveCatalog : ScriptableObject
{
    public const string ResourcePath = "MainObjectiveCatalog";

    [Tooltip("普通の層。")]
    public ObjectiveProfile normalFloor;

    [Tooltip("ボスの層（DungeonBossFloorRule.IsBossDepth）。")]
    public ObjectiveProfile bossFloor;

    [Tooltip("拠点。")]
    public ObjectiveProfile hub;

    [Tooltip("ドレインホールを拾う（球が置かれている層だけ。層の目標より先に出る）。")]
    public ObjectiveProfile drainHole;

    [Tooltip("野外の層（FieldLayerRule.IsFieldDepth）。空ならコードの既定値（集落の主を倒せ → ゲートへ進め）。")]
    public ObjectiveProfile fieldFloor;
}
