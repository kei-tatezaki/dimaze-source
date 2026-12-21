using UnityEngine;

/// <summary>
/// 床の種類ごとの足音の重ね方。主人公も敵も同じものを使う。
/// 1 歩 = その体の足音（踏みしめ）＋ 床の音（草なら草を踏む音、水なら水しぶき）。
/// 草・水の上では踏みしめを小さくして、床の音を主役にする。
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/Audio/Footstep Surface Bank", fileName = "FootstepSurfaces")]
public sealed class FootstepSurfaceBank : ScriptableObject
{
    [System.Serializable]
    public sealed class Surface
    {
        [Tooltip("踏みしめ（体の足音）の音量の倍率")]
        [Range(0f, 1.5f)] public float baseVolume = 1f;
        [Tooltip("上に重ねる床の音（空なら重ねない）")]
        public AudioClip[] overlayClips;
        [Range(0f, 1.5f)] public float overlayVolume = 1f;
    }

    public Surface stone = new Surface { baseVolume = 1f };
    public Surface grass = new Surface { baseVolume = 0.4f, overlayVolume = 0.9f };
    public Surface water = new Surface { baseVolume = 0.3f, overlayVolume = 1f };

    public Surface Get(FootstepSurfaceKind kind)
    {
        switch (kind)
        {
            case FootstepSurfaceKind.Grass: return grass;
            case FootstepSurfaceKind.Water: return water;
            default: return stone;
        }
    }
}
