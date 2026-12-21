using UnityEngine;

/// <summary>
/// 刃が通った道をリボンで描く。
///
/// <para>
/// これまで振りの見た目は「体の残像」と「決まった形の弧 VFX」だけだった。どちらも
/// <b>実際に刃が通った軌道ではない</b>ので、振り下ろしでも薙ぎ払いでも同じ絵に見えていた。
/// 武器の当たり判定の先端に <see cref="TrailRenderer"/> を付けて、判定が開いている間だけ引く。
/// </para>
/// <para>
/// 素手には出さない。拳にリボンが付くと刃物に見える。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(95)]
public sealed class PlayerWeaponBladeTrail : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("未設定なら同じ GameObject 以下から取得する。")]
    [SerializeField] SimpleSwordAttack melee;

    [Tooltip("リボンの材質。未設定なら回避トレイルと同じ物を探して使う。")]
    [SerializeField] Material trailMaterial;

    [Header("形")]
    [Tooltip("リボンが残る秒数。長いと線が寝て『置いた』ように見える。")]
    [SerializeField, Min(0.02f)] float trailSeconds = 0.14f;

    [Tooltip("根元の太さ（m）。先端は 0 まで細くなる。")]
    [SerializeField, Min(0.005f)] float trailWidth = 0.055f;

    [Tooltip("判定が閉じてからリボンを止めるまでの余韻（秒）。0 だと切れ方が硬い。")]
    [SerializeField, Min(0f)] float lingerSeconds = 0.05f;

    [Tooltip("刃先をどれだけ外へ出すか。1 で当たり判定の端、1.1 で少し外。")]
    [SerializeField, Range(0.5f, 1.5f)] float tipReach = 1.05f;

    [Header("色")]
    [SerializeField] Color baseColor = new(0.92f, 0.96f, 1f, 0.85f);

    [Tooltip("流れの段3のあいだの色。")]
    [SerializeField] Color flowStage3Color = new(1f, 0.82f, 0.35f, 0.9f);

    // ── 技から引かせる（2026-11-04 突進魔法: 突進中は剣先から属性の色の筋）──
    static float s_externalUntil;
    static Color s_externalColor;
    static float s_externalWidth, s_externalSeconds;

    /// <summary>このフレームから seconds の間、当たり判定に関係なくリボンを引く（色・太さ・残る秒数も替える）。毎フレーム呼んでよい。</summary>
    public static void RequestExternalEmit(Color color, float width, float trailSecondsOverride, float seconds = 0.05f)
    {
        s_externalUntil = Mathf.Max(s_externalUntil, Time.time + seconds);
        s_externalColor = color;
        s_externalWidth = width;
        s_externalSeconds = trailSecondsOverride;
    }

    static bool ExternalActive => Time.time < s_externalUntil;

    TrailRenderer _trail;
    Transform _anchor;
    Collider _boundHitbox;
    float _offTimer;

    void Awake()
    {
        if (melee == null)
        {
            melee = this.GetComponentOrNull<SimpleSwordAttack>() ?? GetComponentInChildren<SimpleSwordAttack>(true);
        }

        if (trailMaterial == null)
        {
            trailMaterial = FindFallbackMaterial();
        }
    }

    void OnDisable()
    {
        if (_trail != null)
        {
            _trail.emitting = false;
            _trail.Clear();
        }
    }

    void LateUpdate()
    {
        if (melee == null)
        {
            return;
        }

        // 素手はリボンを出さない。
        if (melee.IsUsingUnarmedPunchAttacks)
        {
            Stop();
            return;
        }

        Collider hitbox = melee.CurrentWeaponHitbox;
        if (hitbox == null)
        {
            Stop();
            return;
        }

        if (hitbox != _boundHitbox)
        {
            Bind(hitbox);
        }

        if (_trail == null)
        {
            return;
        }

        bool external = ExternalActive;
        bool open = melee.IsHitboxWindowOpen || external;
        _trail.widthMultiplier = external ? s_externalWidth : trailWidth;
        _trail.time = external ? s_externalSeconds : trailSeconds;
        if (open)
        {
            _offTimer = lingerSeconds;
            if (!_trail.emitting)
            {
                _trail.Clear();
                _trail.emitting = true;
            }
        }
        else if (_trail.emitting)
        {
            _offTimer -= Time.deltaTime;
            if (_offTimer <= 0f)
            {
                _trail.emitting = false;
            }
        }

        // 段3は従来の金。段4以上は流れの色。透明度は金のものを引き継ぐ。
        int flowStage = ComboFlowState.Stage;
        Color c = baseColor;
        if (flowStage >= 4)
        {
            Color f = ComboFlowPalette.Resolve(flowStage);
            c = new Color(f.r, f.g, f.b, flowStage3Color.a);
        }
        else if (flowStage >= 3)
        {
            c = flowStage3Color;
        }
        if (external)
            c = s_externalColor;
        _trail.startColor = c;
        _trail.endColor = new Color(c.r, c.g, c.b, 0f);
    }

    void Stop()
    {
        if (_trail != null && _trail.emitting)
        {
            _trail.emitting = false;
        }
    }

    /// <summary>当たり判定の先端にリボンを付け替える。武器を持ち替えたら呼ばれる。</summary>
    void Bind(Collider hitbox)
    {
        _boundHitbox = hitbox;

        if (_anchor == null)
        {
            var go = new GameObject("BladeTrailAnchor");
            _anchor = go.transform;
            _trail = go.AddComponent<TrailRenderer>();
            ConfigureTrail(_trail);
        }

        _anchor.SetParent(hitbox.transform, false);
        _anchor.localRotation = Quaternion.identity;
        _anchor.localPosition = ResolveTipLocalPosition(hitbox);
        _trail.Clear();
        _trail.emitting = false;
    }

    void ConfigureTrail(TrailRenderer trail)
    {
        trail.time = trailSeconds;
        trail.minVertexDistance = 0.012f;
        trail.autodestruct = false;
        trail.emitting = false;
        trail.alignment = LineAlignment.View;
        trail.numCapVertices = 2;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.widthCurve = new AnimationCurve(
            new Keyframe(0f, 1f),
            new Keyframe(0.65f, 0.45f),
            new Keyframe(1f, 0f));
        trail.widthMultiplier = trailWidth;

        if (trailMaterial != null)
        {
            trail.sharedMaterial = trailMaterial;
        }
    }

    /// <summary>当たり判定の長い辺の先を刃先とみなす。手から遠い側を選ぶ。</summary>
    Vector3 ResolveTipLocalPosition(Collider hitbox)
    {
        Vector3 center;
        Vector3 size;

        if (hitbox is BoxCollider box)
        {
            center = box.center;
            size = box.size;
        }
        else if (hitbox is CapsuleCollider capsule)
        {
            center = capsule.center;
            size = Vector3.one * capsule.radius * 2f;
            size[Mathf.Clamp(capsule.direction, 0, 2)] = capsule.height;
        }
        else
        {
            Bounds local = new(hitbox.transform.InverseTransformPoint(hitbox.bounds.center),
                hitbox.transform.InverseTransformVector(hitbox.bounds.size));
            center = local.center;
            size = local.size;
        }

        int axis = 0;
        if (size.y > size[axis]) axis = 1;
        if (size.z > size[axis]) axis = 2;

        Vector3 tip = center;
        float half = size[axis] * 0.5f * tipReach;

        // 手から遠い側の端を刃先にする。
        Vector3 plus = center;
        plus[axis] += half;
        Vector3 minus = center;
        minus[axis] -= half;

        Vector3 handWorld = transform.position;
        float dPlus = (hitbox.transform.TransformPoint(plus) - handWorld).sqrMagnitude;
        float dMinus = (hitbox.transform.TransformPoint(minus) - handWorld).sqrMagnitude;
        tip = dPlus >= dMinus ? plus : minus;
        return tip;
    }

    static Material FindFallbackMaterial()
    {
        // 回避トレイルと同じ材質を使う。見た目の系統が揃う。
        foreach (TrailRenderer tr in FindObjectsByType<TrailRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (tr.sharedMaterial != null && tr.gameObject.name.StartsWith("DodgeTrail"))
            {
                return tr.sharedMaterial;
            }
        }

        return null;
    }
}
