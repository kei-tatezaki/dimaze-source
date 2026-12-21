using UnityEngine;

/// <summary>
/// 頭の炎に付けるライトのゆらぎ。
///
/// 炎シェーダー（Custom/URP/Flame Sheet）の明滅と同じ形の波を使うので、
/// 見た目の明るさとライトの強さが揃う。位相だけ少しずらして
/// 「光ってから炎が揺れる」ような不自然さを避けている。
/// </summary>
[RequireComponent(typeof(Light))]
[DisallowMultipleComponent]
public class FlameLightFlicker : MonoBehaviour
{
    [Header("基準値")]
    [Tooltip("平常時の明るさ。ゆらぎはこの値を中心に上下する。")]
    [Min(0f)] public float baseIntensity = 6f;
    [Tooltip("平常時の届く距離。")]
    [Min(0.1f)] public float baseRange = 9f;

    [Header("ゆらぎ")]
    [Tooltip("明るさのゆらぎ幅。0.25 なら ±25%。")]
    [Range(0f, 1f)] public float flickerAmount = 0.22f;
    [Tooltip("ゆらぎの速さ。シェーダーの _FlickerSpeed と揃えると馴染む。")]
    [Min(0f)] public float flickerSpeed = 9f;
    [Tooltip("届く距離のゆらぎ幅。明るさより控えめにすると呼吸しているように見える。")]
    [Range(0f, 0.5f)] public float rangeFlicker = 0.06f;

    [Header("咆哮などの一時的な増光")]
    [Tooltip("Boost() を呼んだときの倍率。")]
    [Min(1f)] public float boostMultiplier = 2.2f;
    [Tooltip("増光が戻るまでの秒数。")]
    [Min(0.05f)] public float boostFalloffSeconds = 0.6f;

    Light targetLight;
    float phase;
    float boost;

    void Awake()
    {
        targetLight = GetComponent<Light>();
        // 同じ部屋に複数体居ても同じ拍で光らないよう、個体ごとに位相をずらす。
        phase = Random.Range(0f, 100f);
    }

    void OnEnable()
    {
        boost = 0f;
        Apply(1f);
    }

    void Update()
    {
        float t = Time.time * flickerSpeed + phase;

        // シェーダー側と同じ二重サイン。単一のサインだと機械的に見える。
        float wave = Mathf.Sin(t) * 0.6f + Mathf.Sin(t * 1.7f + 1.3f) * 0.4f;
        float mul = 1f + wave * flickerAmount;

        if (boost > 0f)
        {
            mul *= Mathf.Lerp(1f, boostMultiplier, boost);
            boost -= Time.deltaTime / boostFalloffSeconds;
            if (boost < 0f) boost = 0f;
        }

        Apply(mul);
        targetLight.range = baseRange * (1f + wave * rangeFlicker);
    }

    void Apply(float multiplier)
    {
        if (targetLight == null) targetLight = GetComponent<Light>();
        targetLight.intensity = baseIntensity * multiplier;
    }

    /// <summary>咆哮や被弾のタイミングで一瞬だけ強く光らせる。</summary>
    public void Boost()
    {
        boost = 1f;
    }
}
