using UnityEngine;

/// <summary>
/// 最初の部屋の閉じ込め（<see cref="DungeonGen.FirstRoomLockdown"/>）で使う見た目と音。
/// Resources/FirstRoomLockConfig に 1 つ置く。無くても動く（板は代わりの形・音なし）。
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/Dungeon/First Room Lock Config", fileName = "FirstRoomLockConfig")]
public sealed class FirstRoomLockConfig : ScriptableObject
{
    public const string ResourcePath = "FirstRoomLockConfig";

    [Tooltip("踏むスイッチの見た目（罠の踏み板 Trap_PressurePlate を流用。罠の動きは外して使う）。")]
    public GameObject platePrefab;
    [Tooltip("スイッチを踏んだ音。")]
    public AudioClip plateClick;
    [Tooltip("格子が落ちきった音（扉ごとに鳴る）。")]
    public AudioClip gateSlam;
    [Tooltip("格子が上がる音。")]
    public AudioClip gateOpen;
    [Tooltip("全部倒して開くときの音。")]
    public AudioClip clearChime;

    static FirstRoomLockConfig s_cached;
    static bool s_loaded;

    public static FirstRoomLockConfig Load()
    {
        if (!s_loaded)
        {
            s_cached = Resources.Load<FirstRoomLockConfig>(ResourcePath);
            s_loaded = true;
        }
        return s_cached;
    }
}
