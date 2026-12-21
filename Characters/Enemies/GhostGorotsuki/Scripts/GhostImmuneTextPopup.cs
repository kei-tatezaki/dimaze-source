using UnityEngine;

/// <summary>
/// 幽霊系がスキル以外のダメージを弾いたときに出す「無効」フィードバック。
/// 言語非依存にするため、テキストではなく赤い × マークを2本のクロスしたクアッドで描画し、
/// 少し浮かせて縮小し自壊する。フォント／ローカライズ不要。
/// </summary>
[DisallowMultipleComponent]
public class GhostImmuneTextPopup : MonoBehaviour
{
    public static void Spawn(Vector3 worldPosition, Color color, float size = 0.55f)
    {
        var go = new GameObject("GhostImmuneMark");
        go.transform.position = worldPosition;
        GhostImmuneTextPopup mark = go.AddComponent<GhostImmuneTextPopup>();
        mark.Build(color, size);
    }

    [SerializeField] float lifeSeconds = 0.6f;
    [SerializeField] Vector3 riseVelocity = new Vector3(0f, 0.6f, 0f);

    Transform markRoot;
    Vector3 velocity;
    float elapsed;

    void Build(Color color, float size)
    {
        velocity = riseVelocity;

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Unlit/Color")
            ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        mat.color = color;

        markRoot = new GameObject("Mark").transform;
        markRoot.SetParent(transform, false);

        CreateBar(mat, size, 45f);
        CreateBar(mat, size, -45f);
    }

    void CreateBar(Material mat, float size, float angleZ)
    {
        var bar = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Collider col = bar.GetComponent<Collider>();
        if (col != null)
            Destroy(col);

        bar.transform.SetParent(markRoot, false);
        bar.transform.localScale = new Vector3(size, size * 0.24f, 1f);
        bar.transform.localRotation = Quaternion.Euler(0f, 0f, angleZ);

        var mr = bar.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    void LateUpdate()
    {
        elapsed += Time.deltaTime;
        transform.position += velocity * Time.deltaTime;
        velocity *= 0.9f;

        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 toCam = transform.position - cam.transform.position;
            if (toCam.sqrMagnitude > 1e-6f)
                transform.rotation = Quaternion.LookRotation(toCam, Vector3.up);
        }

        // 終盤に縮んで消える
        float k = Mathf.Clamp01(elapsed / Mathf.Max(0.05f, lifeSeconds));
        if (markRoot != null && k > 0.65f)
        {
            float s = 1f - (k - 0.65f) / 0.35f;
            markRoot.localScale = Vector3.one * Mathf.Max(0f, s);
        }

        if (elapsed >= lifeSeconds)
            Destroy(gameObject);
    }
}
