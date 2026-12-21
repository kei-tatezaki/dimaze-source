using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 復活アイテム発動時の演出。
/// バックパック容量リング(<see cref="BackpackCapacityRingUI"/>)の位置から
/// アイテムアイコンが飛び出し、プレイヤー手前で 3D モデルに切り替わって胸へ吸い込まれる。
/// プレハブ不要・コード生成（ItemUseCastBannerUI と同じ流儀）。
/// </summary>
public static class ReviveItemFlightPresentation
{
    internal const int SortOrder = 6000;
    internal const float IconPixelSize = 96f;

    // 各フェーズの尺の比率（合計 1.0）
    internal const float PopRatio = 0.14f;
    internal const float FlightRatio = 0.50f;
    internal const float AbsorbRatio = 0.36f;

    static ReviveItemFlightRunner _runner;

    /// <summary>演出を開始する。playerRoot は Health を持つプレイヤー側の Transform。</summary>
    public static void Play(Transform playerRoot, ItemData data, float totalSeconds = 1.45f)
    {
        if (playerRoot == null || data == null || data.icon == null)
            return;

        if (_runner == null)
        {
            var go = new GameObject(nameof(ReviveItemFlightPresentation));
            Object.DontDestroyOnLoad(go);
            _runner = go.AddComponent<ReviveItemFlightRunner>();
        }

        _runner.Begin(playerRoot, data, Mathf.Max(0.3f, totalSeconds));
    }
}

/// <summary>演出のコルーチンを回す内部ランナー。</summary>
internal sealed class ReviveItemFlightRunner : MonoBehaviour
{
    Coroutine _running;

    internal void Begin(Transform playerRoot, ItemData data, float totalSeconds)
    {
        if (_running != null)
            StopCoroutine(_running);

        _running = StartCoroutine(CoPlay(playerRoot, data, totalSeconds));
    }

    IEnumerator CoPlay(Transform playerRoot, ItemData data, float total)
    {
        Camera cam = Camera.main;
        if (cam == null)
            yield break;

        Transform chest = ResolveChest(playerRoot);
        bool chestIsBone = chest != null && chest.name == "chest";

        // ---- UI（ScreenSpaceOverlay / 等倍ピクセル）----
        var canvasGo = new GameObject("ReviveFlightCanvas",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = ReviveItemFlightPresentation.SortOrder;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1f;

        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconGo.transform.SetParent(canvasGo.transform, false);
        var iconRect = (RectTransform)iconGo.transform;
        iconRect.anchorMin = iconRect.anchorMax = Vector2.zero;
        iconRect.pivot = new Vector2(0.5f, 0.5f);
        iconRect.sizeDelta = new Vector2(ReviveItemFlightPresentation.IconPixelSize,
                                         ReviveItemFlightPresentation.IconPixelSize);
        var image = iconGo.GetComponent<Image>();
        image.sprite = data.icon;
        image.raycastTarget = false;
        image.preserveAspect = true;

        Vector2 startScreen = ResolveBackpackScreenPos();
        float popT = total * ReviveItemFlightPresentation.PopRatio;
        float flyT = total * ReviveItemFlightPresentation.FlightRatio;
        float absorbT = total * ReviveItemFlightPresentation.AbsorbRatio;

        // ---- 1) リングから飛び出す ----
        float t = 0f;
        while (t < popT)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / popT);
            iconRect.anchoredPosition = startScreen;
            iconRect.localScale = Vector3.one * Mathf.LerpUnclamped(0f, 1.25f, EaseOutBack(k));
            SetAlpha(image, Mathf.Clamp01(k * 2.5f));
            yield return null;
        }

        // ---- 2) 弧を描いてプレイヤーへ（カメラが動いても追従）----
        Vector2 ctrlOffset = new Vector2(0f, Screen.height * 0.22f);
        t = 0f;
        while (t < flyT)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / flyT);
            float e = EaseInOutCubic(k);

            Vector2 endScreen = ChestScreen(cam, chest, chestIsBone);
            Vector2 ctrl = (startScreen + endScreen) * 0.5f + ctrlOffset;

            iconRect.anchoredPosition = Bezier(startScreen, ctrl, endScreen, e);
            iconRect.localScale = Vector3.one * Mathf.Lerp(1.25f, 0.7f, e);
            iconRect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(k * Mathf.PI * 3f) * 14f);
            SetAlpha(image, k > 0.85f ? Mathf.InverseLerp(1f, 0.85f, k) : 1f);
            yield return null;
        }

        Vector2 handoffScreen = iconRect.anchoredPosition;
        Destroy(canvasGo);

        // ---- 3) 3D ハートへバトンタッチして胸に吸い込む ----
        Material[] mats;
        GameObject heart = BuildWorldHeart(data, out mats);
        if (heart == null)
        {
            _running = null;
            yield break;
        }

        float chestDist = Vector3.Distance(cam.transform.position, ChestWorld(chest, chestIsBone));
        Vector3 spawnWorld = cam.ScreenToWorldPoint(
            new Vector3(handoffScreen.x, handoffScreen.y, Mathf.Max(0.4f, chestDist * 0.72f)));
        heart.transform.position = spawnWorld;

        t = 0f;
        while (t < absorbT)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / absorbT);

            Vector3 target = ChestWorld(chest, chestIsBone);
            heart.transform.position = Vector3.Lerp(spawnWorld, target, EaseInCubic(k));
            heart.transform.rotation =
                Quaternion.LookRotation(cam.transform.position - heart.transform.position, Vector3.up)
                * Quaternion.Euler(0f, 0f, k * 220f);

            // 手前で一度膨らみ、そこから一気に縮んで吸い込まれる
            float pulse = k < 0.35f
                ? Mathf.Lerp(1f, 1.35f, k / 0.35f)
                : Mathf.Lerp(1.35f, 0.02f, EaseInCubic((k - 0.35f) / 0.65f));
            heart.transform.localScale = Vector3.one * pulse;

            SetEmissionBoost(mats, Mathf.Lerp(1f, 9f, EaseInCubic(k)));
            yield return null;
        }

        for (int i = 0; i < mats.Length; i++)
            if (mats[i] != null)
                Destroy(mats[i]);

        Destroy(heart);
        _running = null;
    }

    // ---------- helpers ----------

    static Transform ResolveChest(Transform playerRoot)
    {
        if (playerRoot == null)
            return null;

        Transform root = playerRoot.root;
        var all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
            if (all[i].name == "chest")
                return all[i];

        return root;
    }

    static Vector3 ChestWorld(Transform chest, bool isBone)
    {
        if (chest == null)
            return Vector3.zero;

        return isBone ? chest.position : chest.position + Vector3.up * 1.05f;
    }

    static Vector2 ChestScreen(Camera cam, Transform chest, bool isBone)
    {
        Vector3 sp = cam.WorldToScreenPoint(ChestWorld(chest, isBone));
        return new Vector2(sp.x, sp.y);
    }

    static Vector2 ResolveBackpackScreenPos()
    {
        BackpackCapacityRingUI ring = BackpackCapacityRingUI.Instance;
        if (ring != null)
        {
            var rect = ring.transform as RectTransform;
            if (rect != null)
            {
                Canvas c = ring.GetComponentInParent<Canvas>();
                Camera uiCam = (c != null && c.renderMode != RenderMode.ScreenSpaceOverlay) ? c.worldCamera : null;
                Vector2 sp = RectTransformUtility.WorldToScreenPoint(uiCam, rect.position);
                if (!float.IsNaN(sp.x) && !float.IsNaN(sp.y))
                    return sp;
            }
        }

        return new Vector2(Screen.width * 0.9f, Screen.height * 0.12f);
    }

    /// <summary>
    /// ドロップ用プレハブの見た目部分だけを取り出して、軽量な表示用オブジェクトを作る。
    /// 元の Visual の localRotation / localScale を子に引き継ぐので、
    /// 親（返り値）は自由に回転・拡縮してよい。
    /// </summary>
    static GameObject BuildWorldHeart(ItemData data, out Material[] mats)
    {
        mats = new Material[0];

        if (data.worldDropPrefab == null)
            return null;

        MeshFilter srcFilter = data.worldDropPrefab.GetComponentInChildren<MeshFilter>(true);
        MeshRenderer srcRenderer = srcFilter != null ? srcFilter.GetComponent<MeshRenderer>() : null;
        if (srcFilter == null || srcFilter.sharedMesh == null || srcRenderer == null)
            return null;

        var parent = new GameObject("ReviveHeartFlight");

        var child = new GameObject("Mesh");
        child.transform.SetParent(parent.transform, false);
        child.transform.localRotation = srcFilter.transform.localRotation;
        child.transform.localScale = srcFilter.transform.localScale;

        child.AddComponent<MeshFilter>().sharedMesh = srcFilter.sharedMesh;

        var mr = child.AddComponent<MeshRenderer>();
        Material[] src = srcRenderer.sharedMaterials;
        var clones = new Material[src.Length];
        for (int i = 0; i < src.Length; i++)
            clones[i] = src[i] != null ? new Material(src[i]) : null;
        mr.sharedMaterials = clones;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        mats = clones;
        return parent;
    }

    static void SetEmissionBoost(Material[] mats, float boost)
    {
        for (int i = 0; i < mats.Length; i++)
        {
            Material m = mats[i];
            if (m == null || !m.HasProperty("_EmissionColor"))
                continue;

            m.EnableKeyword("_EMISSION");
            Color baseCol = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
            m.SetColor("_EmissionColor", baseCol * boost);
        }
    }

    static void SetAlpha(Image image, float a)
    {
        Color c = image.color;
        c.a = Mathf.Clamp01(a);
        image.color = c;
    }

    static Vector2 Bezier(Vector2 a, Vector2 b, Vector2 c, float t)
    {
        float u = 1f - t;
        return u * u * a + 2f * u * t * b + t * t * c;
    }

    static float EaseOutBack(float k)
    {
        const float s = 2.2f;
        k -= 1f;
        return k * k * ((s + 1f) * k + s) + 1f;
    }

    static float EaseInOutCubic(float k) =>
        k < 0.5f ? 4f * k * k * k : 1f - Mathf.Pow(-2f * k + 2f, 3f) * 0.5f;

    static float EaseInCubic(float k) => k * k * k;
}
