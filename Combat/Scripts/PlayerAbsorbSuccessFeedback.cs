using System.Collections;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

/// <summary>
/// 吸収成功時の視覚フィードバック（Prefab 配置の薄い藍色オーバーレイ＋SE）。
/// </summary>
[DisallowMultipleComponent]
public class PlayerAbsorbSuccessFeedback : MonoBehaviour
{
    [Header("Screen Overlay")]
    [SerializeField] GameObject overlayRoot;
    [SerializeField] CanvasGroup overlayGroup;
    [SerializeField] Image overlayImage;
    [SerializeField] bool enableIndigoOverlay = true;
    [SerializeField] Color indigoOverlayColor = new(0.12f, 0.18f, 0.42f, 0.28f);
    [SerializeField, Min(0.02f)] float overlayFadeInUnscaled = 0.14f;
    [SerializeField, Min(0.05f)] float overlayHoldDurationUnscaled = 2.4f;
    [SerializeField, Min(0.05f)] float overlayFadeOutUnscaled = 0.55f;

    [Tooltip("ON: ドレインホールで受けたときは藍色の全画面オーバーレイを出さない。\n\n"
        + "このオーバーレイは約 3 秒（入り 0.14 / 保持 2.4 / 抜き 0.55）画面全体を藍色に被せる。"
        + "渦で受けたときにこれが乗ると、紫の渦・口の輪・引き戻す光の塊がまとめて濁り、"
        + "『吸った』の絵が読めなくなる（2026-09-21 連写で確認）。渦側は自前の演出で受ける。")]
    [SerializeField] bool skipIndigoOverlayForDrainHole = true;

    [Header("SE")]
    [FormerlySerializedAs("enableJustDodgeSfx")]
    [SerializeField] bool enableAbsorbSuccessSfx = true;
    [FormerlySerializedAs("justDodgeSfxClip")]
    [SerializeField] AudioClip absorbSuccessSfxClip;
    [FormerlySerializedAs("justDodgeSfxVariants")]
    [SerializeField] AudioClip[] absorbSuccessSfxVariants;
    [FormerlySerializedAs("justDodgeSfxVolume")]
    [SerializeField, Range(0f, 1f)] float absorbSuccessSfxVolume = 0.88f;
    [FormerlySerializedAs("justDodgeSfxPitchMin")]
    [SerializeField, Range(0.85f, 1.15f)] float absorbSuccessSfxPitchMin = 0.98f;
    [FormerlySerializedAs("justDodgeSfxPitchMax")]
    [SerializeField, Range(0.85f, 1.15f)] float absorbSuccessSfxPitchMax = 1.06f;
    [Tooltip("吸収成立から SE 再生までの遅延（実時間）。0 で即再生。")]
    [FormerlySerializedAs("justDodgeSfxDelayUnscaled")]
    [SerializeField, Min(0f)] float absorbSuccessSfxDelayUnscaled = 0f;

    [Tooltip("ON: ドレインホールで受けたときは、この吸収成立音を鳴らさない。\n\n"
        + "ドレインホールもディムデコイも同じ吸収の判定機構を使っているので、"
        + "どちらで受けても同じ OnAbsorbSuccess が飛ぶ。"
        + "放っておくと弾いた音（パリィ）と飲み込んだ音が同時に鳴り、"
        + "耳には<b>弾いたほうが先に立つ</b> ―― 吸い込んだのに弾いたように聞こえる。\n\n"
        + "渦のときは PlayerDrainHoleSkill の Absorb Clip Override が"
        + "その瞬間の音を担当するので、こちらは黙る。")]
    [SerializeField] bool muteOnDrainHoleAbsorb = true;

    static Sprite s_whiteSprite;

    Coroutine _overlayRoutine;
    Coroutine _absorbSuccessSfxRoutine;
    bool _overlayLayoutApplied;

    void Awake()
    {
        ValidatePrefabRefs();
        EnsureOverlayLayout();
        ApplyOverlayColor();
        if (overlayGroup != null)
            overlayGroup.alpha = 0f;
    }

    void OnEnable()
    {
        PlayerAbsorbState.OnAbsorbSuccess += HandleAbsorbSuccess;
    }

    void OnDisable()
    {
        PlayerAbsorbState.OnAbsorbSuccess -= HandleAbsorbSuccess;
        StopOverlayRoutine();
        if (overlayGroup != null)
            overlayGroup.alpha = 0f;
        StopAbsorbSuccessSfxRoutine();
    }

    void ValidatePrefabRefs()
    {
        if (overlayGroup == null || overlayImage == null)
        {
            Debug.LogError(
                $"[{nameof(PlayerAbsorbSuccessFeedback)}] {name}: overlayGroup / overlayImage が未設定です。" +
                " Player Prefab の AbsorbOverlayCanvas を割り当ててください。",
                this);
        }
    }

    void ApplyOverlayColor()
    {
        if (overlayImage == null)
            return;

        Color color = indigoOverlayColor;
        color.a = 1f;
        overlayImage.color = color;
    }

    void EnsureOverlayLayout()
    {
        if (overlayRoot == null || overlayImage == null)
            return;

        if (!_overlayLayoutApplied)
        {
            overlayRoot.transform.SetParent(null, false);
            _overlayLayoutApplied = true;
        }

        Canvas canvas = overlayRoot.GetComponent<Canvas>();
        if (canvas != null)
        {
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5000;
            canvas.pixelPerfect = false;
        }

        CanvasScaler scaler = overlayRoot.GetComponent<CanvasScaler>();
        if (scaler != null)
        {
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
        }

        RectTransform canvasRect = overlayRoot.GetComponent<RectTransform>();
        if (canvasRect != null)
        {
            canvasRect.anchorMin = Vector2.zero;
            canvasRect.anchorMax = Vector2.one;
            canvasRect.pivot = new Vector2(0.5f, 0.5f);
            canvasRect.anchoredPosition = Vector2.zero;
            canvasRect.sizeDelta = Vector2.zero;
            canvasRect.localScale = Vector3.one;
            canvasRect.localRotation = Quaternion.identity;
            canvasRect.offsetMin = Vector2.zero;
            canvasRect.offsetMax = Vector2.zero;
        }

        RectTransform imageRect = overlayImage.rectTransform;
        imageRect.SetParent(canvasRect, false);
        imageRect.anchorMin = Vector2.zero;
        imageRect.anchorMax = Vector2.one;
        imageRect.pivot = new Vector2(0.5f, 0.5f);
        imageRect.anchoredPosition = Vector2.zero;
        imageRect.sizeDelta = Vector2.zero;
        imageRect.offsetMin = Vector2.zero;
        imageRect.offsetMax = Vector2.zero;
        imageRect.localScale = Vector3.one;
        imageRect.localRotation = Quaternion.identity;

        overlayImage.sprite = ResolveWhiteSprite();
        overlayImage.type = Image.Type.Simple;
        overlayImage.preserveAspect = false;
        overlayImage.raycastTarget = false;

        overlayRoot.transform.SetAsLastSibling();
    }

    static Sprite ResolveWhiteSprite()
    {
        if (s_whiteSprite != null)
            return s_whiteSprite;

        Texture2D tex = Texture2D.whiteTexture;
        s_whiteSprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, tex.width, tex.height),
            new Vector2(0.5f, 0.5f),
            100f);
        return s_whiteSprite;
    }

    void HandleAbsorbSuccess()
    {
        if (enableIndigoOverlay
            && !(skipIndigoOverlayForDrainHole
                 && PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole))
            StartIndigoOverlay();
        PlayAbsorbSuccessSfx();
    }

    void StartIndigoOverlay()
    {
        EnsureOverlayLayout();
        ApplyOverlayColor();
        if (overlayRoot != null && !overlayRoot.activeSelf)
            overlayRoot.SetActive(true);

        StopOverlayRoutine();
        _overlayRoutine = StartCoroutine(IndigoOverlayRoutine());
    }

    void StopOverlayRoutine()
    {
        if (_overlayRoutine == null)
            return;

        StopCoroutine(_overlayRoutine);
        _overlayRoutine = null;
    }

    /// <summary>
    /// 吸収成立音のクリップを1本選んで返す。<b>鳴らさずに渡すだけ。</b>
    ///
    /// ドレインホールの吸収音が、これを「頭の一撃」の層として重ねるために使う
    /// （<see cref="PlayerDrainHoleSkill"/> の Absorb Snap）。
    ///
    /// <b>ここを開けても <see cref="muteOnDrainHoleAbsorb"/> は要る。</b>
    /// 渦のときに<b>このコンポーネントが</b>そのまま鳴らすと、弾いた音が独立して立って
    /// 「吸ったのに弾いた」に聞こえる。渦側はピッチを下げ音量を落として
    /// 吸収音の下へ敷くので、同じクリップでも別の役になる。
    /// 鳴らす主体を1つに保ったまま、素材だけ共有するための口。
    /// </summary>
    public AudioClip PickAbsorbSuccessSfxClip() =>
        CombatOneShotAudio.PickRandom(absorbSuccessSfxClip, absorbSuccessSfxVariants);

    void PlayAbsorbSuccessSfx()
    {
        if (!enableAbsorbSuccessSfx)
            return;

        // 渦で飲んだときは鳴らさない。判定はここで取る ――
        // 再生はコルーチンで遅延できるので、鳴らす直前に読むと
        // そのときにはもうキャストが終わっていて判定を取り違える。
        if (muteOnDrainHoleAbsorb
            && PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole)
            return;

        StopAbsorbSuccessSfxRoutine();
        _absorbSuccessSfxRoutine = StartCoroutine(PlayAbsorbSuccessSfxRoutine());
    }

    void StopAbsorbSuccessSfxRoutine()
    {
        if (_absorbSuccessSfxRoutine == null)
            return;

        StopCoroutine(_absorbSuccessSfxRoutine);
        _absorbSuccessSfxRoutine = null;
    }

    IEnumerator PlayAbsorbSuccessSfxRoutine()
    {
        if (absorbSuccessSfxDelayUnscaled > 0f)
            yield return new WaitForSecondsRealtime(absorbSuccessSfxDelayUnscaled);

        AudioClip clip = CombatOneShotAudio.PickRandom(absorbSuccessSfxClip, absorbSuccessSfxVariants);
        if (clip != null)
        {
            // 成立音だけは絞らないバスへ。
            // 世界の音が引くのはこの音を立たせるためで、
            // これ自体まで一緒に引いたら、何のために引いたのか分からなくなる。
            CombatOneShotAudio.PlayAtPoint(
                clip,
                transform.position,
                absorbSuccessSfxVolume,
                absorbSuccessSfxPitchMin,
                absorbSuccessSfxPitchMax,
                GameSfxBus.NoDuck,
                emitWorldSound: false); // 吸収成功が敵への位置通知になっては本末転倒
        }

        _absorbSuccessSfxRoutine = null;
    }

    IEnumerator IndigoOverlayRoutine()
    {
        if (overlayGroup == null)
            yield break;

        float peakAlpha = Mathf.Clamp01(indigoOverlayColor.a);
        float fadeIn = Mathf.Max(0.02f, overlayFadeInUnscaled);
        float hold = Mathf.Max(0f, overlayHoldDurationUnscaled);
        float fadeOut = Mathf.Max(0.05f, overlayFadeOutUnscaled);

        float t = 0f;
        while (t < fadeIn)
        {
            t += Time.unscaledDeltaTime;
            overlayGroup.alpha = peakAlpha * Mathf.Clamp01(t / fadeIn);
            yield return null;
        }

        overlayGroup.alpha = peakAlpha;
        if (hold > 0f)
            yield return new WaitForSecondsRealtime(hold);

        t = 0f;
        while (t < fadeOut)
        {
            t += Time.unscaledDeltaTime;
            overlayGroup.alpha = peakAlpha * (1f - Mathf.Clamp01(t / fadeOut));
            yield return null;
        }

        overlayGroup.alpha = 0f;
        _overlayRoutine = null;
    }
}
