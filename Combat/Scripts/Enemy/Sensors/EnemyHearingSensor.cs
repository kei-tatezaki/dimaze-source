using UnityEngine;

/// <summary>
/// <see cref="WorldCombatSound"/> から近くの戦闘音を聞き取る。
/// </summary>
[DisallowMultipleComponent]
public class EnemyHearingSensor : MonoBehaviour
{
    [SerializeField, Min(0.5f)] float hearingRangeMeters = 20f;
    [SerializeField, Min(0.05f)] float soundMemorySeconds = 2.5f;
    [SerializeField] Vector3 earWorldOffset = new Vector3(0f, 1.4f, 0f);

    public float HearingRangeMeters => hearingRangeMeters;

    public bool HeardRecentCombatSound(out Vector3 soundWorldPosition) =>
        HeardRecentCombatSound(out soundWorldPosition, out _);

    public bool HeardRecentCombatSound(out Vector3 soundWorldPosition, out Transform soundSource) =>
        WorldCombatSound.HasAudibleSoundAt(
            EarWorldPosition,
            hearingRangeMeters,
            soundMemorySeconds,
            out soundWorldPosition,
            out soundSource);

    public Vector3 EarWorldPosition => transform.position + earWorldOffset;
}
