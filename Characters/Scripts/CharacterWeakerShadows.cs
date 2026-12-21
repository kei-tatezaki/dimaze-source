using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 子の <see cref="Renderer"/> に対し、キャラへのリアルタイムシャドウ（影マップの受光）を弱める。
/// ネストしたプレハブのメッシュは生成が遅れることがあるため、数フレームにわたり再適用する。
/// 顔のくぼみの暗さの多くは URP の SSAO 側のことがあるため、併せて <see cref="PC_Renderer"/> の SSAOを弱める／オフにするのが効果的。
/// </summary>
[DisallowMultipleComponent]
public class CharacterWeakerShadows : MonoBehaviour
{
    [Tooltip("オフにすると、他オブジェクトからのリアルタイム影をメッシュが受け取らない。")]
    [SerializeField] bool receiveRealtimeShadows = false;

    [Tooltip("このルートから何階層まで辿るか。0＝無制限。")]
    [SerializeField, Min(0)] int maxDepth = 0;

    [SerializeField] ShadowCastingMode shadowCastingMode = ShadowCastingMode.On;

    [Tooltip("子プレハブの Renderer が後から現れる場合に備え、最初の N フレームで毎回再適用する。")]
    [SerializeField, Min(0)] int reapplyFramesAfterEnable = 12;

    Coroutine reapplyRoutine;

    void OnEnable()
    {
        Apply();
        if (reapplyFramesAfterEnable > 0)
        {
            if (reapplyRoutine != null)
                StopCoroutine(reapplyRoutine);
            reapplyRoutine = StartCoroutine(CoReapplyForFrames(reapplyFramesAfterEnable));
        }
    }

    void OnDisable()
    {
        if (reapplyRoutine != null)
        {
            StopCoroutine(reapplyRoutine);
            reapplyRoutine = null;
        }
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (Application.isPlaying && isActiveAndEnabled)
            Apply();
    }
#endif

    IEnumerator CoReapplyForFrames(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            yield return null;
            Apply();
        }
        reapplyRoutine = null;
    }

    public void Apply()
    {
        if (maxDepth <= 0)
        {
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                ApplyOne(r);
            return;
        }

        ApplyRecursive(transform, 0);
    }

    void ApplyRecursive(Transform t, int depth)
    {
        if (t.TryGetComponent(out Renderer r))
            ApplyOne(r);
        if (depth >= maxDepth)
            return;
        for (int i = 0; i < t.childCount; i++)
            ApplyRecursive(t.GetChild(i), depth + 1);
    }

    void ApplyOne(Renderer r)
    {
        if (r == null)
            return;
        r.receiveShadows = receiveRealtimeShadows;
        r.shadowCastingMode = shadowCastingMode;
    }
}
