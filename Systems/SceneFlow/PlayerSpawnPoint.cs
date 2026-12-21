using UnityEngine;

/// <summary>
/// コンテンツシーンに置くプレイヤー出現点。<see cref="PersistentSceneLoadFlow"/> が最も priority の高い1つを使う。
/// 無い場合は名前が Hub_PlayerSpawn / Dungeon_PlayerSpawn / PlayerSpawn の Transform がフォールバック。
/// </summary>
public class PlayerSpawnPoint : MonoBehaviour
{
    [Tooltip("空でなければ lastSpawnId 等の名前解決に使う（例: GateFacility）")]
    [SerializeField] string spawnId;

    [Tooltip("複数あるとき、大きいほど優先")]
    public int priority;

    public string SpawnId => spawnId ?? string.Empty;

    public bool MatchesSpawnId(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        string trimmed = id.Trim();
        if (!string.IsNullOrEmpty(spawnId) && spawnId == trimmed)
            return true;

        return gameObject.name == trimmed;
    }
}
