using System.Collections;
using UnityEngine;

/// <summary>
/// スペルイーターが杭に食いついて、プレイヤーを杭まで引っ張る（2026-11-09）。
/// R（スペルイーター）を押した瞬間、照準の先に食いつける杭があれば、ふつうの吸い込みの代わりにこちらが動く。
/// 引っ張っている間は回避・突進と同じ扱いで、ふつうの移動を止める（<see cref="PlayerGameplayGates.DodgeLockActive"/>）。
/// 着いたら杭は消え、少し跳ね上がって勢いが残る（そのまま空中で動ける）。
/// </summary>
[DisallowMultipleComponent]
public sealed class MagicStakeGrapple : MonoBehaviour
{
    public static bool IsPulling { get; private set; }

    /// <summary>今食いついている杭の位置（体の姿勢で手を伸ばす先。PlayerJumpPose）。</summary>
    public static Vector3 CurrentBitePoint { get; private set; }
    public static bool HasCurrentBitePoint { get; private set; }

    CharacterController _cc;
    SimplePlayerController _move;
    Animator _animator;
    Coroutine _routine;

    void Awake()
    {
        _cc = GetComponent<CharacterController>();
        _move = GetComponent<SimplePlayerController>();
        _animator = GetComponentInChildren<Animator>();
    }

    void OnDisable()
    {
        IsPulling = false;
        HasCurrentBitePoint = false;
        ThirdPersonFollowCamera.ExternalFovAdd = 0f;
        _routine = null;
        if (_targeted != null) { _targeted.SetTargeted(false); _targeted = null; }
    }

    MagicStake _targeted;
    float _nextTargetScan;

    /// <summary>照準の先の杭を光らせる（R で食いつけることを見せる）。0.1 秒ごとに探す。</summary>
    void Update()
    {
        if (IsPulling)
            return;
        if (Time.time < _nextTargetScan)
            return;
        _nextTargetScan = Time.time + 0.1f;
        MagicStake t = MagicStake.Stuck.Count > 0 ? MagicStake.FindBiteTarget(transform.position, Camera.main) : null;
        if (t != null) MagicStakeBitePrompt.Ensure();   // 杭の上にキーを出す（2026-11-11）
        if (t == _targeted)
            return;
        if (_targeted != null) _targeted.SetTargeted(false);
        _targeted = t;
        if (_targeted != null) _targeted.SetTargeted(true);
    }

    /// <summary>今、R で食いつける杭を狙っているか（操作の案内用）。</summary>
    public static bool HasTarget(Transform player)
    {
        var g = player != null ? player.GetComponent<MagicStakeGrapple>() : null;
        return g != null && g._targeted != null && g._targeted.IsAvailable;
    }

    /// <summary>今、食いつける杭（無ければ null）。杭の上のキーの表示用。</summary>
    public static MagicStake CurrentTarget(Transform player)
    {
        var g = player != null ? player.GetComponent<MagicStakeGrapple>() : null;
        return g != null && g._targeted != null && g._targeted.IsAvailable ? g._targeted : null;
    }

    /// <summary>R を押した瞬間に呼ぶ。杭に食いついたら true（ふつうの吸い込みは出さない）。</summary>
    public static bool TryBeginFromDrainPress(Transform player)
    {
        if (player == null || IsPulling)
            return false;
        var g = player.GetComponent<MagicStakeGrapple>();
        if (g == null)
            g = player.gameObject.AddComponent<MagicStakeGrapple>();
        return g.TryBegin();
    }

    bool TryBegin()
    {
        if (_cc == null || !isActiveAndEnabled)
            return false;
        if (PlayerGameplayGates.KnockbackLockActive || PlayerGameplayGates.DodgeLockActive)
            return false;
        MagicStake target = MagicStake.FindBiteTarget(transform.position, Camera.main);
        if (target == null)
            return false;
        _routine = StartCoroutine(Pull(target));
        return true;
    }

    IEnumerator Pull(MagicStake stake)
    {
        MagicStakeSettings set = MagicStakeSettings.Get();
        IsPulling = true;
        if (stake.IsFlying) stake.FreezeInAir();   // 飛んでいる杭はその場で止めて食いつく（追いかけない）
        CurrentBitePoint = stake.BitePoint;
        HasCurrentBitePoint = true;
        Vector3 hand = HandPosition();
        Vector3 biteAt = stake.BitePoint;

        // 食いつく: 左手のスペルイーターの口が杭まで伸びて噛みつく（見た目が無いときは仮の光る顎と光の綱）
        var maw = MagicStakeMawDriver.For(transform);
        LineRenderer tether = null;
        if (maw != null)
            maw.Begin(biteAt, set.pullWindupSeconds);
        else
        {
            tether = MakeTether();
            MagicStakeBiteFlash.Spawn(biteAt, (hand - biteAt).normalized);
        }
        if (set.biteClip != null)
            CombatOneShotAudio.PlayAtPoint(set.biteClip, biteAt, 1f, 0.95f, 1.05f, emitWorldSound: false);
        SetAirAnim(true);

        float t = 0f;
        while (t < set.pullWindupSeconds)
        {
            t += Time.deltaTime;
            hand = HandPosition();
            float reach = Mathf.Clamp01(t / Mathf.Max(0.01f, set.pullWindupSeconds));
            UpdateTether(tether, hand, Vector3.Lerp(hand, biteAt, reach));
            FaceToward(biteAt);
            yield return null;
        }

        AudioSource loop = null;
        if (set.pullClip != null)
        {
            loop = gameObject.AddComponent<AudioSource>();
            loop.clip = set.pullClip;
            loop.spatialBlend = 0f;
            loop.volume = 0.6f;
            loop.loop = true;
            GameAudioRouter.RouteAsSfx(loop);
            loop.Play();
        }

        bool chasing = stake.IsFlying;   // 飛んでいる杭を追いかけている（2026-11-10）
        Vector3 target = chasing ? stake.transform.position : ArrivePoint(stake, set);
        Vector3 surfaceNormal = chasing ? Vector3.zero : stake.SurfaceNormal;
        ThirdPersonFollowCamera.ExternalFovAdd = 9f;   // 引っ張られている間は視野を少し広げて速さを出す
        float speed = 0f;
        float elapsed = 0f;
        float stuckFor = 0f;
        Vector3 lastDir = (target - transform.position).normalized;
        bool interrupted = false;
        while (elapsed < set.pullMaxSeconds && stake != null)
        {
            // 殴られて吹き飛ばされたら、引っ張りはそこで切れる（吹き飛びと引っ張りが同時に体を動かさないように）
            if (PlayerGameplayGates.KnockbackLockActive)
            {
                interrupted = true;
                break;
            }
            float dt = Time.deltaTime;
            elapsed += dt;
            if (chasing)
            {
                if (stake.IsFlying)
                    target = stake.transform.position;
                else if (stake.IsAvailable)
                {
                    // 追いかけている途中で刺さった: ふつうの到着点へ
                    chasing = false;
                    target = ArrivePoint(stake, set);
                    surfaceNormal = stake.SurfaceNormal;
                }
                else
                    break;   // 敵に当たって消えた等
            }
            speed = Mathf.MoveTowards(speed, set.pullMaxSpeed, set.pullMaxSpeed / Mathf.Max(0.02f, set.pullRampSeconds) * dt);
            Vector3 to = target - transform.position;
            float dist = to.magnitude;
            if (dist < (chasing ? 0.9f : 0.35f))
                break;   // 着いた（飛んでいる杭なら追いついた＝その勢いのまま飛ぶ）
            Vector3 dir = to / dist;
            lastDir = dir;
            Vector3 step = dir * Mathf.Min(speed * dt, dist);
            Vector3 before = transform.position;
            _cc.Move(step);
            float moved = (transform.position - before).magnitude;
            if (moved < step.magnitude * 0.25f) stuckFor += dt; else stuckFor = 0f;
            if (stuckFor > 0.12f)
                break;   // 何かに引っかかった
            FaceToward(stake.BitePoint);
            UpdateTether(tether, HandPosition(), stake.BitePoint);
            CurrentBitePoint = stake.BitePoint;
            yield return null;
        }

        ThirdPersonFollowCamera.ExternalFovAdd = 0f;
        HasCurrentBitePoint = false;
        if (maw != null) maw.Release();
        if (loop != null) Destroy(loop);
        if (tether != null) Destroy(tether.gameObject);
        if (interrupted)
        {
            // 途中で切れた杭は残す（まだ使っていない）
            SetAirAnim(false);
            IsPulling = false;
            _routine = null;
            yield break;
        }
        bool wasAnchor = stake != null && stake.IsReusableAnchor;
        if (stake != null)
            stake.Consume();
        if (set.arriveClip != null)
            CombatOneShotAudio.PlayAtPoint(set.arriveClip, transform.position + Vector3.up, 0.8f, 0.95f, 1.05f, emitWorldSound: false);

        // 着いた: 引かれていた勢いのうち、刺さった面に沿う向きをそのまま残す（2026-11-09）。
        // 面に向かう成分だけ消すので、正面から食いつけば壁で止まり、壁の横から食いつけば壁沿いに飛び続ける。
        // 床の杭なら水平の勢いがほぼ全部残る。最低でも少し跳ね上がる
        Vector3 v = lastDir * speed;
        float into = Vector3.Dot(v, -surfaceNormal);
        if (into > 0f) v += surfaceNormal * into;
        v *= wasAnchor ? set.anchorCarryKeep : set.arriveCarryKeep;
        Vector3 flat = new Vector3(v.x, 0f, v.z);
        if (flat.magnitude > set.arriveCarryMax) flat = flat.normalized * set.arriveCarryMax;
        float up = Mathf.Max(wasAnchor ? set.anchorArriveUpVelocity : set.arriveUpVelocity, v.y * 0.7f);
        if (_move != null)
            _move.LaunchAfterPull(flat, up);

        IsPulling = false;
        _routine = null;
    }

    Vector3 ArrivePoint(MagicStake stake, MagicStakeSettings set)
    {
        Vector3 n = stake.SurfaceNormal;
        Vector3 p = stake.BitePoint + n * set.arriveOutFromWall;
        // 床や天井に刺さった杭なら、足を杭の位置に（床）／少し下に（天井）
        if (n.y > 0.6f) return p;
        if (n.y < -0.6f) return p - Vector3.up * (set.arriveFeetBelow + 0.3f);
        return p - Vector3.up * set.arriveFeetBelow;
    }

    Transform _hand;

    Vector3 HandPosition()
    {
        if (_hand == null) _hand = PlayerHeldStakeVisual.FindLeftHand(transform);
        if (_hand != null) return _hand.position;
        return transform.position + Vector3.up * 1.3f + transform.forward * 0.3f;
    }

    void FaceToward(Vector3 p)
    {
        Vector3 d = p - transform.position; d.y = 0f;
        if (d.sqrMagnitude > 1e-4f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d.normalized, Vector3.up), 1440f * Time.deltaTime);
    }

    void SetAirAnim(bool air)
    {
        if (_animator == null) return;
        foreach (var p in _animator.parameters)
        {
            if (p.name == "Grounded" && p.type == AnimatorControllerParameterType.Bool) _animator.SetBool("Grounded", !air);
            if (p.name == "FreeFall" && p.type == AnimatorControllerParameterType.Bool) _animator.SetBool("FreeFall", air);
        }
    }

    static Material s_tetherMat;

    LineRenderer MakeTether()
    {
        var go = new GameObject("MagicStakeTether");
        var lr = go.AddComponent<LineRenderer>();
        if (s_tetherMat == null) s_tetherMat = new Material(Shader.Find("Sprites/Default"));
        lr.sharedMaterial = s_tetherMat;
        lr.positionCount = 2;
        lr.widthCurve = new AnimationCurve(new Keyframe(0f, 0.09f), new Keyframe(1f, 0.16f));
        Color c = MagicStake.GlowColor;
        lr.startColor = new Color(c.r, c.g, c.b, 0.85f);
        lr.endColor = new Color(c.r * 0.8f, c.g, c.b, 1f);
        lr.numCapVertices = 4;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return lr;
    }

    static void UpdateTether(LineRenderer lr, Vector3 a, Vector3 b)
    {
        if (lr == null) return;
        lr.SetPosition(0, a);
        lr.SetPosition(1, b);
    }
}

/// <summary>食いついた瞬間、杭のところで口が閉じる光（上下の顎が閉じる 2 枚の三日月）。</summary>
public sealed class MagicStakeBiteFlash : MonoBehaviour
{
    Transform _upper, _lower;
    float _t;
    static Material s_mat;

    public static void Spawn(Vector3 at, Vector3 towardPlayer)
    {
        var go = new GameObject("MagicStakeBite");
        go.transform.position = at;
        go.transform.rotation = Quaternion.LookRotation(towardPlayer.sqrMagnitude > 1e-4f ? towardPlayer : Vector3.forward, Vector3.up);
        go.AddComponent<MagicStakeBiteFlash>().Build();
    }

    void Build()
    {
        if (s_mat == null)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            s_mat = new Material(lit);
            s_mat.color = MagicStake.GlowColor * 1.6f;
        }
        _upper = Jaw("Upper", 1f);
        _lower = Jaw("Lower", -1f);
        var l = gameObject.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = MagicStake.GlowColor;
        l.range = 4f;
        l.intensity = 5f;
        l.shadows = LightShadows.None;
    }

    Transform Jaw(string name, float side)
    {
        var j = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(j.GetComponent<Collider>());
        j.name = name;
        j.transform.SetParent(transform, false);
        j.transform.localScale = new Vector3(0.55f, 0.12f, 0.35f);
        j.transform.localPosition = new Vector3(0f, side * 0.35f, 0.05f);
        var r = j.GetComponent<Renderer>();
        r.sharedMaterial = s_mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return j.transform;
    }

    void Update()
    {
        _t += Time.deltaTime;
        // 0〜0.08 秒で閉じる → 0.25 秒で縮んで消える
        float close = Mathf.Clamp01(_t / 0.08f);
        float y = Mathf.Lerp(0.35f, 0.04f, close * close);
        if (_upper != null) _upper.localPosition = new Vector3(0f, y, 0.05f);
        if (_lower != null) _lower.localPosition = new Vector3(0f, -y, 0.05f);
        float fade = Mathf.Clamp01((_t - 0.1f) / 0.18f);
        transform.localScale = Vector3.one * (1f - fade);
        var l = GetComponent<Light>();
        if (l != null) l.intensity = 5f * (1f - fade);
        if (_t > 0.3f) Destroy(gameObject);
    }
}
