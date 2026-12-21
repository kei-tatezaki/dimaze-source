using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// プレイヤーの照射レーザー（2026-10-28 本人「Player が使うビームも敵が使うビームに合わせたい」→「押している間照射」）。
///
/// ウォッチャーの照射（<see cref="WizardFireBoltAttack"/> の RunSustainedBeam）と同じ作り:
///   ・毎フレーム手元から照準の向きへなぞり、最初の壁・魔法壁で止める。途中の敵は貫く
///   ・当たっている敵には一定間隔でダメージ。魔法壁は一定間隔で削る（割れたら先へ伸びる）
///   ・見た目は同じ <see cref="LaserBeamVisual"/>（保持して両端を毎フレーム動かす）。根元に魔法陣、当たった所に爆発を間隔で出す
///   ・照準はゆっくり追う（向きを急に変えられない）
///
/// 押している間だけ続く。最初の 1 単位の魔力（撃った時点で払い済み）で <see cref="FireLaserBeamSkillEffect.SustainFreeSeconds"/> 秒、
/// そのあとは 1 秒あたり 1 単位ぶんを少しずつ払い、払えなくなったら止まる。
/// ウォッチャーを一撃で倒す仕様（baneKey）は使わない（本人 10/28「なくす」）。
/// </summary>
public sealed class PlayerSustainedLaserBeam : MonoBehaviour
{
    FireLaserBeamSkillEffect _fx;
    LaserBeamVisual.Settings _look;
    PlayerSwordQiSkill _caster;
    PlayerSkillDefinition _definition;
    Transform _casterTransform;
    Transform _launchAnchor;
    Camera _aimCamera;
    Transform _ownerRoot;
    Health _ownerHealth;
    Func<bool> _isHeld;
    bool _scroll;

    Vector3 _origin;
    Vector3 _dir;
    float _damagePerTick;
    float _t;
    float _maxSeconds;
    float _nextTick, _nextWallChip, _nextImpactVfx;
    float _manaToPay;
    bool _ended;

    LaserBeamVisual _beam;
    AudioSource _loop;
    SkillPlayablePlayer _stance;
    bool _stanceStarted;

    static readonly RaycastHit[] s_hits = new RaycastHit[64];
    static readonly List<RaycastHit> s_sorted = new(64);
    static readonly HashSet<int> s_seen = new();

    /// <summary>今、照射しているか（この持ち主で）。</summary>
    public bool IsActive => !_ended;

    static readonly HashSet<PlayerSustainedLaserBeam> s_live = new();
    /// <summary>どこかで照射中か（2026-11-04 照射中は足を止める）。</summary>
    public static bool AnyActive
    {
        get
        {
            s_live.RemoveWhere(b => b == null || b._ended);
            return s_live.Count > 0;
        }
    }

    /// <summary>スキルから照射を始める。同じ持ち主の前の照射は止める。</summary>
    public static PlayerSustainedLaserBeam BeginFromSkill(FireLaserBeamSkillEffect fx, in PlayerSkillEffectContext ctx,
        Vector3 origin, Vector3 dir, float damage)
    {
        if (fx == null || ctx.casterTransform == null)
            return null;

        PlayerSwordQiSkill caster = ctx.caster;
        PlayerDrainHoleSkill drain = ctx.casterTransform.GetComponentInParent<PlayerDrainHoleSkill>()
            ?? ctx.casterTransform.GetComponentInChildren<PlayerDrainHoleSkill>();
        // スキルの押しっぱなし。吸った魔法を撃ち返したとき（ドレインホールのボタン）は、そちらの押しっぱなしも見る。
        Func<bool> held = () =>
            (caster != null && caster.IsSkillButtonHeldNow)
            || (drain != null && drain.IsCastButtonHeldNow);

        PlayerSustainedLaserBeam run = Prepare(ctx.casterTransform);
        run._caster = caster;
        run._definition = ctx.definition;
        run._casterTransform = ctx.casterTransform;
        run._launchAnchor = ctx.launchAnchor;
        run._aimCamera = ctx.aimCamera;
        run._ownerRoot = ctx.casterTransform.root;
        run._ownerHealth = ctx.health;
        run._isHeld = held;
        run._scroll = false;
        run.Begin(fx, origin, dir, damage, fx.SustainMaxSeconds);
        return run;
    }

    /// <summary>スクロールから照射する。押しっぱなしは無いので、決まった秒数だけ出す（向きは固定）。</summary>
    public static PlayerSustainedLaserBeam BeginFromScroll(FireLaserBeamSkillEffect fx, Transform owner,
        Vector3 origin, Vector3 dir, float damage)
    {
        if (fx == null)
            return null;
        GameObject host = owner != null ? owner.gameObject : new GameObject("ScrollLaserBeam");
        PlayerSustainedLaserBeam run = Prepare(host.transform);
        run._ownerRoot = owner != null ? owner.root : null;
        run._isHeld = () => true;
        run._scroll = true;
        run.Begin(fx, origin, dir, damage, fx.ScrollSustainSeconds);
        return run;
    }

    static PlayerSustainedLaserBeam Prepare(Transform host)
    {
        PlayerSustainedLaserBeam run = host.GetComponent<PlayerSustainedLaserBeam>();
        if (run == null)
            run = host.gameObject.AddComponent<PlayerSustainedLaserBeam>();
        else
            run.Finish();
        run._caster = null;
        run._definition = null;
        run._casterTransform = null;
        run._launchAnchor = null;
        run._aimCamera = null;
        run._ownerHealth = null;
        return run;
    }

    void Begin(FireLaserBeamSkillEffect fx, Vector3 origin, Vector3 dir, float damage, float maxSeconds)
    {
        s_live.Add(this);
        _fx = fx;
        _look = fx.VisualSettings;
        _origin = origin;
        _dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
        _damagePerTick = Mathf.Max(1f, damage * fx.SustainDamagePerTickRatio);
        _t = 0f;
        _maxSeconds = Mathf.Max(0.1f, maxSeconds);
        _nextTick = 0f;
        _nextWallChip = 0f;
        _nextImpactVfx = 0f;
        _manaToPay = 0f;
        _ended = false;
        _stanceStarted = false;
        enabled = true;

        _beam = LaserBeamVisual.Spawn(_look, _origin, _origin + _dir * fx.MaxRange, true, -_dir, null, true, _maxSeconds + 1f);

        if (fx.FireClip != null)
            CombatOneShotAudio.PlayAtPoint(fx.FireClip, _origin, fx.FireVolume, 0.97f, 1.03f);
        if (fx.SustainLoopClip != null)
        {
            _loop = GameSfx.CreateEphemeral("PlayerLaserLoop", _origin, GameSfxBus.Sfx, 1f, _maxSeconds + 1f);
            _loop.clip = fx.SustainLoopClip;
            _loop.loop = true;
            _loop.spatialBlend = 1f;
            _loop.minDistance = 2f;
            _loop.maxDistance = 30f;
            _loop.rolloffMode = AudioRolloffMode.Linear;
            _loop.volume = fx.SustainLoopVolume;
            _loop.Play();
        }

        if (fx.FireHitStopSeconds > 0f)
            GameplayHitStop.Play(fx.FireHitStopSeconds);
        if (fx.FireCameraShake > 0f)
            GameplayCameraShake.Impulse(fx.FireCameraShake, 0.14f);

        if (!_scroll && _casterTransform != null)
            _stance = _casterTransform.GetComponentInChildren<SkillPlayablePlayer>();

        Tick(0f);
    }

    void Update()
    {
        if (_ended)
        {
            enabled = false;
            return;
        }
        Tick(Time.deltaTime);
    }

    void Tick(float dt)
    {
        _t += dt;

        if (ShouldStop())
        {
            Finish();
            return;
        }

        // 魔力: 最初の単位で SustainFreeSeconds 秒。そのあとは 1 秒に 1 単位ぶんを少しずつ払う。
        if (!_scroll && _definition != null && _t > _fx.SustainFreeSeconds && dt > 0f)
        {
            _manaToPay += _definition.ManaUnit / Mathf.Max(0.1f, _fx.SustainSecondsPerUnit) * dt;
            if (_manaToPay >= _fx.SustainManaChunk)
            {
                if (!PlayerMana.TrySpend(_manaToPay, PlayerMana.Reason.Spend))
                {
                    Finish();
                    return;
                }
                _manaToPay = 0f;
            }
        }

        // 照準。手元（銃口）と狙いを毎フレーム解き直し、向きはゆっくり追う。
        if (!_scroll && _fx.TrySolveSustainAim(_aimCamera, _casterTransform, _launchAnchor, out Vector3 muzzle, out Vector3 want))
        {
            _origin = muzzle;
            float turn = _fx.SustainTurnDegreesPerSecond;
            _dir = turn > 0f && dt > 0f
                ? Vector3.RotateTowards(_dir, want, turn * Mathf.Deg2Rad * dt, 0f).normalized
                : want;
        }

        if (!_scroll)
        {
            PlayerGameplayGates.RequestCastFacing(0.15f);
            KeepStance();
            MagicCircleController circle = _casterTransform != null ? MagicCircleController.TryGet(_casterTransform) : null;
            if (circle != null)
            {
                circle.SetPoseOverride(_origin, _dir);
                circle.Sustain(0.25f);
            }
        }

        Trace(out Vector3 end, out Vector3 normal, out bool hitSurface, out MagicWall wall);
        MagicImpactSignal.ReportSegment(_origin, end, _fx.HitRadius, _ownerRoot);

        if (_beam != null)
            _beam.SetEndpoints(_origin, end, normal);
        if (_loop != null)
            _loop.transform.position = _origin;

        bool tick = _t >= _nextTick;
        if (tick)
        {
            _nextTick = _t + _fx.SustainTickSeconds;
            DamageAlong(end);
        }

        if (wall != null && _t >= _nextWallChip)
        {
            _nextWallChip = _t + _fx.SustainWallChipSeconds;
            wall.ApplyOreHit(MagicWall.EnemyAttackChip, end, _ownerRoot);
        }

        if (hitSurface && _fx.ImpactSurfacePrefab != null && _t >= _nextImpactVfx)
        {
            _nextImpactVfx = _t + _fx.SustainImpactVfxSeconds;
            PrefabImpactVfx.SpawnOnSurface(_fx.ImpactSurfacePrefab, end, normal, _fx.SustainImpactVfxScale, 2f);
        }
    }

    bool ShouldStop()
    {
        if (_t >= _maxSeconds)
            return true;
        if (_scroll)
            return false;
        if (_casterTransform == null || !_casterTransform.gameObject.activeInHierarchy)
            return true;
        if (_ownerHealth != null && _ownerHealth.IsDead)
            return true;
        if (PlayerDodgeController.IsDodging || PlayerKnockbackController.IsKnockbackLockActive)
            return true;
        // 押している間だけ。最短 SustainMinSeconds は出す（短く押しても一瞬で消えない）。
        if (_t >= _fx.SustainMinSeconds && (_isHeld == null || !_isHeld()))
            return true;
        return false;
    }

    void KeepStance()
    {
        if (_stance == null || _fx.SustainStanceClip == null)
            return;
        if (_stance.IsPlayingStance)
            return;
        // 撃った瞬間の詠唱クリップが流れている間は待つ（腕を前に出し切ってから構えへ）。
        if (_stance.IsPlaying && !_stance.IsBlendingOut)
            return;
        // 照射中は足も止まる（2026-11-04 スキル中は動けない）ので、踏ん張る構えを全身で流す。
        _stance.UpperBodyOnly = false;
        _stance.UpperBodyPose = null;
        _stance.ArmOutwardDegrees = 0f;
        if (_stance.PlayStance(_fx.SustainStanceClip, 0.1f))
            _stanceStarted = true;
    }

    /// <summary>手元から光線の向きへなぞる。最初の壁・魔法壁で止まる（ウォッチャーの照射と同じ規則）。</summary>
    void Trace(out Vector3 end, out Vector3 normal, out bool hitSurface, out MagicWall wall)
    {
        float range = _fx.MaxRange;
        end = _origin + _dir * range;
        normal = -_dir;
        hitSurface = false;
        wall = null;

        bool prev = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        RaycastHit[] hits;
        try
        {
            hits = Physics.RaycastAll(_origin, _dir, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        }
        finally
        {
            Physics.queriesHitBackfaces = prev;
        }
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || (_ownerRoot != null && c.transform.IsChildOf(_ownerRoot)))
                continue;

            MagicWall mw = c.GetComponentInParent<MagicWall>();
            if (mw != null)
            {
                if (!mw.IsSolid)
                    continue;
                wall = mw;
            }
            else if (c.isTrigger || !CombatLineOfSightUtility.IsEnvironmentOccluder(c))
                continue;

            end = hits[i].point;
            // 宝物庫の松明（目のレンズ）に当たったら知らせる（2026-11-04）。
            DungeonGen.VaultTorch.NotifyBeamHit(c, hits[i].point);
            normal = hits[i].normal.sqrMagnitude > 1e-6f ? hits[i].normal : -_dir;
            if (Vector3.Dot(normal, _dir) > 0f)
                normal = -normal;
            hitSurface = true;
            return;
        }
    }

    /// <summary>光線の上の敵・壺に 1 回ずつダメージ（貫く）。</summary>
    void DamageAlong(Vector3 end)
    {
        float length = Vector3.Distance(_origin, end);
        if (length < 0.05f)
            return;

        int count = Physics.SphereCastNonAlloc(_origin, _fx.HitRadius, _dir, s_hits, length,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        s_sorted.Clear();
        for (int i = 0; i < count; i++)
            s_sorted.Add(s_hits[i]);
        s_sorted.Sort((a, b) => a.distance.CompareTo(b.distance));

        s_seen.Clear();
        bool hitAny = false;
        for (int i = 0; i < s_sorted.Count; i++)
        {
            RaycastHit h = s_sorted[i];
            Collider col = h.collider;
            if (col == null)
                continue;
            if (_ownerRoot != null && col.transform.root == _ownerRoot)
                continue;
            if (EnemySolidBody.IsBlockingCollider(col))
                continue;

            Vector3 point = h.distance <= 0f && h.point == Vector3.zero ? col.ClosestPoint(_origin) : h.point;

            PotCrusherCore.PotBreakable pot = col.GetComponentInParent<PotCrusherCore.PotBreakable>();
            if (pot != null)
            {
                if (s_seen.Add(pot.GetInstanceID()))
                    pot.ApplyDamage(_damagePerTick, point, _dir, 1f);
                continue;
            }

            Health health = null;
            if (EnemyHurtVolume.IsWeaponDamageTarget(col))
                health = col.GetComponentInParent<Health>();
            else if (CombatHitTagRules.PlayerAttackHitValidOnCollider(col))
                health = col.GetComponentOrNull<Health>() ?? col.GetComponentInParent<Health>();

            if (health == null || health.IsDead || !s_seen.Add(health.GetInstanceID()))
                continue;

            // ビームは炎の魔法（2026-11-06）: 炎タイプの体には効かず、炎が弱点の相手には倍
            var hitContext = DamageHitContext.AtPoint(point, -1, _ownerRoot).AsSkillDamage().WithElements(ElementMask.Fire);
            CombatHit.Apply(health, _damagePerTick, in hitContext, HitFeedback.Magic);
            hitAny = true;

            if (_fx.ImpactBodyPrefab != null)
            {
                GameObject bx = Instantiate(_fx.ImpactBodyPrefab, point - _dir * 0.06f, Quaternion.LookRotation(-_dir));
                bx.transform.localScale *= _fx.SustainBodyImpactScale;
                Destroy(bx, 2f);
            }
        }

        if (hitAny)
        {
            if (_fx.ImpactClip != null)
                CombatOneShotAudio.PlayAtPoint(_fx.ImpactClip, end, _fx.ImpactVolume * 0.5f, 0.95f, 1.05f);
            if (_fx.SustainEnemyHitShake > 0f)
                GameplayCameraShake.Impulse(_fx.SustainEnemyHitShake, 0.1f);
        }
    }

    /// <summary>照射を止める。光線は細って消え、音は絞り、構えを解く。</summary>
    public void Finish()
    {
        if (_ended)
            return;
        _ended = true;

        if (_manaToPay > 0.01f && !_scroll)
            PlayerMana.TrySpend(Mathf.Min(_manaToPay, PlayerMana.Current), PlayerMana.Reason.Spend);
        _manaToPay = 0f;

        if (_beam != null)
            _beam.EndHold();
        _beam = null;
        if (_loop != null)
            AudioFadeOutAndDestroy.Begin(_loop, 0.2f);
        _loop = null;
        if (_stanceStarted && _stance != null && _stance.IsPlayingStance)
            _stance.Stop();
        _stanceStarted = false;

        if (_scroll && _casterTransform == null && _ownerRoot == null)
            Destroy(gameObject, 0.1f);
    }

    void OnDisable()
    {
        if (!_ended)
            Finish();
    }
}
