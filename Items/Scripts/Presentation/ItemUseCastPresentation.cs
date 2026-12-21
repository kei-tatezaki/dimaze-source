using System;
using System.Collections;
using TMPro;
using UnityEngine;

/// <summary>
/// スクロール詠唱プレハブの根。Animator / VFX Graph / Particle の長さはプレハブ側で作り、
/// 完走は Animation Event の <see cref="NotifyPresentationComplete"/> か durationSeconds で通知する。
/// </summary>
[DisallowMultipleComponent]
public sealed class ItemUseCastPresentation : MonoBehaviour
{
    [Tooltip("Animation Event 未設定時のフォールバック秒数。プレハブの演出長に合わせる")]
    [Min(0.05f)]
    [SerializeField] float durationSeconds = 3f;

    [Header("Animator（任意）")]
    [SerializeField] Animator animator;
    [SerializeField] int animatorLayer;
    [SerializeField] string animatorStateName;

    [Header("Screen Banner")]
    [SerializeField] bool useScreenBanner = true;
    [Tooltip("空なら GameStrings scroll.return_home.casting.body")]
    [SerializeField] string bannerBody;
    [SerializeField] bool hideWorldTextOnCast = true;
    [Tooltip("魔法陣 VFX 内の Rune 系パーティクル（大きな Return 文字）を非表示")]
    [SerializeField] bool hideFloatingRuneVfx = true;
    [SerializeField] float magicCircleScale = 1.15f;
    [Min(0f)] [SerializeField] float releaseVisualDelaySeconds = 0.12f;

    bool _signaledComplete;
    bool _bannerShown;

    public float DurationSeconds => Mathf.Max(0.05f, durationSeconds);

    /// <summary>Animation Event / Timeline Signal から呼ぶ。</summary>
    public void NotifyPresentationComplete() => _signaledComplete = true;

    void OnEnable()
    {
        AlignMagicCircleToGround();
        ApplyMagicCircleScale();

        if (hideWorldTextOnCast)
            HideWorldTextMeshes();

        if (hideFloatingRuneVfx)
            HideFloatingRuneObjects();

        EnsureVfxPlaying();

        if (!useScreenBanner)
            return;

        string body = string.IsNullOrWhiteSpace(bannerBody)
            ? GameStrings.Get("scroll.return_home.casting.body")
            : bannerBody.Trim();
        ItemUseCastBannerUI.Show(body);
        _bannerShown = true;
    }

    void OnDisable()
    {
        if (_bannerShown)
        {
            ItemUseCastBannerUI.Hide();
            _bannerShown = false;
        }
    }

    public IEnumerator CoWaitUntilComplete(Func<bool> isCancelled)
    {
        if (_signaledComplete)
        {
            yield return CoReleaseVisuals(isCancelled);
            yield break;
        }

        if (TryGetAnimatorWait(out float animatorTimeout))
        {
            float endAt = Time.time + animatorTimeout;
            int stateHash = Animator.StringToHash(animatorStateName);
            while (Time.time < endAt)
            {
                if (_signaledComplete || isCancelled())
                {
                    yield return CoReleaseVisuals(isCancelled);
                    yield break;
                }

                if (animator.isActiveAndEnabled)
                {
                    AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(animatorLayer);
                    if (info.shortNameHash == stateHash && info.normalizedTime >= 0.99f)
                    {
                        yield return CoReleaseVisuals(isCancelled);
                        yield break;
                    }
                }

                yield return null;
            }

            yield return CoReleaseVisuals(isCancelled);
            yield break;
        }

        float fallbackEndAt = Time.time + DurationSeconds;
        while (Time.time < fallbackEndAt)
        {
            if (_signaledComplete || isCancelled())
            {
                yield return CoReleaseVisuals(isCancelled);
                yield break;
            }

            yield return null;
        }

        yield return CoReleaseVisuals(isCancelled);
    }

    public void FinishPresentationImmediate()
    {
        StopParticleVisuals();
        DisableAllRenderers();
        if (_bannerShown)
        {
            ItemUseCastBannerUI.Hide();
            _bannerShown = false;
        }

        gameObject.SetActive(false);
    }

    IEnumerator CoReleaseVisuals(Func<bool> isCancelled)
    {
        StopParticleVisuals();
        if (_bannerShown)
        {
            ItemUseCastBannerUI.Hide();
            _bannerShown = false;
        }

        if (releaseVisualDelaySeconds <= 0f)
            yield break;

        float endAt = Time.time + releaseVisualDelaySeconds;
        while (Time.time < endAt)
        {
            if (isCancelled != null && isCancelled())
                yield break;
            yield return null;
        }
    }

    void StopParticleVisuals()
    {
        ParticleSystem[] systems = GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            if (ps == null)
                continue;

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.Clear(true);
        }

        DisableAllRenderers();
    }

    void DisableAllRenderers()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null)
                renderers[i].enabled = false;
        }
    }

    void HideFloatingRuneObjects()
    {
        HideNamedVfxChildren("Rune1", "rot_rune");
    }

    void HideNamedVfxChildren(params string[] names)
    {
        if (names == null || names.Length == 0)
            return;

        Transform[] transforms = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < transforms.Length; i++)
        {
            Transform child = transforms[i];
            if (child == null || child == transform)
                continue;

            for (int n = 0; n < names.Length; n++)
            {
                if (child.name.Equals(names[n], StringComparison.OrdinalIgnoreCase))
                {
                    child.gameObject.SetActive(false);
                    break;
                }
            }
        }
    }

    void AlignMagicCircleToGround()
    {
        Transform vfxRoot = transform.childCount > 0 ? transform.GetChild(0) : transform;
        Vector3 probeOrigin = transform.position + Vector3.up * 1.5f;
        if (!Physics.Raycast(probeOrigin, Vector3.down, out RaycastHit hit, 3f, Physics.AllLayers, QueryTriggerInteraction.Ignore))
            return;

        Vector3 localGround = transform.InverseTransformPoint(hit.point);
        Vector3 localPos = vfxRoot.localPosition;
        vfxRoot.localPosition = new Vector3(localPos.x, localGround.y + 0.02f, localPos.z);
    }

    void ApplyMagicCircleScale()
    {
        if (magicCircleScale <= 0f)
            return;

        Transform vfxRoot = transform.childCount > 0 ? transform.GetChild(0) : transform;
        Transform posRoot = vfxRoot.Find("Pos");
        if (posRoot == null)
        {
            vfxRoot.localScale = Vector3.one * magicCircleScale;
            return;
        }

        posRoot.localScale = Vector3.one * magicCircleScale;
    }

    void EnsureVfxPlaying()
    {
        ParticleSystem[] systems = GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            if (ps == null || !ps.gameObject.activeInHierarchy)
                continue;

            ps.Play(true);
        }
    }

    void HideWorldTextMeshes()
    {
        TextMeshPro[] worldTexts = GetComponentsInChildren<TextMeshPro>(true);
        for (int i = 0; i < worldTexts.Length; i++)
        {
            if (worldTexts[i] != null)
                worldTexts[i].gameObject.SetActive(false);
        }

        TextMeshProUGUI[] uiTexts = GetComponentsInChildren<TextMeshProUGUI>(true);
        for (int i = 0; i < uiTexts.Length; i++)
        {
            TextMeshProUGUI text = uiTexts[i];
            if (text != null)
                text.gameObject.SetActive(false);
        }
    }

    bool TryGetAnimatorWait(out float timeoutSeconds)
    {
        timeoutSeconds = DurationSeconds;
        if (animator == null || string.IsNullOrEmpty(animatorStateName))
            return false;

        timeoutSeconds = Mathf.Max(DurationSeconds, 0.05f);
        return true;
    }

    public static ItemUseCastPresentation FindOn(GameObject root)
    {
        if (root == null)
            return null;

        ItemUseCastPresentation onRoot = root.GetComponent<ItemUseCastPresentation>();
        if (onRoot != null)
            return onRoot;

        return root.GetComponentInChildren<ItemUseCastPresentation>(true);
    }
}
