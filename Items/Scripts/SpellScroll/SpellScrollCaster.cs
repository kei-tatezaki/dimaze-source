using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 魔法のスクロールを使ったときに出る紙 1 枚ぶんの動き（2026-10-06 試作 → 10-07 設定で組めるように作り直し）。
/// 何をどう動かすかは全部 <see cref="SpellScrollDefinition"/> が決める。ここは時間を進めて、それを当てはめるだけ。
///
/// <para>
/// 流れ: 出る・開く（timing.openSeconds）→ 魔法陣が動く（circle.startSeconds → castDelaySeconds）→
/// 撃つ（castDelaySeconds から shots.count 発、intervalSeconds おき）→ 終わる（ending）。
/// プレイヤーとは切り離されていて（placement.followPlayerUntilCast が OFF なら）、その間も自由に動ける。
/// </para>
/// </summary>
public sealed class SpellScrollCaster : MonoBehaviour
{
    SpellScrollDefinition _def;
    IScrollSpell _spell;
    Transform _owner;
    SpellScrollVisual _visual;

    float _time;
    Vector3 _direction;
    Vector3 _flatForwardAtUse;
    Vector3 _anchorOffsetFromOwner;
    Vector3 _basePosition;
    Transform _target;
    float _nextSearchAt;

    int _shotsFired;
    float _lastShotAt = -1f;
    bool _ended;
    float _endStartedAt = -1f;
    bool _chargeSoundPlayed;

    // 魔法陣（地面へ降りる動き）
    Vector3 _circleGroundPoint;
    bool _hasGroundPoint;
    float _groundCircleDiameter;
    Vector3 _circleStartWorld;
    float _circleStartDiameterWorld;
    bool _circleStartCaptured;
    float _spin;

    static readonly Collider[] s_overlap = new Collider[64];
    static readonly HashSet<Transform> s_seen = new();

    const float MaxLifetimeSeconds = 8f;

    /// <summary>浮かぶスクロールを出す。</summary>
    public static SpellScrollCaster Spawn(SpellScrollDefinition definition, IScrollSpell spell, Transform user)
    {
        if (definition == null || spell == null || user == null)
            return null;

        Vector3 forward = user.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;

        var go = new GameObject("SpellScroll_" + definition.name);
        var caster = go.AddComponent<SpellScrollCaster>();
        caster.Begin(definition, spell, user, forward);
        return caster;
    }

    void Begin(SpellScrollDefinition def, IScrollSpell spell, Transform user, Vector3 flatForward)
    {
        _def = def;
        _spell = spell;
        _owner = user.root;
        _flatForwardAtUse = flatForward;
        _direction = flatForward;

        _basePosition = def.placement.Resolve(user, flatForward);
        _anchorOffsetFromOwner = _basePosition - user.position;
        transform.position = _basePosition;

        if (def.aim.mode == SpellScrollAimMode.CameraAim)
            _direction = ResolveCameraAimDirection(_basePosition, flatForward);
        else if (def.aim.mode == SpellScrollAimMode.NearestEnemy)
            AcquireTarget(force: true);
        ApplyFacing(instant: true);

        if (def.visualPrefab != null)
        {
            _visual = Instantiate(def.visualPrefab, transform);
            _visual.transform.localPosition = Vector3.zero;
            _visual.transform.localRotation = Quaternion.identity;
            _visual.transform.localScale = Vector3.one * def.visualScale;
            _visual.StripPhysics();
            if (def.ending.burnSeconds > 0f)
                _visual.burnSeconds = def.ending.burnSeconds;
            _visual.SetOpen(0f);
            _visual.SetGlow(0f);
        }
        else
        {
            Debug.LogWarning($"[SpellScrollCaster] '{def.name}' に見た目のプレハブが未設定。紙は出さずに撃つだけにします。", def);
        }

        Play(def.sounds.open, def.sounds.openVolume);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        _time += dt;
        SpellScrollDefinition def = _def;

        UpdatePosition();

        bool castingDone = _shotsFired >= def.shots.count;
        if (!castingDone && def.aim.mode == SpellScrollAimMode.NearestEnemy && (def.aim.trackUntilCast || _shotsFired == 0))
            TrackTarget(dt);

        UpdateOpenAndGlow();
        UpdateCircle(dt);

        // 撃つ
        while (!castingDone && _time >= NextShotTime())
        {
            FireOne();
            castingDone = _shotsFired >= def.shots.count;
        }

        // 終わる
        if (castingDone && !_ended && _time >= _lastShotAt + def.ending.delaySeconds)
        {
            _ended = true;
            _endStartedAt = _time;
            if (_visual != null && def.ending.mode == SpellScrollEndMode.Burn)
                _visual.BeginBurn();
        }

        if (IsFinished() || _time >= MaxLifetimeSeconds)
            Destroy(gameObject);
    }

    float NextShotTime() =>
        _def.timing.castDelaySeconds + _shotsFired * _def.shots.intervalSeconds;

    bool IsFinished()
    {
        if (!_ended)
            return false;

        if (_visual == null)
            return true;

        return _def.ending.mode switch
        {
            SpellScrollEndMode.Burn => _visual.IsBurnedOut && CircleFadeDone(),
            _ => _time >= _endStartedAt + _def.ending.rollUpSeconds && CircleFadeDone(),
        };
    }

    bool CircleFadeDone() =>
        _def.circle.mode != SpellScrollCircleMotionMode.DropToGround
        || _time >= _lastShotAt + _def.circle.groundFadeSeconds;

    // ── 位置と向き ───────────────────────────

    void UpdatePosition()
    {
        SpellScrollDefinition def = _def;
        bool beforeCast = _shotsFired == 0;
        if (def.placement.followPlayerUntilCast && beforeCast && _owner != null)
            _basePosition = _owner.position + _anchorOffsetFromOwner;

        // ふわっと浮く（開くときに少し上がり、あとはゆっくり上下）
        float rise = Mathf.SmoothStep(0f, 0.12f, Mathf.Clamp01(_time / def.timing.openSeconds));
        float bob = Mathf.Sin(_time * 5.5f) * 0.025f;
        transform.position = _basePosition + Vector3.up * (rise + bob);
    }

    void ApplyFacing(bool instant, float dt = 0f)
    {
        Vector3 flat = _direction;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-4f)
            flat = _flatForwardAtUse;
        flat.Normalize();

        Quaternion want = _def.placement.facing switch
        {
            // 表（+Z）を下へ。紙の上（+Y）は狙いの向き
            SpellScrollPaperFacing.FaceDown => Quaternion.LookRotation(Vector3.down, flat),
            SpellScrollPaperFacing.FaceUp => Quaternion.LookRotation(Vector3.up, -flat),
            _ => Quaternion.LookRotation(flat, Vector3.up),
        };

        transform.rotation = instant
            ? want
            : Quaternion.RotateTowards(transform.rotation, want, _def.aim.turnDegreesPerSecond * dt);
    }

    void TrackTarget(float dt)
    {
        if (_target != null && !CombatLockOnUtility.IsLockableEnemyRoot(_target, _owner))
            _target = null;

        if (_target == null && _time >= _nextSearchAt)
            AcquireTarget(force: false);

        if (_target != null)
        {
            Vector3 to = CombatLockOnUtility.ResolveAimPoint(_target) - transform.position;
            if (to.sqrMagnitude > 1e-4f)
                _direction = to.normalized;
        }

        ApplyFacing(instant: false, dt);
    }

    void AcquireTarget(bool force)
    {
        _nextSearchAt = _time + 0.1f;
        _target = FindTarget(transform.position, _flatForwardAtUse, _def.aim, _owner);
        if (_target != null)
        {
            Vector3 to = CombatLockOnUtility.ResolveAimPoint(_target) - transform.position;
            if (to.sqrMagnitude > 1e-4f)
                _direction = to.normalized;
        }
    }

    /// <summary>
    /// 狙う敵（ロックオンできる敵と同じ判定）。点数 = 距離（近いほど高い）に、前にいるほど上乗せ（frontBias）。
    /// </summary>
    static Transform FindTarget(Vector3 from, Vector3 flatForward, SpellScrollAim aim, Transform owner)
    {
        if (owner == null || aim.range <= 0f)
            return null;

        int count = Physics.OverlapSphereNonAlloc(from, aim.range, s_overlap, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        s_seen.Clear();
        Transform best = null;
        float bestScore = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            Collider col = s_overlap[i];
            if (col == null || !CombatLockOnUtility.TryResolveEnemyRootFromCollider(col, owner, out Transform root))
                continue;
            if (!s_seen.Add(root))
                continue;

            Vector3 aimPoint = CombatLockOnUtility.ResolveAimPoint(root);
            Vector3 to = aimPoint - from;
            float dist = to.magnitude;
            if (dist > aim.range)
                continue;
            if (aim.requireLineOfSight && !CombatLockOnUtility.HasClearLineOfSight(from, root, owner, 1.35f, default))
                continue;

            Vector3 flatTo = to;
            flatTo.y = 0f;
            float facing = flatTo.sqrMagnitude > 1e-4f ? Vector3.Dot(flatTo.normalized, flatForward) : 1f;
            float score = (1f - dist / aim.range) + aim.frontBias * facing;
            if (score <= bestScore)
                continue;

            best = root;
            bestScore = score;
        }

        return best;
    }

    static Vector3 ResolveCameraAimDirection(Vector3 from, Vector3 fallback)
    {
        Camera cam = Camera.main;
        if (cam == null)
            return fallback;

        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        Vector3 point = Physics.Raycast(ray, out RaycastHit hit, 120f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            ? hit.point
            : ray.origin + ray.direction * 60f;
        Vector3 dir = point - from;
        return dir.sqrMagnitude > 1e-4f ? dir.normalized : fallback;
    }

    // ── 紙・光・魔法陣 ─────────────────────────

    void UpdateOpenAndGlow()
    {
        if (_visual == null)
            return;

        SpellScrollTiming timing = _def.timing;
        float open;
        if (_time < timing.openSeconds)
            open = EaseOutBack(_time / timing.openSeconds);
        else if (_ended && _def.ending.mode == SpellScrollEndMode.RollUp)
            open = 1f - Mathf.SmoothStep(0f, 1f, (_time - _endStartedAt) / _def.ending.rollUpSeconds);
        else
            open = 1f;
        _visual.SetOpen(open);

        // 撃つまでは溜まるように明るくなり、撃った瞬間に最大、そのあと引いていく
        float glow;
        if (_shotsFired == 0)
        {
            float k = timing.castDelaySeconds > 0f ? Mathf.Clamp01(_time / timing.castDelaySeconds) : 1f;
            glow = 0.3f + 0.5f * k * k;
        }
        else
        {
            float since = _time - _lastShotAt;
            glow = Mathf.Lerp(1f, 0.45f, Mathf.Clamp01(since / 0.35f));
            if (_def.circle.mode == SpellScrollCircleMotionMode.DropToGround)
                glow *= 1f - Mathf.Clamp01(since / Mathf.Max(0.05f, _def.circle.groundFadeSeconds));
        }

        _visual.SetGlow(glow * Mathf.Clamp01(open + (_def.circle.mode == SpellScrollCircleMotionMode.DropToGround ? 1f : 0f)));
    }

    /// <summary>魔法陣の動きの進み具合（0〜1）。startSeconds から 1 発目の時刻まで。</summary>
    float CircleProgress()
    {
        SpellScrollCircleMotion c = _def.circle;
        float end = Mathf.Max(c.startSeconds + 0.05f, _def.timing.castDelaySeconds);
        float k = Mathf.Clamp01((_time - c.startSeconds) / (end - c.startSeconds));
        if (_shotsFired > 0)
            k = 1f;
        return Mathf.Clamp01(c.curve != null && c.curve.length > 0 ? c.curve.Evaluate(k) : k);
    }

    void UpdateCircle(float dt)
    {
        if (_visual == null)
            return;

        SpellScrollCircleMotion c = _def.circle;
        float p = CircleProgress();
        _spin += c.spinDegreesPerSecond * (1f + c.spinBoost * p) * dt;

        if (!_chargeSoundPlayed && _time >= c.startSeconds)
        {
            _chargeSoundPlayed = true;
            Play(_def.sounds.charge, _def.sounds.chargeVolume);
        }

        switch (c.mode)
        {
            case SpellScrollCircleMotionMode.LiftOff:
            {
                // 紙のローカル: 表（+Z）へ前、紙の上（+Y）へ上。大きさはワールドの m を紙の倍率で割る。
                float scale = Mathf.Max(0.0001f, _def.visualScale);
                Vector3 local = new(0f, c.liftUp / scale * p, 0.006f + c.liftForward / scale * p);
                float diameter = Mathf.Lerp(_visual.CircleBaseDiameter, c.liftDiameter / scale, p);
                _visual.SetCircleLocalPose(local, _spin, diameter);
                break;
            }

            case SpellScrollCircleMotionMode.DropToGround:
                UpdateDropToGround(c, p);
                break;

            default:
                _visual.SetCircleOnPaper(_spin);
                break;
        }
    }

    void UpdateDropToGround(SpellScrollCircleMotion c, float p)
    {
        if (_time < c.startSeconds && _shotsFired == 0)
        {
            _visual.SetCircleOnPaper(_spin);
            return;
        }

        if (!_circleStartCaptured)
        {
            _circleStartCaptured = true;
            _visual.SetCircleOnPaper(_spin);
            _circleStartWorld = _visual.CircleWorldPosition;
            _circleStartDiameterWorld = _visual.CircleBaseDiameter * _def.visualScale;
            _circleGroundPoint = ResolveGroundPoint();
            _hasGroundPoint = true;
            float radius = _spell != null ? _spell.ScrollAreaRadius : 0f;
            _groundCircleDiameter = c.matchSpellArea && radius > 0f ? radius * 2f * c.areaScale : c.groundDiameter;
        }

        // 前半: 地面へ降りながら寝る。後半: 地面の上で広がる
        float dropK = Mathf.Clamp01(p / c.dropPortion);
        float growK = Mathf.Clamp01((p - c.dropPortion) / (1f - c.dropPortion));
        float dropEase = dropK * dropK * (3f - 2f * dropK);

        Vector3 ground = _circleGroundPoint + Vector3.up * 0.04f;
        Vector3 pos = Vector3.Lerp(_circleStartWorld, ground, dropEase);
        // 紙の面と同じ向きから、地面と平行（上向き）へ寝かせる。材質は両面なので、上を向いた側から始めて裏返りを防ぐ
        Vector3 startNormal = transform.forward;
        if (Vector3.Dot(startNormal, Vector3.up) < 0f)
            startNormal = -startNormal;
        Vector3 normal = Vector3.Slerp(startNormal, Vector3.up, dropEase);
        float smallDiameter = _circleStartDiameterWorld * 1.4f;
        float diameter = dropK < 1f
            ? Mathf.Lerp(_circleStartDiameterWorld, smallDiameter, dropEase)
            : Mathf.Lerp(smallDiameter, _groundCircleDiameter, 1f - (1f - growK) * (1f - growK));

        _visual.SetCircleWorldPose(pos, normal, _spin, diameter);
    }

    Vector3 ResolveGroundPoint()
    {
        Vector3 from = transform.position;
        if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && (_owner == null || hit.transform.root != _owner))
            return hit.point;

        return _owner != null ? new Vector3(from.x, _owner.position.y, from.z) : from - Vector3.up * 1.5f;
    }

    // ── 撃つ ─────────────────────────────

    void FireOne()
    {
        SpellScrollDefinition def = _def;
        if (_shotsFired > 0 && def.shots.reaimEachShot && def.aim.mode == SpellScrollAimMode.NearestEnemy)
            AcquireTarget(force: true);

        Vector3 origin = _visual != null ? _visual.CircleWorldPosition : transform.position;
        Vector3 direction = _direction;
        if (_target != null)
        {
            Vector3 to = CombatLockOnUtility.ResolveAimPoint(_target) - origin;
            if (to.sqrMagnitude > 1e-4f)
                direction = to.normalized;
        }

        if (!def.aim.aimPitch)
        {
            direction.y = 0f;
            direction = direction.sqrMagnitude > 1e-4f ? direction.normalized : _flatForwardAtUse;
        }

        Vector3 groundPoint = _hasGroundPoint ? _circleGroundPoint : ResolveGroundPoint();
        float damage = def.spell != null
            ? PlayerSkillCombatDamage.ApplyPlayerOutgoingMultipliers(def.spell.ResolveOutgoingDamage(1f))
            : 0f;

        var cast = new ScrollSpellCast(_owner, origin + direction * 0.03f, direction, _target, groundPoint, damage);
        bool ok = _spell != null && _spell.CastFromScroll(in cast);
        if (ok)
            _visual?.PlayFireFlash();

        _shotsFired++;
        _lastShotAt = _time;
    }

    void Play(AudioClip clip, float volume)
    {
        if (clip != null)
            GameSfx.PlayAtPoint(clip, transform.position, volume); // 効果音の音量設定（ミキサー）を通す
    }

    static float EaseOutBack(float t)
    {
        t = Mathf.Clamp01(t);
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
    }
}
