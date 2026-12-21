using TMPro;
using UnityEngine;

/// <summary>
/// 敵の頭上に「？」を出す。中断された側の反応を見せるための記号。
///
/// 中断が成立したことは、プレイヤー側の演出（スロー・光り）だけでは
/// 「自分が何かした」までしか伝わらない。相手が止まって困っている絵があって初めて
/// 「相手の企てを潰した」になる。メタルギアの「？」と同じ役割。
///
/// 実時間で動かす。ヒットストップやスロー中に出るので、
/// スケール依存にすると出た瞬間が見えなくなる。
/// </summary>
public static class EnemyConfusedMark
{
    public static string MarkText { get; set; } = "?";
    public static Color MarkColor { get; set; } = new(1f, 0.92f, 0.3f, 1f);

    /// <summary>敵の頭の上にどれだけ浮かせるか（体の高さに対する比率＋固定オフセット）。</summary>
    public static float HeightRatio { get; set; } = 1.0f;
    public static float HeightOffset { get; set; } = 0.55f;

    public static float FontSize { get; set; } = 5.5f;

    public static float PopSeconds { get; set; } = 0.12f;
    public static float HoldSeconds { get; set; } = 0.55f;
    public static float FadeSeconds { get; set; } = 0.3f;

    /// <summary>飛び出すときの縦の動き（m）。</summary>
    public static float RiseDistance { get; set; } = 0.35f;

    public static void Show(Transform enemyRoot)
    {
        if (enemyRoot == null)
            return;

        // 同じ敵に重ねて出さない。連続で中断されたら出し直す。
        EnemyConfusedMarkRunner existing = enemyRoot.GetComponentInChildren<EnemyConfusedMarkRunner>(true);
        if (existing != null)
        {
            existing.Restart();
            return;
        }

        Vector3 top = ResolveHeadTop(enemyRoot);

        var go = new GameObject("EnemyConfusedMark");
        go.transform.SetParent(enemyRoot, worldPositionStays: true);
        go.transform.position = top;

        var text = go.AddComponent<TextMeshPro>();
        text.text = MarkText;
        text.fontSize = FontSize;
        text.color = MarkColor;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = false;
        text.raycastTarget = false;

        // 常に手前に出す。敵の体や壁に隠れると意味がない。
        Renderer textRenderer = go.GetComponent<Renderer>();
        if (textRenderer != null)
            textRenderer.sortingOrder = 500;

        var runner = go.AddComponent<EnemyConfusedMarkRunner>();
        runner.Configure(text, top);
    }

    static Vector3 ResolveHeadTop(Transform root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        Bounds bounds = default;
        bool has = false;

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || r is ParticleSystemRenderer or TrailRenderer or LineRenderer)
                continue;
            if (r.GetComponentInParent<Canvas>(true) != null)
                continue;

            if (!has)
            {
                bounds = r.bounds;
                has = true;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        if (!has)
            return root.position + Vector3.up * 2f;

        float y = bounds.min.y + bounds.size.y * HeightRatio + HeightOffset;
        return new Vector3(bounds.center.x, y, bounds.center.z);
    }
}

[DisallowMultipleComponent]
sealed class EnemyConfusedMarkRunner : MonoBehaviour
{
    TextMeshPro _text;
    Vector3 _basePosition;
    float _startedUnscaled;

    public void Configure(TextMeshPro text, Vector3 basePosition)
    {
        _text = text;
        _basePosition = basePosition;
        _startedUnscaled = Time.unscaledTime;
        transform.localScale = Vector3.zero;
    }

    public void Restart()
    {
        _startedUnscaled = Time.unscaledTime;
    }

    void LateUpdate()
    {
        if (_text == null)
        {
            Destroy(gameObject);
            return;
        }

        float pop = Mathf.Max(0.01f, EnemyConfusedMark.PopSeconds);
        float hold = Mathf.Max(0f, EnemyConfusedMark.HoldSeconds);
        float fade = Mathf.Max(0.01f, EnemyConfusedMark.FadeSeconds);
        float total = pop + hold + fade;

        float elapsed = Time.unscaledTime - _startedUnscaled;
        if (elapsed >= total)
        {
            Destroy(gameObject);
            return;
        }

        float rise;
        float alpha;
        float scale;

        if (elapsed < pop)
        {
            float t = elapsed / pop;
            // 少し行き過ぎて戻る。ポンと出る感じ。
            scale = Mathf.LerpUnclamped(0f, 1f, 1f - Mathf.Pow(1f - t, 3f)) * (1f + 0.25f * Mathf.Sin(t * Mathf.PI));
            rise = EnemyConfusedMark.RiseDistance * t;
            alpha = t;
        }
        else if (elapsed < pop + hold)
        {
            scale = 1f;
            rise = EnemyConfusedMark.RiseDistance;
            alpha = 1f;
        }
        else
        {
            float t = (elapsed - pop - hold) / fade;
            scale = 1f;
            rise = EnemyConfusedMark.RiseDistance + t * 0.25f;
            alpha = 1f - t;
        }

        transform.position = _basePosition + Vector3.up * rise;
        transform.localScale = Vector3.one * scale;

        Color c = EnemyConfusedMark.MarkColor;
        c.a = Mathf.Clamp01(alpha);
        _text.color = c;

        // カメラの方を向かせる。3Dテキストなので背面から見ると裏返る。
        Camera cam = Camera.main;
        if (cam != null)
            transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position, Vector3.up);
    }
}
