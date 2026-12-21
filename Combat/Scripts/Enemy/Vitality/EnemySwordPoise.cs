using UnityEngine;

/// <summary>
/// 大技の溜め中だけ「剣では止まらない」状態にする（2026-10-21）。
///
/// ダメージは普通に通る。止まらないのはのけぞり・スタン・ダウン蓄積だけ。
/// 溜めを止めたいなら、輪を吸うか、奪ったスキルを当てる。
/// ＝ 雑魚でも「殴っていれば勝てる」にならず、スキルで対処する場面が毎回生まれる。
///
/// 判定するのはプレイヤーの剣（SimpleSwordAttack）からの当たりだけ。
/// 奪ったスキルの弾・渦・魔法は通常どおり怯ませる（スキルなら溜めを崩せる）。
/// </summary>
public interface IEnemySwordPoiseSource
{
    /// <summary>今、剣で止まらない時間か。</summary>
    bool IsSwordPoiseWindow { get; }
}

[DisallowMultipleComponent]
public class EnemySwordPoise : MonoBehaviour
{
    [Tooltip("剣が当たったが止まらなかったときの火花。")]
    [SerializeField] Material sparkMaterial;
    [SerializeField] Color sparkColor = new Color(1f, 0.78f, 0.45f, 1f);
    [SerializeField, Min(0)] int sparkCount = 10;
    [SerializeField] AudioClip clip;
    [SerializeField, Range(0f, 1f)] float volume = 0.35f;
    [SerializeField, Min(0f)] float feedbackInterval = 0.12f;
    [SerializeField] bool logPoise;

    IEnemySwordPoiseSource[] _sources;
    float _lastFeedback = -99f;

    public int PoiseHits { get; private set; }

    void Awake() => _sources = GetComponents<IEnemySwordPoiseSource>();

    public bool Active
    {
        get
        {
            // 属性の鎧のように後から付く源もあるので毎回拾い直す（剣が当たった時しか呼ばれない）
            _sources = GetComponents<IEnemySwordPoiseSource>();
            for (int i = 0; i < _sources.Length; i++)
            {
                var s = _sources[i];
                if (s != null && s.IsSwordPoiseWindow)
                    return true;
            }
            return false;
        }
    }

    /// <summary>剣ヒットを受け止めたら true（呼び出し側はのけぞりを入れない）。</summary>
    public static bool TryAbsorbSwordHit(Health health)
    {
        if (health == null)
            return false;
        var poise = health.GetComponent<EnemySwordPoise>();
        if (poise == null || !poise.isActiveAndEnabled || !poise.Active)
            return false;
        poise.OnPoiseHit();
        return true;
    }

    void OnPoiseHit()
    {
        PoiseHits++;
        if (logPoise)
            Debug.Log("[SwordPoise] " + name + " took sword hit without flinching (" + PoiseHits + ")");
        if (Time.unscaledTime - _lastFeedback < feedbackInterval)
            return;
        _lastFeedback = Time.unscaledTime;

        Vector3 center = transform.position + Vector3.up * 0.7f;
        Vector3 away = Vector3.up;
        var player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            Vector3 d = player.transform.position - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > 1e-4f)
            {
                away = d.normalized;
                center += away * 0.45f;
            }
        }
        HeavyImpactFx.Sparks(center, away + Vector3.up * 0.4f, sparkMaterial, sparkCount, sparkColor);

        if (clip != null)
        {
            var go = new GameObject("PoiseSfx");
            go.transform.position = center;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = volume;
            src.pitch = Random.Range(0.8f, 0.9f);
            src.spatialBlend = 1f;
            src.minDistance = 3f;
            src.maxDistance = 30f;
            src.Play();
            Destroy(go, clip.length / src.pitch + 0.1f);
        }
    }
}
