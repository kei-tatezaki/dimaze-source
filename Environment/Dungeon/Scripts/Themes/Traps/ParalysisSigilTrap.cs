using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 麻痺の陣（2026-10-18・3 層）。床に敷く設置罠。
///   休み → 起動（踏まれる／スイッチの信号）→ 予兆 <see cref="telegraphSeconds"/> 秒（<b>吸える</b>）
///   → 縛る（陣の上にいる者を <see cref="paralyzeSeconds"/> 秒止める。敵の詠唱も止まる）→ 休み → また起きられる
/// 組み合わせの基本形: 麻痺で止めて、横から爆裂の柱。
/// 設計: design/3層_魔法仕掛けの層_罠と敵の配分.md
/// </summary>
[DisallowMultipleComponent]
public sealed class ParalysisSigilTrap : MonoBehaviour, ISwitchableSigil
{
    enum Phase { Idle, Telegraph, Cooldown }

    [SerializeField, Min(0.2f)] float telegraphSeconds = 0.8f;
    [Tooltip("踏まれたときの予兆（短い＝踏んだら逃げきれない。止める罠）。スイッチ・糸の信号では telegraphSeconds。2026-10-19")]
    [SerializeField, Min(0.1f)] float stepTelegraphSeconds = 0.35f;
    [SerializeField, Min(0.2f)] float paralyzeSeconds = 1.25f;
    [SerializeField, Min(0.5f)] float cooldownSeconds = 4f;
    [SerializeField, Min(0.3f)] float sigilRadius = 1.3f;
    [SerializeField, Min(0.3f)] float affectHeight = 2.2f;
    [SerializeField] MagicCircleStyle circleStyle;
    [SerializeField, Min(0f)] float manaOnAbsorb = 10f;
    [SerializeField, Min(0.2f)] float catchRadius = 1.0f;
    [SerializeField] Color engravedColor = new Color(1f, 0.9f, 0.3f, 0.22f); // 雷の黄（2026-10-19）
    [ColorUsage(true, true)] [SerializeField] Color litColor = new Color(3.0f, 2.5f, 0.45f, 1f);
    [SerializeField] AudioClip bindClip;
    [SerializeField, Range(0f, 1f)] float volume = 0.8f;
    [SerializeField, Min(5f)] float wakeDistance = 32f;

    Phase _phase = Phase.Idle;
    float _t;
    Bounds _room;
    MagicCircleController _circle;
    LineRenderer _ring, _chain;
    Material _mat;
    AudioSource _audio;
    float _nextEnemyCheck;
    SigilDangerTelegraph _danger;
    SigilFeedback _fb;
    static readonly Collider[] s_overlap = new Collider[32];

    public Vector3 SigilCenter => transform.position + transform.up * 0.05f;
    public Vector3 SigilNormal => transform.up;
    public float SigilRadius => sigilRadius;
    public bool CanBeSwitched => _phase == Phase.Idle;
    public Bounds RoomBounds => _room;
    public void ActivateBySignal()
    {
        if (Trigger() && _fb != null)
            _fb.FlashActivated();
    }

    public void SetSound(AudioClip bind) { if (bind != null) bindClip = bind; }

    public void Configure(Bounds room, MagicCircleStyle style)
    {
        _room = room;
        if (style != null) circleStyle = style;
        ApplyStyle();
    }

    void ApplyStyle()
    {
        if (_danger != null) _danger.Setup(sigilRadius, 0f, 0f, litColor * 0.8f, true, circleStyle);
        _fb = SigilFeedback.For(this, circleStyle, sigilRadius);
        bool lines = circleStyle == null; // 魔法陣の設定があれば線の輪は隠す
        if (_ring != null) _ring.enabled = lines;
        if (_chain != null) _chain.enabled = lines;
    }

    public bool Trigger() => Trigger(false);

    float _curTele = 0.8f;
    readonly List<ISwitchableSigil> _bindLinks = new List<ISwitchableSigil>();

    /// <summary>縛ったら起こす陣（止めて当てる：麻痺の上を横切る壁の爆裂など）。2026-10-19</summary>
    public void AddBindLink(ISwitchableSigil s) { if (s != null && !_bindLinks.Contains(s)) _bindLinks.Add(s); }

    public bool Trigger(bool step)
    {
        if (_phase != Phase.Idle) return false;
        _curTele = step ? stepTelegraphSeconds : telegraphSeconds;
        Enter(Phase.Telegraph);
        return true;
    }

    void Awake()
    {
        _audio = gameObject.AddComponent<AudioSource>();
        _audio.playOnAwake = false;
        _audio.spatialBlend = 1f;
        _audio.maxDistance = 30f;
        _audio.rolloffMode = AudioRolloffMode.Linear;
        TrapRefs.SetDisplayName(gameObject, "hazard.paralysis_sigil");
        _mat = TrapRefs.MakeAdditiveMaterial(engravedColor);
        _ring = Line("Ring", 0.045f);
        _chain = Line("Chain", 0.035f);
        Circle(_ring, sigilRadius, 64);
        // 鎖の輪: 内側に小さな楕円を並べた代わりに、波打つ輪で「縛る」を見せる
        const int n = 96;
        _chain.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = i / (float)n * Mathf.PI * 2f;
            float r = sigilRadius * (0.62f + 0.05f * Mathf.Sin(a * 12f));
            _chain.SetPosition(i, new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
        }

        // 攻撃予兆（当たる円が満ち、外から輪が締まる）と、狙い・起動の合図（2026-10-18）
        _danger = GetComponent<SigilDangerTelegraph>();
        if (_danger == null) _danger = gameObject.AddComponent<SigilDangerTelegraph>();
        ApplyStyle();
    }

    void OnEnable() => SigilRegistry.Register(this);
    void OnDisable() => SigilRegistry.Unregister(this);

    LineRenderer Line(string name, float w)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, 0.03f, 0f);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.widthMultiplier = w;
        lr.sharedMaterial = _mat;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return lr;
    }

    static void Circle(LineRenderer lr, float r, int n)
    {
        lr.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = i / (float)n * Mathf.PI * 2f;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
        }
    }

    void Update()
    {
        if (!TrapRefs.TryPlayer(out Transform player, out Health hp)) return;
        if (_phase == Phase.Idle && (player.position - transform.position).sqrMagnitude > wakeDistance * wakeDistance) return;
        _t += Time.deltaTime;

        switch (_phase)
        {
            case Phase.Idle:
                if (Inside(player.position)) { Trigger(true); break; }
                if (Time.time >= _nextEnemyCheck)
                {
                    _nextEnemyCheck = Time.time + 0.2f;
                    int n = Physics.OverlapSphereNonAlloc(SigilCenter + Vector3.up * 0.6f, sigilRadius, s_overlap, ~0, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < n; i++)
                    {
                        Health eh = s_overlap[i].GetComponentInParent<Health>();
                        if (TrapRefs.IsEnemy(eh) && !eh.IsDead && eh.GetComponent<BeholderWatcherAI>() == null && Inside(eh.transform.position))
                        {
                            Trigger();
                            break;
                        }
                    }
                }
                break;

            case Phase.Telegraph:
                if (_circle != null)
                {
                    _circle.SetFixedPose(SigilCenter + transform.up * 0.02f, transform.up);
                    _circle.SetCharge(Mathf.Clamp01(_t / _curTele));
                    _circle.Sustain(0.1f);
                }
                if (TrapRefs.DrainHoleOverlaps(SigilCenter + transform.up * 0.4f, catchRadius + sigilRadius * 0.5f))
                {
                    TrapRefs.OpenAbsorbWindowForHole();
                    if (manaOnAbsorb > 0f) PlayerMana.Add(manaOnAbsorb, PlayerMana.Reason.AbsorbCircle, SigilCenter);
                    Debug.Log("[Paralysis] 麻痺の陣を吸った: " + name, this);
                    Enter(Phase.Cooldown);
                    break;
                }
                if (_t >= _curTele)
                {
                    Bind(player, hp);
                    Enter(Phase.Cooldown);
                }
                break;

            case Phase.Cooldown:
                if (_t >= cooldownSeconds) Enter(Phase.Idle);
                break;
        }

        Color c = _phase == Phase.Telegraph ? litColor * (0.6f + 0.4f * Mathf.Clamp01(_t / _curTele))
            : _phase == Phase.Cooldown ? engravedColor * 0.35f : engravedColor;
        _mat.SetColor("_BaseColor", c);
    }

    bool Inside(Vector3 p)
    {
        Vector3 d = p - SigilCenter;
        float h = Vector3.Dot(d, transform.up);
        if (h < -0.3f || h > affectHeight) return false;
        return (d - transform.up * h).sqrMagnitude <= sigilRadius * sigilRadius;
    }

    void Enter(Phase p)
    {
        _phase = p;
        _t = 0f;
        if (_danger != null)
        {
            if (p == Phase.Telegraph) _danger.Begin(_curTele);
            else _danger.End();
        }
        if (p == Phase.Telegraph && circleStyle != null)
        {
            if (_circle == null) _circle = gameObject.AddComponent<MagicCircleController>();
            _circle.FadeNearCrosshair = false;
            _circle.Show(circleStyle, null, null, charging: true, minVisibleSeconds: 0.2f);
            _circle.SetSizeMultiplier(sigilRadius / Mathf.Max(0.05f, circleStyle.radius), immediate: true);
            _circle.SetFixedPose(SigilCenter + transform.up * 0.02f, transform.up);
        }
        else if (p != Phase.Telegraph && _circle != null)
        {
            _circle.Pulse(1f);
            _circle.EndCharge(fadeNow: p == Phase.Idle);
        }
    }

    void Bind(Transform player, Health hp)
    {

        if (hp != null && !hp.IsDead && Inside(player.position))
        {
            var kb = player.GetComponentInParent<PlayerKnockbackController>() ?? player.GetComponentInChildren<PlayerKnockbackController>();
            if (kb != null) kb.TryBeginParalysis(paralyzeSeconds); // 感電して痺れるモーション（2026-10-19）
            ParalysisBindFx.Spawn(player, paralyzeSeconds, bindClip, bindClip, volume); // 雷の縛り（2026-10-19）
        }

        // 縛ったら、つないだ陣へ稲妻（止めて当てる）
        for (int i = 0; i < _bindLinks.Count; i++)
        {
            ISwitchableSigil t = _bindLinks[i];
            if (t == null || (t as Object) == null || !t.CanBeSwitched) continue;
            RedLightningBolt.Spawn(SigilCenter + Vector3.up * 0.2f, t.SigilCenter + t.SigilNormal * 0.1f, 0.3f, 0.07f, 1, 0.08f, null, true, () =>
            {
                if (t != null && (t as Object) != null) t.ActivateBySignal();
            });
        }

        int n = Physics.OverlapSphereNonAlloc(SigilCenter + Vector3.up * 0.8f, sigilRadius + 0.3f, s_overlap, ~0, QueryTriggerInteraction.Ignore);
        var done = new HashSet<Health>();
        for (int i = 0; i < n; i++)
        {
            Health eh = s_overlap[i].GetComponentInParent<Health>();
            if (!TrapRefs.IsEnemy(eh) || eh.IsDead || !done.Add(eh) || !Inside(eh.transform.position)) continue;
            var v = eh.GetComponentOrNull<EnemyCombatVitality>() ?? eh.GetComponentInParent<EnemyCombatVitality>();
            if (v != null) v.TryBeginForcedTimedStun(paralyzeSeconds);
            ParalysisBindFx.Spawn(eh.transform, paralyzeSeconds, bindClip, bindClip, volume * 0.8f);
        }
    }

    /// <summary>縛られている間、体の周りに青緑の輪が回る。</summary>
    sealed class BindRings : MonoBehaviour
    {
        Transform _target;
        float _life, _t;
        LineRenderer[] _rings;
        Color _col;
        static Material s_mat;

        public static void Spawn(Transform target, float life, Color col)
        {
            var go = new GameObject("ParalysisBind");
            var b = go.AddComponent<BindRings>();
            b._target = target;
            b._life = life;
            b._col = col;
            if (s_mat == null) s_mat = TrapRefs.MakeAdditiveMaterial(Color.white);
            b._rings = new LineRenderer[3];
            for (int i = 0; i < 3; i++)
            {
                var r = new GameObject("Ring" + i);
                r.transform.SetParent(go.transform, false);
                var lr = r.AddComponent<LineRenderer>();
                lr.sharedMaterial = s_mat;
                lr.useWorldSpace = false;
                lr.loop = true;
                lr.widthMultiplier = 0.05f;
                lr.positionCount = 40;
                for (int k = 0; k < 40; k++)
                {
                    float a = k / 40f * Mathf.PI * 2f;
                    lr.SetPosition(k, new Vector3(Mathf.Cos(a) * 0.55f, 0f, Mathf.Sin(a) * 0.55f));
                }
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                b._rings[i] = lr;
            }
        }

        void Update()
        {
            _t += Time.deltaTime;
            if (_target == null || _t >= _life) { Destroy(gameObject); return; }
            transform.position = _target.position;
            float fade = 1f - Mathf.Clamp01((_t - (_life - 0.25f)) / 0.25f);
            for (int i = 0; i < _rings.Length; i++)
            {
                Transform rt = _rings[i].transform;
                rt.localPosition = new Vector3(0f, 0.45f + i * 0.55f + Mathf.Sin(Time.time * 6f + i) * 0.04f, 0f);
                rt.localRotation = Quaternion.Euler(0f, Time.time * (90f + i * 40f) * (i % 2 == 0 ? 1f : -1f), 0f);
                Color c = _col * fade;
                c.a = fade;
                _rings[i].startColor = _rings[i].endColor = c;
            }
        }
    }
}
