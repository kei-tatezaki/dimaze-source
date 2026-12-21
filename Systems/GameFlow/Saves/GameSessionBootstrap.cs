using UnityEngine;

/// <summary>
/// Persistent 起動時に <see cref="GameSessionState"/> を確保する。
/// BootIntent の反映は <see cref="PersistentSceneLoadFlow"/> が行う。
/// </summary>
[DefaultExecutionOrder(-434)]
public class GameSessionBootstrap : MonoBehaviour
{
    void Awake()
    {
        GameSessionState.EnsureExists();
    }

    // 終了・背面化での保存はしない（2026-09-16）。
    // セーブは層・拠点に入ったときだけ（GameSessionState.SaveCheckpoint）。
}
