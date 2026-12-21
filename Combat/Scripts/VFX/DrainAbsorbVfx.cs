using UnityEngine;

/// <summary>
/// 吸収エフェクト。相手から自分へ、光の粒が弧を描いて吸い寄せられる。
///
/// 効かせどころは2つ。
/// ・**追尾する。** 生成位置に置きっぱなしだと、自分が動いた瞬間に嘘になる
/// ・**バラけて出て、まとまって着く。** 全部が同じ軌道だと1本の線に見えて「吸った」感じが出ない
/// </summary>
[DisallowMultipleComponent]
public sealed class DrainAbsorbVfx : MonoBehaviour
{
    [Header("粒")]
    [SerializeField] Renderer[] motes;
    [Tooltip("出るときのばらけ幅（m）。")]
    [SerializeField, Min(0f)] float spread = 0.55f;
    [Tooltip("弧の高さ。0 だと直線になって吸われている感じが出ない。")]
    [SerializeField, Min(0f)] float arcHeight = 0.85f;

    [Header("時間")]
    [SerializeField, Min(0.05f)] float travelSeconds = 0.42f;
    [Tooltip("粒ごとの出発のずれ。全部同時だと束で飛ぶ。")]
    [SerializeField, Min(0f)] float perMoteDelay = 0.045f;
    [SerializeField, Min(0.02f)] float fadeInSeconds = 0.08f;

    [Header("色")]
    [SerializeField] Color moteColor = new(0.65f, 1f, 0.55f, 1f);
    [SerializeField, Min(0f)] float emissionBoost = 3.2f;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorLegacyId = Shader.PropertyToID("_Color");

    MaterialPropertyBlock _mpb;
    Transform _target;          // 吸い込む側（プレイヤー）
    Vector3 _targetOffset;
    Vector3 _origin;
    Vector3[] _spreadOffsets;
    float[] _delays;
    float _elapsed;
    float _total;

    /// <summary>相手の位置から、追尾する対象へ吸わせる。</summary>
    public static DrainAbsorbVfx Play(
        DrainAbsorbVfx prefab, Vector3 fromWorld, Transform target, Vector3 targetOffset)
    {
        if (prefab == null || target == null)
            return null;

        DrainAbsorbVfx vfx = Instantiate(prefab, fromWorld, Quaternion.identity);
        vfx.Init(fromWorld, target, targetOffset);
        return vfx;
    }

    void Awake()
    {
        _mpb = new MaterialPropertyBlock();
        if (motes == null || motes.Length == 0)
            motes = GetComponentsInChildren<Renderer>(true);
    }

    void Init(Vector3 origin, Transform target, Vector3 targetOffset)
    {
        if (_mpb == null)
            _mpb = new MaterialPropertyBlock();
        if (motes == null || motes.Length == 0)
            motes = GetComponentsInChildren<Renderer>(true);

        _origin = origin;
        _target = target;
        _targetOffset = targetOffset;

        int n = motes.Length;
        _spreadOffsets = new Vector3[n];
        _delays = new float[n];
        for (int i = 0; i < n; i++)
        {
            // 決まった形にならないよう、球状にばらけさせる
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.6f;
            _spreadOffsets[i] = dir * (spread * Random.Range(0.35f, 1f));
            _delays[i] = perMoteDelay * i;
        }

        _elapsed = 0f;
        _total = travelSeconds + perMoteDelay * Mathf.Max(0, n - 1) + 0.05f;
        Apply();
    }

    void Update()
    {
        _elapsed += Time.deltaTime;
        if (_elapsed >= _total || _target == null)
        {
            Destroy(gameObject);
            return;
        }

        Apply();
    }

    void Apply()
    {
        if (motes == null || _spreadOffsets == null)
            return;

        // 追尾。吸い込む側が動いても線が繋がったままになる
        Vector3 dest = _target != null
            ? _target.position + _targetOffset
            : _origin;

        for (int i = 0; i < motes.Length; i++)
        {
            Renderer r = motes[i];
            if (r == null)
                continue;

            float t = Mathf.Clamp01((_elapsed - _delays[i]) / Mathf.Max(0.01f, travelSeconds));
            Vector3 start = _origin + _spreadOffsets[i];

            // 終わりに向けて加速。等速だと「流れている」だけで吸われて見えない
            float eased = t * t;
            Vector3 pos = Vector3.Lerp(start, dest, eased);
            // 弧。中間で持ち上げる
            pos.y += arcHeight * Mathf.Sin(Mathf.PI * t) * (1f - eased * 0.5f);
            r.transform.position = pos;

            // 着いたら消える。手前で薄くなると吸われた実感が減るので、ぎりぎりまで見せる
            float alphaIn = Mathf.Clamp01((_elapsed - _delays[i]) / fadeInSeconds);
            float alphaOut = 1f - Mathf.Clamp01((t - 0.85f) / 0.15f);
            Color c = moteColor * emissionBoost;
            c.a = moteColor.a * alphaIn * alphaOut;
            // 加算合成なので、色もアルファで落とす
            c.r *= c.a; c.g *= c.a; c.b *= c.a;

            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, c);
            _mpb.SetColor(ColorLegacyId, c);
            r.SetPropertyBlock(_mpb);

            // 近づくほど小さく＝吸い込まれて消える
            float scale = Mathf.Lerp(1f, 0.35f, eased);
            r.transform.localScale = Vector3.one * scale;
        }
    }

    /// <summary>ビルダーから配線するとき用。</summary>
    public void Configure(Renderer[] moteRenderers) => motes = moteRenderers;
}
