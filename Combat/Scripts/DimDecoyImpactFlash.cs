using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// DIM DECOY が攻撃を吸った瞬間の全画面フラッシュ。
///
/// <para>
/// 2枚を重ねて役割を分ける。
/// <list type="bullet">
/// <item><b>フラッシュ（面）</b>：ごく短い。命中フレームがどこかを一発で伝える合図。</item>
/// <item><b>ビネット（縁）</b>：やや長い。画面の縁だけを染めて、停止〜スローの間ずっと
/// 「今は特別な時間」だと示し続ける。面で長く出すと画が読めなくなるので縁に逃がす。</item>
/// </list>
/// ビネットの色は敵グリッチ（<see cref="EnemyDimGlitch"/>）側に寄せておくと、
/// 「奪った側の色」で画面が縁取られて意味が繋がる。
/// </para>
///
/// <para>
/// Canvas も Image も実行時に自前で作るので、シーンやプレハブへの事前準備は要らない。
/// Sprite も 64×64 を手続きで焼くだけで、外部アセットに依存しない。
/// </para>
///
/// Player に付けて使う。既存スクリプトは一切変更していない。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(90)]
public sealed class DimDecoyImpactFlash : MonoBehaviour
{
    [Header("全体")]
    [SerializeField]
    [Tooltip("OFF で丸ごと止める。")]
    bool enableFlash = true;

    [SerializeField]
    [Tooltip("他の UI より確実に手前へ出すための並び順。HUD が隠れると困る場合だけ下げる。")]
    int sortingOrder = 30000;

    [Header("フラッシュ（面）")]
    [SerializeField]
    [Tooltip("囮のホログラム（淡い青白）に寄せる。ここを敵色にすると『やられた』に見えるので注意。")]
    Color flashColor = new(0.72f, 0.93f, 1f, 1f);

    [SerializeField, Range(0f, 1f)]
    [Tooltip("最大の濃さ。0.5 を超えると白飛びして次のフレームが読めない。")]
    float flashPeakAlpha = 0.38f;

    [SerializeField, Min(0f)]
    [Tooltip("最大の濃さを保つ秒数（実時間）。ほぼ 0 でよい。")]
    float flashHoldSecondsUnscaled = 0.02f;

    [SerializeField, Min(0.01f)]
    [Tooltip("消えるまでの秒数（実時間）。0.10〜0.18 が目安。長いと重く濁る。")]
    float flashFadeSecondsUnscaled = 0.14f;

    [Header("ビネット（縁）")]
    [SerializeField]
    [Tooltip("ON: 縁の染めを併用する。")]
    bool enableVignette = true;

    [SerializeField]
    [Tooltip("敵グリッチと同系にすると『奪った側の色』で画面が縁取られる。")]
    Color vignetteColor = new(1f, 0.25f, 0.55f, 1f);

    [SerializeField, Range(0f, 1f)]
    [Tooltip("縁の最大の濃さ。")]
    float vignettePeakAlpha = 0.55f;

    [SerializeField, Min(0.01f)]
    [Tooltip("縁が消えるまでの秒数（実時間）。スローの長さ（既定 1.1s）の半分くらいが目安。")]
    float vignetteFadeSecondsUnscaled = 0.5f;

    [SerializeField, Range(0f, 0.95f)]
    [Tooltip("縁の染めが始まる半径（画面中心=0／隅=1）。上げるほど縁だけになる。")]
    float vignetteInnerRadius = 0.42f;

    [Header("ドレインホールで受けたとき")]
    [SerializeField]
    [Tooltip("ON: ドレインホールで飲んだときは、面のフラッシュを焚かず、縁だけを渦の色（紫）で薄く染める。\n\n"
        + "この部品は囮（ディムデコイ）用に作られていて、同じ吸収イベントを聞いているので渦でも鳴る。"
        + "そのままだと青白い面＋ピンクの縁が画面全体を覆い、<b>一番見せたい渦の口が白く濁って見えなくなる</b>。"
        + "渦のときは口の衝撃波・光・カメラで見せるので、画面は中央を空けて縁だけにする。")]
    bool drainHoleUsesOwnLook = true;

    [SerializeField]
    Color drainHoleVignetteColor = new(0.45f, 0.2f, 1f, 1f);

    [SerializeField, Range(0f, 1f)]
    float drainHoleVignettePeakAlpha = 0.22f;

    [SerializeField, Min(0.01f)]
    float drainHoleVignetteFadeSecondsUnscaled = 0.4f;

    [Header("デバッグ")]
    [SerializeField] bool enableDebugLog;

    GameObject overlayRoot;
    Image flashImage;
    Image vignetteImage;
    Sprite vignetteSprite;
    Texture2D vignetteTexture;

    Coroutine flashRoutine;
    Coroutine vignetteRoutine;

    void OnEnable()
    {
        PlayerAbsorbState.OnAbsorbSuccess += HandleJustSuccess;
    }

    void OnDisable()
    {
        PlayerAbsorbState.OnAbsorbSuccess -= HandleJustSuccess;
        StopRoutines();
        SetAlpha(flashImage, 0f);
        SetAlpha(vignetteImage, 0f);
    }

    void OnDestroy()
    {
        if (overlayRoot != null)
            Destroy(overlayRoot);
        if (vignetteSprite != null)
            Destroy(vignetteSprite);
        if (vignetteTexture != null)
            Destroy(vignetteTexture);
    }

    void HandleJustSuccess()
    {
        if (!enableFlash)
            return;
        if (!EnsureOverlay())
            return;

        StopRoutines();

        bool drainHole = drainHoleUsesOwnLook
            && PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole;

        if (drainHole)
        {
            SetAlpha(flashImage, 0f);
            if (vignetteImage != null)
            {
                vignetteImage.color = new Color(
                    drainHoleVignetteColor.r, drainHoleVignetteColor.g, drainHoleVignetteColor.b, 0f);
                vignetteRoutine = StartCoroutine(
                    CoVignette(drainHoleVignettePeakAlpha * Mathf.Clamp(AbsorbFeel.Weight, 0.2f, 1.5f), drainHoleVignetteFadeSecondsUnscaled));
            }

            return;
        }

        flashRoutine = StartCoroutine(CoFlash());

        if (enableVignette && vignetteImage != null)
        {
            vignetteImage.color = new Color(vignetteColor.r, vignetteColor.g, vignetteColor.b, 0f);
            vignetteRoutine = StartCoroutine(CoVignette(vignettePeakAlpha, vignetteFadeSecondsUnscaled));
        }

        if (enableDebugLog)
            Debug.Log("[DimDecoyImpactFlash] 命中フラッシュ。", this);
    }

    void StopRoutines()
    {
        if (flashRoutine != null)
        {
            StopCoroutine(flashRoutine);
            flashRoutine = null;
        }

        if (vignetteRoutine != null)
        {
            StopCoroutine(vignetteRoutine);
            vignetteRoutine = null;
        }
    }

    IEnumerator CoFlash()
    {
        SetAlpha(flashImage, flashPeakAlpha);

        float hold = Mathf.Max(0f, flashHoldSecondsUnscaled);
        float elapsed = 0f;
        while (elapsed < hold)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        float fade = Mathf.Max(0.01f, flashFadeSecondsUnscaled);
        float t = 0f;
        while (t < fade)
        {
            t += Time.unscaledDeltaTime;
            float k = 1f - Mathf.Clamp01(t / fade);
            SetAlpha(flashImage, flashPeakAlpha * k * k);   // 二次で落として尾を引かせない
            yield return null;
        }

        SetAlpha(flashImage, 0f);
        flashRoutine = null;
    }

    IEnumerator CoVignette(float peakAlpha, float fadeSeconds)
    {
        SetAlpha(vignetteImage, peakAlpha);

        float fade = Mathf.Max(0.01f, fadeSeconds);
        float t = 0f;
        while (t < fade)
        {
            t += Time.unscaledDeltaTime;
            float k = 1f - Mathf.Clamp01(t / fade);
            SetAlpha(vignetteImage, peakAlpha * Mathf.SmoothStep(0f, 1f, k));
            yield return null;
        }

        SetAlpha(vignetteImage, 0f);
        vignetteRoutine = null;
    }

    static void SetAlpha(Image image, float alpha)
    {
        if (image == null)
            return;

        Color c = image.color;
        c.a = Mathf.Clamp01(alpha);
        image.color = c;
    }

    // ─────────────────────────────────────────────
    // オーバーレイの生成
    // ─────────────────────────────────────────────

    bool EnsureOverlay()
    {
        if (overlayRoot != null && flashImage != null)
            return true;

        overlayRoot = new GameObject("DimDecoyImpactFlashOverlay");
        RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(overlayRoot, this);

        var canvas = overlayRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;

        // GraphicRaycaster は付けない。付けると全画面が入力を吸ってボタンが押せなくなる。

        flashImage = CreateFullScreenImage(overlayRoot.transform, "Flash", flashColor, null);

        if (enableVignette)
        {
            vignetteTexture = BuildVignetteTexture();
            vignetteSprite = Sprite.Create(
                vignetteTexture,
                new Rect(0f, 0f, vignetteTexture.width, vignetteTexture.height),
                new Vector2(0.5f, 0.5f));
            vignetteSprite.name = "DimDecoyVignette";

            vignetteImage = CreateFullScreenImage(
                overlayRoot.transform, "Vignette", vignetteColor, vignetteSprite);
        }

        return true;
    }

    static Image CreateFullScreenImage(Transform parent, string name, Color color, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        var rect = (RectTransform)go.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        image.color = new Color(color.r, color.g, color.b, 0f);
        return image;
    }

    /// <summary>
    /// 中心が透明・隅が不透明の放射グラデーションを焼く。
    /// 単色を全面に敷くと「画面が汚れた」ようにしか見えないので、縁に寄せる。
    /// </summary>
    Texture2D BuildVignetteTexture()
    {
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "DimDecoyVignetteTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        float inner = Mathf.Clamp01(vignetteInnerRadius);
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x + 0.5f) / size * 2f - 1f;
                float ny = (y + 0.5f) / size * 2f - 1f;

                // 画面は横長なので、真円ではなく正規化距離で扱う（Image が引き伸ばす）。
                float r = Mathf.Sqrt(nx * nx + ny * ny) / 1.41421f;
                float a = Mathf.SmoothStep(inner, 1f, r);

                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        return texture;
    }
}
