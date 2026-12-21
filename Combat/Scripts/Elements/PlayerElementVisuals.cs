using UnityEngine;

/// <summary>
/// 属性バフ中のプレイヤーの見た目。設計: 属性鉱石_設計.md §7
///
/// <para>
/// ・体: 属性ごとの粒（雷=火花と小さな稲妻 / 炎=火の粉 / 毒=雫と足元の霧 / 氷=白い息と冷気）。付いている属性は全部重ねて出す<br/>
/// ・武器: 持っている武器がその属性に対応しているときだけ、刃にも出す（＝効いている合図）<br/>
/// ・輪郭光: 付いている属性の色を順に切り替える<br/>
/// ・残り数秒で点滅
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerElementVisuals : MonoBehaviour
{
    sealed class Fx
    {
        public GameObject Root;
        public ParticleSystem[] Systems;
        public ElementBoltFlicker[] Bolts;
        public bool Emitting = true;

        public void Capture()
        {
            Systems = Root.GetComponentsInChildren<ParticleSystem>(true);
            Bolts = Root.GetComponentsInChildren<ElementBoltFlicker>(true);
        }

        public void SetEmitting(bool on)
        {
            if (Emitting == on || Root == null)
                return;
            Emitting = on;
            for (int i = 0; i < Systems.Length; i++)
            {
                if (Systems[i] == null) continue;
                var em = Systems[i].emission;
                em.enabled = on;
            }
            for (int i = 0; i < Bolts.Length; i++)
                if (Bolts[i] != null) Bolts[i].Suppressed = !on;
        }
    }

    [SerializeField, Min(0.2f)] float outlineCycleSeconds = 1.6f;
    [SerializeField, Min(1f)] float outlineWidthScale = 1.35f;
    [SerializeField, Min(0f)] float chestLightIntensity = 0.35f;
    [SerializeField, Min(0f)] float chestLightRange = 2.2f;

    PlayerElementBuffController _buff;
    SimpleSwordAttack _sword;
    PlayerCharacterOutline _outline;
    bool _outlineOverridden;
    Color _outlineColor;
    float _outlineWidth;

    readonly Fx[] _body = new Fx[ElementKinds.Count];
    readonly Fx[] _weapon = new Fx[ElementKinds.Count];
    Renderer _weaponRenderer;
    Transform _weaponPosition;

    Transform _chest, _head, _shoulderL, _shoulderR, _hips;
    Light _light;

    /// <summary>輪郭光がいま出している属性（剣筋の色もこれに合わせる）。</summary>
    public ElementKind CurrentGlowElement { get; private set; }

    void Awake()
    {
        if (GetComponent<ElementSlashFx>() == null)
            gameObject.AddComponent<ElementSlashFx>();
        if (GetComponent<PlayerElementHairTint>() == null)
            gameObject.AddComponent<PlayerElementHairTint>();   // 髪の色（2026-10-12）
        if (GetComponent<PlayerElementBodyAura>() == null)
            gameObject.AddComponent<PlayerElementBodyAura>();   // 体全体にまとう属性（2026-10-12）
        _buff = GetComponent<PlayerElementBuffController>();
        _sword = GetComponentInChildren<SimpleSwordAttack>(true);
        _outline = GetComponentInChildren<PlayerCharacterOutline>(true);

        _chest = ElementBodyAnchors.Find(transform, "chest", "Socket_chest", "spine");
        _head = ElementBodyAnchors.Find(transform, "head", "Socket_Head");
        _shoulderL = ElementBodyAnchors.Find(transform, "shoulder.L", "upper_arm.L");
        _shoulderR = ElementBodyAnchors.Find(transform, "shoulder.R", "upper_arm.R");
        _hips = ElementBodyAnchors.Find(transform, "hips", "hips.002");
        _weaponPosition = ElementBodyAnchors.Find(transform, "WeaponPosition");
    }

    void OnDisable()
    {
        for (int i = 0; i < ElementKinds.Count; i++)
        {
            KillFx(ref _body[i], 0f);
            KillFx(ref _weapon[i], 0f);
        }
        RestoreOutline();
        if (_light != null)
            _light.enabled = false;
    }

    void LateUpdate()
    {
        if (_buff == null)
            return;

        RefreshWeaponRenderer();
        ElementMask enchant = ElementWeaponEnchant.ResolveActiveMask(transform, _sword != null ? _sword.EquippedWeaponData : null);
        ElementCatalog cat = ElementCatalog.Instance;
        bool blinkOn = Mathf.Repeat(Time.unscaledTime * 5f, 1f) < 0.55f;

        int activeCount = 0;
        for (int i = 0; i < ElementKinds.Count; i++)
        {
            var kind = (ElementKind)i;
            bool active = _buff.IsActive(kind);
            if (active) activeCount++;

            if (active && _body[i] == null)
                _body[i] = BuildBody(kind);
            else if (!active && _body[i] != null)
                KillFx(ref _body[i], 2.5f);

            bool wantWeapon = active && enchant.Has(kind) && _weaponRenderer != null;
            if (wantWeapon && _weapon[i] == null)
                _weapon[i] = BuildWeapon(kind, _weaponRenderer);
            else if (!wantWeapon && _weapon[i] != null)
                KillFx(ref _weapon[i], 1.5f);

            if (active)
            {
                bool warn = _buff.Remaining(kind) <= cat.blinkWarningSeconds;
                bool on = !warn || blinkOn;
                _body[i]?.SetEmitting(on);
                _weapon[i]?.SetEmitting(on);
            }
        }

        UpdateOutlineAndLight(activeCount, blinkOn, cat);
    }

    // ── 輪郭光と胸の光 ───────────────────────────────────

    void UpdateOutlineAndLight(int activeCount, bool blinkOn, ElementCatalog cat)
    {
        if (activeCount == 0)
        {
            RestoreOutline();
            if (_light != null)
                _light.enabled = false;
            return;
        }

        // 付いている属性の色を順番に回す。境目はなめらかに。
        float t = Time.unscaledTime / outlineCycleSeconds;
        int slot = Mathf.FloorToInt(t) % activeCount;
        float blend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - Mathf.Floor(t) - 0.75f) * 4f));
        ElementKind current = NthActive(slot);
        CurrentGlowElement = current;
        ElementKind next = NthActive((slot + 1) % activeCount);
        Color color = Color.Lerp(cat.Get(current).glowColor, cat.Get(next).glowColor, blend);

        bool warn = _buff.Remaining(current) <= cat.blinkWarningSeconds;
        float strength = warn && !blinkOn ? 0.25f : 1f;

        if (_outline != null)
        {
            if (!_outlineOverridden)
            {
                _outlineOverridden = true;
                _outlineColor = _outline.OutlineColor;
                _outlineWidth = _outline.OutlineWidth;
                _outline.OutlineWidth = _outlineWidth * outlineWidthScale;
            }
            _outline.OutlineColor = Color.Lerp(_outlineColor, color, strength);
        }

        if (_light == null)
            _light = CreateChestLight();
        if (_light != null)
        {
            _light.enabled = true;
            _light.color = color;
            _light.intensity = chestLightIntensity * strength;
            _light.range = chestLightRange;
        }
    }

    ElementKind NthActive(int n)
    {
        for (int i = 0; i < ElementKinds.Count; i++)
        {
            if (!_buff.IsActive((ElementKind)i))
                continue;
            if (n-- == 0)
                return (ElementKind)i;
        }
        return ElementKind.Thunder;
    }

    void RestoreOutline()
    {
        if (!_outlineOverridden || _outline == null)
            return;
        _outlineOverridden = false;
        _outline.OutlineColor = _outlineColor;
        _outline.OutlineWidth = _outlineWidth;
    }

    Light CreateChestLight()
    {
        Transform parent = _chest != null ? _chest : transform;
        var go = new GameObject("ElementGlowLight");
        go.transform.SetParent(parent, false);
        // 体に近すぎると服が白く飛ぶので、少し前・上に離す。
        go.transform.position = parent.position + transform.forward * 0.7f + Vector3.up * 0.5f;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForceVertex;
        return light;
    }

    // ── 武器 ──────────────────────────────────────────

    void RefreshWeaponRenderer()
    {
        Renderer found = null;
        if (_weaponPosition != null && _sword != null && _sword.EquippedWeaponData != null)
        {
            float best = 0f;
            foreach (Renderer r in _weaponPosition.GetComponentsInChildren<Renderer>(false))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer))
                    continue;
                if (!r.enabled)
                    continue;
                float size = r.bounds.size.sqrMagnitude;
                if (size > best)
                {
                    best = size;
                    found = r;
                }
            }
        }

        if (found == _weaponRenderer)
            return;

        // 持ち替えた。刃の粒は付け直す（古い刃に付いたまま消えるのを防ぐ）。
        _weaponRenderer = found;
        for (int i = 0; i < ElementKinds.Count; i++)
            KillFx(ref _weapon[i], 0f);
    }

    static bool TryGetLocalBounds(Renderer r, out Bounds local)
    {
        local = default;
        if (r is SkinnedMeshRenderer smr)
        {
            local = smr.localBounds;
            return true;
        }

        MeshFilter mf = r.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null)
        {
            local = mf.sharedMesh.bounds;
            return true;
        }
        return false;
    }

    Fx BuildWeapon(ElementKind kind, Renderer blade)
    {
        if (!TryGetLocalBounds(blade, out Bounds local))
            return null;

        ElementCatalog.Entry e = ElementCatalog.Instance.Get(kind);
        var root = new GameObject("ElementBlade_" + kind);
        root.transform.SetParent(blade.transform, false);
        root.transform.localPosition = local.center;
        root.transform.localRotation = Quaternion.identity;

        // 刃は細長い箱。いちばん長い軸以外は細めにして、刃の芯から出す。
        Vector3 size = local.size;
        int longAxis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
        Vector3 box = size * 0.55f;
        box[longAxis] = size[longAxis] * 0.9f;

        ElementFx.Recipe r = ElementFx.Defaults;
        r.shape = ParticleSystemShapeType.Box;
        r.box = box;

        switch (kind)
        {
            case ElementKind.Thunder:
            {
                ElementFx.Recipe sparks = r;
                sparks.rate = 28f;
                sparks.life = new Vector2(0.05f, 0.12f);
                sparks.speed = new Vector2(1f, 3f);
                sparks.size = new Vector2(0.02f, 0.04f);
                sparks.colorA = e.accentColor;
                sparks.colorB = e.glowColor;
                sparks.stretch = true;
                sparks.stretchScale = 0.03f;
                sparks.fadeIn = 0.01f;
                ElementFx.Build("Sparks", root.transform, Vector3.zero, sparks);

                ElementFx.Recipe glow = r;
                glow.rate = 18f;
                glow.local = true;
                glow.life = new Vector2(0.12f, 0.2f);
                glow.speed = Vector2.zero;
                glow.size = new Vector2(0.1f, 0.18f);
                glow.colorA = ElementFx.WithAlpha(e.glowColor, 0.35f);
                glow.colorB = ElementFx.WithAlpha(e.accentColor, 0.25f);
                ElementFx.Build("Glow", root.transform, Vector3.zero, glow);

                var bolts = root.AddComponent<ElementBoltFlicker>();
                bolts.color = new Color(e.accentColor.r, e.accentColor.g, e.accentColor.b, 1f);
                bolts.interval = new Vector2(0.15f, 0.45f);
                bolts.flashSeconds = 0.07f;
                bolts.width = 0.018f;
                bolts.jitter = 0.12f;
                bolts.lightningStyle = true;
                Transform bladeT = blade.transform;
                Bounds lb = local;
                bolts.Sampler = (out Vector3 a, out Vector3 b) =>
                {
                    a = bladeT.TransformPoint(RandomInBox(lb, longAxis));
                    b = bladeT.TransformPoint(RandomInBox(lb, longAxis));
                    return bladeT != null;
                };
                break;
            }
            case ElementKind.Fire:
            {
                ElementFx.Recipe embers = r;
                embers.rate = 36f;
                embers.life = new Vector2(0.4f, 0.8f);
                embers.speed = new Vector2(0.05f, 0.3f);
                embers.size = new Vector2(0.02f, 0.05f);
                embers.colorA = e.color;
                embers.colorB = e.accentColor;
                embers.drift = new Vector3(0f, 0.8f, 0f);
                embers.noise = 0.3f;
                ElementFx.Build("Embers", root.transform, Vector3.zero, embers);

                ElementFx.Recipe flame = r;
                flame.rate = 30f;
                flame.life = new Vector2(0.15f, 0.3f);
                flame.speed = Vector2.zero;
                flame.size = new Vector2(0.08f, 0.16f);
                flame.colorA = ElementFx.WithAlpha(e.color, 0.45f);
                flame.colorB = ElementFx.WithAlpha(e.accentColor, 0.35f);
                flame.drift = new Vector3(0f, 0.6f, 0f);
                flame.sizeEnd = 0.3f;
                ElementFx.Build("Flame", root.transform, Vector3.zero, flame);
                break;
            }
            case ElementKind.Poison:
            {
                ElementFx.Recipe drips = r;
                drips.rate = 7f;
                drips.life = new Vector2(0.7f, 1.1f);
                drips.speed = Vector2.zero;
                drips.size = new Vector2(0.03f, 0.05f);
                drips.colorA = ElementFx.WithAlpha(e.accentColor, 0.95f);
                drips.colorB = ElementFx.WithAlpha(e.color, 0.95f);
                drips.gravity = 1.2f;
                drips.alphaBlend = true;
                drips.fadeIn = 0.05f;
                ElementFx.Build("Drips", root.transform, Vector3.zero, drips);

                ElementFx.Recipe ooze = r;
                ooze.rate = 16f;
                ooze.local = true;
                ooze.life = new Vector2(0.3f, 0.5f);
                ooze.speed = Vector2.zero;
                ooze.size = new Vector2(0.06f, 0.12f);
                ooze.colorA = ElementFx.WithAlpha(e.color, 0.4f);
                ooze.colorB = ElementFx.WithAlpha(e.accentColor, 0.3f);
                ElementFx.Build("Ooze", root.transform, Vector3.zero, ooze);
                break;
            }
            case ElementKind.Grass:
            {
                // 草（2026-11-16）: 武器から小さな葉がひらひら落ちる
                ElementFx.Recipe leaves = r;
                leaves.rate = 9f;
                leaves.life = new Vector2(0.8f, 1.3f);
                leaves.speed = new Vector2(0f, 0.15f);
                leaves.size = new Vector2(0.03f, 0.06f);
                leaves.colorA = ElementFx.WithAlpha(e.accentColor, 0.95f);
                leaves.colorB = ElementFx.WithAlpha(e.color, 0.95f);
                leaves.gravity = 0.25f;
                leaves.noise = 0.5f;
                leaves.randomRotation = true;
                leaves.alphaBlend = true;
                leaves.fadeIn = 0.05f;
                ElementFx.Build("GrassLeaves", root.transform, Vector3.zero, leaves);
                break;
            }
            default:
            {
                ElementFx.Recipe mist = r;
                mist.rate = 18f;
                mist.life = new Vector2(0.7f, 1.1f);
                mist.speed = Vector2.zero;
                mist.size = new Vector2(0.1f, 0.2f);
                mist.colorA = new Color(0.9f, 0.97f, 1f, 0.28f);
                mist.colorB = ElementFx.WithAlpha(e.color, 0.2f);
                mist.alphaBlend = true;
                mist.drift = new Vector3(0f, -0.25f, 0f);
                mist.sizeEnd = 1.8f;
                ElementFx.Build("ColdMist", root.transform, Vector3.zero, mist);

                ElementFx.Recipe frost = r;
                frost.rate = 14f;
                frost.local = true;
                frost.life = new Vector2(0.2f, 0.4f);
                frost.speed = Vector2.zero;
                frost.size = new Vector2(0.02f, 0.045f);
                frost.colorA = Color.white;
                frost.colorB = e.accentColor;
                ElementFx.Build("Glints", root.transform, Vector3.zero, frost);
                break;
            }
        }

        var fx = new Fx { Root = root };
        fx.Capture();
        return fx;
    }

    static Vector3 RandomInBox(Bounds b, int longAxis)
    {
        Vector3 p = b.center;
        Vector3 ext = b.extents;
        for (int a = 0; a < 3; a++)
        {
            float k = a == longAxis ? 0.9f : 0.25f;
            p[a] += Random.Range(-ext[a], ext[a]) * k;
        }
        return p;
    }

    // ── 体 ─────────────────────────────────────────────

    Fx BuildBody(ElementKind kind)
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(kind);
        var root = new GameObject("ElementBody_" + kind);
        root.transform.SetParent(transform, false);

        Transform chest = _chest != null ? _chest : transform;
        Transform head = _head != null ? _head : chest;
        Transform hips = _hips != null ? _hips : transform;

        switch (kind)
        {
            case ElementKind.Thunder:
            {
                ElementFx.Recipe sparks = ElementFx.Defaults;
                sparks.rate = 14f;
                sparks.life = new Vector2(0.06f, 0.14f);
                sparks.speed = new Vector2(1.5f, 3.5f);
                sparks.size = new Vector2(0.02f, 0.045f);
                sparks.colorA = e.accentColor;
                sparks.colorB = e.glowColor;
                sparks.stretch = true;
                sparks.stretchScale = 0.03f;
                sparks.radius = 0.28f;
                sparks.fadeIn = 0.01f;
                Attach(ElementFx.Build("Sparks", root.transform, Vector3.zero, sparks), chest);

                var bolts = root.AddComponent<ElementBoltFlicker>();
                bolts.color = new Color(e.accentColor.r, e.accentColor.g, e.accentColor.b, 1f);
                bolts.interval = new Vector2(0.35f, 1.1f);
                bolts.flashSeconds = 0.08f;
                bolts.width = 0.02f;
                bolts.jitter = 0.18f;
                bolts.lightningStyle = true;
                Transform[] anchors = { chest, head, _shoulderL, _shoulderR, hips };
                bolts.Sampler = (out Vector3 a, out Vector3 b) => SampleAnchorPair(anchors, 0.12f, out a, out b);
                break;
            }
            case ElementKind.Fire:
            {
                ElementFx.Recipe embers = ElementFx.Defaults;
                embers.rate = 16f;
                embers.life = new Vector2(0.8f, 1.4f);
                embers.speed = new Vector2(0.05f, 0.25f);
                embers.size = new Vector2(0.02f, 0.045f);
                embers.colorA = e.color;
                embers.colorB = e.accentColor;
                embers.drift = new Vector3(0f, 0.9f, 0f);
                embers.noise = 0.35f;
                embers.radius = 0.22f;
                AttachShoulders(root.transform, embers, "Embers");

                ElementFx.Recipe wisps = ElementFx.Defaults;
                wisps.rate = 9f;
                wisps.life = new Vector2(0.3f, 0.5f);
                wisps.speed = new Vector2(0f, 0.1f);
                wisps.size = new Vector2(0.12f, 0.22f);
                wisps.colorA = ElementFx.WithAlpha(e.color, 0.35f);
                wisps.colorB = ElementFx.WithAlpha(e.accentColor, 0.25f);
                wisps.drift = new Vector3(0f, 0.7f, 0f);
                wisps.sizeEnd = 0.3f;
                wisps.radius = 0.15f;
                AttachShoulders(root.transform, wisps, "Wisps");

                ElementFx.Recipe haze = ElementFx.Defaults;
                haze.rate = 4f;
                haze.life = new Vector2(0.8f, 1.2f);
                haze.speed = new Vector2(0f, 0.05f);
                haze.size = new Vector2(0.5f, 0.8f);
                haze.colorA = ElementFx.WithAlpha(e.color, 0.08f);
                haze.colorB = ElementFx.WithAlpha(e.accentColor, 0.06f);
                haze.shape = ParticleSystemShapeType.Circle;
                haze.radius = 0.35f;
                haze.drift = new Vector3(0f, 0.3f, 0f);
                haze.sizeEnd = 1.4f;
                Attach(ElementFx.Build("Haze", root.transform, Vector3.zero, haze), transform, Vector3.up * 0.05f);
                break;
            }
            case ElementKind.Poison:
            {
                ElementFx.Recipe drips = ElementFx.Defaults;
                drips.rate = 6f;
                drips.life = new Vector2(0.8f, 1.2f);
                drips.speed = Vector2.zero;
                drips.size = new Vector2(0.035f, 0.06f);
                drips.colorA = ElementFx.WithAlpha(e.accentColor, 0.95f);
                drips.colorB = ElementFx.WithAlpha(e.color, 0.95f);
                drips.gravity = 1.1f;
                drips.alphaBlend = true;
                drips.radius = 0.25f;
                drips.fadeIn = 0.05f;
                Attach(ElementFx.Build("Drips", root.transform, Vector3.zero, drips), chest);

                ElementFx.Recipe mist = ElementFx.Defaults;
                mist.rate = 5f;
                mist.life = new Vector2(1.5f, 2.2f);
                mist.speed = new Vector2(0.05f, 0.15f);
                mist.size = new Vector2(0.45f, 0.75f);
                mist.colorA = ElementFx.WithAlpha(e.color, 0.18f);
                mist.colorB = ElementFx.WithAlpha(e.accentColor * 0.7f, 0.12f);
                mist.alphaBlend = true;
                mist.shape = ParticleSystemShapeType.Circle;
                mist.radius = 0.4f;
                mist.sizeEnd = 1.6f;
                Attach(ElementFx.Build("Mist", root.transform, Vector3.zero, mist), transform, Vector3.up * 0.05f);

                ElementFx.Recipe bubbles = ElementFx.Defaults;
                bubbles.rate = 6f;
                bubbles.life = new Vector2(0.4f, 0.7f);
                bubbles.speed = new Vector2(0f, 0.1f);
                bubbles.size = new Vector2(0.03f, 0.06f);
                bubbles.colorA = ElementFx.WithAlpha(e.accentColor, 0.7f);
                bubbles.colorB = ElementFx.WithAlpha(e.color, 0.7f);
                bubbles.drift = new Vector3(0f, 0.35f, 0f);
                bubbles.radius = 0.22f;
                bubbles.sizeEnd = 1.5f;
                Attach(ElementFx.Build("Bubbles", root.transform, Vector3.zero, bubbles), chest);
                break;
            }
            case ElementKind.Grass:
            {
                // 草（2026-11-16）: 胸のまわりを葉が舞い、足もとに緑の光の粒
                ElementFx.Recipe leaves = ElementFx.Defaults;
                leaves.rate = 7f;
                leaves.life = new Vector2(1.2f, 1.8f);
                leaves.speed = new Vector2(0.05f, 0.2f);
                leaves.size = new Vector2(0.04f, 0.07f);
                leaves.colorA = ElementFx.WithAlpha(e.accentColor, 0.95f);
                leaves.colorB = ElementFx.WithAlpha(e.color, 0.95f);
                leaves.gravity = 0.12f;
                leaves.noise = 0.6f;
                leaves.randomRotation = true;
                leaves.alphaBlend = true;
                leaves.radius = 0.35f;
                leaves.fadeIn = 0.1f;
                Attach(ElementFx.Build("GrassLeaves", root.transform, Vector3.zero, leaves), chest);

                ElementFx.Recipe motes = ElementFx.Defaults;
                motes.rate = 10f;
                motes.life = new Vector2(0.8f, 1.3f);
                motes.speed = new Vector2(0.05f, 0.2f);
                motes.size = new Vector2(0.025f, 0.05f);
                motes.colorA = ElementFx.WithAlpha(new Color(0.9f, 1f, 0.7f), 0.9f);
                motes.colorB = ElementFx.WithAlpha(e.glowColor, 0.9f);
                motes.drift = new Vector3(0f, 0.5f, 0f);
                motes.shape = ParticleSystemShapeType.Circle;
                motes.radius = 0.45f;
                Attach(ElementFx.Build("GrassMotes", root.transform, Vector3.zero, motes), transform, Vector3.up * 0.05f);
                break;
            }
            default:
            {
                ElementFx.Recipe breath = ElementFx.Defaults;
                breath.rate = 0f;
                breath.burstInterval = 2.2f;
                breath.burstCount = 6;
                breath.life = new Vector2(0.7f, 1f);
                breath.speed = new Vector2(0.4f, 0.8f);
                breath.size = new Vector2(0.08f, 0.14f);
                breath.colorA = new Color(0.95f, 0.98f, 1f, 0.35f);
                breath.colorB = new Color(0.85f, 0.95f, 1f, 0.25f);
                breath.alphaBlend = true;
                breath.shape = ParticleSystemShapeType.Cone;
                breath.radius = 0.02f;
                breath.sizeEnd = 3f;
                ParticleSystem b = ElementFx.Build("Breath", root.transform, Vector3.zero, breath);
                var shape = b.shape;
                shape.angle = 18f;
                Attach(b, head, Vector3.zero, faceForward: true);

                ElementFx.Recipe cold = ElementFx.Defaults;
                cold.rate = 8f;
                cold.life = new Vector2(0.8f, 1.3f);
                cold.speed = Vector2.zero;
                cold.size = new Vector2(0.18f, 0.32f);
                cold.colorA = new Color(0.88f, 0.96f, 1f, 0.2f);
                cold.colorB = ElementFx.WithAlpha(e.color, 0.14f);
                cold.alphaBlend = true;
                cold.drift = new Vector3(0f, -0.35f, 0f);
                cold.radius = 0.25f;
                cold.sizeEnd = 1.7f;
                Attach(ElementFx.Build("ColdAir", root.transform, Vector3.zero, cold), chest);

                ElementFx.Recipe glints = ElementFx.Defaults;
                glints.rate = 7f;
                glints.local = true;
                glints.life = new Vector2(0.2f, 0.4f);
                glints.speed = Vector2.zero;
                glints.size = new Vector2(0.02f, 0.04f);
                glints.colorA = Color.white;
                glints.colorB = e.accentColor;
                glints.radius = 0.12f;
                AttachShoulders(root.transform, glints, "Glints");
                break;
            }
        }

        var fx = new Fx { Root = root };
        fx.Capture();
        return fx;
    }

    void AttachShoulders(Transform root, in ElementFx.Recipe r, string name)
    {
        Transform l = _shoulderL != null ? _shoulderL : _chest;
        Transform rt = _shoulderR != null ? _shoulderR : _chest;
        if (l != null)
            Attach(ElementFx.Build(name + "_L", root, Vector3.zero, r), l);
        if (rt != null && rt != l)
            Attach(ElementFx.Build(name + "_R", root, Vector3.zero, r), rt);
        if (l == null && rt == null)
            Attach(ElementFx.Build(name, root, Vector3.zero, r), transform, Vector3.up * 1.2f);
    }

    /// <summary>
    /// 粒を骨に追従させる。親子付けはしない ―― 付け替えると「この属性の粒」を root からまとめて止められなくなる。
    /// </summary>
    static void Attach(ParticleSystem ps, Transform bone, Vector3 offset = default, bool faceForward = false)
    {
        if (ps == null || bone == null)
            return;
        var follow = ps.gameObject.AddComponent<ElementFollow>();
        follow.target = bone;
        follow.offset = offset;
        follow.faceForward = faceForward;
        follow.Snap();
    }

    static bool SampleAnchorPair(Transform[] anchors, float jitter, out Vector3 a, out Vector3 b)
    {
        a = b = default;
        int n = anchors.Length;
        int ia = Random.Range(0, n);
        int ib = (ia + 1 + Random.Range(0, n - 1)) % n;
        if (anchors[ia] == null || anchors[ib] == null || anchors[ia] == anchors[ib])
            return false;
        a = anchors[ia].position + Random.insideUnitSphere * jitter;
        b = anchors[ib].position + Random.insideUnitSphere * jitter;
        return true;
    }

    void KillFx(ref Fx fx, float delay)
    {
        if (fx == null)
            return;
        if (fx.Root != null)
        {
            if (delay <= 0f)
            {
                foreach (ParticleSystem ps in fx.Root.GetComponentsInChildren<ParticleSystem>(true))
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            ElementFx.StopAndDestroy(fx.Root, delay);
        }
        fx = null;
    }
}
