using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 拾ったドレインホールが<b>スキル枠に入る</b>ところまでを見せる演出。
///
/// <b>なぜ枠まで運ぶのか。</b>
/// 体に吸い込まれて終わりだと、伝わるのは「何かが自分に入った」までで止まる。
/// プレイヤーが次に知りたいのは<b>それがどこに置かれたか</b> ―― つまり
/// どのボタンで出るのか。胸から画面隅の枠へ実際に飛ばして、その枠が生まれる瞬間を
/// 見せてしまえば、置き場所と操作が 1 動作で繋がる。
/// 「取った」の実感は、持ち物が増えたことが目に見えて初めて出る。
///
/// <b>順番が命。</b>枠は飛行中ずっと隠しておく
/// （<see cref="PlayerDimDecoyCooldownHud.BeginAcquireReveal"/>）。
/// 着地点に枠が先に出来ていると、何を運んでいるのか読めない。
/// 空の場所へ着弾して、そこで枠が生まれる ―― この順でないと「入った」に見えない。
///
/// 実時間で動かす理由: 取得の瞬間はヒットストップで <c>Time.timeScale</c> が
/// 0.04 まで落ちている。通常時間で組むと、止まっている間だけ飛行も止まる。
///
/// 同じ構造の先例が <see cref="PlayerStolenSkillAcquireFx"/>（奪取したスキルの
/// アイコン飛行）。あちらはホットバーの 1〜4 枠、こちらは R 枠を狙う。
/// </summary>
public static class DrainHoleSlotAcquireFx
{
    /// <summary>飛行の長さ（実時間秒）。</summary>
    public static float FlightDurationUnscaled { get; set; } = 0.62f;

    /// <summary>飛ぶ絵の一辺（px）。着弾するとこれが枠の大きさに縮む。</summary>
    public static float FlightSize { get; set; } = 96f;

    /// <summary>枠に入る色。渦の縁と揃える。</summary>
    public static Color FlightColor { get; set; } = new Color(0.62f, 0.86f, 1f, 1f);

    /// <summary>
    /// 胸から枠へ飛ばす。<paramref name="originWorld"/> は吸い込まれた位置。
    /// <paramref name="landClip"/> は着弾＝枠が生まれる瞬間に鳴らす音。
    /// </summary>
    public static void Play(Vector3 originWorld, AudioClip landClip = null, float landVolume = 1f)
    {
        PlayerDimDecoyCooldownHud hud = PlayerDimDecoyCooldownHud.FindActiveInstance();
        if (hud == null)
            return;

        // 隠すのは「飛ばせると分かってから」。ホストが作れない環境で
        // 隠しただけで終わると、枠が出てこない時間ができる。
        DrainHoleSlotAcquireFxHost host = DrainHoleSlotAcquireFxHost.Ensure();
        if (host == null)
            return;

        hud.BeginAcquireReveal();
        host.PlayFlight(hud, originWorld, landClip, landVolume);
    }

    /// <summary>
    /// 着弾音。UI の音なので距離で減衰させたくない ―― カメラの位置で鳴らして
    /// 実質 2D にする。<c>PlayClipAtPoint</c> を使わないのは、あれがミキサーグループを
    /// 持たない AudioSource を作るせいで音量設定にもスロー中のダッキングにも従わないため
    /// （<see cref="CombatOneShotAudio"/> のコメント参照）。
    /// </summary>
    internal static void PlayLandClip(AudioClip clip, float volume)
    {
        if (clip == null || volume <= 0.0001f)
            return;

        Camera cam = Camera.main;
        Vector3 at = cam != null ? cam.transform.position : Vector3.zero;

        CombatOneShotAudio.PlayAtPoint(clip, at, volume, emitWorldSound: false);
    }
}

/// <summary>飛行コルーチン用ホスト（Main Canvas 配下）。</summary>
[DisallowMultipleComponent]
sealed class DrainHoleSlotAcquireFxHost : MonoBehaviour
{
    static DrainHoleSlotAcquireFxHost _instance;
    static Sprite _fallbackSprite;

    public static DrainHoleSlotAcquireFxHost Ensure()
    {
        if (_instance != null)
            return _instance;

        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return null;

        var go = new GameObject("DrainHoleSlotAcquireFx", typeof(RectTransform));
        go.transform.SetParent(canvasRoot.transform, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);

        _instance = go.AddComponent<DrainHoleSlotAcquireFxHost>();
        return _instance;
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    public void PlayFlight(
        PlayerDimDecoyCooldownHud hud, Vector3 originWorld, AudioClip landClip, float landVolume)
    {
        StartCoroutine(CoFly(hud, originWorld, landClip, landVolume));
    }

    IEnumerator CoFly(
        PlayerDimDecoyCooldownHud hud, Vector3 originWorld, AudioClip landClip, float landVolume)
    {
        // 何があっても最後は必ず枠を出す。途中で return しても finally に落ちる。
        try
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            RectTransform canvasRect = canvas != null
                ? canvas.transform as RectTransform
                : transform as RectTransform;
            if (canvasRect == null)
                yield break;

            Camera uiCam = null;
            if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                uiCam = canvas.worldCamera;

            Camera worldCam = Camera.main;
            if (worldCam == null || !hud.TryGetSlotScreenCenter(out Vector2 endScreen))
                yield break;

            Vector2 startScreen = RectTransformUtility.WorldToScreenPoint(worldCam, originWorld);

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    canvasRect, startScreen, uiCam, out Vector2 startLocal)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    canvasRect, endScreen, uiCam, out Vector2 endLocal))
            {
                yield break;
            }

            var iconGo = new GameObject(
                "DrainHoleFlightIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconGo.transform.SetParent(transform, false);
            iconGo.transform.SetAsLastSibling();

            var iconRect = iconGo.GetComponent<RectTransform>();
            iconRect.anchorMin = iconRect.anchorMax = new Vector2(0.5f, 0.5f);
            iconRect.pivot = new Vector2(0.5f, 0.5f);

            float size = Mathf.Max(24f, DrainHoleSlotAcquireFx.FlightSize);
            iconRect.sizeDelta = new Vector2(size, size);
            iconRect.anchoredPosition = startLocal;

            var image = iconGo.GetComponent<Image>();
            // 枠が出す絵をそのまま運ぶ。運んだ物と枠に収まる物が同じでないと
            // 「これが入った」にならない。アイコン未設定なら丸で代用する。
            image.sprite = hud.SlotIconSprite != null ? hud.SlotIconSprite : ResolveFallbackSprite();
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.color = DrainHoleSlotAcquireFx.FlightColor;

            // 手前へ大きく張り出してから枠へ落ちる。直線だと UI 部品の移動に見える。
            Vector2 midLocal = Vector2.Lerp(startLocal, endLocal, 0.42f)
                + new Vector2(0f, Mathf.Abs(endLocal.y - startLocal.y) * 0.22f + 70f);

            float duration = Mathf.Max(0.12f, DrainHoleSlotAcquireFx.FlightDurationUnscaled);
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);

                // 終盤で加速させる。等速だと「置きに行った」、加速だと「吸い込まれた」。
                float eased = t * t * (3f - 2f * t);
                eased = Mathf.Lerp(eased, t * t * t, 0.45f);

                Vector2 a = Vector2.Lerp(startLocal, midLocal, eased);
                Vector2 b = Vector2.Lerp(midLocal, endLocal, eased);
                iconRect.anchoredPosition = Vector2.Lerp(a, b, eased);

                float scale = Mathf.Lerp(1.35f, 0.55f, eased);
                iconRect.localScale = new Vector3(scale, scale, 1f);
                iconRect.localRotation = Quaternion.Euler(0f, 0f, -360f * eased);

                Color c = image.color;
                c.a = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(t * 3f));
                image.color = c;

                yield return null;
            }

            Destroy(iconGo);
        }
        finally
        {
            // 着弾。ここで初めて枠が生まれて、大きく跳ねる。音も同じ瞬間に置く。
            if (hud != null)
            {
                hud.FinishAcquireReveal();
                DrainHoleSlotAcquireFx.PlayLandClip(landClip, landVolume);
            }
        }
    }

    /// <summary>
    /// 枠にアイコンが入っていないときの代用。白い丸を 1 枚だけ作って使い回す。
    /// 「何も飛ばない」より「丸が飛ぶ」ほうが遥かにましなので、必ず何かを返す。
    /// </summary>
    static Sprite ResolveFallbackSprite()
    {
        if (_fallbackSprite != null)
            return _fallbackSprite;

        const int Size = 64;
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            name = "DrainHoleFlightDot",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
        };

        var pixels = new Color32[Size * Size];
        const float Center = (Size - 1) * 0.5f;
        const float Radius = Size * 0.46f;

        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float dx = x - Center;
                float dy = y - Center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                // 縁を 2px だけぼかす。硬い円だと UI の部品に見える。
                float a = Mathf.Clamp01((Radius - dist) / 2f);
                pixels[y * Size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        _fallbackSprite = Sprite.Create(
            tex, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f);
        _fallbackSprite.name = "DrainHoleFlightDot";
        _fallbackSprite.hideFlags = HideFlags.HideAndDontSave;

        return _fallbackSprite;
    }
}
