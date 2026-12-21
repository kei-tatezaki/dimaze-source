using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 静寂の層の番人（2026-10-15）。中身はバンジャ（<see cref="BanjaCombatAI"/>）で、外から次を足す。
///
/// ・大きい（<see cref="bodyScale"/> 倍）。マント（<see cref="CloakAttachment"/>）を着る
/// ・俊敏（走る・横歩き・徘徊の速さを <see cref="speedMultiplier"/> 倍）
/// ・部屋から部屋へ巡回する（Alien: Isolation のエイリアン／RE2 のタイラントの簡易版）
/// ・耳がいい: 近くで走る・ダッシュする・戦う音を聞くと、その場所を調べに来る
///   静かに歩いていれば気づかれない。見えたら（視界）いつものバンジャとして戦う
/// ・近くに長く居続けたら、一度遠くの部屋へ下がる（プレイヤーに進む余地を残す）
///
/// 前の障壁はバンジャの構え（<see cref="EnemyMagicGuardStance"/>）。正面からの魔法は斬られる。背中と横は通る。
/// </summary>
[DisallowMultipleComponent]
public sealed class SilentWarden : MonoBehaviour
{
    [Header("体")]
    [SerializeField, Min(1f)] float bodyScale = 1.4f;
    [SerializeField, Min(1f)] float speedMultiplier = 1.3f;
    [SerializeField] string cloakResourcePath = "Wardrobe/WardenCloak";

    [Header("強さ（10/16）")]
    [Tooltip("普通のバンジャの何倍の体力か。")]
    [SerializeField, Min(1f)] float healthMultiplier = 1.8f;
    [Tooltip("間合いを測ってから踏み込むまでの秒数（普通のバンジャは 2.2〜3.8）。")]
    [SerializeField] Vector2 measureBeforeStepIn = new Vector2(0.7f, 1.5f);

    [Header("巡回")]
    [SerializeField, Min(1f)] float patrolRoamRadius = 3.5f;
    [SerializeField, Min(0.5f)] float patrolSpeed = 2.2f;
    [SerializeField] Vector2 patrolIdleSeconds = new Vector2(1.5f, 3f);
    [Tooltip("巡回先の部屋にこの秒数いたら次の部屋へ。")]
    [SerializeField, Min(2f)] float dwellSeconds = 9f;

    [Header("耳")]
    [SerializeField, Min(2f)] float hearRunRadius = 16f;
    [Tooltip("プレイヤーがこの速さ（m/s）より速く動いたら「走った音」。歩きは 5 未満。")]
    [SerializeField, Min(1f)] float loudSpeed = 5.6f;
    [SerializeField, Min(2f)] float hearCombatRadius = 24f;
    [SerializeField, Min(0.5f)] float investigateSpeed = 4.2f;
    [SerializeField, Min(1f)] float investigateSeconds = 7f;

    [Header("引く（圧の計の簡易版）")]
    [SerializeField, Min(3f)] float pressureRadius = 12f;
    [SerializeField, Min(3f)] float pressureSecondsToRetreat = 22f;

    [Header("気づきの段階（2026-10-19）。OFF で前のまま（見えた瞬間に戦う）")]
    [Tooltip("見えてもすぐには戦わない。「？」が満ちたら気づく（ゼルダ・アサクリ式）。")]
    [SerializeField] bool useAwareness = true;
    [SerializeField, Min(2f)] float sightDistance = 14f;
    [SerializeField, Range(10f, 90f)] float sightHalfAngle = 60f;
    [Tooltip("この距離より近いと、見えた瞬間に気づく。")]
    [SerializeField, Min(0.5f)] float instantNoticeDistance = 2.4f;
    [Tooltip("満ちるまでの秒数（近いとき／遠いとき）。")]
    [SerializeField] Vector2 fillSecondsNearFar = new Vector2(0.45f, 2.6f);
    [Tooltip("走っていると満ちる速さが何倍になるか。")]
    [SerializeField, Min(1f)] float runningFillMultiplier = 1.8f;
    [Tooltip("見えなくなったら、1 秒でどれだけ下がるか。")]
    [SerializeField, Min(0.05f)] float suspicionDecayPerSecond = 0.28f;
    [Tooltip("怪しんでいる間の歩く速さ（見えた辺りへ近づく）。")]
    [SerializeField, Min(0.3f)] float suspiciousWalkSpeed = 1.3f;
    [Tooltip("探す場所に着いたら、立ち止まって見回す秒数。")]
    [SerializeField, Min(0.5f)] float lookAroundSeconds = 3.2f;
    [SerializeField, Range(10f, 120f)] float lookAroundDegrees = 75f;

    [Header("頭の灯り（視線が見える）")]
    [SerializeField] bool headLantern = true;
    [SerializeField] Color lanternCalm = new Color(0.62f, 0.78f, 1f);
    [SerializeField] Color lanternSuspicious = new Color(1f, 0.82f, 0.25f);
    [SerializeField] Color lanternAlert = new Color(1f, 0.18f, 0.12f);
    [SerializeField, Min(0f)] float lanternIntensity = 9f;
    [SerializeField, Min(1f)] float lanternRange = 15f;
    [SerializeField, Range(20f, 140f)] float lanternAngle = 78f;

    [Header("不意打ち（気づかれていない間）")]
    [Tooltip("気づかれる前に当てた攻撃のダメージ倍率。")]
    [SerializeField, Min(1f)] float sneakDamageMultiplier = 3f;
    [Tooltip("不意打ちでダウン値を足す（大きいと一撃でダウン）。")]
    [SerializeField, Min(0f)] float sneakDownPoints = 999f;

    BanjaCombatAI _ai;
    NavMeshAgent _agent;
    EnemyHearingSensor _ears;
    readonly List<Vector3> _patrol = new List<Vector3>();
    int _patrolIndex;
    float _arrivedAt = -1f;
    float _investigateUntil = -1f;
    float _pressure;
    Transform _player;
    Vector3 _lastPlayerPos;
    bool _hasLastPlayerPos;
    float _nextPlayerLookup;

    public bool IsInvestigating => Time.time < _investigateUntil;

    public enum Awareness { Unaware, Suspicious, Searching, Alert }
    public Awareness State => _state;
    public float Suspicion01 => _suspicion;
    Awareness _state = Awareness.Unaware;
    float _suspicion;
    Vector3 _lastSeenPos;
    float _searchArrivedAt = -1f;
    float _searchBaseYaw;
    float _visionFullDistance = 12f;
    EnemyVisionSensor _vision;
    WardenFrontBarrier _barrier;
    WardenAwarenessMark _mark;
    Light _lantern;
    Transform _head;
    Health _health;
    bool _applyingSneak;

    public void Setup(IList<Vector3> patrolPoints)
    {
        _patrol.Clear();
        if (patrolPoints != null)
            _patrol.AddRange(patrolPoints);
        _patrolIndex = _patrol.Count > 1 ? Random.Range(0, _patrol.Count) : 0;
    }

    void Start()
    {
        _ai = GetComponent<BanjaCombatAI>();
        _agent = GetComponent<NavMeshAgent>();
        _ears = GetComponent<EnemyHearingSensor>();

        transform.localScale *= bodyScale;
        if (_ai != null)
        {
            _ai.ScaleSpeeds(speedMultiplier);
            _ai.SetRoamIdleSeconds(patrolIdleSeconds);
            _ai.SetRoamSpeed(patrolSpeed);
            _ai.SetDisengageSeconds(5f);
            _ai.SetMeasureBeforeStepIn(measureBeforeStepIn);
        }

        // 前の障壁（正面の攻撃を弾く。背中・横と、斬りかかる瞬間は通る）
        if (useFrontBarrier && GetComponent<WardenFrontBarrier>() == null)
            gameObject.AddComponent<WardenFrontBarrier>();
        // 掴み（プレイヤーが何もしていないときだけ）
        if (useGrab)
            _grab = this.GetComponentOrNull<WardenGrab>() ?? gameObject.AddComponent<WardenGrab>();
        if (useSpells)
        {
            var set = Resources.Load<DungeonFloorThemeSettings>("Dungeon/DungeonFloorThemeSettings");
            if (set != null && (set.wardenSpellWallPrefab != null || set.wardenSpellFireModule != null))
            {
                _spells = this.GetComponentOrNull<WardenSpellcaster>() ?? gameObject.AddComponent<WardenSpellcaster>();
                _spells.Init(set.wardenSpellWallPrefab, set.wardenSpellFireModule, set.wardenSpellFireSkill);
                _spells.SetTelegraph(set.wardenSpellWallPreviewMaterial, set.wardenSpellCageCastSfx);
            }
        }
        StartCoroutine(CoRaiseHealth());

        AttachCloak();
        MagicSigilTrap.SetDisplayName(gameObject, "enemy.silent_warden");
        GoToPatrolPoint(_patrolIndex);

        _vision = GetComponent<EnemyVisionSensor>();
        _barrier = GetComponent<WardenFrontBarrier>();
        _health = GetComponent<Health>();
        if (_health != null) _health.DamageApplied += OnDamaged;
        if (_vision != null) _visionFullDistance = Mathf.Max(_vision.ViewDistanceMeters, sightDistance);
        Animator an = GetComponent<Animator>();
        if (an != null && an.isHuman) _head = an.GetBoneTransform(HumanBodyBones.Head);
        if (useAwareness)
        {
            // 頭の骨の上に出す（体を大きくしているので、根からの高さで置くと頭に埋まる）
            _mark = _head != null ? WardenAwarenessMark.Create(_head, 0.95f) : WardenAwarenessMark.Create(transform, 3.4f);
            SetAwareness(Awareness.Unaware);
        }
        if (headLantern) BuildLantern();
        if (loudFootsteps) TuneFootsteps();
        if (usePoise) ApplyPoise();
        if (useCombo && _ai != null)
        {
            _ai.ConfigureCombo(true, null, null);
            _ai.ConfigureComboMindGames(comboJumpFollowUp, comboJumpFollowUpChance, firstSwingDelayChance, firstSwingDelaySeconds);
        }
    }

    void ApplyPoise()
    {
        if (_ai != null) _ai.SetRecover(recoverStandSeconds, recoverBackDistance);
        // 普通の攻撃でひるまない（重さを上げて、プレイヤーの剣でののけぞりを通さない）。
        // 壁に刺さった・体幹が満ちた などの「設計上の隙」は強制スタンで通す。
        var bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        EnemyCombatVitality v = GetComponent<EnemyCombatVitality>();
        if (v != null)
        {
            typeof(EnemyCombatVitality).GetField("weight", bf)?.SetValue(v, 9);
            typeof(EnemyCombatVitality).GetField("allowForcedTimedStunIgnoringWeight", bf)?.SetValue(v, true);
        }
        EnemyDownGauge g = GetComponent<EnemyDownGauge>();
        if (g != null)
        {
            g.ConfigureGauge(poiseMax, poiseDecayDelay, poiseDecayPerSecond, poiseImmunityAfterBreak);
            EnemyTelegraphedSpinCharge charge = GetComponent<EnemyTelegraphedSpinCharge>();
            g.DownPointsModifier = pts =>
            {
                if (_ai == null) return pts;
                bool punish = _ai.IsInRecoverWindow || _ai.IsInJumpLandingRecover
                    || (charge != null && charge.Phase == EnemyTelegraphedSpinCharge.ChargePhase.MissRecover)
                    || (v != null && v.IsStunned);
                if (punish) return pts * punishPoiseMultiplier;
                if (_ai.IsAttackBusy) return pts * duringAttackPoiseMultiplier;
                return pts;
            };
        }
    }

    [Header("体幹（2026-10-19）。OFF で前のまま（殴るたびにひるむ）")]
    [Tooltip("普通の攻撃ではひるまない。ダウンゲージ（体幹）が満ちたときだけ大きく崩れる。")]
    [SerializeField] bool usePoise = true;
    [SerializeField, Min(10f)] float poiseMax = 100f;
    [Tooltip("最後に当ててから減り始めるまでの秒数。")]
    [SerializeField, Min(0f)] float poiseDecayDelay = 1.6f;
    [Tooltip("1 秒に減る量。ちびちび削るだけでは崩れないように速め。")]
    [SerializeField, Min(0f)] float poiseDecayPerSecond = 22f;
    [SerializeField, Min(0f)] float poiseImmunityAfterBreak = 4f;
    [Tooltip("隙（斬り終わり・突進の外し・壁に刺さった）に当てたときの倍率。")]
    [SerializeField, Min(1f)] float punishPoiseMultiplier = 3f;
    [Tooltip("番人が攻撃している最中に当てたときの倍率（振りかぶりは止まらない＝相打ち）。")]
    [SerializeField, Range(0f, 1f)] float duringAttackPoiseMultiplier = 0.5f;
    [Tooltip("斬り終わりの隙（秒）。その場に立ち止まる（普通のバンジャは 0.55 秒で 2.2m 下がる）。")]
    [SerializeField, Min(0.1f)] float recoverStandSeconds = 1.0f;
    [SerializeField, Min(0f)] float recoverBackDistance = 0.4f;

    [Header("連撃（2026-10-19）。中身は Banja_Sword の BanjaCombatAI の Combo Swings")]
    [SerializeField] bool useCombo = true;
    [Tooltip("連撃の後に後ろへ下がった相手を跳び斬りで追う。")]
    [SerializeField] bool comboJumpFollowUp = true;
    [SerializeField, Range(0f, 1f)] float comboJumpFollowUpChance = 0.5f;
    [Tooltip("1 振り目を扇が満ちてからさらに溜める確率（ディレイ）。")]
    [SerializeField, Range(0f, 1f)] float firstSwingDelayChance = 0.3f;
    [SerializeField, Min(0f)] float firstSwingDelaySeconds = 0.38f;

    [Header("足音（静寂の層で唯一の音）")]
    [SerializeField] bool loudFootsteps = true;
    [SerializeField, Min(5f)] float footstepHearDistance = 30f;
    [SerializeField] Vector2 footstepPitch = new Vector2(0.8f, 0.9f);

    void TuneFootsteps()
    {
        // 遠くでも聞こえるように（足音で居場所を探す遊び）。体が大きいので低く重く
        foreach (AudioSource a in GetComponentsInChildren<AudioSource>(true))
        {
            if (a.name != "FootstepSource") continue;
            a.minDistance = 3f;
            a.maxDistance = footstepHearDistance;
            a.rolloffMode = AudioRolloffMode.Linear;
        }
        System.Type ft = System.Type.GetType("CharacterFootsteps, Assembly-CSharp");
        Component fs = ft != null ? GetComponent(ft) : null;
        if (fs != null)
        {
            var f = ft.GetField("pitch", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (f != null && f.FieldType == typeof(Vector2)) f.SetValue(fs, footstepPitch);
        }
    }

    void OnDestroy()
    {
        if (_health != null) _health.DamageApplied -= OnDamaged;
        if (_mark != null) Destroy(_mark.gameObject);
    }

    // ── 気づきの段階 ────────────────────────────────────

    void SetAwareness(Awareness next)
    {
        if (_state == next && _mark != null) { RefreshVisuals(); return; }
        _state = next;
        bool alert = next == Awareness.Alert;
        // 気づくまでは目（視界センサー）を極端に近くする。戦う AI と「!」は、気づいた瞬間に目が戻ってから動く
        if (_vision != null)
            _vision.SetViewDistanceMeters(alert || !useAwareness ? _visionFullDistance : instantNoticeDistance);
        if (_barrier != null)
            _barrier.Dormant = useAwareness && !alert;
        if (next == Awareness.Searching)
            _searchArrivedAt = -1f;
        RefreshVisuals();
    }

    // ---------------------------------------------------------------- 吸おうとした瞬間の踏み込み（2026-10-19 午後）

    [Header("吸おうとした瞬間の踏み込み（2026-10-19）")]
    [Tooltip("戦っている最中にプレイヤーが渦を出したら、構えている（何もしていない）ときだけ斜めから詰めて斬る。"
             + "番人の目の前で悠長に渦を出すと咎められる。番人が動いている最中は割り込まない。")]
    [SerializeField] bool useDrainPunish = true;
    [SerializeField] Vector2 drainPunishRange = new(3f, 9f);
    [SerializeField, Min(1f)] float drainPunishSpeedMultiplier = 1.7f;
    [SerializeField, Min(0.2f)] float drainPunishWindupSeconds = 0.5f;
    [SerializeField, Min(0f)] float drainPunishCooldown = 7f;

    PlayerDrainHoleSkill _drain;
    bool _drainWasBusy;
    float _nextDrainPunish;

    void TickDrainPunish()
    {
        if (_lantern != null && _lanternFlashUntil > 0f && Time.time >= _lanternFlashUntil)
        {
            _lantern.intensity = lanternIntensity;
            _lanternFlashUntil = 0f;
        }
        if (!useDrainPunish || _player == null) return;
        if (_drain == null) _drain = _player.GetComponentInChildren<PlayerDrainHoleSkill>();
        if (_drain == null) return;

        bool busy = _drain.IsCharging || _drain.IsNetActive;
        // 渦を張った瞬間に動けなくても（振り終わりの硬直など）、渦が残っている間に動けるようになったら踏み込む
        if (busy && !_drainWasBusy) _drainPunishPending = true;
        if (!busy) _drainPunishPending = false;
        _drainWasBusy = busy;
        if (!_drainPunishPending || Time.time < _nextDrainPunish) return;

        float dist = Vector3.Distance(_player.position, transform.position);
        if (dist < drainPunishRange.x || dist > drainPunishRange.y) return;
        if (_ai.TryPunishLunge(_player.forward, drainPunishSpeedMultiplier, drainPunishWindupSeconds))
        {
            _nextDrainPunish = Time.time + drainPunishCooldown;
            _drainPunishPending = false;
            // 合図：頭の灯りを一瞬強く赤く（「見られた」）
            if (_lantern != null) { _lantern.color = new Color(1f, 0.15f, 0.1f); _lantern.intensity = lanternIntensity * 2.5f; _lanternFlashUntil = Time.time + 0.25f; }
        }
    }

    float _lanternFlashUntil;
    bool _drainPunishPending;

    // ---------------------------------------------------------------- 第 2 段階（2026-10-19 午後）

    [Header("第 2 段階（体力が半分を切ったら）")]
    [Tooltip("体力が半分を切ったら、構えている瞬間に剣を床に突き立てて衝撃を放ち、以降は速く・長い連撃・ディレイが増える。")]
    [SerializeField] bool usePhaseTwo = true;
    [SerializeField, Range(0.1f, 0.9f)] float phaseTwoHealthRatio = 0.5f;
    [SerializeField, Min(0f)] float phaseTwoRoarSeconds = 1.3f;
    [SerializeField, Min(0f)] float phaseTwoPushRadius = 4.5f;
    [SerializeField, Min(1f)] float phaseTwoSpeedMultiplier = 1.15f;
    [SerializeField] Color phaseTwoLanternColor = new(1f, 0.05f, 0.03f, 1f);
    [Tooltip("咆哮で体の動き（Skill＝Buff01）を出す。切ると構えたまま。")]
    [SerializeField] bool phaseTwoRoarAnimation = true;
    [Tooltip("体の気（リム・まとわりつく粒）を、第 2 段階でこの色へ変える。")]
    [SerializeField, ColorUsage(false, true)] Color phaseTwoSpiritColor = new(1.6f, 0.12f, 0.05f, 1f);
    [SerializeField, Range(0f, 3f)] float phaseTwoAuraTier = 1.6f;
    [Tooltip("床を打った瞬間の止め（秒・実時間）。0 で無し。")]
    [SerializeField, Min(0f)] float phaseTwoHitStopSeconds = 0.08f;
    [SerializeField, Min(0.1f)] float phaseTwoSlamVfxScale = 1.25f;

    bool _phaseTwo;
    bool _phaseTwoPending;
    bool _phaseTwoRunning;

    [Header("正面の障壁（2026-10-19 夕方: 本人「バリアは消そうか」で既定は無し）")]
    [Tooltip("正面からの攻撃を弾く障壁を張る。")]
    [SerializeField] bool useFrontBarrier = false;

    [Header("掴み（2026-10-19 午後）")]
    [Tooltip("プレイヤーが立ち止まって何もしていないとき、左腕を赤く光らせて掴みに来る。中身は WardenGrab。")]
    [SerializeField] bool useGrab = true;
    WardenGrab _grab;
    [Header("魔法（2026-10-19 夜）")]
    [Tooltip("魔法壁で囲んで足止め → 火球を溜めて撃つ。中身は WardenSpellcaster。OFF で前のまま（剣だけ）。")]
    [SerializeField] bool useSpells = true;
    WardenSpellcaster _spells;

    /// <summary>第 2 段階に入ったか。</summary>
    public bool IsPhaseTwo => _phaseTwo;

    void TickPhaseTwo()
    {
        if (!usePhaseTwo || _phaseTwo) return;
        if (_health == null) _health = GetComponent<Health>();
        if (_health == null || _health.IsDead) return;
        if (_health.HealthRatio01 > phaseTwoHealthRatio) return;
        _phaseTwoPending = true;
        // 自分の動きを途中で変えない。構えている（何もしていない）瞬間まで待つ
        if (!_ai.IsNeutral && !_ai.IsInRecoverWindow) return;
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform)) return;
        _phaseTwo = true;
        _phaseTwoPending = false;
        StartCoroutine(CoPhaseTwo());
    }

    System.Collections.IEnumerator CoPhaseTwo()
    {
        _phaseTwoRunning = true;
        _ai.PauseCombat(phaseTwoRoarSeconds, phaseTwoRoarAnimation);
        if (phaseTwoRoarAnimation)
        {
            Animator an = GetComponentInChildren<Animator>();
            if (an != null && HasTrigger(an, "Skill")) an.SetTrigger("Skill");
        }
        EnemySpiritAura aura = GetComponentInChildren<EnemySpiritAura>();
        Color auraFrom = aura != null ? aura.SpiritColor : Color.white;
        float tierFrom = aura != null ? aura.TierScale : 1f;

        // 溜め：灯りと体の気が赤く膨らむ
        float t = 0f;
        float baseI = lanternIntensity;
        while (t < phaseTwoRoarSeconds * 0.45f)
        {
            t += Time.deltaTime;
            float k = t / (phaseTwoRoarSeconds * 0.45f);
            if (_lantern != null)
            {
                _lantern.color = Color.Lerp(_lantern.color, phaseTwoLanternColor, 1f - Mathf.Exp(-Time.deltaTime * 10f));
                _lantern.intensity = baseI * Mathf.Lerp(1f, 3f, k);
            }
            if (aura != null)
            {
                aura.SpiritColor = Color.Lerp(auraFrom, phaseTwoSpiritColor, k);
                aura.SetTierScale(Mathf.Lerp(tierFrom, phaseTwoAuraTier * 1.4f, k));
            }
            yield return null;
        }
        if (phaseTwoHitStopSeconds > 0f) CombatHitStop.Request(phaseTwoHitStopSeconds, 0.05f, 0.12f);

        // 衝撃：床に衝撃の輪、近くのプレイヤーを押し返す、画面を揺らす
        var themeSet = Resources.Load<DungeonFloorThemeSettings>("Dungeon/DungeonFloorThemeSettings");
        GameObject[] slam = themeSet != null ? themeSet.wardenPhaseTwoSlamVfx : null;
        if (slam != null && slam.Length > 0)
        {
            foreach (GameObject s in slam)
            {
                if (s == null) continue;
                GameObject v = VfxPrefabUtility.Instantiate(s, transform.position + Vector3.up * 0.05f, Quaternion.identity);
                if (v != null) { v.transform.localScale *= phaseTwoSlamVfxScale; Destroy(v, 3f); }
            }
        }
        else
        {
            GameObject vfx = _ai.LandingVfxPrefab;
            if (vfx != null)
            {
                GameObject v = VfxPrefabUtility.Instantiate(vfx, transform.position + Vector3.up * 0.05f, Quaternion.identity);
                if (v != null) { v.transform.localScale *= 1.1f; Destroy(v, 2.5f); }
            }
        }
        AudioClip[] land = _ai.LandSfx;
        if (land != null && land.Length > 0 && land[0] != null)
            CombatOneShotAudio.PlayAtPoint(land[Random.Range(0, land.Length)], transform.position, 1f, 0.72f, 0.78f);
        if (_player != null)
        {
            Vector3 away = _player.position - transform.position; away.y = 0f;
            if (away.magnitude <= phaseTwoPushRadius)
            {
                var kb = _player.GetComponentOrNull<PlayerKnockbackController>() ?? _player.GetComponentInParent<PlayerKnockbackController>();
                if (kb != null) kb.TryBeginKnockback(away.normalized, 8f, 2.5f);
            }
            if (away.magnitude < 14f) GameplayCameraShake.Impulse(0.35f, 0.35f, 26f, 1.4f);
        }

        // 以降：速く、長い連撃、ディレイが増える、跳んで追う
        _ai.ScaleSpeeds(phaseTwoSpeedMultiplier);
        _ai.ConfigureCombo(true, null, new[] { 0.1f, 0.35f, 0.55f });
        _ai.ConfigureComboMindGames(true, 0.75f, 0.45f, 0.42f);
        _ai.SetMeasureBeforeStepIn(new Vector2(1.3f, 2.4f));
        if (_grab != null) _grab.ConfigurePhaseTwo(0.5f, 11f);

        while (t < phaseTwoRoarSeconds)
        {
            t += Time.deltaTime;
            if (_lantern != null) _lantern.intensity = Mathf.Lerp(_lantern.intensity, baseI * 1.6f, 1f - Mathf.Exp(-Time.deltaTime * 4f));
            if (aura != null) aura.SetTierScale(Mathf.Lerp(aura.TierScale, phaseTwoAuraTier, 1f - Mathf.Exp(-Time.deltaTime * 3f)));
            yield return null;
        }
        lanternAlert = phaseTwoLanternColor;
        lanternIntensity = baseI * 1.6f;
        _phaseTwoRunning = false;
        Debug.Log($"[SilentWarden] {name}: 第 2 段階", this);
    }

    static bool HasTrigger(Animator an, string name)
    {
        foreach (var p in an.parameters)
            if (p.type == AnimatorControllerParameterType.Trigger && p.name == name) return true;
        return false;
    }

    void RefreshVisuals()
    {
        if (_lantern != null && _lanternFlashUntil > 0f && Time.time >= _lanternFlashUntil)
        {
            _lantern.intensity = lanternIntensity;
            _lanternFlashUntil = 0f;
        }
        if (_mark != null)
            _mark.Set(_state == Awareness.Suspicious || _state == Awareness.Searching, _state == Awareness.Searching ? 0f : _suspicion, _state == Awareness.Searching);
        if (_lantern != null)
        {
            Color c = _state == Awareness.Alert ? lanternAlert
                : _state == Awareness.Unaware ? lanternCalm
                : Color.Lerp(lanternCalm, lanternSuspicious, _state == Awareness.Searching ? 1f : Mathf.Clamp01(_suspicion * 2f));
            _lantern.color = Color.Lerp(_lantern.color, c, 1f - Mathf.Exp(-Time.deltaTime * 8f));
        }
    }

    bool CanSeePlayer(out float dist)
    {
        dist = float.MaxValue;
        if (_player == null) return false;
        Vector3 eye = _vision != null ? _vision.EyeWorldPosition : transform.position + Vector3.up * 1.6f * bodyScale;
        Vector3 target = _player.position + Vector3.up * 1.0f;
        Vector3 to = target - eye;
        dist = new Vector2(to.x, to.z).magnitude;
        if (dist > sightDistance) return false;
        Vector3 flat = new Vector3(to.x, 0f, to.z);
        Vector3 fwd = transform.forward; fwd.y = 0f;
        if (dist > 0.8f && Vector3.Angle(fwd, flat) > sightHalfAngle) return false;
        LayerMask mask = _vision != null ? _vision.OcclusionMask : (LayerMask)~0;
        if (Physics.Raycast(eye, to.normalized, out RaycastHit hit, to.magnitude, mask, QueryTriggerInteraction.Ignore))
        {
            if (hit.transform != _player && !hit.transform.IsChildOf(_player) && !hit.transform.IsChildOf(transform))
                return false;
        }
        return true;
    }

    void TickAwareness(float playerSpeed)
    {
        float dt = Time.deltaTime;
        if (_ai.IsEngagedWithPlayer)
        {
            _suspicion = 1f;
            if (_state != Awareness.Alert) SetAwareness(Awareness.Alert);
            if (_player != null) _lastSeenPos = _player.position;
            RefreshVisuals();
            return;
        }

        if (_state == Awareness.Alert)
        {
            // 戦っていたが見失った → 最後に見た所を探す
            _suspicion = 0.6f;
            SetAwareness(Awareness.Searching);
            Investigate(_lastSeenPos);
        }

        bool sees = CanSeePlayer(out float dist);
        if (sees)
        {
            _lastSeenPos = _player.position;
            if (dist <= instantNoticeDistance)
                _suspicion = 1f;
            else
            {
                float k = Mathf.InverseLerp(instantNoticeDistance, sightDistance, dist);
                float secs = Mathf.Lerp(fillSecondsNearFar.x, fillSecondsNearFar.y, k);
                float mul = playerSpeed > loudSpeed ? runningFillMultiplier : 1f;
                _suspicion = Mathf.Min(1f, _suspicion + dt / Mathf.Max(0.05f, secs) * mul);
            }
        }
        else
            _suspicion = Mathf.Max(0f, _suspicion - dt * suspicionDecayPerSecond);

        if (_suspicion >= 1f)
        {
            SetAwareness(Awareness.Alert);
            return;
        }

        if (sees && _suspicion > 0.12f && _state != Awareness.Suspicious)
        {
            SetAwareness(Awareness.Suspicious);
        }

        if (_state == Awareness.Suspicious)
        {
            // 見えた辺りへゆっくり近づき、そちらを向く
            _investigateUntil = Time.time + 1f;
            _ai.SetRoamSpeed(suspiciousWalkSpeed);
            _ai.SetRoamIdleSeconds(new Vector2(0.2f, 0.4f));
            Vector3 d = _lastSeenPos - transform.position; d.y = 0f;
            if (d.sqrMagnitude > 4f)
                _ai.SetRoamArea(transform.position + d * 0.5f, 0.6f);
            if (_suspicion <= 0.02f)
            {
                // 見失った。最後に見た所を確かめる
                SetAwareness(Awareness.Searching);
                Investigate(_lastSeenPos);
            }
        }
        else if (_state == Awareness.Searching)
        {
            Vector3 d = _lastSeenPos - transform.position; d.y = 0f;
            UnityEngine.AI.NavMeshAgent ag = _agent;
            bool arrived = d.magnitude < 2.2f || (ag != null && !ag.pathPending && ag.hasPath && ag.remainingDistance < 0.8f && Time.time - _investigateStartedAt > 1.5f);
            if (arrived && _searchArrivedAt < 0f)
            {
                _searchArrivedAt = Time.time;
                _searchBaseYaw = transform.eulerAngles.y;
                _ai.SetRoamArea(transform.position, 0.3f);
                _ai.SetRoamIdleSeconds(new Vector2(lookAroundSeconds, lookAroundSeconds));
            }
            _investigateUntil = Time.time + 1f;
            if (_searchArrivedAt > 0f && Time.time - _searchArrivedAt >= lookAroundSeconds)
            {
                _investigateUntil = -1f;
                _ai.SetRoamIdleSeconds(patrolIdleSeconds);
                SetAwareness(Awareness.Unaware);
                _ai.SetRoamSpeed(patrolSpeed);
                GoToPatrolPoint(_patrolIndex);
            }
        }
        RefreshVisuals();
    }

    float _investigateStartedAt;

    void LateUpdate()
    {
        // 探す場所で立ち止まって左右を見回す
        if (_state == Awareness.Searching && _searchArrivedAt > 0f && _ai != null && !_ai.IsEngagedWithPlayer)
        {
            float t = (Time.time - _searchArrivedAt) / Mathf.Max(0.1f, lookAroundSeconds);
            float yaw = _searchBaseYaw + Mathf.Sin(t * Mathf.PI * 2f) * lookAroundDegrees;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, yaw, 0f), 1f - Mathf.Exp(-Time.deltaTime * 5f));
        }
        if (_lantern != null && _head != null)
        {
            Transform lt = _lantern.transform;
            lt.position = _head.position + transform.forward * 0.25f + Vector3.up * 0.1f;
            Vector3 f = transform.forward; f.y = 0f; f.Normalize();
            lt.rotation = Quaternion.LookRotation(f * 0.94f + Vector3.down * 0.34f, Vector3.up);
        }
    }

    void BuildLantern()
    {
        var go = new GameObject("WardenLantern");
        go.transform.SetParent(transform, false);
        _lantern = go.AddComponent<Light>();
        _lantern.type = LightType.Spot;
        _lantern.spotAngle = lanternAngle;
        _lantern.innerSpotAngle = lanternAngle * 0.55f;
        _lantern.range = lanternRange;
        _lantern.intensity = lanternIntensity;
        _lantern.color = lanternCalm;
        _lantern.shadows = LightShadows.Soft;
        _lantern.shadowStrength = 0.85f;
        if (_head == null)
            go.transform.localPosition = new Vector3(0f, 1.6f, 0.3f);
    }

    void OnDamaged(float damage, DamageHitContext ctx)
    {
        if (_applyingSneak || damage <= 0f || !useAwareness || ctx.IsDamageOverTime) return;
        if (_state == Awareness.Alert || (_ai != null && _ai.IsEngagedWithPlayer && _state != Awareness.Unaware && _state != Awareness.Suspicious && _state != Awareness.Searching)) return;
        // 気づかれていない間の一撃 = 不意打ち
        _applyingSneak = true;
        try
        {
            float extra = damage * (sneakDamageMultiplier - 1f);
            if (extra > 0f && _health != null && !_health.IsDead)
                _health.TakeDamageIgnoringDefense(extra);
            EnemyDownGauge g = GetComponent<EnemyDownGauge>();
            if (g != null && sneakDownPoints > 0f && _health != null && !_health.IsDead)
                g.TryApplyPlayerMeleeHit(sneakDownPoints);
            Debug.Log($"[SilentWarden] 不意打ち ×{sneakDamageMultiplier}（+{extra:0}）", this);
        }
        finally { _applyingSneak = false; }
        SetAwareness(Awareness.Alert);
    }

    System.Collections.IEnumerator CoRaiseHealth()
    {
        // レア度・戦闘ステータスが最大 HP を決め終わってから掛ける
        yield return null;
        yield return null;
        Health h = GetComponent<Health>();
        if (h == null || h.IsDead)
            yield break;
        float max = h.maxHealth * healthMultiplier;
        h.SetVitality(max, max);
        Debug.Log($"[SilentWarden] 体力 {max:0}（×{healthMultiplier}）", this);
    }

    void AttachCloak()
    {
        if (string.IsNullOrEmpty(cloakResourcePath) || GetComponentInChildren<CloakAttachment>() != null)
            return;
        GameObject prefab = Resources.Load<GameObject>(cloakResourcePath);
        if (prefab == null)
            return;
        GameObject cloak = Instantiate(prefab);
        var attach = cloak.GetComponent<CloakAttachment>();
        if (attach != null)
            attach.AttachTo(gameObject);
        else
            cloak.transform.SetParent(transform, false);
    }

    void Update()
    {
        if (_ai == null)
            return;

        ResolvePlayer();
        float playerSpeed = MeasurePlayerSpeed();

        if (useAwareness)
            TickAwareness(playerSpeed);

        if (_ai.IsEngagedWithPlayer)
        {
            _investigateUntil = -1f;
            bool grabbing = _grab != null && _grab.IsBusy;
            bool casting = _spells != null && _spells.IsBusy;
            if (!grabbing && !casting && !(_phaseTwoRunning))
                TickDrainPunish();
            if (!grabbing && !casting)
                TickPhaseTwo();
            if (_grab != null && !_phaseTwoRunning && !casting)
                _grab.Tick(_player, true);
            if (_spells != null && !grabbing && !_phaseTwoRunning)
                _spells.Tick(_player);
            return;
        }
        if (useAwareness && (_state == Awareness.Suspicious || _state == Awareness.Searching))
        {
            // 怪しむ・探す間は巡回より優先。耳は効いたまま（下で物音を拾うと探す場所が変わる）
            if (_player != null && _ears != null && _ears.HeardRecentCombatSound(out Vector3 heard2)
                && Vector3.Distance(heard2, transform.position) <= hearCombatRadius)
            { _lastSeenPos = heard2; Investigate(heard2); }
            return;
        }

        // 耳: 走った音・戦いの音
        if (_player != null)
        {
            float dist = Vector3.Distance(_player.position, transform.position);
            bool ranNearby = playerSpeed > loudSpeed && dist <= hearRunRadius;
            bool fightNearby = false;
            Vector3 soundPos = _player.position;
            if (_ears != null && _ears.HeardRecentCombatSound(out Vector3 heardAt))
            {
                if (Vector3.Distance(heardAt, transform.position) <= hearCombatRadius)
                {
                    fightNearby = true;
                    soundPos = heardAt;
                }
            }

            if (ranNearby || fightNearby)
            {
                Investigate(soundPos);
                if (useAwareness && _state == Awareness.Unaware)
                {
                    _lastSeenPos = soundPos;
                    _suspicion = Mathf.Max(_suspicion, 0.35f);
                    SetAwareness(Awareness.Searching);
                }
            }

            // 近くに居続けたら一度下がる
            if (dist <= pressureRadius)
                _pressure += Time.deltaTime;
            else
                _pressure = Mathf.Max(0f, _pressure - Time.deltaTime * 0.5f);
            if (_pressure >= pressureSecondsToRetreat && !IsInvestigating)
            {
                _pressure = 0f;
                RetreatFrom(_player.position);
                return;
            }
        }

        if (IsInvestigating)
            return;

        if (_investigateUntil > 0f)
        {
            // 調べ終わった。巡回に戻る
            _investigateUntil = -1f;
            _ai.SetRoamSpeed(patrolSpeed);
            GoToPatrolPoint(_patrolIndex);
        }

        if (_patrol.Count == 0)
            return;

        Vector3 target = _patrol[_patrolIndex];
        Vector3 d = target - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude <= (patrolRoamRadius + 1.5f) * (patrolRoamRadius + 1.5f))
        {
            if (_arrivedAt < 0f)
                _arrivedAt = Time.time;
            else if (Time.time - _arrivedAt >= dwellSeconds)
                GoToPatrolPoint(NextPatrolIndex());
        }
    }

    void Investigate(Vector3 position)
    {
        bool fresh = !IsInvestigating;
        _investigateStartedAt = Time.time;
        _searchArrivedAt = -1f;
        _investigateUntil = Time.time + investigateSeconds;
        _ai.SetRoamSpeed(investigateSpeed);
        _ai.SetRoamArea(position, 1.5f);
        if (fresh)
            Debug.Log("[SilentWarden] 物音を聞いた → 調べに行く", this);
    }

    void RetreatFrom(Vector3 playerPos)
    {
        if (_patrol.Count == 0)
            return;
        int best = _patrolIndex;
        float bestD = -1f;
        for (int i = 0; i < _patrol.Count; i++)
        {
            float d = (_patrol[i] - playerPos).sqrMagnitude;
            if (d > bestD)
            {
                bestD = d;
                best = i;
            }
        }
        Debug.Log("[SilentWarden] 長く近くにいたので、遠くの部屋へ下がる", this);
        GoToPatrolPoint(best);
    }

    int NextPatrolIndex()
    {
        if (_patrol.Count <= 1)
            return 0;
        // わざと最短順にしない（行ったり来たりして「迷っている」ように見せる）
        int next = _patrolIndex;
        for (int i = 0; i < 4 && next == _patrolIndex; i++)
            next = Random.Range(0, _patrol.Count);
        return next;
    }

    void GoToPatrolPoint(int index)
    {
        if (_patrol.Count == 0 || _ai == null)
            return;
        _patrolIndex = Mathf.Clamp(index, 0, _patrol.Count - 1);
        _arrivedAt = -1f;
        _ai.SetRoamSpeed(patrolSpeed);
        _ai.SetRoamArea(_patrol[_patrolIndex], patrolRoamRadius);
    }

    void ResolvePlayer()
    {
        if (_player != null || Time.unscaledTime < _nextPlayerLookup)
            return;
        _nextPlayerLookup = Time.unscaledTime + 0.5f;
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        _player = p != null ? p.transform : null;
    }

    float MeasurePlayerSpeed()
    {
        if (_player == null || Time.deltaTime <= 0f)
            return 0f;
        Vector3 pos = _player.position;
        float speed = 0f;
        if (_hasLastPlayerPos)
        {
            Vector3 d = pos - _lastPlayerPos;
            d.y = 0f;
            speed = d.magnitude / Time.deltaTime;
        }
        _lastPlayerPos = pos;
        _hasLastPlayerPos = true;
        return speed;
    }
}
