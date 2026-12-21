using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// バンジャの長刀の演出。装備プレハブ（banja_blade.prefab）のルートに付ける。
///
///   1) 3 段目＝バンジャと同じジャンプ斬り: しゃがんで溜め、敵へ向かって跳び、頭上に振りかぶって剣を床へ叩きつける。
///      叩きつけた後は剣を床に付けたまま硬直（隙）してから起き上がる（クリップ hero_sword_banjaLeapSlam）。
///      着地した剣先に衝撃波（vfx_Shockwave_01）・カメラ揺れ・岩を叩く音・周りへの範囲ダメージ
///   2) 3 段目の音: 振りかぶりの擦れ音／跳ぶ風切り音／着地の岩の音
///   3) 手に取ったときの抜刀音
///
/// 動かし方:
///   ・時間は 3 段目ステートの正規化時間（<see cref="SimpleSwordAttack.ActiveAttackNormalizedTime"/>）で決める。
///     ヒットストップや攻撃速度が変わっても、跳ぶ・落ちる・当たるの順番がクリップとずれない
///   ・前へ跳ぶ距離は CharacterController.Move で動かす（壁で止まる）
///   ・高さはモデル（hero_model）だけを持ち上げる。当たり判定の体と地面の接地は動かさないので、
///     重力・着地判定・カメラとぶつからない
///   ・プレイヤーだけ（NPC 仲間が持ったときは跳ばない）
/// </summary>
[DisallowMultipleComponent]
public class BanjaBladeFx : MonoBehaviour
{
    [Header("ジャンプ斬り（3 段目）: タイミング（3 段目ステートの正規化時間）")]
    [Tooltip("しゃがみ終わり＝跳び始め。3 段目のクリップは hero_sword_banjaLeapSlam（しゃがみ→跳躍→叩きつけ→硬直→起き上がり）。")]
    [SerializeField, Range(0f, 1f)] float takeoffN = 0.113f;
    [Tooltip("一番高い所に着く。")]
    [SerializeField, Range(0f, 1f)] float apexN = 0.27f;
    [Tooltip("落ち始め（ここまで最高点で振りかぶったまま）。")]
    [SerializeField, Range(0f, 1f)] float fallN = 0.33f;
    [Tooltip("着地＝剣が床を叩く。この後は剣を床に叩きつけたまま硬直（隙）→ 起き上がり。")]
    [SerializeField, Range(0f, 1f)] float landN = 0.406f;
    [Tooltip("3 段目の当たり窓（正規化時間）。叩きつけた瞬間から少しだけ。SimpleSwordAttack の 3 段目の窓をこの武器の間だけ上書きする。")]
    [SerializeField] Vector2 finisherHitWindow = new Vector2(0.39f, 0.52f);
    [Tooltip("跳ぶ前にしゃがむ深さ（m）。モデルだけ下げる。")]
    [SerializeField, Min(0f)] float crouchDepth = 0.2f;

    [Header("ジャンプ斬り: 高さと距離")]
    [Tooltip("クリップの跳び（約 0.5m）に足す高さ（m）。モデルだけ上げる。")]
    [SerializeField, Min(0f)] float extraApexHeight = 1.0f;
    [Tooltip("着地した体から、剣が床を叩く所までの距離（m）。ここに敵が来るように跳ぶ距離を決める。")]
    [SerializeField, Min(0f)] float slamForward = 1.3f;
    [Tooltip("跳ぶ距離の範囲（m）。敵が近くても最低 x は前へ跳ぶ（敵の体に当たればそこで止まる）。敵がいないときも x だけ跳ぶ。")]
    [SerializeField] Vector2 travelRange = new Vector2(3.0f, 6.0f);
    [Tooltip("狙う敵がいるとき、敵の中心からこの距離（m）より手前で着地する（敵をすり抜けない）。")]
    [SerializeField, Min(0f)] float stopShortOfTarget = 0.9f;
    [Tooltip("狙う敵をこの距離（m）まで探す。")]
    [SerializeField, Min(1f)] float targetSearchRange = 9f;

    [Header("ジャンプ斬り: 着地の衝撃波")]
    [SerializeField] GameObject landingVfxPrefab;
    [SerializeField, Min(0.05f)] float landingVfxScale = 0.5f;
    [Tooltip("衝撃波の範囲（m）。剣が直接当たらなかった敵にも入る。")]
    [SerializeField, Min(0.3f)] float shockwaveRadius = 1.8f;
    [Tooltip("衝撃波のダメージ（攻撃力 × これ）。剣が当たった敵には入らない。")]
    [SerializeField, Min(0f)] float shockwaveDamageMultiplier = 0.6f;
    [SerializeField, Range(0f, 0.6f)] float landShakeAmplitude = 0.2f;
    [SerializeField, Min(0.02f)] float landShakeSeconds = 0.22f;

    [Header("音")]
    [Tooltip("3 段目の振りかぶり（剣が擦れる）。")]
    [SerializeField] AudioClip[] windupSfx = System.Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 2f)] float windupSfxVolume = 0.45f;
    [Tooltip("跳ぶ瞬間の風切り。")]
    [SerializeField] AudioClip[] takeoffSfx = System.Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 2f)] float takeoffSfxVolume = 0.6f;
    [Tooltip("着地で剣が床を叩く音。全部重ねて鳴らす。")]
    [SerializeField] AudioClip[] landSfx = System.Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 2f)] float landSfxVolume = 0.85f;
    [Tooltip("手に取ったとき（装備したとき）の抜刀音。")]
    [SerializeField] AudioClip equipSfx;
    [SerializeField, Range(0f, 2f)] float equipSfxVolume = 0.6f;

    enum Phase { Idle, Armed, Air, Landed }

    SimpleSwordAttack owner;
    CharacterController cc;
    UnitStats stats;
    Transform model;
    Vector3 modelBaseLocal;
    bool modelOffsetApplied;
    float currentLift;

    Phase phase;
    Vector3 startPos;
    Vector3 travel;
    float lastN;
    readonly HashSet<int> bladeHitIds = new();
    readonly HashSet<int> shockHitIds = new();
    static readonly Collider[] Overlap = new Collider[48];

    /// <summary>確認用: 直近のジャンプ斬りの記録。</summary>
    public string LastLeapLog { get; private set; } = "";
    public float CurrentLift => currentLift;

    void OnEnable()
    {
        SimpleSwordAttack.GlobalAttackStarted += OnAttackStarted;
        SimpleSwordAttack.GlobalSwordHit += OnSwordHit;
    }

    void OnDisable()
    {
        SimpleSwordAttack.GlobalAttackStarted -= OnAttackStarted;
        SimpleSwordAttack.GlobalSwordHit -= OnSwordHit;
        phase = Phase.Idle;
        ResetModelOffset();
        if (owner != null)
            owner.ClearFinisherHitWindowOverride();
    }

    void Start()
    {
        owner = GetComponentInParent<SimpleSwordAttack>();
        if (owner == null)
            return; // 地面に落ちている・アイコン撮影

        cc = owner.GetComponent<CharacterController>();
        stats = owner.GetComponent<UnitStats>();
        model = ResolveModelRoot();
        if (model != null)
            modelBaseLocal = model.localPosition;
        if (IsPlayerOwner())
            owner.SetFinisherHitWindowOverride(finisherHitWindow.x, finisherHitWindow.y);

        // ロード直後の装備復元では鳴らさない
        if (equipSfx != null && Time.timeSinceLevelLoad > 1.5f && IsPlayerOwner())
            CombatOneShotAudio.PlayAtPoint(equipSfx, transform.position, equipSfxVolume, 0.97f, 1.03f);
    }

    bool IsPlayerOwner() => owner != null && owner.CompareTag("Player");

    /// <summary>手のボーンから上へたどって、SimpleSwordAttack の直下の子（モデルの根）を探す。</summary>
    Transform ResolveModelRoot()
    {
        Transform t = transform;
        while (t != null && t.parent != null && t.parent != owner.transform)
            t = t.parent;
        return t != null && t.parent == owner.transform ? t : null;
    }

    // ------------------------------------------------------------------ 開始

    void OnAttackStarted()
    {
        if (owner == null || !isActiveAndEnabled || !IsPlayerOwner())
            return;
        // GlobalAttackStarted は誰の攻撃でも来る。自分の 3 段目だけ
        if (!owner.IsPlayerAttackMotionActive || owner.ActiveComboStageIndex != 2 || owner.IsDashAttackSwing)
        {
            if (phase != Phase.Idle)
                Finish();
            return;
        }

        phase = Phase.Armed;
        lastN = -1f;
        bladeHitIds.Clear();
        shockHitIds.Clear();
        PlayRandom(windupSfx, windupSfxVolume, 0.95f, 1.05f);
    }

    void OnSwordHit(Collider hit)
    {
        if (phase == Phase.Idle || hit == null)
            return;
        Health h = hit.GetComponentInParent<Health>();
        if (h != null)
            bladeHitIds.Add(h.GetInstanceID());
    }

    // ------------------------------------------------------------------ 毎フレーム

    void Update()
    {
        if (phase == Phase.Idle || owner == null)
            return;

        // 攻撃が途中で切れた（被弾・回避・死亡）
        if (!owner.IsMeleeAttackMotionActive || owner.ActiveComboStageIndex != 2)
        {
            Finish();
            return;
        }

        float n = owner.ActiveAttackNormalizedTime;
        if (n < 0f)
            return; // まだ 3 段目ステートに入っていない
        if (lastN >= 0f && n + 0.2f < lastN)
        {
            Finish(); // 巻き戻った＝別の攻撃に切り替わった
            return;
        }
        lastN = n;

        if (phase == Phase.Armed && n >= takeoffN)
            BeginAir();

        if (phase == Phase.Air)
        {
            TickAir(n);
            if (n >= landN)
                Land();
        }

        if (phase == Phase.Landed && n >= 0.98f)
            Finish();
    }

    void LateUpdate()
    {
        if (model == null || owner == null)
            return;
        bool driving = phase == Phase.Air || phase == Phase.Armed;
        if (!driving && !modelOffsetApplied)
            return;

        if (driving)
            currentLift = LiftAt(owner.ActiveAttackNormalizedTime);
        else
            currentLift = Mathf.MoveTowards(currentLift, 0f, 12f * Time.deltaTime); // 途中で切れても一瞬で床へ戻さない

        model.localPosition = modelBaseLocal + owner.transform.InverseTransformVector(Vector3.up * currentLift);
        modelOffsetApplied = Mathf.Abs(currentLift) > 1e-4f;
        if (!modelOffsetApplied)
            model.localPosition = modelBaseLocal;
    }

    // ------------------------------------------------------------------ 跳ぶ

    void BeginAir()
    {
        phase = Phase.Air;
        startPos = owner.transform.position;

        Vector3 fwd = Flat(owner.transform.forward).normalized;
        float dist = travelRange.x;
        Transform target = PlayerMeleeAutoTarget.GetCurrentTarget(owner.transform);
        if (target == null)
            target = FindTargetInFront(fwd);
        string targetName = "none";
        float targetDist = -1f;
        if (target != null)
        {
            Vector3 to = Flat(target.position - startPos);
            float d = to.magnitude;
            if (d > 0.05f && d <= targetSearchRange)
            {
                fwd = to / d;
                dist = d - slamForward;
                targetDist = d;
                targetName = target.name + " d=" + d.ToString("F2");
            }
        }
        dist = Mathf.Clamp(dist, travelRange.x, travelRange.y);
        // 敵の体は CharacterController で止まらない（すり抜ける）ので、敵の手前で止める。
        // 剣はこの位置から前へ届くので、叩きつけは敵に当たる。
        if (targetDist > 0f)
            dist = Mathf.Clamp(dist, 0f, Mathf.Max(0f, targetDist - stopShortOfTarget));
        travel = fwd * dist;
        owner.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        LastLeapLog = "target=" + targetName + " travel=" + dist.ToString("F2");

        PlayRandom(takeoffSfx, takeoffSfxVolume, 0.95f, 1.05f);
    }

    /// <summary>
    /// ロックしている敵がいないとき: 前方 ±60 度・targetSearchRange 以内で一番近い敵。
    /// 自動ロックは近い敵しか拾わないので、バンジャのように間合いの外から跳び込めるようにする。
    /// </summary>
    Transform FindTargetInFront(Vector3 fwd)
    {
        Vector3 origin = owner.transform.position;
        int count = Physics.OverlapSphereNonAlloc(origin + Vector3.up, targetSearchRange, Overlap, ~0, QueryTriggerInteraction.Collide);
        Transform best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            Collider col = Overlap[i];
            if (col == null || col.transform.root == owner.transform.root)
                continue;
            Health h = col.GetComponentInParent<Health>();
            if (h == null || h.IsDead || h.CompareTag("Player"))
                continue;
            Vector3 to = Flat(h.transform.position - origin);
            float d = to.magnitude;
            if (d < 0.05f || d > targetSearchRange || d >= bestDist)
                continue;
            if (Vector3.Dot(to / d, fwd) < 0.5f)
                continue;
            best = h.transform;
            bestDist = d;
        }
        return best;
    }

    void TickAir(float n)
    {
        if (cc == null || !cc.enabled)
            return;
        float u = Mathf.InverseLerp(takeoffN, landN, Mathf.Min(n, landN));
        Vector3 want = startPos + travel * u;
        Vector3 delta = Flat(want - owner.transform.position);
        if (delta.sqrMagnitude > 1e-8f)
        {
            // 1 フレームで大きく飛ばない（ヒットストップ明けなど）
            delta = Vector3.ClampMagnitude(delta, 1.2f);
            cc.Move(delta);
        }
    }

    /// <summary>モデルを持ち上げる高さ。上りは減速、最高点で少し止まり、落ちは加速する。</summary>
    float LiftAt(float n)
    {
        if (n < 0f || n >= landN)
            return 0f;
        if (n <= takeoffN)
        {
            // しゃがんで溜める → 最後に伸び上がる
            float c = Mathf.InverseLerp(0f, takeoffN, n);
            float dip = c < 0.7f ? Mathf.SmoothStep(0f, 1f, c / 0.7f) : Mathf.SmoothStep(1f, 0f, (c - 0.7f) / 0.3f);
            return -crouchDepth * dip;
        }
        if (n < apexN)
        {
            float k = Mathf.InverseLerp(takeoffN, apexN, n);
            return extraApexHeight * (1f - (1f - k) * (1f - k));
        }
        if (n < fallN)
            return extraApexHeight;
        float f = Mathf.InverseLerp(fallN, landN, n);
        return extraApexHeight * (1f - f * f);
    }

    // ------------------------------------------------------------------ 着地

    void Land()
    {
        phase = Phase.Landed;
        currentLift = 0f;
        if (model != null)
            model.localPosition = modelBaseLocal;
        modelOffsetApplied = false;

        Vector3 fwd = Flat(owner.transform.forward).normalized;
        Vector3 slam = owner.transform.position + fwd * slamForward;
        if (Physics.Raycast(slam + Vector3.up * 1.2f, Vector3.down, out RaycastHit ground, 3f, ~0, QueryTriggerInteraction.Ignore))
            slam.y = ground.point.y;

        if (landingVfxPrefab != null)
        {
            GameObject vfx = VfxPrefabUtility.Instantiate(landingVfxPrefab, slam + Vector3.up * 0.05f, Quaternion.identity);
            if (vfx != null)
            {
                vfx.transform.localScale *= landingVfxScale;
                Destroy(vfx, 2f);
            }
        }

        foreach (AudioClip c in landSfx)
            if (c != null)
                CombatOneShotAudio.PlayAtPoint(c, slam, landSfxVolume, 0.95f, 1.05f);
        WorldCombatSound.Emit(slam, 18f, WorldCombatSound.Kind.WeaponSwing, owner.transform);

        if (landShakeAmplitude > 0f)
            GameplayCameraShake.Impulse(landShakeAmplitude, landShakeSeconds, 30f, 1.2f);

        int hits = ApplyShockwave(slam);
        LastLeapLog += " landed=" + Flat(owner.transform.position - startPos).magnitude.ToString("F2") + " shockHits=" + hits + " bladeHits=" + bladeHitIds.Count;
    }

    int ApplyShockwave(Vector3 center)
    {
        if (shockwaveDamageMultiplier <= 0f || stats == null)
            return 0;
        float damage = Mathf.Max(0f, stats.Attack) * shockwaveDamageMultiplier;
        if (damage <= 0f)
            return 0;

        int hits = 0;
        int count = Physics.OverlapSphereNonAlloc(center + Vector3.up * 0.5f, shockwaveRadius, Overlap, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < count; i++)
        {
            Collider col = Overlap[i];
            if (col == null || col.transform.root == owner.transform.root)
                continue;
            Health h = col.GetComponentInParent<Health>();
            if (h == null || h.IsDead)
                continue;
            int id = h.GetInstanceID();
            if (bladeHitIds.Contains(id) || !shockHitIds.Add(id))
                continue;
            if (PlayerSkillCombatDamage.TryApplyToCollider(col, damage, owner.transform, 2))
            {
                hits++;
                GamepadHaptics.PulseMeleeHit();
            }
        }
        return hits;
    }

    // ------------------------------------------------------------------ 後片付け

    void Finish()
    {
        phase = Phase.Idle;
        // 高さは LateUpdate でなめらかに床へ戻す
        modelOffsetApplied = Mathf.Abs(currentLift) > 1e-4f;
        if (!modelOffsetApplied)
            ResetModelOffset();
    }

    void ResetModelOffset()
    {
        currentLift = 0f;
        modelOffsetApplied = false;
        if (model != null)
            model.localPosition = modelBaseLocal;
    }

    void PlayRandom(AudioClip[] clips, float volume, float pMin, float pMax)
    {
        if (clips == null || clips.Length == 0 || volume <= 0f || owner == null)
            return;
        AudioClip c = clips[Random.Range(0, clips.Length)];
        if (c != null)
            CombatOneShotAudio.PlayAtPoint(c, owner.transform.position + Vector3.up, volume, pMin, pMax);
    }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }
}
