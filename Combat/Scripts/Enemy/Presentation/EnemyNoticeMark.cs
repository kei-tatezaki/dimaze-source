using UnityEngine;

/// <summary>
/// 敵がプレイヤーに気づいた瞬間、頭上に出る「!」マーク。
/// フォント／プレハブ／ローカライズ不要にするため、縦棒＋点の2枚のクアッドで描画する
/// （GhostImmuneTextPopup と同じ方式）。ポンと跳ねてから少し留まり、縮んで消える。
/// </summary>
[DisallowMultipleComponent]
public class EnemyNoticeMark : MonoBehaviour
{
    /// <summary>ワールド座標に「!」を出す。anchor を渡すとその頭上に追従する。</summary>
    public static EnemyNoticeMark Spawn(Transform anchor, Vector3 worldPosition, Color color, float size = 0.55f)
    {
        var go = new GameObject("EnemyNoticeMark");
        go.transform.position = worldPosition;
        EnemyNoticeMark mark = go.AddComponent<EnemyNoticeMark>();
        mark._anchor = anchor;
        mark._anchorOffset = anchor != null ? worldPosition - anchor.position : Vector3.zero;
        mark.Build(color, size);
        return mark;
    }

    const float LifeSeconds = 1.15f;
    const float PopSeconds = 0.18f;
    const float FadeStart01 = 0.7f;

    Transform _anchor;
    Vector3 _anchorOffset;
    Transform _markRoot;
    float _elapsed;

    void Build(Color color, float size)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Unlit/Color")
            ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        mat.color = color;

        _markRoot = new GameObject("Mark").transform;
        _markRoot.SetParent(transform, false);
        _markRoot.localScale = Vector3.zero;

        // 縦棒
        CreateQuad(mat, new Vector3(0f, size * 0.22f, 0f), new Vector3(size * 0.22f, size * 0.72f, 1f));
        // 点
        CreateQuad(mat, new Vector3(0f, -size * 0.36f, 0f), new Vector3(size * 0.22f, size * 0.22f, 1f));
    }

    void CreateQuad(Material mat, Vector3 localPos, Vector3 localScale)
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Collider col = quad.GetComponent<Collider>();
        if (col != null)
            Destroy(col);

        quad.transform.SetParent(_markRoot, false);
        quad.transform.localPosition = localPos;
        quad.transform.localScale = localScale;

        var mr = quad.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    void LateUpdate()
    {
        _elapsed += Time.deltaTime;

        if (_anchor != null)
            transform.position = _anchor.position + _anchorOffset;

        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 toCam = transform.position - cam.transform.position;
            if (toCam.sqrMagnitude > 1e-6f)
                transform.rotation = Quaternion.LookRotation(toCam, Vector3.up);
        }

        if (_markRoot != null)
            _markRoot.localScale = Vector3.one * EvaluateScale();

        if (_elapsed >= LifeSeconds)
            Destroy(gameObject);
    }

    float EvaluateScale()
    {
        // 立ち上がりはオーバーシュートさせて「ポン」と出す。
        if (_elapsed < PopSeconds)
        {
            float t = _elapsed / PopSeconds;
            return Mathf.LerpUnclamped(0f, 1f, 1f - Mathf.Pow(1f - t, 3f)) * 1.25f;
        }

        float k = Mathf.Clamp01(_elapsed / LifeSeconds);
        float settle = _elapsed < PopSeconds * 2f
            ? Mathf.Lerp(1.25f, 1f, (_elapsed - PopSeconds) / PopSeconds)
            : 1f;

        if (k <= FadeStart01)
            return settle;

        float fade = 1f - (k - FadeStart01) / (1f - FadeStart01);
        return settle * Mathf.Max(0f, fade);
    }
}
