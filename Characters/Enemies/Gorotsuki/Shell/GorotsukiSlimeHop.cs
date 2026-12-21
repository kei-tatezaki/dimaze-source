using UnityEngine;

/// <summary>
/// 殻が剥がれたごろつきの跳ね逃げ（2026-10-28 本人「クネクネじゃなくて、スライムみたいに跳ねて逃げる」）。
/// Animator のあと（LateUpdate）に Armature を上下させ、着地でつぶれ・空中で縦に伸びる。
/// 前に進むのは空中だけ（<see cref="MoveFactor"/> を AI が速さに掛ける）。<see cref="Amount"/> を AI が 0〜1 で入れる。
/// </summary>
[DisallowMultipleComponent]
public sealed class GorotsukiSlimeHop : MonoBehaviour
{
    [Tooltip("1 回の跳ねの秒数。")]
    [SerializeField, Min(0.15f)] float period = 0.46f;
    [Tooltip("1 回のうち空中にいる割合。")]
    [SerializeField, Range(0.3f, 0.9f)] float airFraction = 0.68f;
    [Tooltip("跳ねる高さ（m）。")]
    [SerializeField, Min(0f)] float height = 0.38f;
    [Tooltip("着地でつぶれる量（縦が 1 − これ）。")]
    [SerializeField, Range(0f, 0.6f)] float squash = 0.32f;
    [Tooltip("踏み切り・着地の直前に縦へ伸びる量。")]
    [SerializeField, Range(0f, 0.6f)] float stretch = 0.2f;
    [Tooltip("つぶれたとき横に広がる割合（縦の縮みに対して）。")]
    [SerializeField, Range(0f, 1.5f)] float bulge = 0.65f;
    [Tooltip("0 → 1 へ入っていく速さ。")]
    [SerializeField, Min(0.1f)] float blendSpeed = 5f;
    [SerializeField] AudioClip landClip;
    [SerializeField, Range(0f, 1f)] float landVolume = 0.35f;

    /// <summary>0 = 跳ねない、1 = 全力で跳ねる。</summary>
    public float Amount { get; set; }

    /// <summary>移動の速さに掛ける値。空中は 1/airFraction（平均で 1）、地面は 0。跳ねていないときは 1。</summary>
    public float MoveFactor { get; private set; } = 1f;

    /// <summary>今、地面についているか。</summary>
    public bool Grounded { get; private set; } = true;

    Transform _arm;
    Vector3 _basePos, _finalPos, _baseScale, _finalScale;
    bool _init;
    float _k;
    float _phase;
    bool _wasAir;
    int _upAxis = 1;

    void Awake()
    {
        _arm = transform.Find("Armature");
        if (_arm == null)
        {
            var smr = GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null && smr.rootBone != null) _arm = smr.rootBone.parent;
        }
        if (_arm == null) { enabled = false; return; }
        // Armature のどの軸が上を向いているか（拡大縮小を縦横に分けるため）
        Vector3 u = _arm.InverseTransformDirection(transform.up);
        float ax = Mathf.Abs(u.x), ay = Mathf.Abs(u.y), az = Mathf.Abs(u.z);
        _upAxis = ay >= ax && ay >= az ? 1 : (ax >= az ? 0 : 2);
    }

    void OnDisable() => Restore();

    void Restore()
    {
        if (_arm != null && _init)
        {
            _arm.localPosition = _basePos;
            _arm.localScale = _baseScale;
        }
        _init = false;
    }

    void LateUpdate()
    {
        _k = Mathf.MoveTowards(_k, Mathf.Clamp01(Amount), Time.deltaTime * blendSpeed);
        if (_k <= 0.001f)
        {
            if (_init) Restore();
            MoveFactor = 1f;
            Grounded = true;
            return;
        }

        // Animator が書いた値か、前のフレームに自分が書いた値のままか（書いていなければ前の土台を使う）
        Vector3 curP = _arm.localPosition, curS = _arm.localScale;
        Vector3 baseP = _init && (curP - _finalPos).sqrMagnitude < 1e-10f ? _basePos : curP;
        Vector3 baseS = _init && (curS - _finalScale).sqrMagnitude < 1e-10f ? _baseScale : curS;

        _phase += Time.deltaTime / period;
        if (_phase >= 1f) _phase -= Mathf.Floor(_phase);
        bool air = _phase < airFraction;
        float y = 0f, sy = 1f;
        if (air)
        {
            float u = _phase / airFraction;
            y = 4f * height * u * (1f - u);
            // 踏み切りと着地の近くほど縦に伸びる（速く動いている所）。てっぺんで丸
            float v = Mathf.Abs(1f - 2f * u);
            sy = 1f + stretch * v * v;
        }
        else
        {
            float u = (_phase - airFraction) / (1f - airFraction);
            sy = 1f - squash * Mathf.Sin(u * Mathf.PI);
        }
        if (air && !_wasAir) { }   // 踏み切り
        if (!air && _wasAir) Land();
        _wasAir = air;
        Grounded = !air;
        MoveFactor = Mathf.Lerp(1f, air ? 1f / airFraction : 0f, _k);

        y *= _k;
        sy = Mathf.Lerp(1f, sy, _k);
        float sx = 1f + (1f - sy) * bulge;   // 縦に縮めば横に広がる、伸びれば細る

        // 位置: 親の空間での上向き（親の大きさで割る）
        Transform parent = _arm.parent;
        Vector3 upLocal = parent != null ? parent.InverseTransformDirection(transform.up) : Vector3.up;
        float parentScale = parent != null ? Mathf.Max(1e-4f, parent.lossyScale.y) : 1f;
        _arm.localPosition = baseP + upLocal.normalized * (y / parentScale);

        Vector3 s = new Vector3(sx, sx, sx);
        s[_upAxis] = sy;
        _arm.localScale = Vector3.Scale(baseS, s);

        _basePos = baseP; _baseScale = baseS;
        _finalPos = _arm.localPosition; _finalScale = _arm.localScale;
        _init = true;
    }

    void Land()
    {
        if (landClip != null && _k > 0.5f)
            CombatOneShotAudio.PlayAtPoint(landClip, transform.position, landVolume, 0.9f, 1.15f, emitWorldSound: false, spatialBlend: 0.8f);
    }
}
