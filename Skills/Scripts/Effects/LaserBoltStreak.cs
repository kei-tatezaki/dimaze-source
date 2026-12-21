using UnityEngine;

/// <summary>
/// 飛んでいくレーザー弾（シューティングゲームの弾）の尾を伸ばす。
///
/// 弾の見た目は「頭が今の位置、尾が後ろへ伸びた光の筋」。最初から尾が全長あると、
/// 撃った瞬間に尾が撃ち手の体の<b>後ろ</b>まで突き抜けて、背中から出てきたように見える。
/// そこで尾の長さを<b>実際に飛んだ距離</b>で頭打ちにする ―― 銃口から伸び出して見える。
///
/// 子の LineRenderer（ローカル空間、+Z が頭）の 0 番目の点を後ろへずらすだけ。
/// 奔流（Pulse）の筋はテクスチャを流して、弾の中をエネルギーが走って見えるようにする。
/// </summary>
[DisallowMultipleComponent]
public sealed class LaserBoltStreak : MonoBehaviour
{
    [Tooltip("尾を伸ばす線（ローカル空間の 2 点。0 番が尾、1 番が頭）。空なら子から全部拾う。")]
    [SerializeField] LineRenderer[] streaks;
    [Tooltip("流す筋の線。空なら流さない。")]
    [SerializeField] LineRenderer pulse;
    [SerializeField] float pulseScrollSpeed = 6f;
    [Tooltip("太さの明滅の強さ。")]
    [SerializeField, Range(0f, 0.5f)] float flicker = 0.15f;

    [Header("輪（スキルアイコンの、光線に巻き付く輪）")]
    [Tooltip("輪の線のマテリアル。空なら尾の線と同じもの。")]
    [SerializeField] Material ringMaterial;
    [SerializeField] Color ringColor = new(1f, 0.62f, 0.42f, 1f);
    [SerializeField, Min(0)] int ringCount = 3;
    [SerializeField, Min(0.01f)] float ringRadius = 0.36f;
    [SerializeField, Min(0.005f)] float ringWidth = 0.06f;
    [Tooltip("輪と輪の間隔（m）。頭から尾へ流れ、間隔×数の距離で消える。")]
    [SerializeField, Min(0.1f)] float ringSpacing = 0.9f;
    [Tooltip("輪が頭から尾へ流れる速さ（m/秒）。")]
    [SerializeField] float ringScrollSpeed = 4f;
    [SerializeField, Range(0f, 60f)] float ringTilt = 22f;

    static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");

    float[] _fullLengths;
    Vector3 _spawnWorld;
    MaterialPropertyBlock _mpb;
    float _seed;
    LineRenderer[] _rings;
    const int RingSegments = 28;

    void OnEnable()
    {
        if (streaks == null || streaks.Length == 0)
            streaks = GetComponentsInChildren<LineRenderer>(true);

        _fullLengths = new float[streaks.Length];
        for (int i = 0; i < streaks.Length; i++)
            _fullLengths[i] = streaks[i] != null ? Mathf.Abs(streaks[i].GetPosition(0).z) : 0f;

        _spawnWorld = transform.position;
        _seed = Random.value * 50f;
        _mpb ??= new MaterialPropertyBlock();
        EnsureRings();
        Apply();
    }

    void LateUpdate() => Apply();

    void Apply()
    {
        float traveled = Vector3.Distance(transform.position, _spawnWorld);
        float scale = Mathf.Max(0.0001f, transform.lossyScale.z);
        float f = 1f + flicker * (Mathf.PerlinNoise(_seed, Time.time * 30f) * 2f - 1f);

        for (int i = 0; i < streaks.Length; i++)
        {
            LineRenderer lr = streaks[i];
            if (lr == null)
                continue;
            float len = Mathf.Min(_fullLengths[i], traveled / scale);
            lr.SetPosition(0, new Vector3(0f, 0f, -Mathf.Max(0.02f, len)));
            lr.widthMultiplier = f;
        }

        UpdateRings(traveled / scale, f);

        if (pulse != null)
        {
            pulse.GetPropertyBlock(_mpb);
            _mpb.SetVector(BaseMapStId, new Vector4(1f, 1f, -Time.time * pulseScrollSpeed, 0f));
            pulse.SetPropertyBlock(_mpb);
        }
    }

    void EnsureRings()
    {
        if (_rings != null || ringCount <= 0)
            return;

        Material mat = ringMaterial;
        if (mat == null && streaks != null && streaks.Length > 0 && streaks[0] != null)
            mat = streaks[0].sharedMaterial;

        _rings = new LineRenderer[ringCount];
        for (int i = 0; i < ringCount; i++)
        {
            var go = new GameObject("Ring" + i);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = RingSegments + 1;
            lr.sharedMaterial = mat;
            lr.alignment = LineAlignment.View;
            lr.textureMode = LineTextureMode.Stretch;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.startColor = ringColor;
            lr.endColor = ringColor;
            _rings[i] = lr;
        }
    }

    /// <summary>輪を頭から尾へ流す。尾の長さ（＝飛んだ距離）より後ろには出さない ―― 撃ち手の体の後ろに輪が出ないように。</summary>
    void UpdateRings(float traveledLocal, float flickerScale)
    {
        if (_rings == null)
            return;

        float span = ringSpacing * _rings.Length;
        Quaternion tilt = Quaternion.Euler(ringTilt, 0f, 0f);
        for (int i = 0; i < _rings.Length; i++)
        {
            LineRenderer lr = _rings[i];
            float d = Mathf.Repeat(Time.time * ringScrollSpeed + i * ringSpacing, span);
            if (d > traveledLocal)
            {
                lr.widthMultiplier = 0f;
                continue;
            }

            float u = d / span;
            // 頭の近くが一番大きく、尾へ行くほど絞れて薄れる。
            float r = ringRadius * Mathf.Lerp(1.15f, 0.55f, u);
            Vector3 c = new Vector3(0f, 0f, -d);
            for (int k = 0; k <= RingSegments; k++)
            {
                float a = k / (float)RingSegments * Mathf.PI * 2f;
                lr.SetPosition(k, c + tilt * new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f));
            }

            lr.widthMultiplier = ringWidth * (1f - u) * flickerScale;
        }
    }
}
