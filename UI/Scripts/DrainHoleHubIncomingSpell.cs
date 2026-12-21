using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HUD の渦に「吸える魔法の魔法陣」を出す（2026-10-26）。
///
/// 本人「ドレインホールがアイコン見ただけじゃ何ができるかわからない」
/// 「吸ってないのに魔法陣吸ったみたいな見た目になってて違和感。通常状態、吸えるものが近くにある状態、吸った時、発動中にわけて」。
///
///   通常           … 何も出さない（渦は DrainHoleHubVortexVisual が静かに回す）
///   吸える物が近い … その魔法の専用の魔法陣（スキル定義の magicCircle）が渦の縁の<b>外</b>に現れ、外周をゆっくり回って待つ。
///                    渦の中へは入らない ―― まだ吸っていないので
///   吸った時       … 待っていた魔法陣が回りながら加速して渦の中心へ吸い込まれる（PlayerDrainHoleSkill.AnyAbsorbed のときだけ）
///   吸える物が去った … 縁の外へ離れながら薄れて消える（吸い込まない）
/// 発動中（渦が開いている）は DrainHoleHubVortexVisual が喉を開いて速く回す。待っている魔法陣はそのまま残る。
/// </summary>
[DisallowMultipleComponent]
public sealed class DrainHoleHubIncomingSpell : MonoBehaviour
{
    [Tooltip("魔法陣を置く親（DimDecoyCooldownHud）。空なら自分。")]
    [SerializeField] RectTransform host;
    [Tooltip("渦の半径（px、host の単位）。")]
    [SerializeField] float vortexRadius = 100f;
    [Tooltip("魔法陣の直径（px）。")]
    [SerializeField] float circleSize = 150f;
    [Tooltip("縁の外で待つ位置（渦の半径に対する倍率）。")]
    [SerializeField] float waitRadiusScale = 1.3f;
    [Tooltip("待っている間に外周を回る速さ（度/秒）。")]
    [SerializeField] float orbitDegreesPerSecond = 14f;
    [Tooltip("現れる秒数・消える秒数（実時間）。")]
    [SerializeField, Min(0.05f)] float appearSeconds = 0.25f;
    [SerializeField, Min(0.05f)] float fadeSeconds = 0.35f;
    [Tooltip("吸った時、縁から中心まで吸い込まれる秒数（実時間）。")]
    [SerializeField, Min(0.1f)] float swallowSeconds = 0.55f;
    [Tooltip("吸い込まれるまでの回転（周）。")]
    [SerializeField] float swallowTurns = 0.85f;
    [Tooltip("同時に待たせる最大数。")]
    [SerializeField, Min(1)] int maxConcurrent = 4;
    [Tooltip("魔法陣が無い魔法（アブソリュートゼロなど）に使う魔法陣。")]
    [SerializeField] MagicCircleStyle fallbackStyle;

    enum Phase { Appear, Wait, Swallow, Fade }

    sealed class Flyer
    {
        public RectTransform root;
        public readonly List<RawImage> layers = new();
        public readonly List<float> spins = new();
        public readonly List<float> layerAlpha = new();
        public Object source;
        public MagicCircleStyle style;
        public Phase phase;
        public float t;
        public float angle;
        public float phaseStartAngle;
        public float fadeFrom;
        public bool active;
    }

    readonly List<Flyer> _flyers = new();
    readonly List<Object> _sources = new();
    MagicCircleStyle _lastStyle;
    bool _absorbPending;

    void Awake()
    {
        if (host == null)
            host = transform as RectTransform;
    }

    void OnEnable() => PlayerDrainHoleSkill.AnyAbsorbed += HandleAbsorbed;

    void OnDisable()
    {
        PlayerDrainHoleSkill.AnyAbsorbed -= HandleAbsorbed;
        for (int i = 0; i < _flyers.Count; i++)
        {
            _flyers[i].active = false;
            if (_flyers[i].root != null)
                _flyers[i].root.gameObject.SetActive(false);
        }
    }

    void HandleAbsorbed() => _absorbPending = true;

    void LateUpdate()
    {
        bool allowed = DrainHoleGrantState.IsGranted && !PlayerInputModeState.IsCinematicBlockActive;
        if (allowed)
            AbsorbableThreatSignal.CopySources(_sources);
        else
            _sources.Clear();

        // ── 吸えるものが近い: 魔法陣ごとに 1 つ待たせる ──
        for (int i = 0; i < _sources.Count; i++)
        {
            Object src = _sources[i];
            if (FindWaiting(src) != null)
                continue;
            MagicCircleStyle style = ResolveStyle(src);
            if (style == null)
                continue;
            // 同じ魔法陣が既に待っていれば出どころを引き継ぐ（溜め → 飛んでいる弾、で 2 つに増えないように）
            Flyer same = FindWaitingByStyle(style);
            if (same != null)
            {
                if (same.source == null || !_sources.Contains(same.source))
                    same.source = src;
                continue;
            }
            Spawn(src, style);
        }

        // ── 吸った時: 待っているものを吸い込む ──
        if (_absorbPending)
        {
            _absorbPending = false;
            // 吸ったのは「どの魔法か」を引いて、その魔法陣だけを吸い込む。
            // 周りに別の魔法（風のゴロツキと炎のゴロツキなど）が待っていても、吸っていない方は残す。
            MagicCircleStyle absorbed = ResolveAbsorbedStyle();
            bool any = false;
            for (int i = 0; i < _flyers.Count; i++)
            {
                Flyer f = _flyers[i];
                if (!f.active || f.phase == Phase.Swallow)
                    continue;
                if (absorbed != null && f.style != absorbed)
                    continue;
                Begin(f, Phase.Swallow);
                any = true;
                if (absorbed == null)
                    break;   // 何を吸ったか分からないときは 1 つだけ
            }
            MagicCircleStyle show = absorbed != null ? absorbed : _lastStyle;
            if (!any && show != null)
            {
                Flyer f = Spawn(null, show, ignoreLimit: true);
                if (f != null)
                    Begin(f, Phase.Swallow);
            }
        }

        // ── 吸える物が去った: 縁の外で薄れる ──
        for (int i = 0; i < _flyers.Count; i++)
        {
            Flyer f = _flyers[i];
            if (!f.active || f.phase == Phase.Swallow || f.phase == Phase.Fade)
                continue;
            if (f.source == null || !_sources.Contains(f.source))
                Begin(f, Phase.Fade);
        }

        Tick(Time.unscaledDeltaTime);
    }

    Flyer FindWaiting(Object src)
    {
        for (int i = 0; i < _flyers.Count; i++)
        {
            Flyer f = _flyers[i];
            if (f.active && f.source == src && (f.phase == Phase.Appear || f.phase == Phase.Wait))
                return f;
        }
        return null;
    }

    Flyer FindWaitingByStyle(MagicCircleStyle style)
    {
        for (int i = 0; i < _flyers.Count; i++)
        {
            Flyer f = _flyers[i];
            if (f.active && f.style == style && (f.phase == Phase.Appear || f.phase == Phase.Wait))
                return f;
        }
        return null;
    }

    /// <summary>今吸った魔法の魔法陣（PlayerAbsorbState の「最後に吸った相手と攻撃」から）。</summary>
    MagicCircleStyle ResolveAbsorbedStyle()
    {
        Transform dealer = PlayerAbsorbState.LastAbsorbDealer;
        if (dealer == null)
            return null;
        EnemySkillRewardOnDeath reward = EnemySkillRewardOnDeath.FindOn(dealer);
        if (reward == null || !reward.TryResolveStolenSkill(PlayerAbsorbState.LastAbsorbStealAttackId, out PlayerSkillDefinition skill) || skill == null)
            return null;
        return skill.magicCircle != null ? skill.magicCircle : fallbackStyle;
    }

    MagicCircleStyle ResolveStyle(Object src)
    {
        PlayerSkillDefinition skill = null;
        if (src is EnemySkillRewardOnDeath reward)
        {
            reward.TryResolveStolenSkill(reward.ActiveAttackId, out skill);
        }
        else if (src is EnemyRangedProjectile projectile && projectile.DealerRoot != null)
        {
            EnemySkillRewardOnDeath r = EnemySkillRewardOnDeath.FindOn(projectile.DealerRoot);
            if (r != null)
                r.TryResolveStolenSkill(projectile.StealAttackId, out skill);
        }
        else if (src is MagicWall wall)
        {
            // 魔法壁（2026-10-29 本人「魔法壁もドレインホールのアイコンに表示されるように」）。
            // 壁の EnemySkillRewardOnDeath が「魔法壁を出す技」を持っている。
            EnemySkillRewardOnDeath r = EnemySkillRewardOnDeath.FindOn(wall.transform);
            if (r != null)
                r.TryResolveStolenSkill(null, out skill);
        }

        if (skill == null)
            return null;
        return skill.magicCircle != null ? skill.magicCircle : fallbackStyle;
    }

    Flyer Spawn(Object src, MagicCircleStyle style, bool ignoreLimit = false)
    {
        if (host == null || style.layers == null || style.layers.Count == 0)
            return null;

        int alive = 0;
        Flyer flyer = null;
        for (int i = 0; i < _flyers.Count; i++)
        {
            if (_flyers[i].active) alive++;
            else if (flyer == null) flyer = _flyers[i];
        }
        if (alive >= maxConcurrent && !ignoreLimit)
            return null;
        if (flyer == null)
        {
            flyer = new Flyer();
            var go = new GameObject("IncomingSpellCircle", typeof(RectTransform));
            go.hideFlags = HideFlags.DontSave;
            flyer.root = (RectTransform)go.transform;
            flyer.root.SetParent(host, false);
            flyer.root.anchorMin = flyer.root.anchorMax = new Vector2(0.5f, 0.5f);
            flyer.root.pivot = new Vector2(0.5f, 0.5f);
            flyer.root.sizeDelta = Vector2.zero;
            _flyers.Add(flyer);
        }

        while (flyer.layers.Count < style.layers.Count)
        {
            var lg = new GameObject("Layer", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            lg.hideFlags = HideFlags.DontSave;
            var rt = (RectTransform)lg.transform;
            rt.SetParent(flyer.root, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            var raw = lg.GetComponent<RawImage>();
            raw.raycastTarget = false;
            flyer.layers.Add(raw);
            flyer.spins.Add(0f);
            flyer.layerAlpha.Add(1f);
        }

        Color baseColor = ToLdr(style.baseColor);
        for (int i = 0; i < flyer.layers.Count; i++)
        {
            RawImage raw = flyer.layers[i];
            bool use = i < style.layers.Count && style.layers[i].texture != null;
            raw.gameObject.SetActive(use);
            if (!use)
                continue;
            MagicCircleLayer layer = style.layers[i];
            raw.texture = layer.texture;
            float s = circleSize * Mathf.Max(0.2f, layer.scale);
            raw.rectTransform.sizeDelta = new Vector2(s, s);
            Color c = baseColor * layer.tint;
            c.a = 0f;
            raw.color = c;
            flyer.spins[i] = layer.spinDegreesPerSecond;
            flyer.layerAlpha[i] = Mathf.Clamp01(Mathf.Max(0.6f, layer.alpha));
            raw.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
        }

        // 左上（画面の中央・敵のいる側）から。空いている場所（上・左上・左）を順に使う ―― 重ならないように
        flyer.angle = FreeSlotAngle() * Mathf.Deg2Rad;
        flyer.source = src;
        flyer.style = style;
        flyer.active = true;
        flyer.root.gameObject.SetActive(true);
        flyer.root.SetAsLastSibling();
        _lastStyle = style;
        Begin(flyer, Phase.Appear);
        Apply(flyer);
        return flyer;
    }

    static readonly float[] s_slotAngles = { 135f, 82f, 188f, 30f };

    /// <summary>待っている魔法陣と 40° 以上離れた最初の場所。全部埋まっていれば先頭。</summary>
    float FreeSlotAngle()
    {
        for (int a = 0; a < s_slotAngles.Length; a++)
        {
            float want = s_slotAngles[a];
            bool taken = false;
            for (int i = 0; i < _flyers.Count; i++)
            {
                Flyer f = _flyers[i];
                if (!f.active || f.phase == Phase.Swallow || f.phase == Phase.Fade)
                    continue;
                if (Mathf.Abs(Mathf.DeltaAngle(f.angle * Mathf.Rad2Deg, want)) < 40f)
                {
                    taken = true;
                    break;
                }
            }
            if (!taken)
                return want;
        }
        return s_slotAngles[0];
    }

    int CountWaiting()
    {
        int n = 0;
        for (int i = 0; i < _flyers.Count; i++)
            if (_flyers[i].active && (_flyers[i].phase == Phase.Appear || _flyers[i].phase == Phase.Wait))
                n++;
        return n;
    }

    void Begin(Flyer f, Phase phase)
    {
        if (phase == Phase.Fade)
            f.fadeFrom = CurrentAlpha(f);
        f.phase = phase;
        f.t = 0f;
        f.phaseStartAngle = f.angle;
    }

    void Tick(float dt)
    {
        for (int i = 0; i < _flyers.Count; i++)
        {
            Flyer f = _flyers[i];
            if (!f.active)
                continue;
            f.t += dt;

            float spinBoost = 1f;
            if (f.phase == Phase.Swallow)
            {
                float u = Mathf.Clamp01(f.t / swallowSeconds);
                f.angle = f.phaseStartAngle - swallowTurns * Mathf.PI * 2f * u * u;
                spinBoost = 1f + 5f * u * u;
            }
            else
            {
                // 外周を行き来する（回り続けると、複数のときに重なっていく）
                f.angle += Mathf.Sin(Time.unscaledTime * 0.9f + f.phaseStartAngle) * orbitDegreesPerSecond * Mathf.Deg2Rad * dt;
                if (f.phase == Phase.Appear && f.t >= appearSeconds)
                    Begin(f, Phase.Wait);
            }

            for (int k = 0; k < f.layers.Count; k++)
            {
                if (f.layers[k].gameObject.activeSelf)
                    f.layers[k].rectTransform.localRotation *= Quaternion.Euler(0f, 0f, f.spins[k] * spinBoost * dt);
            }

            Apply(f);

            bool done = (f.phase == Phase.Swallow && f.t >= swallowSeconds)
                || (f.phase == Phase.Fade && f.t >= fadeSeconds);
            if (done)
            {
                f.active = false;
                f.source = null;
                f.root.gameObject.SetActive(false);
            }
        }
    }

    float CurrentAlpha(Flyer f)
    {
        switch (f.phase)
        {
            case Phase.Appear: return Smooth(Mathf.Clamp01(f.t / appearSeconds));
            case Phase.Fade: return f.fadeFrom * (1f - Smooth(Mathf.Clamp01(f.t / fadeSeconds)));
            case Phase.Swallow: return 1f - Mathf.Clamp01((Mathf.Clamp01(f.t / swallowSeconds) - 0.8f) / 0.2f);
            default: return 1f;
        }
    }

    void Apply(Flyer f)
    {
        float wait = vortexRadius * waitRadiusScale;
        float radius = wait;
        float scale = 1f;
        float squash = 1f;
        switch (f.phase)
        {
            case Phase.Appear:
            {
                float a = Smooth(Mathf.Clamp01(f.t / appearSeconds));
                radius = wait * Mathf.Lerp(1.12f, 1f, a);
                scale = Mathf.Lerp(0.7f, 1f, a);
                break;
            }
            case Phase.Wait:
                scale = 1f + 0.04f * Mathf.Sin(Time.unscaledTime * 3.2f);
                break;
            case Phase.Swallow:
            {
                float u = Mathf.Clamp01(f.t / swallowSeconds);
                float eased = u * u;   // 吸った瞬間から動き出し、加速して入る
                radius = Mathf.Lerp(wait, 0f, eased);
                scale = Mathf.Lerp(1f, 0.1f, eased);
                squash = Mathf.Lerp(1f, 0.55f, eased);
                break;
            }
            case Phase.Fade:
            {
                float u = Smooth(Mathf.Clamp01(f.t / fadeSeconds));
                radius = wait * Mathf.Lerp(1f, 1.15f, u);
                scale = Mathf.Lerp(1f, 0.85f, u);
                break;
            }
        }

        if (f.phase != Phase.Swallow && CountWaiting() >= 2)
            scale *= CountWaiting() >= 4 ? 0.68f : 0.78f;   // 並ぶほど小さく
        f.root.anchoredPosition = new Vector2(Mathf.Cos(f.angle), Mathf.Sin(f.angle)) * radius;
        f.root.localScale = new Vector3(scale, scale * squash, 1f);
        f.root.localRotation = Quaternion.Euler(0f, 0f, f.angle * Mathf.Rad2Deg - 90f);

        float alpha = CurrentAlpha(f);
        for (int k = 0; k < f.layers.Count; k++)
        {
            RawImage raw = f.layers[k];
            if (!raw.gameObject.activeSelf)
                continue;
            Color c = raw.color;
            c.a = alpha * f.layerAlpha[k];
            raw.color = c;
        }
    }

    static float Smooth(float x) => x * x * (3f - 2f * x);

    static Color ToLdr(Color hdr)
    {
        float m = Mathf.Max(hdr.r, Mathf.Max(hdr.g, hdr.b));
        if (m <= 1f)
            return new Color(hdr.r, hdr.g, hdr.b, 1f);
        Color c = new(hdr.r / m, hdr.g / m, hdr.b / m, 1f);
        return Color.Lerp(c, Color.white, Mathf.Clamp01((m - 1f) * 0.15f));
    }
}
