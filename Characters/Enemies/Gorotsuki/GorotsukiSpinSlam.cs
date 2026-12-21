using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

/// <summary>
/// ゴロツキの回転叩きつけ（2026-10-21）。
///
/// 本人「ごろつきが、回転して、勢いつけて、上に飛んで、プレイヤーに上から丸まりながら叩きつける技。
/// 丸い当たり判定でこれは物理だから吸えない。攻撃予兆は噛みつきと同じでだんだん溜まって直撃する瞬間に貯まるようにする」
///
/// 流れ
/// 1. その場で丸まって回り、勢いをつける（<see cref="windupSeconds"/>）。床の円はプレイヤーの足元を追う
/// 2. 跳ぶ。着地点はここで決まる（跳んだ後に円の外へ出れば避けられる）。丸まったまま山なりに飛ぶ
/// 3. 着地＝当たり。床の円と同じ場所・同じ大きさの丸い判定。<b>円の塗りは着地の瞬間に満ちる</b>（噛みつき・突進と同じ契約）
/// 4. 着地したまま少し動けない（斬りどき）
///
/// 物理なので吸えない: 判定は MeleeDamageHitbox（攻撃 ID なし）で、AI 側も奪える攻撃として名乗らない。
/// 呼び出しは <see cref="GorotsukiCombatAI"/> が行う（<see cref="CanStart"/> → <see cref="Run"/>）。
/// </summary>
[DisallowMultipleComponent]
public sealed class GorotsukiSpinSlam : MonoBehaviour
{
    [Tooltip("OFF にすると使わない。")]
    public bool useSpinSlam = true;

    [Header("使う距離・頻度")]
    [SerializeField, Min(0f)] float minDistance = 2.6f;
    [SerializeField, Min(0.5f)] float maxDistance = 7.5f;
    [SerializeField, Min(0f)] float cooldownSeconds = 7f;
    [Tooltip("距離と待ち時間が合ったとき、突進の代わりにこれを選ぶ確率。")]
    [SerializeField, Range(0f, 1f)] float chance = 0.45f;

    [Header("時間")]
    [Tooltip("その場で回って勢いをつける秒数。")]
    [SerializeField, Min(0.1f)] float windupSeconds = 0.75f;
    [Tooltip("跳んでから着地するまでの秒数。")]
    [SerializeField, Min(0.15f)] float airSeconds = 0.6f;
    [Tooltip("いちばん高いところ（m）。")]
    [SerializeField, Min(0.3f)] float apexHeight = 2.8f;
    [Tooltip("着地の当たりが出ている秒数。")]
    [SerializeField, Min(0.02f)] float hitSeconds = 0.12f;
    [Tooltip("着地したまま動けない秒数（斬りどき）。")]
    [SerializeField, Min(0f)] float recoverSeconds = 1.0f;

    [Header("当たり")]
    [Tooltip("丸い当たりと床の円の半径（m）。")]
    [SerializeField, Min(0.3f)] float slamRadius = 1.7f;
    [Tooltip("噛みつき（本体の近接）に対するダメージの倍率。")]
    [SerializeField, Min(0f)] float damageMultiplier = 1.0f;
    [Tooltip("跳べる距離の範囲（m）。")]
    [SerializeField] Vector2 travelRange = new Vector2(0.5f, 7.5f);
    [Tooltip("着地点のまわりのこの距離（m）以内で NavMesh が切れていても、壁とはみなさない（プレイヤーの障害物の穴）。")]
    [SerializeField, Min(0f)] float playerHoleIgnoreRadius = 2.6f;

    [Header("見た目・音")]
    [SerializeField] Color telegraphOutlineColor = new Color(1f, 0.25f, 0.12f, 0.75f);
    [SerializeField] Color telegraphFillColor = new Color(0.92f, 0.1f, 0.06f, 0.58f);
    [Tooltip("丸まる Bool（突進と同じ）。")]
    [SerializeField] string animatorRollBool = "IsSpinCharging";
    [Tooltip("溜めの最後の回転の速さ（度/秒）。")]
    [SerializeField, Min(0f)] float windupSpinDegreesPerSecond = 1080f;
    [Tooltip("回して見せる子（骨の親）。体の真ん中を軸に回す。")]
    [SerializeField] string spinVisualName = "Armature";
    [Tooltip("着地のエフェクト（マジャークの着地と同じ作り方: ひび・熱い光・輪・石・砂ぼこり・重ねた音）。")]
    public HeavyImpactFx.Settings landingFx = new HeavyImpactFx.Settings();
    [Tooltip("空中の残像（灰色の筋）。魔力の青緑は使わない。")]
    [SerializeField] Material trailMaterial;
    [SerializeField] Color trailColor = new Color(0.85f, 0.82f, 0.78f, 0.55f);
    [Tooltip("溜めで足元から跳ねる砂ぼこりの間隔（秒）。回転が速くなるほど詰まる。")]
    [SerializeField, Min(0.02f)] float windupDustInterval = 0.09f;
    [Tooltip("前の版の着地エフェクト（使わない。landingFx に置き換えた）。")]
    [SerializeField] GameObject landingVfxPrefab;
    [SerializeField, Min(0.1f)] float landingVfxScale = 0.8f;
    [SerializeField] AudioClip windupClip;
    [SerializeField] AudioClip takeoffClip;
    [SerializeField] AudioClip landClip;
    [SerializeField, Range(0f, 1f)] float sfxVolume = 0.9f;
    [SerializeField, Min(0f)] float landShakeAmplitude = 0.35f;
    [SerializeField] bool logSlam;

    [Header("上の床から飛び降りて叩きつける（2026-11-10）")]
    [Tooltip("本人「上からPlayerに気づいたとき、上から落下攻撃をするようにしてほしい」。自分がプレイヤーよりこれ以上高い所にいて、見えていたら飛び降りる。")]
    public bool useDropSlam = true;
    [Tooltip("プレイヤーよりこれ（m）以上高いときに使う。")]
    [SerializeField, Min(0.5f)] float dropMinHeight = 1.4f;
    [Tooltip("横の距離（m）がこれ以内なら飛び降りる。")]
    [SerializeField, Min(1f)] float dropMaxDistance = 14f;
    [Tooltip("気づいてから跳ぶまでの溜め（秒）。床の円はこの間プレイヤーを追う。")]
    [SerializeField, Min(0.1f)] float dropWindupSeconds = 0.5f;
    [Tooltip("滞空の基本（秒）。高さ 1m ごとに dropAirPerMeter を足す。")]
    [SerializeField, Min(0.15f)] float dropAirSeconds = 0.5f;
    [SerializeField, Min(0f)] float dropAirPerMeter = 0.05f;
    [Tooltip("跳び出す山の高さ（m・出発点より上）。手すりを越えるぶん。")]
    [SerializeField, Min(0f)] float dropApexHeight = 1.4f;
    [Tooltip("ダメージの倍率（普通の叩きつけに掛ける）。落ちてくる勢いのぶん少し重い。")]
    [SerializeField, Min(0f)] float dropDamageMultiplier = 1.25f;
    [SerializeField, Min(0f)] float dropCooldownSeconds = 4f;
    float _nextDropTime;
    bool _dropMode;
    float _dropApex = 1.4f;
    Vector2 _dropJitter;
    static float s_lastDropStart = -99f;   // 群れが同時に飛ぶと重なるので、飛び降りは 0.45 秒ずつずらす   // CanStartDrop が選んだ山の高さ（手すりを足で越えられる一番低いもの）

    float _nextUseTime;
    NavMeshAgent _agent;
    EnemyTelegraphedSpinCharge _spinCharge;
    Animator _animator;
    Health _health;
    MeleeDamageHitbox _bodyHitbox;
    MeleeDamageHitbox _slamHitbox;
    EnemyExpandingRangeTelegraph _telegraph;
    Transform _spinVisual;
    Quaternion _spinVisualBase;
    Vector3 _spinVisualBasePos;
    Vector3 _spinCenterLocal;
    bool _airborne;
    TrailRenderer _trail;
    int _rollHash;
    bool _hasRoll;

    public bool IsRunning { get; private set; }

    void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
        _spinCharge = GetComponent<EnemyTelegraphedSpinCharge>();
        _animator = GetComponentInChildren<Animator>(true);
        _health = GetComponent<Health>();
        _bodyHitbox = GetComponentInChildren<MeleeDamageHitbox>(true);
        if (_animator != null && !string.IsNullOrEmpty(animatorRollBool))
        {
            _rollHash = Animator.StringToHash(animatorRollBool);
            foreach (AnimatorControllerParameter p in _animator.parameters)
                if (p.nameHash == _rollHash && p.type == AnimatorControllerParameterType.Bool)
                    _hasRoll = true;
        }
        // 本体ごと回すとナビと向きが狂うので、骨の親（見た目の子）だけを体の真ん中を軸に回す
        _spinVisual = !string.IsNullOrEmpty(spinVisualName) ? transform.Find(spinVisualName) : null;
        if (_spinVisual != null)
        {
            _spinVisualBase = _spinVisual.localRotation;
            _spinVisualBasePos = _spinVisual.localPosition;
            SkinnedMeshRenderer smr = GetComponentInChildren<SkinnedMeshRenderer>(true);
            Vector3 centerWorld = smr != null ? smr.bounds.center : transform.position + Vector3.up * 0.5f;
            Transform parent = _spinVisual.parent;
            _spinCenterLocal = parent.InverseTransformPoint(centerWorld);
            _spinCenterLocal.x = 0f;
            _spinCenterLocal.z = 0f;
        }
        _nextUseTime = Time.time + 2f;
    }

    /// <summary>今この距離で使えるか（抽選込み）。</summary>
    public bool CanStart(float planarDistance)
    {
        if (!useSpinSlam || IsRunning || Time.time < _nextUseTime)
            return false;
        if (planarDistance < minDistance || planarDistance > maxDistance)
            return false;
        if (Random.value > chance)
        {
            _nextUseTime = Time.time + 1.2f; // 外れたらしばらく引き直さない
            return false;
        }
        return true;
    }

    /// <summary>突進からつなぐとき用。確率は呼ぶ側で引くので、距離と待ち時間だけ見る。</summary>
    public bool CanStartCombo(float planarDistance)
    {
        if (!useSpinSlam || IsRunning || Time.time < _nextUseTime)
            return false;
        return planarDistance >= 1.2f && planarDistance <= maxDistance;
    }

    public float TotalBusySeconds => windupSeconds + airSeconds + hitSeconds + recoverSeconds;

    /// <summary>飛び降りの全体の秒数（高さで滞空がのびる）。</summary>
    public float DropBusySeconds(Transform player)
    {
        float dy = player != null ? Mathf.Max(0f, transform.position.y - player.position.y) : 3f;
        return dropWindupSeconds + dropAirSeconds + dropAirPerMeter * dy + hitSeconds + recoverSeconds;
    }

    /// <summary>
    /// 上の床から下のプレイヤーへ飛び降りられるか（2026-11-10）。
    /// 自分のほうが dropMinHeight 以上高く、横の距離が dropMaxDistance 以内で、胸から着地点までと胸からプレイヤーまでが壁や天井でふさがれていないとき。
    /// </summary>
    public bool CanStartDrop(Transform player)
    {
        if (!useSpinSlam || !useDropSlam || IsRunning || player == null || Time.time < _nextDropTime)
            return false;
        if (Time.time - s_lastDropStart < 0.45f)
            return false;
        float dy = transform.position.y - player.position.y;
        if (dy < dropMinHeight)
            return false;
        Vector3 flat = player.position - transform.position; flat.y = 0f;
        if (flat.magnitude > dropMaxDistance)
            return false;
        // 実際に飛ぶ道（DropArc）を 16 に分けて、<b>体ごと</b>（足元から頭まで）壁・手すり・天井に当たらないか見る。
        // 2026-11-10 本人「子ごろつきが上の廊下から縁を貫通して落下してくる」: 前は体の真ん中の点だけを見ていたので、
        // 真ん中は手すりの上を通っても足が手すりを突き抜けていた。山を高くして足で越えられる道だけを選ぶ。
        ComputeDropTarget(player, out Vector3 land, out _);
        foreach (float apex in new[] { dropApexHeight, dropApexHeight + 0.8f, dropApexHeight + 1.6f, dropApexHeight + 2.6f })
        {
            if (ArcClear(transform.position, land, apex, player))
            {
                _dropApex = apex;
                return true;
            }
        }
        return false;
    }

    /// <summary>飛び降りの道: 横はまっすぐ、縦は最初は高いまま（u²）で後半に一気に落ちる＋山の分。</summary>
    Vector3 DropArc(Vector3 start, Vector3 land, float u) => DropArc(start, land, u, _dropApex);

    static Vector3 DropArc(Vector3 start, Vector3 land, float u, float apex)
    {
        Vector3 p = Vector3.Lerp(start, land, u);
        p.y = Mathf.Lerp(start.y, land.y, u * u) + 4f * apex * u * (1f - u);
        return p;
    }

    /// <summary>体の太さの球を、足元のすぐ上と頭の高さで道にそって流し、何にも当たらないか。最後の着地の直前（床すれすれ）は見ない。</summary>
    bool ArcClear(Vector3 start, Vector3 land, float apex, Transform player)
    {
        float r = BodyRadius();
        const int n = 16;
        foreach (float lift in new[] { r + 0.12f, Mathf.Max(r + 0.12f, BodyHeight() - r) })
        {
            Vector3 prev = start + Vector3.up * lift;
            for (int i = 1; i <= n; i++)
            {
                Vector3 q = DropArc(start, land, i / (float)n, apex) + Vector3.up * lift;
                Vector3 d = q - prev;
                float len = d.magnitude;
                if (len > 1e-3f && i < n)
                {
                    var hits = Physics.SphereCastAll(prev, r, d / len, len, ~0, QueryTriggerInteraction.Ignore);
                    foreach (var h in hits)
                    {
                        Transform root = h.transform.root;
                        if (root == transform.root || (player != null && root == player.root)) continue;
                        if (h.collider.GetComponentInParent<Health>() != null) continue;
                        if (h.distance <= 0f && i == 1) continue; // 出発の床に触れているだけ
                        return false;
                    }
                }
                prev = q;
            }
        }
        return true;
    }

    float BodyRadius()
    {
        float s = Mathf.Abs(transform.lossyScale.x);
        if (_agent != null) return Mathf.Clamp(_agent.radius * s * 0.85f, 0.2f, 0.9f);
        return 0.45f;
    }

    float BodyHeight()
    {
        float s = Mathf.Abs(transform.lossyScale.y);
        if (_agent != null) return Mathf.Clamp(_agent.height * s, 0.6f, 2.5f);
        return 1.4f;
    }

    bool Blocked(Vector3 a, Vector3 b, Transform player)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        if (len < 0.01f)
            return false;
        var hits = Physics.RaycastAll(a, d / len, len, ~0, QueryTriggerInteraction.Ignore);
        foreach (var h in hits)
        {
            Transform r = h.transform.root;
            if (r == transform.root || (player != null && r == player.root))
                continue;
            if (h.collider.GetComponentInParent<Health>() != null)
                continue; // ほかの敵は越える
            return true;
        }
        return false;
    }

    /// <summary>上の床からプレイヤーの足元へ飛び降りて叩きつける。中身は普通の叩きつけと同じ（溜め・円・着地の当たり・斬りどき）。</summary>
    public IEnumerator RunDrop(Transform player)
    {
        _dropMode = true;
        s_lastDropStart = Time.time;
        _dropJitter = Random.insideUnitCircle * 1.1f;   // 同じ所に重なって降りないように少しずらす（叩きつけの円の内側）
        _nextDropTime = Time.time + dropCooldownSeconds + DropBusySeconds(player);
        float keep = _nextUseTime;
        IEnumerator it = Run(player);
        while (true)
        {
            bool more;
            try { more = it.MoveNext(); }
            catch { _dropMode = false; throw; }
            if (!more) break;
            yield return it.Current;
        }
        _nextUseTime = Mathf.Max(keep, Time.time + 1.5f); // 着地してすぐ普通の叩きつけを重ねない
        _dropMode = false;
    }

    public IEnumerator Run(Transform player)
    {
        IsRunning = true;
        if (!_dropMode)
            _nextUseTime = Time.time + cooldownSeconds + TotalBusySeconds;
        EnsureSlamHitbox();
        {
            float baseMul = _bodyHitbox != null ? _bodyHitbox.AttackPowerMultiplier : 1f;
            _slamHitbox.SetAttackPowerMultiplier(baseMul * damageMultiplier * (_dropMode ? dropDamageMultiplier : 1f));
        }
        SetRoll(true);
        Play(windupClip);

        float windupSeconds = _dropMode ? dropWindupSeconds : this.windupSeconds;
        float airSeconds = _dropMode ? dropAirSeconds + dropAirPerMeter * Mathf.Max(0f, transform.position.y - (player != null ? player.position.y : transform.position.y)) : this.airSeconds;
        float apexHeight = _dropMode ? dropApexHeight : this.apexHeight;

        ComputeTarget(player, out Vector3 land, out Vector3 dir);
        float total = windupSeconds + airSeconds;
        _telegraph = EnemyExpandingRangeTelegraph.SpawnCircle(land, slamRadius, telegraphOutlineColor, telegraphFillColor, 0.03f);

        // 1) その場で回って勢いをつける（円はプレイヤーを追う）
        float t = 0f;
        float spinAngle = 0f;
        float dustTimer = 0f;
        while (t < windupSeconds)
        {
            if (IsInterrupted()) { Abort(); yield break; }
            if (_agent != null && _agent.isActiveAndEnabled && _agent.isOnNavMesh)
                _agent.isStopped = true;
            ComputeTarget(player, out land, out dir);
            if (dir.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir, Vector3.up), 540f * Time.deltaTime);
            _telegraph?.SetWorldCenter(land);
            _telegraph?.SetFill01(t / total);
            float k = t / windupSeconds;
            spinAngle += windupSpinDegreesPerSecond * k * k * Time.deltaTime;
            // 回る足元から砂ぼこりと砂粒が跳ねる（回転が速くなるほど多く・大きく）
            dustTimer -= Time.deltaTime;
            if (dustTimer <= 0f)
            {
                dustTimer = Mathf.Lerp(windupDustInterval * 1.8f, windupDustInterval * 0.6f, k);
                float a = Random.value * Mathf.PI * 2f;
                Vector3 feet = transform.position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.55f + Vector3.up * 0.05f;
                HeavyImpactFx.DustPuff(feet, landingFx.dustPuffPrefab, landingFx.dustColor, Mathf.Lerp(0.18f, 0.42f, k));
                if (k > 0.4f)
                    HeavyImpactFx.GrainBurst(feet, landingFx.grainMaterial, landingFx.dustColor, 6, 0.2f);
            }
            SetSpin(Quaternion.Euler(0f, spinAngle, 0f));
            t += Time.deltaTime;
            yield return null;
        }

        // 2) 跳ぶ。着地点はここで決まる
        ComputeTarget(player, out land, out dir);
        _telegraph?.SetWorldCenter(land);
        if (dir.sqrMagnitude > 1e-4f)
            transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        SetSpin(Quaternion.identity);
        Vector3 start = transform.position;
        if (_spinCharge != null)
            _spinCharge.ExternalScriptedMove = true;
        if (_agent != null && _agent.isActiveAndEnabled)
            _agent.updatePosition = false;
        _airborne = true;
        Play(takeoffClip);
        // 跳ぶ瞬間: 足元で砂ぼこりがボンと広がる
        for (int i = 0; i < 5; i++)
        {
            float a = i / 5f * Mathf.PI * 2f;
            HeavyImpactFx.DustPuff(start + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.7f + Vector3.up * 0.05f,
                landingFx.dustPuffPrefab, landingFx.dustColor, 0.45f);
        }
        HeavyImpactFx.GrainBurst(start + Vector3.up * 0.05f, landingFx.grainMaterial, landingFx.dustColor, 24, 0.4f);
        SetTrail(true);
        float air = 0f;
        while (air < airSeconds)
        {
            if (_health != null && _health.IsDead) { Abort(); yield break; }
            air = Mathf.Min(airSeconds, air + Time.deltaTime);
            float u = air / airSeconds;
            Vector3 p = Vector3.Lerp(start, land, u);
            if (_dropMode)
                p = DropArc(start, land, u);
            else
                p.y += 4f * apexHeight * u * (1f - u);
            transform.position = p;
            if (_agent != null && _agent.isActiveAndEnabled)
                _agent.nextPosition = new Vector3(p.x, _agent.nextPosition.y, p.z);
            // 丸まったまま前へ回る（見た目の子だけ）
            SetSpin(Quaternion.Euler(360f * u, 0f, 0f));
            _telegraph?.SetFill01((windupSeconds + air) / total);
            if (air >= airSeconds)
                break;
            yield return null;
        }
        transform.position = land;
        EndAirborne();
        SetSpin(Quaternion.identity);
        SetTrail(false);
        DisposeTelegraph();

        // 3) 着地＝当たり（床の円と同じ場所・同じ大きさ）
        _slamHitbox.transform.position = land + Vector3.up * 0.6f;
        _slamHitbox.BeginMeleeHitWindow();
        Physics.SyncTransforms(); // 動かした直後の判定を同じフレームで取る
        _slamHitbox.PollPlayerOverlapNow();
        if (logSlam && player != null)
            Debug.Log($"[SpinSlam] 着地 プレイヤーとの距離 {Vector3.Distance(new Vector3(player.position.x, land.y, player.position.z), land):F2}m（半径 {slamRadius}）当たった={_slamHitbox.DamagedAnyTargetThisWindow}", this);
        // 着地: マジャークの着地と同じ作り方（ひび・熱い光・輪・石・砂ぼこり・重ねた音・揺れ）
        HeavyImpactFx.PlayLanding(land, landingFx, transform);
        float h = 0f;
        while (h < hitSeconds)
        {
            h += Time.deltaTime;
            _slamHitbox.PollPlayerOverlapNow();
            yield return null;
        }
        _slamHitbox.EndMeleeHitWindow();
        SetRoll(false);

        // 4) 着地したまま少し動けない（斬りどき）
        float r = 0f;
        while (r < recoverSeconds)
        {
            if (_health != null && _health.IsDead)
                break;
            if (_agent != null && _agent.isActiveAndEnabled && _agent.isOnNavMesh)
                _agent.isStopped = true;
            r += Time.deltaTime;
            yield return null;
        }
        if (_agent != null && _agent.isActiveAndEnabled && _agent.isOnNavMesh)
            _agent.isStopped = false;
        IsRunning = false;
    }

    void SetTrail(bool on)
    {
        if (trailMaterial == null)
            return;
        if (_trail == null)
        {
            var go = new GameObject("SpinSlamTrail");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.up * (_spinCenterLocal.y > 0.05f ? _spinCenterLocal.y : 0.6f);
            _trail = go.AddComponent<TrailRenderer>();
            _trail.sharedMaterial = trailMaterial;
            _trail.time = 0.16f;
            _trail.minVertexDistance = 0.05f;
            _trail.widthCurve = new AnimationCurve(new Keyframe(0f, 0.75f), new Keyframe(1f, 0f));
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(trailColor, 0f), new GradientColorKey(trailColor, 1f) },
                      new[] { new GradientAlphaKey(trailColor.a, 0f), new GradientAlphaKey(0f, 1f) });
            _trail.colorGradient = g;
            _trail.shadowCastingMode = ShadowCastingMode.Off;
            _trail.emitting = false;
        }
        if (on)
            _trail.Clear();
        _trail.emitting = on;
    }

    /// <summary>骨の親を、体の真ん中を軸に回す（identity で元に戻る）。</summary>
    void SetSpin(Quaternion q)
    {
        if (_spinVisual == null)
            return;
        _spinVisual.localRotation = q * _spinVisualBase;
        _spinVisual.localPosition = _spinVisualBasePos + _spinCenterLocal - q * _spinCenterLocal;
    }

    bool IsInterrupted() =>
        EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform) || (_health != null && _health.IsDead);

    /// <summary>途中で止める（よろけ・死亡・AI 側の打ち切り）。</summary>
    public void Abort()
    {
        _dropMode = false;
        if (!IsRunning && _telegraph == null && !_airborne)
            return; // 走っていないときは何もしない（突進の丸まりを消さないため）
        DisposeTelegraph();
        EndAirborne();
        if (_slamHitbox != null)
            _slamHitbox.EndMeleeHitWindow();
        SetRoll(false);
        SetSpin(Quaternion.identity);
        SetTrail(false);
        IsRunning = false;
    }

    void OnDisable() => Abort();

    void ComputeTarget(Transform player, out Vector3 land, out Vector3 dir)
    {
        if (_dropMode && player != null)
        {
            ComputeDropTarget(player, out land, out dir);
            return;
        }
        Vector3 to = player != null ? player.position - transform.position : transform.forward;
        to.y = 0f;
        float d = to.magnitude;
        dir = d > 0.01f ? to / d : transform.forward;
        float travel = Mathf.Clamp(d, travelRange.x, travelRange.y);
        Vector3 want = transform.position + dir * travel;
        if (_agent != null && _agent.isActiveAndEnabled && _agent.isOnNavMesh)
        {
            // 壁の手前で止める。ただしプレイヤーのまわりは NavMesh が抜かれている（障害物の穴）ことがあるので、
            // 着地点の近く（穴の大きさ以内）で当たったものは壁とみなさない ―― 見ると 2.4m 手前に落ちていた
            if (NavMesh.Raycast(transform.position, want, out NavMeshHit edge, _agent.areaMask)
                && edge.distance < travel - playerHoleIgnoreRadius)
                want = transform.position + dir * Mathf.Max(0f, edge.distance - 0.3f);
        }
        // 高さは床に合わせる（着地後に EndAirborne が NavMesh へ戻す）
        if (Physics.Raycast(want + Vector3.up * 1.5f, Vector3.down, out RaycastHit floor, 4f, ~0, QueryTriggerInteraction.Ignore)
            && floor.transform.root != transform.root
            && (player == null || floor.transform.root != player.root))
            want.y = floor.point.y;
        else
            want.y = transform.position.y;
        land = want;
    }

    /// <summary>飛び降りの着地点: プレイヤーの足元の床（下の階）。NavMesh があればそこへ寄せる。</summary>
    void ComputeDropTarget(Transform player, out Vector3 land, out Vector3 dir)
    {
        Vector3 to = player.position - transform.position;
        to.y = 0f;
        float d = to.magnitude;
        dir = d > 0.01f ? to / d : transform.forward;
        Vector3 want = player.position + (_dropMode ? new Vector3(_dropJitter.x, 0f, _dropJitter.y) : Vector3.zero);
        var hits = Physics.RaycastAll(want + Vector3.up * 1.2f, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        foreach (var h in hits)
        {
            Transform r = h.transform.root;
            if (r == transform.root || r == player.root || h.collider.GetComponentInParent<Health>() != null)
                continue;
            if (h.point.y > best) best = h.point.y;
        }
        if (!float.IsNegativeInfinity(best))
            want.y = best;
        if (_agent != null && _agent.isActiveAndEnabled
            && NavMesh.SamplePosition(want, out NavMeshHit nh, 1.5f, _agent.areaMask) && Mathf.Abs(nh.position.y - want.y) < 0.6f)
            want = new Vector3(want.x, nh.position.y, want.z);
        land = want;
    }

    void EnsureSlamHitbox()
    {
        if (_slamHitbox != null)
            return;
        var go = new GameObject("SpinSlamHitbox");
        go.transform.SetParent(transform, false);
        go.layer = gameObject.layer;
        var sc = go.AddComponent<SphereCollider>();
        sc.isTrigger = true;
        float scale = Mathf.Max(1e-3f, Mathf.Abs(transform.lossyScale.x));
        sc.radius = slamRadius / scale;
        _slamHitbox = go.AddComponent<MeleeDamageHitbox>();
        _slamHitbox.ConfigureDealerRoot(transform);
        float baseMul = _bodyHitbox != null ? _bodyHitbox.AttackPowerMultiplier : 1f;
        _slamHitbox.SetAttackPowerMultiplier(baseMul * damageMultiplier);
        _slamHitbox.EndMeleeHitWindow();
    }

    void EndAirborne()
    {
        if (!_airborne)
            return;
        _airborne = false;
        if (_spinCharge != null)
            _spinCharge.ExternalScriptedMove = false;
        if (_agent != null && _agent.isActiveAndEnabled)
        {
            Vector3 p = transform.position;
            if (NavMesh.SamplePosition(p, out NavMeshHit h, 3f, _agent.areaMask))
                p = h.position;
            _agent.Warp(p);
            _agent.updatePosition = true;
        }
    }

    void DisposeTelegraph()
    {
        if (_telegraph != null)
        {
            _telegraph.Dispose();
            _telegraph = null;
        }
    }

    void SetRoll(bool on)
    {
        if (_hasRoll && _animator != null && _animator.isActiveAndEnabled)
            _animator.SetBool(_rollHash, on);
    }

    void Play(AudioClip clip)
    {
        if (clip != null)
            GameSfx.PlayAtPoint(clip, transform.position + Vector3.up * 0.6f, sfxVolume);
    }
}
