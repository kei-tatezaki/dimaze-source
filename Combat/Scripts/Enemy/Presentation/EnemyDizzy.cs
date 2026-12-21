using UnityEngine;

/// <summary>
/// 敵を「目を回した」状態にする入口（2026-11-12 本人「上からの落下攻撃でもくるくるするようにしよう」）。
/// ・その場で止める（よろけ: EnemyCombatVitality.TryBeginForcedTimedStun）
/// ・頭の上に「？」（EnemyConfusedMark）
/// ・ゴロツキ系は GorotsukiManaDrainDown の「目を回す」（星が回る・ふらふら揺れる）。それ以外の敵は頭の上に星だけ回す
/// </summary>
public static class EnemyDizzy
{
    public static void Play(Transform enemyRoot, float seconds)
    {
        if (enemyRoot == null || seconds <= 0f)
            return;
        var health = enemyRoot.GetComponentInChildren<Health>(true);
        if (health != null && health.IsDead)
            return;
        var vit = enemyRoot.GetComponentInChildren<EnemyCombatVitality>(true);
        if (vit != null)
            vit.TryBeginForcedTimedStun(seconds);
        EnemyConfusedMark.Show(enemyRoot);
        var goro = enemyRoot.GetComponentInChildren<GorotsukiManaDrainDown>(true);
        if (goro != null)
        {
            goro.PlayDizzy(seconds);
            return;
        }
        var stars = enemyRoot.GetComponent<EnemyDizzyStars>();
        if (stars == null) stars = enemyRoot.gameObject.AddComponent<EnemyDizzyStars>();
        stars.Play(seconds);
    }
}

/// <summary>頭の上を回る星（ゴロツキ以外の敵の「目を回す」）。必要になったときに付く。</summary>
public sealed class EnemyDizzyStars : MonoBehaviour
{
    const int Count = 3;
    const float Radius = 0.4f;
    const float SpinPerSecond = 1.4f;
    static Material s_mat;

    Transform _root;
    float _until, _start;
    float _height = -1f;
    Health _health;

    public void Play(float seconds)
    {
        if (_root == null || Time.time >= _until) _start = Time.time;
        _until = Mathf.Max(_until, Time.time + seconds);
        enabled = true;
    }

    void Awake() => _health = GetComponentInChildren<Health>(true);

    void LateUpdate()
    {
        bool on = Time.time < _until && (_health == null || !_health.IsDead);
        if (!on)
        {
            if (_root != null) { Destroy(_root.gameObject); _root = null; }
            enabled = false;
            return;
        }
        if (_root == null) Build();
        if (_height < 0f)
        {
            float top = transform.position.y + 1.6f;
            foreach (var r in GetComponentsInChildren<Renderer>())
                if (!(r is ParticleSystemRenderer) && r.enabled && r.transform != _root && !r.transform.IsChildOf(_root))
                    top = Mathf.Max(top, r.bounds.max.y);
            _height = Mathf.Clamp(top - transform.position.y, 0.8f, 6f);
        }
        float k = Mathf.Clamp01((Time.time - _start) / 0.2f) * Mathf.Clamp01((_until - Time.time) / 0.2f);
        _root.position = transform.position + Vector3.up * (_height * 0.92f + 0.1f + 0.04f * Mathf.Sin(Time.time * 5f));
        Camera cam = Camera.main;
        float spin = Time.time * SpinPerSecond * Mathf.PI * 2f;
        for (int i = 0; i < _root.childCount; i++)
        {
            Transform c = _root.GetChild(i);
            float a = spin + i * Mathf.PI * 2f / Count;
            c.localPosition = new Vector3(Mathf.Cos(a) * Radius, 0.05f * Mathf.Sin(a * 2f), Mathf.Sin(a) * Radius);
            c.localScale = Vector3.one * 0.34f * k * (0.85f + 0.15f * Mathf.Sin(Time.time * 9f + i));
            if (cam != null) c.rotation = Quaternion.LookRotation(c.position - cam.transform.position, cam.transform.up) * Quaternion.Euler(0f, 0f, Time.time * 200f + i * 40f);
        }
    }

    void OnDisable()
    {
        if (_root != null) { Destroy(_root.gameObject); _root = null; }
    }

    void Build()
    {
        _root = new GameObject("DizzyStars").transform;
        Material m = Mat();
        for (int i = 0; i < Count; i++)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "Star" + i;
            Destroy(q.GetComponent<Collider>());
            var r = q.GetComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            q.transform.SetParent(_root, false);
        }
    }

    static Material Mat()
    {
        if (s_mat != null) return s_mat;
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        var m = new Material(sh) { name = "EnemyDizzyStar (runtime)", hideFlags = HideFlags.DontSave };
        if (m.HasProperty("_Surface"))
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 2f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        }
        m.renderQueue = 3100;
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "EnemyDizzyStar", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = Mathf.Atan2(dy, dx) + Mathf.PI * 0.5f;
                float f = Mathf.Abs(Mathf.Repeat(ang / (Mathf.PI * 2f) * 5f, 1f) - 0.5f) * 2f;
                float edge = Mathf.Lerp(0.95f, 0.42f, f);
                float a = Mathf.Clamp01((edge - r) / 0.08f);
                float glow = Mathf.Clamp01(1f - r) * 0.35f;
                px[y * N + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a + glow));
            }
        tex.SetPixels(px);
        tex.Apply();
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        m.mainTexture = tex;
        Color c = new Color(1f, 0.88f, 0.35f, 1f) * 3.2f; c.a = 1f;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        m.color = c;
        s_mat = m;
        return m;
    }
}
