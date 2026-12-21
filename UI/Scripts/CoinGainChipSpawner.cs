using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 「+N」チップ用の Overlay Canvas とプールを所有する。
/// DamagePopupSpawner と同じく初回だけ生成し、以後はインスタンスを使い回す。
/// </summary>
[DisallowMultipleComponent]
public sealed class CoinGainChipSpawner : MonoBehaviour
{
    public static CoinGainChipSpawner Instance { get; private set; }

    [Header("プール")]
    [SerializeField, Min(1)] int prewarmCount = 8;
    [SerializeField, Min(1)] int maxPoolSize = 16;

    [Header("同時表示")]
    [Tooltip("これを超える取得は既存チップへ合算され、数字が育つ。")]
    [SerializeField, Min(1)] int maxConcurrentChips = 8;

    [Header("見た目")]
    [SerializeField] Vector2 referenceResolution = new(1920f, 1080f);
    [SerializeField] float fontSize = 34f;

    [Tooltip("所持金と同じ**真鍮**。以前は黄色 (1, 0.85, 0.2) で、画面に金色が 2 つある状態だった"
             + "（設計 Docs/Hub_ShopScene_Design.md §4-3「取引の色＝真鍮」）。")]
    [SerializeField] Color chipColor = new(0.90f, 0.74f, 0.44f, 1f);

    [Header("出現エリア（座標が取れないときだけ使う・画面比率）")]
    [SerializeField] Vector2 spawnAreaMin = new(0.40f, 0.28f);
    [SerializeField] Vector2 spawnAreaMax = new(0.60f, 0.44f);

    readonly Stack<CoinGainChip> _inactive = new();
    readonly List<CoinGainChip> _active = new();

    Canvas _canvas;
    RectTransform _canvasRect;
    int _createdCount;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void BootstrapIfMissing()
    {
        if (Instance != null)
            return;

        CoinGainChipSpawner existing = FindFirstObjectByType<CoinGainChipSpawner>();
        if (existing != null)
        {
            Instance = existing;
            return;
        }

        var go = new GameObject(nameof(CoinGainChipSpawner));
        go.AddComponent<CoinGainChipSpawner>();
        DontDestroyOnLoad(go);
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (transform.parent == null)
            DontDestroyOnLoad(gameObject);

        EnsureCanvas();
        Prewarm();
    }

    void OnEnable() => CoinGainEvents.GoldGained += HandleGoldGained;

    void OnDisable() => CoinGainEvents.GoldGained -= HandleGoldGained;

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void HandleGoldGained(int amount)
    {
        if (amount <= 0 || _canvasRect == null)
            return;

        // HUD が無いシーン（タイトル等）では演出しない。
        if (!PlayerWalletGoldHud.TryGetScreenPosition(out _))
            return;

        if (_active.Count >= Mathf.Max(1, maxConcurrentChips))
        {
            CoinGainChip merge = FindMergeTarget();
            if (merge != null)
            {
                merge.AddAmount(amount);
                return;
            }
        }

        SpawnChip(amount);
    }

    /// <summary>まだ飛んでいない最新のチップを優先。全部飛行中なら最新へ合算して取りこぼしを防ぐ。</summary>
    CoinGainChip FindMergeTarget()
    {
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (_active[i] != null && _active[i].IsMergeable)
                return _active[i];
        }

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            if (_active[i] != null)
                return _active[i];
        }

        return null;
    }

    void SpawnChip(int amount)
    {
        CoinGainChip chip = Rent();
        if (chip == null)
            return;

        _active.Add(chip);
        chip.Play(amount, ResolveSpawnPoint(), ResolveTargetLocalPoint, Release);
    }

    /// <summary>
    /// チップの出発点。**拾った場所から出す。**
    ///
    /// <para>
    /// 以前は画面左下の矩形からランダムに湧いて右上まで対角線を飛んでいたので、
    /// +1 のコインにしては移動が長く、どのコインの結果なのかも読めなかった。
    /// 座標が取れないとき（売却など）だけ画面中央寄りへ落とす。
    /// </para>
    /// </summary>
    Vector2 ResolveSpawnPoint()
    {
        Vector3? world = CoinGainEvents.LastGainWorldPoint;
        if (world.HasValue)
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 sp = cam.WorldToScreenPoint(world.Value);
                // カメラの後ろは画面座標が反転するので採用しない
                if (sp.z > 0f && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                        _canvasRect, sp, _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera,
                        out Vector2 local))
                {
                    return ClampInside(local);
                }
            }
        }

        return RandomSpawnPoint();
    }

    /// <summary>画面外へ出た分は縁に寄せる。画面の外から飛んでくるより、縁から出るほうが読める。</summary>
    Vector2 ClampInside(Vector2 local)
    {
        Rect rect = _canvasRect.rect;
        float mx = rect.width * 0.45f;
        float my = rect.height * 0.42f;
        return new Vector2(Mathf.Clamp(local.x, -mx, mx), Mathf.Clamp(local.y, -my, my));
    }

    Vector2 RandomSpawnPoint()
    {
        Rect rect = _canvasRect.rect;
        float x = Mathf.Lerp(spawnAreaMin.x, spawnAreaMax.x, Random.value);
        float y = Mathf.Lerp(spawnAreaMin.y, spawnAreaMax.y, Random.value);

        // 0..1 の画面比率を、中心原点のローカル座標へ変換する。
        return new Vector2((x - 0.5f) * rect.width, (y - 0.5f) * rect.height);
    }

    /// <summary>ウォレットHUDのスクリーン座標を、このキャンバスのローカル座標へ変換する。</summary>
    Vector2 ResolveTargetLocalPoint()
    {
        if (!PlayerWalletGoldHud.TryGetScreenPosition(out Vector2 screenPos))
        {
            Rect r = _canvasRect.rect;
            return new Vector2(0f, r.height * 0.42f);
        }

        Camera cam = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? _canvas.worldCamera
            : null;

        return RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screenPos, cam, out Vector2 local)
            ? local
            : Vector2.zero;
    }

    void EnsureCanvas()
    {
        _canvas = GetComponent<Canvas>();
        if (_canvas == null)
            _canvas = gameObject.AddComponent<Canvas>();

        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 5000;
        _canvasRect = (RectTransform)_canvas.transform;

        CanvasScaler scaler = GetComponent<CanvasScaler>();
        if (scaler == null)
            scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = referenceResolution;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
    }

    void Prewarm()
    {
        for (int i = 0; i < prewarmCount; i++)
        {
            CoinGainChip chip = CreateChip();
            if (chip != null)
                _inactive.Push(chip);
        }
    }

    CoinGainChip CreateChip()
    {
        if (_createdCount >= maxPoolSize)
            return null;

        _createdCount++;
        var go = new GameObject("CoinGainChip", typeof(RectTransform));
        go.transform.SetParent(_canvasRect, false);

        CoinGainChip chip = go.AddComponent<CoinGainChip>();
        chip.Initialize(ResolveFont(), fontSize, chipColor);
        return chip;
    }

    static TMP_FontAsset ResolveFont()
    {
        TMP_FontAsset hudFont = PlayerWalletGoldHud.ResolveLabelFont();
        return hudFont != null ? hudFont : TMP_Settings.defaultFontAsset;
    }

    CoinGainChip Rent()
    {
        while (_inactive.Count > 0)
        {
            CoinGainChip pooled = _inactive.Pop();
            if (pooled != null)
                return pooled;
        }

        return CreateChip();
    }

    void Release(CoinGainChip chip)
    {
        if (chip == null)
            return;

        _active.Remove(chip);
        if (_inactive.Count < maxPoolSize)
            _inactive.Push(chip);
        else
            Destroy(chip.gameObject);
    }
}
