using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ドレインホールが飲み込んだ瞬間、<b>画面の周りを一瞬暗く締める</b>。
///
/// <b>なぜ光らせるのではなく暗くするのか。</b>
/// 渦は「奪う」技なので、周りの光を吸い込む方が動詞に合う。
/// それに白・紫の全画面フラッシュは 9/15 に試して、どちらも渦が濁って見えなくなった。
/// 暗くする方は逆に、HDR で光っている渦だけが相対的に浮く。
///
/// 中心は薄く、縁ほど濃い（中心 35% → 縁 100%）。渦はだいたい画面中央〜やや右にあるので、
/// 中心まで真っ黒にすると主役が消える。
///
/// 実時間で動く。飲み込んだ瞬間はヒットストップ（timeScale 0.02）の最中なので、
/// スケール時間で数えると暗いまま固まる。
///
/// Overlay キャンバスの sortingOrder を負にしてあるので、HUD（0 以上）は暗くならない。
/// </summary>
public sealed class DrainHoleAbsorbVignette : MonoBehaviour
{
    static DrainHoleAbsorbVignette s_instance;
    static Texture2D s_texture;

    RawImage image;
    float startedUnscaled = -1f;
    float peakAlpha;
    float attackSeconds;
    float holdSeconds;
    float releaseSeconds;

    /// <summary>
    /// 暗く締める。連続で呼ばれたら、強い方を残して頭から掛け直す。
    /// </summary>
    public static void Play(
        float peak, float attack = 0.025f, float hold = 0.07f, float release = 0.34f)
    {
        if (peak <= 0.001f)
            return;

        DrainHoleAbsorbVignette v = Ensure();
        if (v == null)
            return;

        // 前のがまだ濃いうちに弱いのが来ても、薄めない。
        float current = v.CurrentAlpha();
        v.peakAlpha = Mathf.Max(peak, current);
        v.attackSeconds = Mathf.Max(0.001f, attack);
        v.holdSeconds = Mathf.Max(0f, hold);
        v.releaseSeconds = Mathf.Max(0.01f, release);
        v.startedUnscaled = Time.unscaledTime;
        v.image.enabled = true;
    }

    static DrainHoleAbsorbVignette Ensure()
    {
        if (s_instance != null)
            return s_instance;

        var go = new GameObject("DrainHoleAbsorbVignette")
        {
            hideFlags = HideFlags.DontSave,
        };
        DontDestroyOnLoad(go);

        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = -50;      // HUD より下 ＝ 世界だけ暗くする

        var imgGo = new GameObject("Vignette");
        imgGo.hideFlags = HideFlags.DontSave;
        imgGo.transform.SetParent(go.transform, false);
        var rt = imgGo.AddComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        var img = imgGo.AddComponent<RawImage>();
        img.texture = EnsureTexture();
        img.raycastTarget = false;
        img.color = new Color(0f, 0f, 0f, 0f);
        img.enabled = false;

        s_instance = go.AddComponent<DrainHoleAbsorbVignette>();
        s_instance.image = img;
        return s_instance;
    }

    /// <summary>
    /// 中心 35%・縁 100% の黒。楕円ではなく画面比に引き伸ばされるので、横長の画面でも四隅が一番濃い。
    /// </summary>
    static Texture2D EnsureTexture()
    {
        if (s_texture != null)
            return s_texture;

        const int size = 128;
        s_texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave,
            name = "DrainHoleAbsorbVignette",
        };

        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size * 2f - 1f;
                float v = (y + 0.5f) / size * 2f - 1f;
                float d = Mathf.Clamp01(Mathf.Sqrt(u * u + v * v) / 1.41421356f);
                float edge = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.9f, d));
                float a = Mathf.Lerp(0.35f, 1f, edge);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }

        s_texture.SetPixels32(px);
        s_texture.Apply(false, true);
        return s_texture;
    }

    float CurrentAlpha()
    {
        if (startedUnscaled < 0f)
            return 0f;

        float t = Time.unscaledTime - startedUnscaled;
        if (t < attackSeconds)
            return peakAlpha * (t / attackSeconds);

        t -= attackSeconds;
        if (t < holdSeconds)
            return peakAlpha;

        t -= holdSeconds;
        float k = Mathf.Clamp01(t / releaseSeconds);

        // 戻りは頭で速く、尻でゆっくり。線形だと最後だけ急に明るくなって「点滅」に見える。
        return peakAlpha * (1f - k) * (1f - k);
    }

    void Update()
    {
        if (image == null || !image.enabled)
            return;

        float a = CurrentAlpha();
        image.color = new Color(0f, 0f, 0f, a);

        if (startedUnscaled >= 0f
            && Time.unscaledTime - startedUnscaled > attackSeconds + holdSeconds + releaseSeconds)
        {
            startedUnscaled = -1f;
            image.enabled = false;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        // Domain Reload を切っていると前回の再生のインスタンス参照が残る。
        s_instance = null;
    }
}
