using UnityEngine;

/// <summary>
/// タイトル背景の 1 レイヤー分の挙動。
/// 明滅・回転・テクスチャスクロール・スケール脈動を担当する。
///
/// 位相の基準時刻は <see cref="TitleBackdropController"/> が 1 つだけ持ち、
/// 各レイヤーは <see cref="phaseOffsetSeconds"/> のズレだけを持つ。
/// これによりゲート → 光柱 → 塔 → ロゴ の因果が読み取れる。
/// </summary>
[DisallowMultipleComponent]
public class TitleBackdropLayer : MonoBehaviour
{
    public enum DimGroup
    {
        /// <summary>空・雲など、寄ったときに落としてよい奥のレイヤー。</summary>
        Far = 0,
        /// <summary>ゲート・光柱。寄ってもあまり落とさない。</summary>
        Mid = 1,
        /// <summary>塔・地面。基本落とさない。</summary>
        Near = 2,
    }

    [Header("グループ")]
    [Tooltip("Approach 時の一括減光の対象グループ。")]
    [SerializeField] DimGroup dimGroup = DimGroup.Far;

    [Header("明滅")]
    [Tooltip("明滅の振れ幅。0 で明滅なし。1.0 と 1.45 の間で振らせたいなら base=1.0 / amp=0.45。")]
    [SerializeField] float brightnessBase = 1f;
    [SerializeField] float brightnessAmplitude = 0f;
    [Tooltip("共通クロックからの位相ずれ(秒)。ゲート 0 / 光柱 0.15 / 塔 0.35 / ロゴ 0.70。")]
    [SerializeField] float phaseOffsetSeconds = 0f;

    [Header("回転")]
    [Tooltip("Z 軸回転(度/秒)。スプライトを画面内で回す。")]
    [SerializeField] float spinZDegPerSec = 0f;
    [Tooltip("Y 軸回転(度/秒)。渦を水平クアッドとして回す用。")]
    [SerializeField] float spinYDegPerSec = 0f;

    [Header("楕円スワール")]
    [Tooltip("UV を楕円空間で回す(度/秒)。DIMAZE/Title/EllipseSwirl マテリアルが必要。\n" +
             "Transform を回さないので、素材に焼き込まれたパースが崩れない。")]
    [SerializeField] float swirlDegPerSec = 0f;

    [Header("カメラ揺れの打ち消し")]
    [Tooltip("カメラの Idle 揺れ(ボブ + マウス追従)を何割打ち消すか。\n" +
             "1 で画面上に完全固定。塔と地面は 1、奥のレイヤーは 0 のままにする。\n" +
             "Approach / Dive の寄りは打ち消さないので、寄りの手応えは残る。")]
    [SerializeField, Range(0f, 1f)] float cameraSwayCancel = 0f;

    [Header("テクスチャスクロール")]
    [Tooltip("マテリアルの _MainTex オフセットを動かす(単位/秒)。SpriteRenderer では効かない。")]
    [SerializeField] Vector2 textureScrollPerSec = Vector2.zero;

    [Header("スケール脈動")]
    [Tooltip("横方向のスケール振れ幅(比率)。0.04 で ±4%。")]
    [SerializeField] float scalePulseX = 0f;
    [SerializeField] float scalePulseY = 0f;

    Renderer _renderer;
    SpriteRenderer _sprite;
    MaterialPropertyBlock _mpb;
    Material _instancedMat;
    Color _baseColor = Color.white;
    Vector3 _baseScale = Vector3.one;
    Vector3 _basePosition;
    Vector2 _scrollAccum;
    float _swirlDeg;

    float _groupDim = 1f;
    float _energy;                 // Dive 中の追い込み (0..1)
    static readonly int ColorId      = Shader.PropertyToID("_Color");
    static readonly int BaseColorId  = Shader.PropertyToID("_BaseColor");
    static readonly int SwirlAngleId = Shader.PropertyToID("_SwirlAngle");

    public DimGroup Group => dimGroup;

    void Awake()
    {
        _renderer = GetComponent<Renderer>();
        _sprite   = _renderer as SpriteRenderer;
        _baseScale    = transform.localScale;
        _basePosition = transform.localPosition;

        if (_sprite != null)
        {
            _baseColor = _sprite.color;
        }
        else if (_renderer != null)
        {
            _mpb = new MaterialPropertyBlock();
            Material m = _renderer.sharedMaterial;
            if (m != null)
            {
                if (m.HasProperty(BaseColorId))   _baseColor = m.GetColor(BaseColorId);
                else if (m.HasProperty(ColorId))  _baseColor = m.GetColor(ColorId);
            }
        }
    }

    /// <summary>Approach 時の一括減光。1 で等倍。</summary>
    public void SetGroupDim(float dim) => _groupDim = Mathf.Max(0f, dim);

    /// <summary>Dive 中のエネルギー追い込み。0 で通常、1 で最大。</summary>
    public void SetEnergy(float energy) => _energy = Mathf.Clamp01(energy);

    /// <summary>
    /// <see cref="TitleBackdropController"/> から毎フレーム呼ばれる。
    /// レイヤー側で Update を持たないのは、共通クロックの一貫性を壊さないため。
    /// </summary>
    public void Tick(float clock, float deltaTime)
    {
        float phase = (clock + phaseOffsetSeconds) * Mathf.PI * 2f;
        float wave  = Mathf.Sin(phase);

        if (spinZDegPerSec != 0f)
            transform.Rotate(0f, 0f, spinZDegPerSec * deltaTime, Space.Self);
        if (spinYDegPerSec != 0f)
            transform.Rotate(0f, spinYDegPerSec * deltaTime, 0f, Space.Self);

        if (swirlDegPerSec != 0f)
        {
            // Dive ではゲートの渦も一緒に巻き上げる
            float swirlSpeed = 1f + _energy * 4.0f;
            _swirlDeg += swirlDegPerSec * deltaTime * swirlSpeed;
            if (_swirlDeg >= 360f)      _swirlDeg -= 360f;
            else if (_swirlDeg <= -360f) _swirlDeg += 360f;

            Material m = InstancedMaterial();
            if (m != null && m.HasProperty(SwirlAngleId))
                m.SetFloat(SwirlAngleId, _swirlDeg);
        }

        if (textureScrollPerSec != Vector2.zero && _renderer != null && _sprite == null)
        {
            // Dive では光柱を一気に加速させる
            float speed = 1f + _energy * 7.8f;
            _scrollAccum += textureScrollPerSec * (deltaTime * speed);
            _scrollAccum.x -= Mathf.Floor(_scrollAccum.x);
            _scrollAccum.y -= Mathf.Floor(_scrollAccum.y);
            InstancedMaterial()?.SetTextureOffset("_MainTex", _scrollAccum);
        }

        if (scalePulseX != 0f || scalePulseY != 0f)
        {
            transform.localScale = new Vector3(
                _baseScale.x * (1f + wave * scalePulseX),
                _baseScale.y * (1f + wave * scalePulseY),
                _baseScale.z);
        }

        ApplyBrightness(brightnessBase + wave * brightnessAmplitude);
    }

    /// <summary>
    /// カメラの Idle 揺れを打ち消して、このレイヤーを画面上に固定する。
    ///
    /// 透視カメラの「平行移動だけ」なら、被写体を同じ XY だけ動かせば
    /// 奥行きに関係なく画面上の位置は 1px も変わらない。だから深度補正はいらない。
    /// <see cref="TitleCameraRig"/> の LateUpdate から、カメラ位置を確定した直後に呼ばれる。
    /// </summary>
    public void ApplyCameraSway(Vector3 idleSway)
    {
        if (cameraSwayCancel <= 0f) return;
        transform.localPosition = _basePosition + idleSway * cameraSwayCancel;
    }

    Material InstancedMaterial()
    {
        if (_instancedMat != null) return _instancedMat;
        if (_renderer == null)     return null;
        _instancedMat = _renderer.material;   // レンダラごとのインスタンスを 1 度だけ作る
        return _instancedMat;
    }

    void OnDestroy()
    {
        if (_instancedMat != null) Destroy(_instancedMat);
    }

    void ApplyBrightness(float pulse)
    {
        // Dive では明滅の上に一気に光量を足す
        float mul = Mathf.Max(0f, pulse) * _groupDim * (1f + _energy * 1.6f);
        Color c = new Color(_baseColor.r * mul, _baseColor.g * mul, _baseColor.b * mul, _baseColor.a);

        if (_sprite != null)
        {
            _sprite.color = c;
            return;
        }
        if (_renderer == null || _mpb == null)
            return;

        _renderer.GetPropertyBlock(_mpb);
        _mpb.SetColor(BaseColorId, c);
        _mpb.SetColor(ColorId, c);
        _renderer.SetPropertyBlock(_mpb);
    }

    /// <summary>アルファだけを外から乗算する(ロゴや UI のフェード用)。</summary>
    public void SetAlphaMultiplier(float a)
    {
        Color c = _baseColor; c.a *= Mathf.Clamp01(a);
        if (_sprite != null) { _sprite.color = c; return; }
        if (_renderer == null || _mpb == null) return;
        _renderer.GetPropertyBlock(_mpb);
        _mpb.SetColor(BaseColorId, c);
        _mpb.SetColor(ColorId, c);
        _renderer.SetPropertyBlock(_mpb);
    }
}
