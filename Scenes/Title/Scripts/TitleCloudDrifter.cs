using UnityEngine;

/// <summary>
/// 雲塊 1 個分の挙動。横に流し、画面外に出たら反対側へ巻き戻す。
/// 塊ごとに速度・位相をばらけさせることで、7 枚のスプライトの使い回しを目立たなくする。
/// </summary>
[DisallowMultipleComponent]
public class TitleCloudDrifter : MonoBehaviour
{
    [Header("流れ")]
    [Tooltip("横方向の速度(ワールド単位/秒)。右が正。奥の雲は +0.4〜0.8、手前は -1.1〜-1.7 相当。")]
    [SerializeField] float driftPerSec = -0.4f;

    [Header("ループ範囲")]
    [Tooltip("この X を越えたら反対側へ巻き戻す。左端。")]
    [SerializeField] float wrapMinX = -26f;
    [Tooltip("この X を越えたら反対側へ巻き戻す。右端。")]
    [SerializeField] float wrapMaxX = 26f;

    [Header("透明度ゆらぎ")]
    [Tooltip("振れ幅(比率)。0.08 で ±8%。")]
    [SerializeField] float alphaWobble = 0.08f;
    [Tooltip("周期(秒)。塊ごとに 9〜13 秒でばらけさせる。")]
    [SerializeField] float wobblePeriod = 11f;
    [Tooltip("位相(0〜1)。塊ごとにランダムに散らす。")]
    [SerializeField, Range(0f, 1f)] float wobblePhase01 = 0f;

    SpriteRenderer _sprite;
    float _baseAlpha = 1f;
    float _groupDim = 1f;

    void Awake()
    {
        _sprite = GetComponent<SpriteRenderer>();
        if (_sprite != null)
            _baseAlpha = _sprite.color.a;

        if (wrapMaxX <= wrapMinX)
        {
            Debug.LogWarning("[TitleCloudDrifter] wrapMaxX が wrapMinX 以下です。ループしません。", this);
            wrapMaxX = wrapMinX + 1f;
        }
    }

    /// <summary>Approach 時の一括減光。</summary>
    public void SetGroupDim(float dim) => _groupDim = Mathf.Max(0f, dim);

    /// <summary><see cref="TitleBackdropController"/> から毎フレーム呼ばれる。</summary>
    public void Tick(float clock, float deltaTime)
    {
        Vector3 p = transform.localPosition;
        p.x += driftPerSec * deltaTime;

        float span = wrapMaxX - wrapMinX;
        if (p.x > wrapMaxX)      p.x -= span;
        else if (p.x < wrapMinX) p.x += span;
        transform.localPosition = p;

        if (_sprite == null)
            return;

        float t = wobblePeriod > 0.01f ? (Time.time / wobblePeriod + wobblePhase01) : 0f;
        float wave = Mathf.Sin(t * Mathf.PI * 2f);
        Color c = _sprite.color;
        c.a = Mathf.Clamp01(_baseAlpha * (1f + wave * alphaWobble) * _groupDim);
        _sprite.color = c;
    }

    /// <summary>速度と位相をばらけさせる。シーン構築ツールから呼ぶ想定。</summary>
    public void Randomize(float minDrift, float maxDrift, int seed)
    {
        Random.State s = Random.state;
        Random.InitState(seed);
        driftPerSec   = Random.Range(minDrift, maxDrift);
        wobblePeriod  = Random.Range(9f, 13f);
        wobblePhase01 = Random.value;
        Random.state  = s;
    }
}
