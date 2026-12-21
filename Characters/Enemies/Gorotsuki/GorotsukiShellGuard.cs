using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ゴロツキの殻（2026-10-21）。剣を弾いて固まり、奪った技で崩れる。
///
/// 本人「奪ったスキルを使おうってなってない。どうにか使わせる、本能的に使わせるのが正解」。
/// 1 層はほぼゴロツキで、全部剣で倒せるので、スキルを使う理由がなかった。
/// 最初の数部屋に 1 体ずつ、この殻を持つゴロツキを置く（<see cref="TgsFixedSpawnTable.RoomRoster.firstHasShell"/>）。
///
/// 流れ
/// 1. 近く（<see cref="provokeRadius"/>）で剣を振られると、丸まって殻を閉じる（その場で止まる）。
///    攻撃の最中なら止めずに殻だけ閉じる。よろけ・ダウン中は閉じない（斬れる時間）
/// 2. 殻の間は剣を弾く（ガキン・✕・ダメージなし）。剣が効かないことが一目で分かる
/// 3. <see cref="curlSeconds"/> 後、殻のまま突風突進の溜めに入る ＝ 魔法陣が出る（吸える・覚えられる）
/// 4. 奪った技（スキルのダメージ）が当たると殻が崩れ、追加ダメージ＋よろける
/// 5. 何もしなくても、突進が終わって少しすると殻は解ける（スキルを使わない人も待てば斬れる）
///
/// プレハブには付けたまま（<see cref="armed"/> OFF）にしておき、出すときに <see cref="Arm"/> で入れる。
/// OFF の間は何もしない。
/// </summary>
[DisallowMultipleComponent]
public sealed class GorotsukiShellGuard : MonoBehaviour, IDamageIntakeGuard
{
    [Tooltip("ON のときだけ殻を使う。固定編成で選ばれた個体だけ、出したときに ON にする。")]
    [SerializeField] bool armed;

    [Header("閉じる")]
    [Tooltip("プレイヤーがこの距離（m）以内で剣を振ったら殻を閉じる。")]
    [SerializeField, Min(0.5f)] float provokeRadius = 3.4f;
    [Tooltip("丸まってその場で止まる秒数。この後、殻のまま突風突進の溜め（魔法陣）に入る。")]
    [SerializeField, Min(0.2f)] float curlSeconds = 1.8f;
    [Tooltip("止まりが解けてから、殻が開くまでの最短の秒数（突進の最中は開かない）。")]
    [SerializeField, Min(0f)] float shellAfterCurlSeconds = 2.4f;
    [Tooltip("殻を閉じていられる最長の秒数。突進を続けていても、これを過ぎたら開く（待てば必ず斬れるように）。")]
    [SerializeField, Min(1f)] float maxShellSeconds = 6f;
    [Tooltip("殻が開いてから、次に閉じられるまでの秒数。この間は剣で斬れる。")]
    [SerializeField, Min(0f)] float cooldownSeconds = 6f;

    [Header("崩れる")]
    [Tooltip("殻の間に奪った技が当たったときの追加ダメージ。")]
    [SerializeField, Min(0f)] float breakBonusDamage = 60f;
    [Tooltip("崩れたあとよろける秒数。")]
    [SerializeField, Min(0f)] float breakStunSeconds = 2.6f;

    [Header("見た目")]
    [SerializeField] Color shellTint = new Color(0.42f, 0.55f, 0.95f, 1f);
    [Tooltip("殻の間のうっすらした光（暗いダンジョンでも殻だと分かるように）。")]
    [SerializeField, ColorUsage(false, true)] Color shellGlow = new Color(0.08f, 0.16f, 0.45f, 1f);
    [SerializeField] Color immuneMarkColor = new Color(0.95f, 0.15f, 0.15f, 1f);
    [SerializeField, Min(0.05f)] float immuneMarkSize = 0.5f;
    [SerializeField] string animatorCurlBool = "IsSpinCharging";

    [Header("エフェクト")]
    [Tooltip("剣を弾いたときの火花（マジャークの刃の火花と同じ材質）。")]
    [SerializeField] Material sparkMaterial;
    [SerializeField] Color sparkColor = new Color(5f, 2.6f, 0.9f, 1f);
    [SerializeField, Min(0)] int deflectSparkCount = 22;
    [Tooltip("殻が崩れたときの破片。")]
    [SerializeField] Material shardMaterial;
    [SerializeField, Min(0)] int shardCount = 12;
    [SerializeField] GameObject dustPuffPrefab;
    [SerializeField] Color dustColor = new Color(0.62f, 0.55f, 0.46f, 0.8f);

    [Header("音")]
    [SerializeField] AudioClip curlClip;
    [SerializeField, Range(0f, 1f)] float curlVolume = 0.55f;
    [SerializeField] AudioClip deflectClip;
    [SerializeField, Range(0f, 1f)] float deflectVolume = 0.85f;
    [SerializeField] AudioClip breakClip;
    [SerializeField, Range(0f, 1f)] float breakVolume = 1f;

    enum Phase { Open, Curl, Shelled }

    Phase _phase = Phase.Open;
    float _curlEndAt;
    float _shellMinEndAt;
    float _shellMaxEndAt;
    float _cooldownUntil;
    float _nextDeflectFxAt;
    GorotsukiCombatAI _ai;
    Health _health;
    EnemyCombatVitality _vitality;
    EnemyTelegraphedSpinCharge _spin;
    Animator _animator;
    int _curlHash;
    bool _hasCurlParam;
    Renderer[] _renderers;
    MaterialPropertyBlock _mpb;
    Coroutine _punch;
    Vector3 _baseScale;
    float _glowBoost;   // 殻を閉じた瞬間の光沢（すぐ消える）
    float _flashWhite;  // 崩れた瞬間の白い光（すぐ消える）

    /// <summary>殻の間か（閉じている・殻のまま突進の溜め）。</summary>
    public bool IsShelled => _phase != Phase.Open;
    public bool IsArmed => armed;

    public void Arm()
    {
        armed = true;
        if (_health != null)
            _health.ReresolveDamageGuards();
    }

    void Awake()
    {
        _ai = this.GetComponentOrNull<GorotsukiCombatAI>() ?? GetComponentInParent<GorotsukiCombatAI>();
        _health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>();
        _vitality = this.GetComponentOrNull<EnemyCombatVitality>() ?? GetComponentInParent<EnemyCombatVitality>();
        _spin = GetComponentInChildren<EnemyTelegraphedSpinCharge>(true);
        _animator = GetComponentInChildren<Animator>(true);
        _renderers = GetComponentsInChildren<Renderer>(true);
        _baseScale = transform.localScale;
        if (_animator != null && !string.IsNullOrEmpty(animatorCurlBool))
        {
            _curlHash = Animator.StringToHash(animatorCurlBool);
            foreach (AnimatorControllerParameter p in _animator.parameters)
                if (p.nameHash == _curlHash && p.type == AnimatorControllerParameterType.Bool)
                    _hasCurlParam = true;
        }
    }

    void OnEnable()
    {
        SimpleSwordAttack.GlobalAttackStarted += OnPlayerSwing;
        if (_health != null)
            _health.DamageApplied += OnDamageApplied;
    }

    void OnDisable()
    {
        SimpleSwordAttack.GlobalAttackStarted -= OnPlayerSwing;
        if (_health != null)
            _health.DamageApplied -= OnDamageApplied;
        if (_phase != Phase.Open)
            Open(broken: false, playSound: false);
    }

    void OnPlayerSwing()
    {
        if (!armed || _phase != Phase.Open || Time.time < _cooldownUntil)
            return;
        if (_health == null || _health.IsDead)
            return;
        if (_ai != null && _ai.IsSleeping)
            return;   // 檻の間で眠っている間は殻を閉じない（寝たまま丸まって止まっていた・2026-11-13 見回り）
        // よろけ・ダウン中は殻を閉じない（ここが剣で斬れる時間）
        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            return;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return;
        Vector3 d = player.transform.position - transform.position;
        d.y = 0f;
        if (d.sqrMagnitude > provokeRadius * provokeRadius)
            return;

        // 攻撃の最中（突進の溜め・噛みつき）は止めずに、そのまま殻だけ閉じる。
        // このゴロツキはほぼずっと突進しているので、攻撃中を除くと殻を閉じる機会がほとんど無かった。
        if (_ai != null && _ai.IsAttackInProgress)
            BeginShellWithoutCurl();
        else
            BeginCurl();
    }

    void BeginShellWithoutCurl()
    {
        _phase = Phase.Shelled;
        _shellMinEndAt = Time.time + shellAfterCurlSeconds;
        _shellMaxEndAt = Time.time + maxShellSeconds;
        ApplyTint(true);
        _glowBoost = 1f;
        Play(curlClip, curlVolume, 0.9f);
        Punch(new Vector3(1.1f, 0.86f, 1.1f));
    }

    void BeginCurl()
    {
        _phase = Phase.Curl;
        _curlEndAt = Time.time + curlSeconds;
        _shellMinEndAt = _curlEndAt + shellAfterCurlSeconds;
        _shellMaxEndAt = Time.time + Mathf.Max(maxShellSeconds, curlSeconds + 0.5f);
        _ai?.HoldForShell(curlSeconds);
        SetCurlPose(true);
        ApplyTint(true);
        _glowBoost = 1f;
        Play(curlClip, curlVolume, 0.9f);
        Punch(new Vector3(1.12f, 0.82f, 1.12f));
    }

    void Update()
    {
        if (_phase == Phase.Open)
            return;

        if (_health == null || _health.IsDead)
        {
            Open(broken: false, playSound: false);
            return;
        }

        if (_phase == Phase.Curl)
        {
            if (Time.time < _curlEndAt)
            {
                SetCurlPose(true);
                return;
            }
            // 丸まりを解いて、殻のまま突進の溜め（魔法陣）へ
            SetCurlPose(false);
            _ai?.ReleaseShellHoldAndAttackSoon(0.05f);
            _phase = Phase.Shelled;
            return;
        }

        // 殻のまま。突進の最中は開かない
        bool spinBusy = _spin != null && _spin.IsBusy;
        if ((Time.time >= _shellMinEndAt && !spinBusy) || Time.time >= _shellMaxEndAt)
            Open(broken: false, playSound: true);
    }

    // 被弾の白い光（EnemyHitFlash）も同じ _BaseColor を書くので、殻の間は毎フレーム後から塗り直す
    void LateUpdate()
    {
        _glowBoost = Mathf.MoveTowards(_glowBoost, 0f, Time.deltaTime / 0.2f);
        bool flashing = _flashWhite > 0f;
        _flashWhite = Mathf.MoveTowards(_flashWhite, 0f, Time.deltaTime / 0.15f);
        if (_phase != Phase.Open || flashing)
            ApplyTint(_phase != Phase.Open);
    }

    void Open(bool broken, bool playSound)
    {
        _phase = Phase.Open;
        _cooldownUntil = Time.time + cooldownSeconds;
        SetCurlPose(false);
        ApplyTint(false);
        _ai?.ReleaseShellHoldAndAttackSoon(broken ? 1.5f : 0.6f);
        if (playSound && !broken)
            Play(curlClip, curlVolume * 0.7f, 1.15f);
    }

    // ── IDamageIntakeGuard ───────────────────────────────

    public bool ShouldBlockDamage(float amount, in DamageHitContext context)
    {
        if (!armed || _phase == Phase.Open)
            return false;
        return !context.IsSkillDamage;
    }

    public void OnDamageBlocked(float amount, in DamageHitContext context)
    {
        if (Time.time < _nextDeflectFxAt)
            return;
        _nextDeflectFxAt = Time.time + 0.12f;

        Vector3 pos = context.WorldHitPoint ?? (transform.position + Vector3.up * 0.9f);
        GhostImmuneTextPopup.Spawn(pos + Vector3.up * 0.3f, immuneMarkColor, immuneMarkSize);
        Vector3 away = context.DamageSource != null ? (context.DamageSource.position + Vector3.up - pos) : -transform.forward;
        HeavyImpactFx.Sparks(pos, away.normalized + Vector3.up * 0.3f, sparkMaterial, deflectSparkCount, sparkColor);
        _glowBoost = Mathf.Max(_glowBoost, 0.6f);
        Play(deflectClip, deflectVolume, Random.Range(1.05f, 1.2f));
        Punch(new Vector3(1.06f, 0.94f, 1.06f));
    }

    void OnDamageApplied(float amount, DamageHitContext context)
    {
        if (!armed || _phase == Phase.Open || !context.IsSkillDamage)
            return;

        // 奪った技が当たった → 殻が崩れる
        Open(broken: true, playSound: false);
        Play(breakClip, breakVolume, 0.85f);
        // 殻の破片が飛び散り、体が一瞬白く光る（全画面は光らせない）
        Vector3 center = transform.position + Vector3.up * 0.6f;
        HeavyImpactFx.SpawnRocks(center, Vector3.up * 0.6f, shardCount, new Vector2(0.06f, 0.15f), new Vector2(3f, 6.5f), shardMaterial, shellTint, 1f, 2f);
        HeavyImpactFx.Sparks(center, Vector3.up, sparkMaterial, deflectSparkCount * 2, sparkColor);
        HeavyImpactFx.DustPuff(transform.position + Vector3.up * 0.1f, dustPuffPrefab, dustColor, 0.6f);
        _flashWhite = 1f;
        Punch(new Vector3(1.25f, 0.7f, 1.25f));
        if (_health != null && !_health.IsDead && breakBonusDamage > 0f)
            _health.TakeDamageIgnoringDefense(breakBonusDamage, new DamageHitContext(context.WorldHitPoint, false, -1, context.DamageSource));
        if (_health != null && !_health.IsDead && _vitality != null && breakStunSeconds > 0f)
            _vitality.TryBeginForcedTimedStun(breakStunSeconds);
    }

    // ── 見た目・音 ──────────────────────────────────────

    void SetCurlPose(bool on)
    {
        if (_hasCurlParam && _animator != null && _animator.isActiveAndEnabled)
            _animator.SetBool(_curlHash, on);
    }

    void ApplyTint(bool on)
    {
        if (_renderers == null)
            return;
        _mpb ??= new MaterialPropertyBlock();
        for (int i = 0; i < _renderers.Length; i++)
        {
            Renderer r = _renderers[i];
            if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor("_BaseColor", on ? shellTint : Color.white);
            Color emi = on ? shellGlow * (1f + _glowBoost * 4f) : Color.black;
            if (_flashWhite > 0f)
                emi += new Color(2.2f, 2.2f, 2.2f, 0f) * _flashWhite;
            _mpb.SetColor("_EmissionColor", emi);
            r.SetPropertyBlock(_mpb);
        }
    }

    void Play(AudioClip clip, float volume, float pitch)
    {
        if (clip == null)
            return;
        var go = new GameObject("ShellSfx");
        go.transform.position = transform.position + Vector3.up * 0.8f;
        var src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.volume = volume;
        src.pitch = pitch;
        src.spatialBlend = 1f;
        src.minDistance = 3f;
        src.maxDistance = 30f;
        src.Play();
        Destroy(go, clip.length / Mathf.Max(0.1f, pitch) + 0.1f);
    }

    void Punch(Vector3 peak)
    {
        if (!isActiveAndEnabled)
            return;
        if (_punch != null)
        {
            StopCoroutine(_punch);
            transform.localScale = _baseScale;
        }
        _punch = StartCoroutine(CoPunch(peak));
    }

    IEnumerator CoPunch(Vector3 peak)
    {
        const float dur = 0.18f;
        float t = 0f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float k = Mathf.Sin(Mathf.Clamp01(t / dur) * Mathf.PI);
            transform.localScale = Vector3.Scale(_baseScale, Vector3.LerpUnclamped(Vector3.one, peak, k));
            yield return null;
        }
        transform.localScale = _baseScale;
        _punch = null;
    }
}
