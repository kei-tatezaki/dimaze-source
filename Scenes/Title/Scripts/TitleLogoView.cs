using UnityEngine;

/// <summary>
/// タイトルロゴ。BackdropCamera の子に置き、画面に完全固定する。
///
/// カメラの子にしているので、カメラがドリーしてもロゴは 1px も動かない。
/// それでいて背景リグの一部なので、雲・ゲート・光柱より確実に手前に出せる。
///
/// 注意: カメラの子スプライトは FOV を変えると見かけの大きさが変わる。
/// そのため Approach では FOV を動かさない(<see cref="TitleCameraRig"/> 参照)。
/// </summary>
[DisallowMultipleComponent]
public class TitleLogoView : MonoBehaviour
{
    [Header("逆パララックス")]
    [Tooltip("背景と逆方向に動かすと浮いて見える。カメラ側は ±0.30、ロゴは ∓4px 相当。")]
    [SerializeField] float counterParallax = -0.012f;
    [SerializeField] float followLerp = 3f;

    [Header("リム発光")]
    [Tooltip("ロゴの縁を光らせる子オブジェクト。無くてもよい。")]
    [SerializeField] SpriteRenderer rimRenderer;
    [SerializeField] float rimAmplitude = 0.30f;
    [Tooltip("ゲートからの位相ずれ(秒)。設計値 0.70。")]
    [SerializeField] float rimPhaseOffsetSeconds = 0.70f;
    [SerializeField] float pulsePeriodSeconds = 4f;

    SpriteRenderer[] _renderers;
    Color[] _baseColors;
    Vector3 _basePos;
    Vector2 _offset;
    float _alpha = 1f;

    void Awake()
    {
        _basePos   = transform.localPosition;
        _renderers = GetComponentsInChildren<SpriteRenderer>(true);
        _baseColors = new Color[_renderers.Length];
        for (int i = 0; i < _renderers.Length; i++)
            _baseColors[i] = _renderers[i].color;

        if (_renderers.Length == 0)
            Debug.LogWarning("[TitleLogoView] SpriteRenderer が見つかりません。", this);
    }

    void LateUpdate()
    {
        // マウスが使えない(パッド操作)ときは中央に戻す
        Vector2 target = Vector2.zero;
        if (Screen.width > 0 && Screen.height > 0 && UsesPointer())
        {
            Vector3 mp = Input.mousePosition;
            target = new Vector2(mp.x / Screen.width - 0.5f, mp.y / Screen.height - 0.5f) * 2f;
        }

        _offset = Vector2.Lerp(_offset, target, 1f - Mathf.Exp(-followLerp * Time.unscaledDeltaTime));
        transform.localPosition = _basePos + new Vector3(_offset.x, _offset.y, 0f) * counterParallax;

        if (rimRenderer != null && pulsePeriodSeconds > 0.05f)
        {
            float t = (Time.time + rimPhaseOffsetSeconds) / pulsePeriodSeconds;
            float wave = (Mathf.Sin(t * Mathf.PI * 2f) + 1f) * 0.5f;   // 0..1
            Color c = rimRenderer.color;
            c.a = wave * rimAmplitude * _alpha;
            rimRenderer.color = c;
        }
    }

    static bool UsesPointer()
    {
        // InputDevicePreference がある構成ではそちらを優先したいが、
        // ここは背景演出なので依存を増やさず Input で判定する。
        return Input.mousePresent;
    }

    /// <summary>Dive 開始時にロゴを消す。0 で完全透明。</summary>
    public void SetAlpha(float a)
    {
        _alpha = Mathf.Clamp01(a);
        if (_renderers == null) return;
        for (int i = 0; i < _renderers.Length; i++)
        {
            if (_renderers[i] == null || _renderers[i] == rimRenderer) continue;
            Color c = _baseColors[i];
            c.a *= _alpha;
            _renderers[i].color = c;
        }
    }
}
