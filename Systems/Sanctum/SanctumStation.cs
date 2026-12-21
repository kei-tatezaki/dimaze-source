using System;
using UnityEngine;

/// <summary>
/// 拠点の区画（2026-11-09。本人「決まった区画に入る」）。部屋に置いておくと、plotId に合う設備の定義を一覧から探し、
/// 今の段階の見た目を区画の位置に出す。段階が上がったら見た目を差し替えて、直した演出（SanctumRestoreFx）を出す。
/// 合う設備が無い区画は空のまま（後のアップデートで設備の定義を足せば埋まる）。
/// 設計: design/拠点_塔の聖域_直して広げる_設計.md
/// </summary>
public sealed class SanctumPlot : MonoBehaviour
{
    [Tooltip("区画の ID。設備の定義の plotId と合わせる。一度決めたら変えない")]
    public string plotId = "plot_forge";
    [Tooltip("区画の広さの目安（幅・奥行き m）。見た目のプレハブはこの中に収める")]
    public Vector2 size = new Vector2(4f, 3f);

    public SanctumStationDefinition Definition { get; private set; }
    public int Level { get; private set; } = -1;
    GameObject _look;

    void OnEnable()
    {
        Definition = SanctumCatalog.FindByPlot(plotId);
        SanctumProgressStore.LevelChanged += OnLevelChanged;
        if (Definition != null)
            Show(SanctumProgressStore.GetLevel(Definition.stationId), false);
    }

    void OnDisable() => SanctumProgressStore.LevelChanged -= OnLevelChanged;

    void OnLevelChanged(string id, int level)
    {
        if (Definition != null && id == Definition.stationId) Show(level, true);
    }

    void Show(int level, bool celebrate)
    {
        level = Mathf.Clamp(level, 0, Definition.MaxLevel);
        bool raised = Level >= 0 && level > Level;
        Level = level;
        if (_look != null) Destroy(_look);
        var prefab = Definition.stages.Length > level ? Definition.stages[level].lookPrefab : null;
        if (prefab != null)
        {
            _look = Instantiate(prefab, transform);
            _look.transform.localPosition = Vector3.zero;
            _look.transform.localRotation = Quaternion.identity;
        }
        if (celebrate && raised)
            SanctumRestoreFx.Play(transform, _look);
    }

    void OnDrawGizmos()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(1f, 0.8f, 0.3f, 0.6f);
        Gizmos.DrawWireCube(new Vector3(0f, 0.05f, size.y * 0.5f), new Vector3(size.x, 0.1f, size.y));
    }
}

/// <summary>直す（お金とかけらを払って 1 段上げる）。修繕の画面から呼ぶ。</summary>
public static class SanctumService
{
    public enum Result { Ok, Maxed, Locked, NotEnoughShards, NotEnoughGold, Unknown, NotEnoughMaterials }

    public static bool IsUnlocked(SanctumStationDefinition d) =>
        d != null && (string.IsNullOrEmpty(d.requiresStationId) || SanctumProgressStore.GetLevel(d.requiresStationId) >= d.requiresLevel);

    public static Result CanRestore(SanctumStationDefinition d, Func<int, bool> canAffordGold)
    {
        if (d == null) return Result.Unknown;
        int level = SanctumProgressStore.GetLevel(d.stationId);
        if (level >= d.MaxLevel) return Result.Maxed;
        if (!IsUnlocked(d)) return Result.Locked;
        var next = d.stages[level + 1];
        if (next.materials != null)
            foreach (var m in next.materials)
                if (m != null && !string.IsNullOrEmpty(m.id) && SanctumInventory.Count(m.id) < m.count) return Result.NotEnoughMaterials;
        if (SanctumProgressStore.Shards < next.shardCost) return Result.NotEnoughShards;
        if (next.goldCost > 0 && (canAffordGold == null || !canAffordGold(next.goldCost))) return Result.NotEnoughGold;
        return Result.Ok;
    }

    /// <summary>払って 1 段上げる。trySpendGold は「払えたら true」を返すお金の払い方。</summary>
    public static Result TryRestore(SanctumStationDefinition d, Func<int, bool> canAffordGold, Func<int, bool> trySpendGold)
    {
        var r = CanRestore(d, canAffordGold);
        if (r != Result.Ok) return r;
        int level = SanctumProgressStore.GetLevel(d.stationId);
        var next = d.stages[level + 1];
        if (next.goldCost > 0 && !trySpendGold(next.goldCost)) return Result.NotEnoughGold;
        if (next.materials != null)
            foreach (var m in next.materials)
                if (m != null && !string.IsNullOrEmpty(m.id)) SanctumInventory.TrySpend(m.id, m.count);
        // かけらと段を 1 回の保存で（間で落ちてかけらだけ減るのを防ぐ）
        if (!SanctumProgressStore.TrySpendShardsAndSetLevel(d.stationId, level + 1, next.shardCost))
            return Result.NotEnoughShards;
        SanctumProgressStore.SaveHubCheckpoint("設備を直した");   // 持ち物（素材・お金）も同時に確定
        return Result.Ok;
    }
}

/// <summary>直した瞬間の演出: 足元から光が立ち、新しい姿が下から伸びて出る。</summary>
public static class SanctumRestoreFx
{
    public static void Play(Transform at, GameObject newLook)
    {
        var host = new GameObject("SanctumRestoreFx");
        host.transform.position = at.position;
        host.AddComponent<SanctumRestoreFxRunner>().Begin(newLook);
    }
}

public sealed class SanctumRestoreFxRunner : MonoBehaviour
{
    GameObject look;
    Light glow;
    float t;
    Vector3 lookScale;

    public void Begin(GameObject newLook)
    {
        look = newLook;
        if (look != null) { lookScale = look.transform.localScale; look.transform.localScale = new Vector3(lookScale.x, lookScale.y * 0.05f, lookScale.z); }
        var lg = new GameObject("Glow");
        lg.transform.SetParent(transform, false);
        lg.transform.localPosition = Vector3.up * 1.2f;
        glow = lg.AddComponent<Light>();
        glow.type = LightType.Point; glow.color = new Color(1f, 0.85f, 0.55f); glow.range = 9f; glow.intensity = 0f; glow.shadows = LightShadows.None;
    }

    void Update()
    {
        t += Time.deltaTime;
        float k = Mathf.Clamp01(t / 0.9f);
        if (look != null)
        {
            float e = 1f - Mathf.Pow(1f - k, 3f);
            look.transform.localScale = new Vector3(lookScale.x, lookScale.y * Mathf.Lerp(0.05f, 1f, e), lookScale.z);
        }
        glow.intensity = t < 0.4f ? Mathf.Lerp(0f, 40f, t / 0.4f) : Mathf.Lerp(40f, 0f, (t - 0.4f) / 1.4f);
        if (t > 1.8f)
        {
            if (look != null) look.transform.localScale = lookScale;
            Destroy(gameObject);
        }
    }
}
