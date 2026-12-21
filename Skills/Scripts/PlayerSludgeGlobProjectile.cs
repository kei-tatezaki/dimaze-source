using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 奪ったヘドロ弾。山なりに飛んで、当たった敵にダメージと毒を残す。
///
/// <b>敵の撃つヘドロと同じ物であること。</b>
/// 奪取の面白さは「さっき自分を殺しかけた物を、そのまま投げ返す」ところにあるので、
/// 弾道・滞空時間・見た目は敵側（<see cref="AngryMushroomSludgeShotAttack"/>）と
/// 揃えておく。強化版にすると別の技になって、奪った実感が薄れる。
///
/// <b><see cref="PlayerSwordQiProjectile"/> を使い回さない理由。</b>
/// あちらは斬撃波のための部品（斬撃頭への判定の付け替え、軌跡、掃引）を抱えていて、
/// 塊を放るのに要るのは<b>そのどれでもない</b>。継ぎ足すと、
/// 斬撃を直したいときにヘドロが壊れる関係ができる。
///
/// <b>毒は敵側の状態異常ではなく <see cref="EnemyPoisonDot"/> で刻む。</b>
/// 敵に状態異常の仕組みが無いため（理由はそちらの説明に書いてある）。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerSludgeGlobProjectile : MonoBehaviour, IMagicGuardCuttable
{
    [Header("弾道")]
    [Tooltip("重力（m/s²）。敵の撃つヘドロと同じ値にしておくこと。")]
    [SerializeField, Range(4f, 60f)] float arcGravity = 20f;

    [Tooltip("狙点へ落ちるまでの秒数。短いほど平たく速く飛ぶ。")]
    [SerializeField, Range(0.2f, 3f)] float defaultFlightSeconds = 0.8f;

    [Tooltip("これを超えたら消える保険（秒）。壁の外へ飛んだ弾が残り続けないように。")]
    [SerializeField, Min(0.5f)] float maxLifetimeSeconds = 6f;

    /// <summary>
    /// 予兆を描く側が同じ放物線を引くために読む。
    /// 重力を撃つ側にもう1つ持たせると、片方だけ変えられて予兆が嘘になる。
    /// </summary>
    public float ArcGravity => arcGravity;

    [Header("判定")]
    [Tooltip("当たり判定の半径（m）。")]
    [SerializeField, Range(0.1f, 1.5f)] float hitRadius = 0.42f;

    [Tooltip("発射直後に自分の体で暴発しないための距離（m）。")]
    [SerializeField, Min(0f)] float minTravelBeforeHit = 0.4f;

    [Tooltip("1発で当てられる相手の数。1 なら最初の1体で消える。\n\n"
        + "増やすと、山なりで着弾点に集まった敵をまとめて汚せる。"
        + " ただし上げすぎると『投げるだけで全部溶ける』になるので、"
        + "貫通ではなく<b>着弾点の巻き込み</b>として少数に留めること。")]
    [SerializeField, Range(1, 8)] int maxTargets = 1;

    [Header("毒")]
    [Tooltip("ON: 当てた敵に毒を残す。")]
    [SerializeField] bool applyPoison = true;

    [Tooltip("1刻みのダメージを、着弾ダメージの何割にするか。")]
    [SerializeField, Range(0.02f, 1f)] float poisonTickRatio = 0.12f;

    [SerializeField, Range(0.2f, 3f)] float poisonTickIntervalSeconds = 0.8f;

    [SerializeField, Range(1f, 20f)] float poisonDurationSeconds = 6f;

    [Header("見た目")]
    [Tooltip("未設定なら手続き生成の球を使う。")]
    [SerializeField] GameObject globVisualPrefab;

    [SerializeField] Color globColor = new(0.42f, 0.62f, 0.16f, 1f);

    [SerializeField, Min(0.05f)] float visualScale = 0.5f;

    [Header("音")]
    [Tooltip("着弾音。複数入れるとランダムで選ばれる。")]
    [SerializeField] AudioClip[] impactClips = System.Array.Empty<AudioClip>();

    [SerializeField, Range(0f, 1f)] float impactVolume = 0.8f;

    [Tooltip("着弾音の下に敷く2枚目（濡れた層）。重い層だけだと石、濡れた層だけだと軽い。")]
    [SerializeField] AudioClip[] impactLayerClips = System.Array.Empty<AudioClip>();

    [SerializeField, Range(0f, 1f)] float impactLayerVolume = 0.45f;

    [Tooltip("着弾音のピッチ幅。<b>1 より下げるほど重く、長く、粘る。</b>"
        + " 敵のヘドロと同じ値にしておくこと。")]
    [SerializeField] Vector2 impactPitchRange = new(0.62f, 0.74f);

    readonly HashSet<int> _damagedIds = new();
    static readonly Collider[] s_overlapBuffer = new Collider[24];

    Transform _owner;
    SludgeGlobVfx _vfx;
    Vector3 _velocity;
    float _damage;
    float _expireAt;
    float _traveled;
    bool _spent;

    /// <summary>
    /// 狙点へ必ず落ちる初速を解いて撃つ。式と理由は
    /// <see cref="EnemyRangedProjectile.LaunchBallistic"/> と同じ。
    /// </summary>
    /// <summary>
    /// 着弾音を撃つ側から差し込む。
    /// この弾はプレハブ無しで組み立てられることがあるので、SerializeField の値を持てない。
    /// </summary>
    public void ConfigureImpactAudio(
        AudioClip[] clips, float volume = -1f,
        AudioClip[] layerClips = null, float layerVolume = -1f)
    {
        if (clips != null && clips.Length > 0)
            impactClips = clips;
        if (volume >= 0f)
            impactVolume = Mathf.Clamp01(volume);
        if (layerClips != null && layerClips.Length > 0)
            impactLayerClips = layerClips;
        if (layerVolume >= 0f)
            impactLayerVolume = Mathf.Clamp01(layerVolume);
    }

    public void LaunchBallistic(
        Transform owner,
        Vector3 targetPoint,
        float launchDamage,
        float flightSeconds = -1f)
    {
        _owner = owner;
        _damage = Mathf.Max(0.05f, launchDamage);
        _damagedIds.Clear();
        _spent = false;
        _traveled = 0f;

        float t = flightSeconds > 0.01f ? flightSeconds : defaultFlightSeconds;
        t = Mathf.Max(0.15f, t);

        Vector3 delta = targetPoint - transform.position;
        _velocity = delta / t + 0.5f * arcGravity * t * Vector3.up;

        // 寿命は滞空時間より必ず長く取る。ぴったりだと着弾の1フレーム前に消える。
        _expireAt = Time.time + Mathf.Min(maxLifetimeSeconds, t * 2f + 1f);

        EnsureVisual();
        MagicGuardCuttableRegistry.Register(this);
    }

    // ── 敵の構えに斬られる（ヘドロは魔力の弾） ───────────────────

    public Vector3 GuardProbePosition => transform.position;
    public Vector3 GuardVelocity => _velocity;
    public bool IsCuttableNow => !_spent && this != null && isActiveAndEnabled;

    public void CutByMagicGuard(Vector3 cutPoint)
    {
        if (_spent)
            return;
        _spent = true;
        MagicGuardCuttableRegistry.Unregister(this);
        Destroy(gameObject);
    }

    void OnDestroy() => MagicGuardCuttableRegistry.Unregister(this);

    void Update()
    {
        if (_spent)
            return;

        if (Time.time >= _expireAt)
        {
            Destroy(gameObject);
            return;
        }

        _velocity += arcGravity * Time.deltaTime * Vector3.down;

        if (_velocity.sqrMagnitude > 1e-6f)
            transform.rotation = Quaternion.LookRotation(_velocity.normalized, Vector3.up);

        Vector3 step = _velocity * Time.deltaTime;

        // 魔法壁は跳ね返さない（2026-10-14）。普通の壁として止まる（TryStopAtEnvironment）。

        // 壁・床の判定は<b>進む前</b>に見る。進めてから見ると、
        // 速い弾は1フレームで壁の向こうへ抜けてから消えることになる。
        if (TryStopAtEnvironment(step))
            return;

        transform.position += step;
        _traveled += step.magnitude;

        if (_traveled >= minTravelBeforeHit)
            TryHitEnemies();
    }

    bool TryStopAtEnvironment(Vector3 step)
    {
        float distance = step.magnitude;
        if (distance < 1e-5f)
            return false;

        if (!Physics.SphereCast(
                transform.position,
                hitRadius * 0.6f,
                step / distance,
                out RaycastHit hit,
                distance,
                ~0,
                QueryTriggerInteraction.Ignore))
        {
            return false;
        }

        if (!CombatLineOfSightUtility.IsEnvironmentOccluder(hit.collider))
            return false;

        // 魔法壁は魔法でも削れる（2026-10-14）。
        MagicWall wall = hit.collider.GetComponentInParent<MagicWall>();
        if (wall != null)
            wall.ApplyOreHit(1, hit.point, _owner);

        transform.position = hit.point;
        Burst();
        return true;
    }

    void TryHitEnemies()
    {
        int count = Physics.OverlapSphereNonAlloc(
            transform.position,
            hitRadius,
            s_overlapBuffer,
            ~0,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < count; i++)
        {
            Collider col = s_overlapBuffer[i];
            if (col == null)
                continue;

            // 自分と自分の持ち物には当たらない
            if (_owner != null && col.transform.root == _owner.root)
                continue;

            Health health = col.GetComponentInParent<Health>();
            if (health == null || health.IsDead)
                continue;

            if (!_damagedIds.Add(health.GetInstanceID()))
                continue;

            Transform source = _owner != null ? _owner : transform;
            if (!PlayerSkillCombatDamage.TryApplyToCollider(col, _damage, source))
            {
                // 判定として通らなかった相手（壺の判定など）は数えない。
                // ここで数えると、当たっていないのに弾だけ消える。
                _damagedIds.Remove(health.GetInstanceID());
                continue;
            }

            if (applyPoison)
            {
                EnemyPoisonDot.Apply(
                    health,
                    source,
                    _damage * poisonTickRatio,
                    poisonTickIntervalSeconds,
                    poisonDurationSeconds);
            }

            if (_damagedIds.Count >= maxTargets)
            {
                Burst();
                return;
            }
        }
    }

    void Burst()
    {
        if (_spent)
            return;

        _spent = true;

        float pMin = Mathf.Min(impactPitchRange.x, impactPitchRange.y);
        float pMax = Mathf.Max(impactPitchRange.x, impactPitchRange.y);

        if (impactClips != null && impactClips.Length > 0)
        {
            AudioClip clip = impactClips[Random.Range(0, impactClips.Length)];
            if (clip != null)
                CombatOneShotAudio.PlayAtPoint(clip, transform.position, impactVolume, pMin, pMax);
        }

        // 2枚目（濡れた層）。敵のヘドロと同じ組み方にしておく。
        if (impactLayerClips != null && impactLayerClips.Length > 0 && impactLayerVolume > 0.001f)
        {
            AudioClip layer = impactLayerClips[Random.Range(0, impactLayerClips.Length)];
            if (layer != null)
                CombatOneShotAudio.PlayAtPoint(layer, transform.position, impactLayerVolume, pMin, pMax);
        }

        PlayImpactVfx();
        Destroy(gameObject);
    }

    /// <summary>
    /// 見た目を用意する。プレハブが無ければ球を1つ組む。
    /// アセットが揃う前でも技として触れるようにするための逃げ道で、
    /// 敵側（<see cref="AngryMushroomSludgeShotAttack"/>）と同じ作り。
    /// </summary>
    void EnsureVisual()
    {
        if (transform.childCount > 0)
            return;

        GameObject visual;
        if (globVisualPrefab != null)
        {
            visual = Instantiate(globVisualPrefab);
            visual.transform.localScale = Vector3.one * visualScale;
            foreach (Collider col in visual.GetComponentsInChildren<Collider>(true))
                col.enabled = false;

            _vfx = visual.GetComponentInChildren<SludgeGlobVfx>(true);
            if (_vfx != null)
            {
                visual.transform.localScale = Vector3.one;
                _vfx.SetDiameter(visualScale);
            }
        }
        else
        {
            // 敵の撃つヘドロと同じ部品を使う。奪って投げ返す技なので、
            // 見た目が違うと「同じ物を返している」が崩れる。
            visual = new GameObject("SludgeGlob_Visual");
            _vfx = visual.AddComponent<SludgeGlobVfx>();
            _vfx.SetColors(
                new Color(globColor.r, globColor.g, globColor.b, 0.78f),
                Color.Lerp(globColor, new Color(0.85f, 1f, 0.35f, 1f), 0.6f));
            _vfx.SetDiameter(visualScale);
        }

        visual.transform.SetParent(transform, false);
        visual.transform.localPosition = Vector3.zero;
    }

    /// <summary>着弾の飛沫。弾が消える前に呼ぶ（撒いた物は弾の子にしない）。</summary>
    void PlayImpactVfx()
    {
        if (_vfx == null)
            return;

        Vector3 incoming = _velocity.sqrMagnitude > 1e-6f
            ? _velocity.normalized
            : transform.forward;

        _vfx.PlayImpact(transform.position, incoming);
    }
}
