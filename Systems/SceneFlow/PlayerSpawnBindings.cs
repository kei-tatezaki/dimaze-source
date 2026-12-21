using UnityEngine;

/// <summary>
/// ダンジョンシーンに1つ置き、スポーン用 Transform をインスペクタで参照する。
/// <see cref="PlayerSpawnUtility.FindSpawnTransform"/> は「優先スポーン未登録時」にここの入口を先に使う。
/// 未設定ならここのボス部屋スポーンを使える。
/// </summary>
[DisallowMultipleComponent]
public class PlayerSpawnBindings : MonoBehaviour
{
    [Tooltip("初回・ボス撃破後の再スポーンなど。空なら PlayerSpawnPoint / 名前フォールバックへ進む。")]
    [SerializeField] Transform dungeonEntrySpawn;

    [Tooltip("ドア（F）入室時のテレポート先・優先スポーン登録に使う。")]
    [SerializeField] Transform bossRoomSpawn;

    public Transform DungeonEntrySpawn => dungeonEntrySpawn;
    public Transform BossRoomSpawn => bossRoomSpawn;
}
