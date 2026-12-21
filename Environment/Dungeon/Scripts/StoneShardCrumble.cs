using UnityEngine;

/// <summary>
/// 破砕した石の破片を「その場で崩れ落ちて消える」ように動かす。
///
/// 物理（Rigidbody / Collider）を一切使わない。理由が3つある:
/// ・プレイヤーに当たらないことを**保証**できる（レイヤー設定や IgnoreCollision に頼らない）
/// ・床に着地させる必要がないので、地形の作りに左右されない
/// ・48個の Rigidbody を毎回生成しないので軽い
///
/// 見た目の狙いは「爆発」ではなく「崩落」。
/// 派手に吹き飛ばすと漫画的になり、石の重さが消える。
/// 少しだけ外へこぼれて、すぐ落ちて、視界から消えるのが正解。
/// </summary>
[DisallowMultipleComponent]
public class StoneShardCrumble : MonoBehaviour
{
    [Header("寿命")]
    [Tooltip("生成から消滅までの秒数。長いと画面に残って邪魔になる。")]
    [SerializeField, Min(0.2f)] float lifetime = 1.1f;

    [Tooltip("この割合を過ぎたら縮み始める（0.5 = 寿命の半分から）。")]
    [SerializeField, Range(0.1f, 0.95f)] float shrinkStartRatio = 0.45f;

    [Header("大きさ")]
    [Tooltip("破片の表示倍率。1 だと元の球と同じ体積になり、瓦礫としては大きく見える。")]
    [SerializeField, Range(0.2f, 1f)] float shardScale = 0.55f;

    [Header("崩れ方")]
    [Tooltip("外へこぼれる速さ。大きいと爆発に見えるので控えめに。")]
    [SerializeField, Min(0f)] float spreadSpeed = 1.4f;

    [Tooltip("衝突方向（跳ね返り）へ乗せる速さ。")]
    [SerializeField, Min(0f)] float reboundSpeed = 1.8f;

    [Tooltip("最初の跳ね上がり。0 に近いほど「崩れ落ちる」感じになる。")]
    [SerializeField, Min(0f)] float upSpeed = 0.8f;

    [Tooltip("落下の加速度。大きいほど重く見える。")]
    [SerializeField, Min(0f)] float gravity = 22f;

    [Tooltip("回転の速さ（度/秒）の上限。")]
    [SerializeField, Min(0f)] float spinDegrees = 220f;

    Transform[] _shards;
    Vector3[] _velocity;
    Vector3[] _spinAxis;
    float[] _spinSpeed;
    Vector3[] _baseScale;
    float _elapsed;
    bool _played;

    /// <summary>破片を動かし始める。impactDirection は跳ね返る向き。</summary>
    public void Play(Vector3 impactDirection)
    {
        int n = transform.childCount;
        _shards = new Transform[n];
        _velocity = new Vector3[n];
        _spinAxis = new Vector3[n];
        _spinSpeed = new float[n];
        _baseScale = new Vector3[n];

        Vector3 center = transform.position;
        Vector3 rebound = impactDirection.sqrMagnitude > 0.0001f
            ? impactDirection.normalized
            : Vector3.up;

        for (int i = 0; i < n; i++)
        {
            Transform t = transform.GetChild(i);
            _shards[i] = t;

            // 破片は球ローカル座標のまま置いてあるので、メッシュの中心から広がる向きを取る
            var mf = t.GetComponent<MeshFilter>();
            Vector3 localCenter = mf != null && mf.sharedMesh != null
                ? mf.sharedMesh.bounds.center
                : Vector3.zero;

            // 見た目を小さくしつつ、位置関係は保つ
            t.localScale = Vector3.one * shardScale;
            t.localPosition = localCenter * (shardScale - 1f);
            _baseScale[i] = t.localScale;

            Vector3 outward = (t.TransformPoint(localCenter) - center);
            if (outward.sqrMagnitude < 0.0001f) outward = Random.onUnitSphere;
            outward.Normalize();

            _velocity[i] = outward * (spreadSpeed * Random.Range(0.5f, 1.2f))
                         + rebound * (reboundSpeed * Random.Range(0.3f, 1.0f))
                         + Vector3.up * (upSpeed * Random.Range(0f, 1f));

            _spinAxis[i] = Random.onUnitSphere;
            _spinSpeed[i] = Random.Range(-spinDegrees, spinDegrees);
        }

        _played = true;
        Destroy(gameObject, lifetime + 0.1f);
    }

    void Start()
    {
        // Play を呼ばずに置かれた場合でも一応動くようにしておく
        if (!_played) Play(Vector3.up);
    }

    void Update()
    {
        if (!_played || _shards == null) return;

        float dt = Time.deltaTime;
        _elapsed += dt;

        float shrinkStart = lifetime * shrinkStartRatio;
        float shrink = _elapsed <= shrinkStart
            ? 1f
            : Mathf.Clamp01(1f - (_elapsed - shrinkStart) / Mathf.Max(0.05f, lifetime - shrinkStart));
        shrink = shrink * shrink;   // 最後に一気に消える

        for (int i = 0; i < _shards.Length; i++)
        {
            Transform t = _shards[i];
            if (t == null) continue;

            _velocity[i] += Vector3.down * (gravity * dt);
            t.position += _velocity[i] * dt;
            t.Rotate(_spinAxis[i], _spinSpeed[i] * dt, Space.World);
            t.localScale = _baseScale[i] * shrink;
        }
    }
}
