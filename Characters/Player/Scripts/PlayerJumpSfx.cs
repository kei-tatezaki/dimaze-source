using UnityEngine;

/// <summary>ジャンプと着地の音（2026-11-09）。Resources/MagicStake/PlayerJumpSfx に 1 つ置く。</summary>
[CreateAssetMenu(fileName = "PlayerJumpSfx", menuName = "DIMAZE/Player Jump Sfx")]
public sealed class PlayerJumpSfx : ScriptableObject
{
    public AudioClip jumpClip;
    [Range(0f, 1.5f)] public float jumpVolume = 0.55f;
    public AudioClip landClip;
    [Range(0f, 1.5f)] public float landVolume = 0.8f;
}
