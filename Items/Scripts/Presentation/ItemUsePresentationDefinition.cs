using System;
using UnityEngine;

[Serializable]
public class ItemUsePresentationCue
{
    public enum CueKind
    {
        SpawnAttachedVfx,
        SpawnWorldVfx,
        Wait,
        PlaySfx,
        ScreenFadeOut,
        /// <summary>詠唱プレハブを出し、ItemUseCastPresentation の完走まで待つ。</summary>
        PlayCastPrefab,
    }

    public enum AnchorKind
    {
        UserRoot,
        UserFacingOffset,
        WorldAtUser,
    }

    [Min(0f)] public float delay;
    public CueKind kind = CueKind.SpawnAttachedVfx;
    public AnchorKind anchor = AnchorKind.UserRoot;
    public Vector3 localOffset;
    public Vector3 localEuler;
    [Tooltip("Wait 秒数 / VFX 寿命")]
    [Min(0f)] public float duration = 1.5f;
    public GameObject prefab;

    [Header("PlaySfx")]
    public AudioClip sfxClip;
    public AudioClip[] sfxClipVariants;
    [Range(0f, 1f)] public float sfxVolume = 0.85f;
    [Range(0.85f, 1.15f)] public float sfxPitchMin = 0.95f;
    [Range(0.85f, 1.15f)] public float sfxPitchMax = 1.05f;
}

[Serializable]
public class ItemUsePresentationStep
{
    [Tooltip("ステップ開始前の待ち（秒）")]
    [Min(0f)] public float delayBeforeStep;
    public ItemUsePresentationCue[] cues = Array.Empty<ItemUsePresentationCue>();
}

/// <summary>
/// アイテム使用演出の定義。VFX 直刺しは ItemData ではなくここに集約する。
/// </summary>
[CreateAssetMenu(fileName = "Presentation_", menuName = "Items/Use Presentation")]
public sealed class ItemUsePresentationDefinition : ScriptableObject
{
    [SerializeField] ItemUsePresentationStep[] steps = Array.Empty<ItemUsePresentationStep>();

    public ItemUsePresentationStep[] Steps => steps != null ? steps : Array.Empty<ItemUsePresentationStep>();
}
