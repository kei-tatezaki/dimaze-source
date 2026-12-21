using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 属性の剣筋。武器に属性が乗っている間、剣筋（<see cref="SlashArcEffect"/>）の弧に沿って属性の演出を足す。
/// <para>
/// ・雷: 電光石火の稲妻（<see cref="ElementLightning"/>）が弧をなぞって走る。先端で火花、振り終わりに残光の稲妻<br/>
/// ・炎: ファイアボールの炎・火の粉・煙（CFXR の粒をそのまま複製）が弧から噴き出す<br/>
/// ・毒: しぶきが弧から振り飛ばされ、紫の霧が残る<br/>
/// ・氷: 氷の粒が散り、白い冷気が垂れる<br/>
/// 剣筋の色も、いま乗っている属性の色にする（2 つ以上なら輪郭光と同じ順番で切り替わる）。
/// </para>
/// 剣筋の設定（SlashArcProfile）が無い武器では何も出ない（いまの対応武器 3 本は全部持っている）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(230)]   // 剣筋（220）が先頭を進めた後に読む
public sealed class ElementSlashFx : MonoBehaviour
{
    sealed class Track
    {
        public SlashArcEffect Fx;
        public float PrevHead;
        public float LastBoltT;
        public bool ReleaseDone;
        public ElementMask Mask;
        // 形のある帯（氷 = 凍って残る板、炎 = 燃える帯、毒 = 垂れる毒液の帯）
        public ElementSolidTrail Ice, Fire, Poison;
        public float LastSolidT;
    }

    public static ElementSlashFx Instance { get; private set; }

    SimpleSwordAttack _sword;
    WeaponSlashArcDriver _driver;
    PlayerElementVisuals _visuals;
    readonly List<Track> _tracks = new List<Track>();

    // 炎（ファイアボールの粒の複製）
    GameObject _fireRoot;
    ParticleSystem _fireFlame, _fireStreak, _fireEmber, _fireSmoke, _fireCore, _fireSheet;
    static readonly Color FlameTint = new Color(1f, 0.55f, 0.18f, 1f);
    // 資料（炎の呼吸の再現）: 塗りの上にアニメ調の暗い輪郭。粒の帯の外側に、暗い紅の縁を敷く
    static readonly Color FlameRim = new Color(0.28f, 0.02f, 0.02f, 0.6f);
    ParticleSystem _fireRim, _fireGlow;
    Material _fireSheetMat;
    // 毒・氷
    ParticleSystem _poisonDrop, _poisonMist, _poisonGlow, _iceGlint, _iceMist, _iceShard;

    // 氷: 剣筋の跡がその場で固い氷の板になって残り、少しして割れて塊で下へ落ちる（2026-10-11 太郎）
    const float SolidRibStep = 0.025f;
    static readonly bool FireSolidBand = false;   // 炎の形のある帯（2026-10-12 写実寄りで止めた）   // 形のある帯の骨の間隔（弧の進み）
    Material _fireBodyMat, _poisonBodyMat;

    // ── 自然の色（2026-10-11 太郎「一色すぎる。自然界にある見た目に」）──────────
    // 炎: 実際の炎は燃えている物に近いほど白→黄→橙→赤と上へ温度が下がり、根元には青が出る。煤で黄に光り、冷えた先は赤黒い煙になる
    static readonly Color FireWhite = new Color(1f, 0.9f, 0.72f);
    static readonly Color FireYellow = new Color(1f, 0.7f, 0.24f);   // 黄は青い背景に重ねると緑に濁るので橙寄り
    static readonly Color FireOrange = new Color(1f, 0.45f, 0.1f);
    static readonly Color FireRed = new Color(0.95f, 0.24f, 0.05f);
    static readonly Color FireCrimson = new Color(0.62f, 0.07f, 0.04f);
    static readonly Color FireBlue = new Color(0.3f, 0.5f, 1f);
    // 雷: 芯は白（高温のプラズマで全部の色が出て目には白）、周りの光は青〜紫。善逸の金はそのまま主役に残す
    static readonly Color BoltBlue = new Color(0.28f, 0.42f, 1f, 0.95f);
    static readonly Color BoltViolet = new Color(0.58f, 0.18f, 1f, 0.9f);
    static readonly Color BoltPale = new Color(0.55f, 0.75f, 1f, 0.9f);
    static readonly Color BoltCoreWhite = new Color(0.96f, 0.98f, 1f, 1f);
    // 毒: 毒を持つ生き物（ヤドクガエル・毒キノコ）の警告色。黄緑・緑・紫・黒ずんだ赤紫が混ざる
    static readonly Color[] PoisonDrops =
    {
        new Color(0.78f, 0.94f, 1f), new Color(0.35f, 0.65f, 1f), new Color(0.2f, 0.45f, 0.95f),
        new Color(0.55f, 0.85f, 1f), new Color(0.1f, 0.25f, 0.6f), new Color(0.88f, 0.97f, 1f),
    };
    // 氷: 霜は白、薄い氷は水色、厚い氷（氷河）は青、割れ目は青緑、影は薄紫
    static readonly Color[] IceGlints =
    {
        Color.white, new Color(0.78f, 0.97f, 1f), new Color(0.38f, 0.66f, 1f),
        new Color(0.3f, 0.86f, 0.85f), new Color(0.78f, 0.76f, 1f),
    };

    /// <summary>heat = 1 が最も熱い（白）、0 が冷えた先（赤黒）。</summary>
    static Color FireColor(float heat)
    {
        heat = Mathf.Clamp01(heat);
        if (heat > 0.8f) return Color.Lerp(FireYellow, FireWhite, (heat - 0.8f) / 0.2f);
        if (heat > 0.55f) return Color.Lerp(FireOrange, FireYellow, (heat - 0.55f) / 0.25f);
        if (heat > 0.3f) return Color.Lerp(FireRed, FireOrange, (heat - 0.3f) / 0.25f);
        return Color.Lerp(FireCrimson, FireRed, heat / 0.3f);
    }

    static Color Pick(Color[] pal) => pal[Random.Range(0, pal.Length)];

    /// <summary>剣筋の帯の奥の色（縁の色と分けて、帯の中で色が移り変わるようにする）。</summary>
    static Color BodyColorOf(ElementKind k)
    {
        switch (k)
        {
            case ElementKind.Fire: return new Color(0.85f, 0.12f, 0.04f);
            case ElementKind.Thunder: return new Color(0.32f, 0.36f, 0.95f);   // 写実: 青紫の光
            case ElementKind.Poison: return new Color(0.12f, 0.3f, 0.7f);    // 2026-10-22 毒→水: 深い青
            case ElementKind.Grass: return new Color(0.15f, 0.55f, 0.12f);   // 草（2026-11-16）
            default: return new Color(0.14f, 0.34f, 0.95f);
        }
    }

    /// <summary>剣筋の帯の縁の色。</summary>
    static Color EdgeColorOf(ElementKind k)
    {
        switch (k)
        {
            case ElementKind.Fire: return new Color(1f, 0.58f, 0.12f);
            case ElementKind.Thunder: return new Color(0.85f, 0.9f, 1f);       // 写実: 白い芯
            case ElementKind.Poison: return new Color(0.55f, 0.85f, 1f);   // 2026-10-22 毒→水: 水しぶきの水色
            case ElementKind.Grass: return new Color(0.7f, 1f, 0.45f);     // 草（2026-11-16）
            default: return new Color(0.6f, 0.95f, 1f);
        }
    }

    void Awake()
    {
        Instance = this;
        _sword = GetComponentInChildren<SimpleSwordAttack>(true);
        _visuals = GetComponent<PlayerElementVisuals>();
        // 見やすさ C: エフェクトに隠れたプレイヤーの輪郭
        if (GetComponent<PlayerEffectSilhouette>() == null)
            gameObject.AddComponent<PlayerEffectSilhouette>();
    }

    void OnDestroy()
    {
        foreach (Track tr in _tracks)
            SealSolids(tr);
        if (_fireBodyMat != null) Destroy(_fireBodyMat);
        if (_poisonBodyMat != null) Destroy(_poisonBodyMat);
        if (_iceBodyMat != null) Destroy(_iceBodyMat);
        if (Instance == this) Instance = null;
        if (_driver != null) { _driver.Spawned -= OnSpawned; _driver.TintOverride = null; }
        if (_driver != null) _driver.BodyTintOverride = null;
        if (_fireSheetMat != null) Destroy(_fireSheetMat);
        foreach (Object o in new Object[] { _fireRoot, Root(_poisonDrop), Root(_poisonMist), Root(_poisonGlow), Root(_iceGlint), Root(_iceMist), Root(_iceShard) })
            if (o != null) Destroy(o);
    }

    static GameObject Root(ParticleSystem ps) => ps != null ? ps.gameObject : null;

    void Update()
    {
        if (_driver == null && _sword != null)
        {
            _driver = _sword.GetComponent<WeaponSlashArcDriver>();
            if (_driver != null)
            {
                _driver.Spawned += OnSpawned;
                _driver.TintOverride = ResolveTint;
                _driver.BodyTintOverride = ResolveBody;
            }
        }
    }

    ElementMask CurrentMask() =>
        ElementWeaponEnchant.ResolveActiveMask(transform, _sword != null ? _sword.EquippedWeaponData : null);

    ElementKind? ResolveKind()
    {
        ElementMask mask = CurrentMask();
        if (mask == ElementMask.None)
            return null;
        return _visuals != null && mask.Has(_visuals.CurrentGlowElement) ? _visuals.CurrentGlowElement : FirstOf(mask);
    }

    Color? ResolveTint()
    {
        ElementKind? k = ResolveKind();
        return k.HasValue ? EdgeColorOf(k.Value) : (Color?)null;
    }

    Color? ResolveBody()
    {
        ElementKind? k = ResolveKind();
        return k.HasValue ? BodyColorOf(k.Value) : (Color?)null;
    }

    static ElementKind FirstOf(ElementMask mask)
    {
        foreach (ElementKind k in ElementKinds.All)
            if (mask.Has(k)) return k;
        return ElementKind.Thunder;
    }

    void OnSpawned(SlashArcEffect fx, SlashArcProfile.Stroke stroke)
    {
        ElementMask mask = CurrentMask();
        if (mask == ElementMask.None || fx == null)
            return;
        _tracks.Add(new Track { Fx = fx, Mask = mask });
    }

    void LateUpdate()
    {
        for (int i = _tracks.Count - 1; i >= 0; i--)
        {
            Track tr = _tracks[i];
            if (tr.Fx == null || !tr.Fx.IsPlaying)
            {
                SealSolids(tr);
                _tracks.RemoveAt(i);
                continue;
            }

            float head = tr.Fx.Head;
            if (head > tr.PrevHead + 0.001f)
            {
                EmitAlong(tr, tr.PrevHead, head);
                tr.PrevHead = head;
            }

            if (!tr.ReleaseDone && tr.Fx.IsReleased && head > 0.6f)
            {
                tr.ReleaseDone = true;
                OnRelease(tr);
            }
        }
    }

    // ── 弧に沿って出す ─────────────────────────────────
    // 演出は切っ先だけでなく刀身全体（つかの少し先〜切っ先）に出す（太く見せる。2026-10-11 太郎）。

    /// <summary>刀身の帯の中の半径（割合）。u = 0 がつか側、1 が切っ先。</summary>
    /// 見やすさ B（2026-10-12）: 出し始めを刀身の途中にずらせる（<see cref="ElementCatalog.bladeStart"/>）。キャラの近くを空ける
    static float BladeLane(SlashArcEffect fx, float u)
    {
        float hilt = Mathf.Min(0.95f, fx.InnerRatio + 0.06f);
        float start = Mathf.Lerp(hilt, 1f, ElementCatalog.Instance.bladeStart);
        return Mathf.Lerp(start, 1.02f, Mathf.Clamp01(u));
    }

    /// <summary>属性の演出が最後に出た時刻＋余韻。プレイヤーの輪郭（見やすさ C）はこの間だけ出す。</summary>
    public static float EffectsActiveUntil { get; private set; } = -1f;

    void EmitAlong(Track tr, float from, float to)
    {
        float dh = to - from;
        SlashArcEffect fx = tr.Fx;
        EffectsActiveUntil = Time.time + 1.2f;
        EnsureSolids(tr);

        if (tr.Mask.Has(ElementKind.Thunder))
        {
            // 弧をなぞる稲妻: 先頭が 0.1 進むごとに 1 本。外縁の少し外を走らせる（帯に埋もれないように）
            while (to - tr.LastBoltT >= 0.1f)
            {
                float t0 = tr.LastBoltT, t1 = Mathf.Min(1f, tr.LastBoltT + 0.1f);
                // 切っ先・刀身の中ほど・つか側の 3 本の筋。太い帯の中を雷が埋める
                // 切っ先は善逸の金が主役。ときどき青白い稲妻に入れ替えて、金一色にしない
                if (Random.value < 0.35f)
                    SpawnRealBolt(fx.ArcWorldPoint(t0, 1.03f), fx.ArcWorldPoint(t1 + 0.07f, 1.03f), 0.13f, 0.26f, 0.06f, 1);
                else
                    SpawnRealBolt(fx.ArcWorldPoint(t0, 1.03f), fx.ArcWorldPoint(t1 + 0.07f, 1.03f), 0.13f, 0.26f, 0.06f, Random.value < 0.35f ? 1 : 0);
                // 中ほどは自然の雷の色: 白い芯に青白い光。金の帯の中に青が混ざって単色に見えない
                float mid = BladeLane(fx, Random.Range(0.4f, 0.65f));
                SpawnRealBolt(fx.ArcWorldPoint(t0, mid), fx.ArcWorldPoint(t1 + 0.06f, mid), 0.1f, 0.24f, 0.07f, 0);
                // つか側は黒い雷・紫の雷・金の雷をかわるがわる
                float hilt = BladeLane(fx, Random.Range(0f, 0.2f));
                float r = Random.value;
                if (r < 0.35f)
                    SpawnRealBolt(fx.ArcWorldPoint(t0, hilt), fx.ArcWorldPoint(t1, hilt), 0.07f, 0.22f, 0.06f, 0);
                else if (r < 0.7f)
                    SpawnRealBolt(fx.ArcWorldPoint(t0, hilt), fx.ArcWorldPoint(t1, hilt), 0.07f, 0.22f, 0.06f, 0);
                else
                    SpawnRealBolt(fx.ArcWorldPoint(t0, hilt), fx.ArcWorldPoint(t1, hilt), 0.07f, 0.22f, 0.06f, 0);
                // 刀身を横切る稲妻（つか側 → 切っ先）。帯の幅を見せる。青白〜金
                if (Random.value < 0.6f)
                {
                    float tc = Mathf.Lerp(t0, t1, Random.value);
                    if (Random.value < 0.5f)
                        SpawnRealBolt(fx.ArcWorldPoint(tc, BladeLane(fx, 0f)), fx.ArcWorldPoint(tc + 0.03f, 1.06f), 0.08f, 0.2f, 0.08f, 0);
                    else
                        SpawnRealBolt(fx.ArcWorldPoint(tc, BladeLane(fx, 0f)), fx.ArcWorldPoint(tc + 0.03f, 1.06f), 0.08f, 0.2f, 0.08f, 0);
                }
                tr.LastBoltT = t1;
            }
            if (Random.value < Mathf.Clamp01(dh * 6f))
            {
                ElementLightning.SpawnSparks(fx.ArcWorldPoint(to, 1f), 4, false, 0.45f, BoltPale);
                ElementLightning.SpawnSparks(fx.ArcWorldPoint(to, BladeLane(fx, Random.value)), 3, false, 0.4f, BoltBlue);
            }
        }

        if (tr.Mask.Has(ElementKind.Fire))
        {
            EnsureFire();
            EmitFireAlong(fx, from, to, Mathf.CeilToInt(dh * 42f), Mathf.CeilToInt(dh * 16f), Mathf.CeilToInt(dh * 34f), Random.value < dh * 4f ? 1 : 0);
        }

        if (tr.Mask.Has(ElementKind.Poison))
        {
            EnsurePoison();
            Color a = ElementCatalog.Instance.Get(ElementKind.Poison).accentColor, b = ElementCatalog.Instance.Get(ElementKind.Poison).color;
            int drops = Mathf.CeilToInt(dh * 60f);
            for (int i = 0; i < drops; i++)
            {
                float t = Mathf.Lerp(from, to, Random.value);
                Emit(_poisonDrop, fx.ArcWorldPoint(t, BladeLane(fx, Random.value)),
                    fx.ArcWorldOutward(t) * Random.Range(1.2f, 3f) - fx.ArcWorldTangent(t) * Random.Range(0.3f, 1.2f) + Vector3.up * Random.Range(0.5f, 1.5f),
                    Random.Range(0.04f, 0.09f), Random.Range(0.6f, 1f), Color.Lerp(Pick(PoisonDrops), Random.value < 0.5f ? a : b, Random.Range(0f, 0.3f)));
            }
            // 毒の燐光: 弱く光る黄緑の点（毒キノコの発光のような）
            int glow = Mathf.CeilToInt(dh * 14f);
            for (int i = 0; i < glow; i++)
            {
                float t = Mathf.Lerp(from, to, Random.value);
                Emit(_poisonGlow, fx.ArcWorldPoint(t, BladeLane(fx, Random.value)), fx.ArcWorldOutward(t) * Random.Range(0.2f, 0.7f) + Vector3.up * Random.Range(0.1f, 0.5f),
                    Random.Range(0.06f, 0.14f), Random.Range(0.35f, 0.7f), Random.value < 0.7f ? new Color(0.6f, 1f, 0.2f) : new Color(0.85f, 0.4f, 1f));
            }
            int mist = Mathf.CeilToInt(dh * 18f);
            for (int i = 0; i < mist; i++)
            {
                float t = Mathf.Lerp(from, to, Random.value);
                Emit(_poisonMist, fx.ArcWorldPoint(t, BladeLane(fx, Random.value)), Vector3.up * 0.15f + fx.ArcWorldOutward(t) * 0.2f,
                    Random.Range(0.55f, 0.9f), Random.Range(0.9f, 1.4f), PoisonMistColor());
            }
        }

        if (tr.Mask.Has(ElementKind.Ice))
        {
            EnsureIce();
            Color c = ElementCatalog.Instance.Get(ElementKind.Ice).color;
            // 凍って残る氷: 刀身が通った帯を厚みのある 1 枚の氷の板にしてその場に残す。刀が先に通った所から順に割れて塊で落ちる
            // （板は EnsureSolids が作る）

            int glints = Mathf.CeilToInt(dh * 20f);
            for (int i = 0; i < glints; i++)
            {
                float t = Mathf.Lerp(from, to, Random.value);
                Emit(_iceGlint, fx.ArcWorldPoint(t, BladeLane(fx, Random.value)),
                    fx.ArcWorldOutward(t) * Random.Range(0.6f, 2.2f) - fx.ArcWorldTangent(t) * Random.Range(0.2f, 0.8f) + Random.insideUnitSphere * 0.3f,
                    Random.Range(0.025f, 0.065f), Random.Range(0.35f, 0.8f), Color.Lerp(Pick(IceGlints), c, Random.value * 0.2f));
            }
            // 凍った剣筋にまとわりつく薄い霜のもや（小さめ・ほぼ止まる）。少しずつ下へ垂れる
            int mist = Mathf.CeilToInt(dh * 16f);
            for (int i = 0; i < mist; i++)
            {
                float t = Mathf.Lerp(from, to, Random.value);
                Emit(_iceMist, fx.ArcWorldPoint(t, BladeLane(fx, Random.value)), Vector3.down * 0.12f,
                    Random.Range(0.22f, 0.38f), Random.Range(0.8f, 1.3f), IceMistColor());
            }
        }
    }

    /// <summary>
    /// 写実の稲妻（2026-10-12）: 芯は白、光は青〜青紫（約 5 万度のプラズマ。目には白く、光は青寄り）。
    /// 形はコマ打ちで描き直さず、ごく短く光って消える（稲妻の中で 1 度光り直すことがある）。
    /// </summary>
    static void SpawnRealBolt(Vector3 a, Vector3 b, float width, float life, float jitter, int branches)
    {
        Color glow = Color.Lerp(new Color(0.32f, 0.45f, 1f, 1f), new Color(0.5f, 0.3f, 1f, 0.95f), Random.value * 0.6f);
        ElementLightning.SpawnBoltTinted(a, b, width * 0.8f, life * 0.6f, jitter, glow, new Color(0.97f, 0.98f, 1f, 1f), branches, 0f);
    }

    // ── 形のある帯 ─────────────────────────────────────

    static readonly ElementSolidTrail.Style IceStyle = new ElementSolidTrail.Style
    {
        Hold = 0.45f, End = ElementSolidTrail.EndMode.Shatter, Thickness = 0.07f, OuterRatio = 0.3f, GrowTime = 0.05f,
        SpikeChance = 0.35f, SpikeLength = new Vector2(0.08f, 0.22f),
        Inner = new Color(0.62f, 0.86f, 1f, 0.78f), Outer = new Color(0.86f, 0.97f, 1f, 0.62f), SpikeTip = new Color(1f, 1f, 1f, 0.9f),
    };

    // 炎: 刀身に張り付く燃える帯。つか側は白熱〜黄、切っ先側は橙〜赤。縁から炎の舌がコマ打ちでゆらぐ。
    // 少し残ってから、上へ流れながら細く薄くなって燃え尽きる
    static readonly ElementSolidTrail.Style FireStyle = new ElementSolidTrail.Style
    {
        Hold = 0.14f, End = ElementSolidTrail.EndMode.Melt, EndTime = 0.32f, EndDrift = new Vector3(0f, 0.7f, 0f),
        Thickness = 0.05f, OuterRatio = 0.25f, GrowTime = 0.04f,
        SpikeChance = 0.6f, SpikeLength = new Vector2(0.15f, 0.42f), SpikeDir = Vector3.up, BoilFps = 12f,
        Inner = new Color(1f, 0.84f, 0.32f, 0.9f), Outer = new Color(0.96f, 0.3f, 0.05f, 0.85f), SpikeTip = new Color(0.55f, 0.05f, 0.02f, 0.55f),
    };

    // 毒: とろみのある毒液の帯。つか側は光る黄緑、切っ先側は濃い紫。縁から雫が垂れ下がり、
    // 少し残ってから下へ垂れ落ちながら細く薄くなる
    static readonly ElementSolidTrail.Style PoisonStyle = new ElementSolidTrail.Style
    {
        Hold = 0.3f, End = ElementSolidTrail.EndMode.Melt, EndTime = 0.55f, EndDrift = new Vector3(0f, -0.9f, 0f),
        Thickness = 0.06f, OuterRatio = 0.7f, GrowTime = 0.05f,
        SpikeChance = 0.5f, SpikeLength = new Vector2(0.1f, 0.35f), SpikeDir = Vector3.down,
        // 写実寄り（2026-10-12）: 蛍光色を抑え、濁った黄緑の毒液〜黒ずんだ紫に
        Inner = new Color(0.62f, 0.88f, 1f, 0.85f), Outer = new Color(0.15f, 0.4f, 0.85f, 0.9f), SpikeTip = new Color(0.08f, 0.2f, 0.5f, 0.95f),
    };

    void EnsureSolids(Track tr)
    {
        SlashArcEffect fx = tr.Fx;
        // 炎は形のある帯をやめた（2026-10-12 写実寄り: 本物の炎は板にならない。代わりに炎の粒を増やした）
        if (FireSolidBand && tr.Fire == null && tr.Mask.Has(ElementKind.Fire))
        {
            tr.Fire = ElementSolidTrail.Create("ElementFireTrail", FireBodyMaterial(), Scaled(FireStyle));
            tr.Fire.Broke = OnFireBurnOut;
        }
        if (tr.Poison == null && tr.Mask.Has(ElementKind.Poison))
        {
            tr.Poison = ElementSolidTrail.Create("ElementPoisonTrail", PoisonBodyMaterial(), Scaled(PoisonStyle));
            tr.Poison.Broke = OnPoisonDrip;
        }
        if (tr.Ice == null && tr.Mask.Has(ElementKind.Ice))
        {
            EnsureIce();
            tr.Ice = ElementSolidTrail.Create("ElementIceTrail", IceBodyMaterial(), Scaled(IceStyle));
            tr.Ice.Broke = OnIceBroke;
        }
        if (tr.Fire == null && tr.Poison == null && tr.Ice == null)
            return;
        while (tr.LastSolidT <= fx.Head)
        {
            float t = tr.LastSolidT;
            Vector3 inner = fx.ArcWorldPoint(t, BladeLane(fx, 0f));
            Vector3 n = Vector3.Cross(fx.ArcWorldTangent(t), fx.ArcWorldOutward(t));
            if (tr.Ice != null) tr.Ice.AddRib(inner, fx.ArcWorldPoint(t, BladeLane(fx, 1f) * Random.Range(0.96f, 1.05f)), n);
            if (tr.Fire != null) tr.Fire.AddRib(inner, fx.ArcWorldPoint(t, BladeLane(fx, 1f) * Random.Range(0.98f, 1.08f)), n);
            if (tr.Poison != null) tr.Poison.AddRib(inner, fx.ArcWorldPoint(t, BladeLane(fx, 1f) * Random.Range(0.97f, 1.03f)), n);
            tr.LastSolidT += SolidRibStep;
        }
    }

    /// <summary>見やすさ D: 残る時間と濃さを倍率で。</summary>
    static ElementSolidTrail.Style Scaled(ElementSolidTrail.Style st)
    {
        ElementCatalog cat = ElementCatalog.Instance;
        st.Hold *= cat.trailHoldScale;
        st.AlphaScale = cat.effectAlphaScale;
        return st;
    }

    // 氷の板: 結晶の材質（Lit）は頂点の色・透明度を使わず、体に重なる所を薄くできないので、頂点の色で塗る半透明にした。
    // 面ごとの明暗（ElementSolidTrail の Shade）で角の立った氷に見せる
    Material _iceBodyMat;
    Material IceBodyMaterial() => _iceBodyMat != null ? _iceBodyMat
        : (_iceBodyMat = VertexColorMaterial(ElementCatalog.Instance.particleAlpha, Color.white));

    static void SealSolids(Track tr)
    {
        if (tr.Ice != null) tr.Ice.Sealed = true;
        if (tr.Fire != null) tr.Fire.Sealed = true;
        if (tr.Poison != null) tr.Poison.Sealed = true;
    }

    /// <summary>頂点の色で塗る、白い粒の材質（加算 = 炎、半透明 = 毒）。</summary>
    static Material VertexColorMaterial(Material template, Color baseColor)
    {
        if (template == null) return null;
        var m = new Material(template) { hideFlags = HideFlags.DontSave };
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", Texture2D.whiteTexture);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
        m.SetInt("_Cull", 0);
        return m;
    }

    Material FireBodyMaterial() => _fireBodyMat != null ? _fireBodyMat
        // 加算だと重なりで真っ白に飛んだので、塗りの炎（半透明）にする。上にファイアボールのコマ送りの炎が加算で乗る
        : (_fireBodyMat = VertexColorMaterial(ElementCatalog.Instance.particleAlpha, Color.white));

    Material PoisonBodyMaterial() => _poisonBodyMat != null ? _poisonBodyMat
        : (_poisonBodyMat = VertexColorMaterial(ElementCatalog.Instance.particleAlpha, Color.white));

    /// <summary>炎の帯が燃え尽き始めた区間: そこから炎が上へ立ちのぼり、火の粉が散る。</summary>
    void OnFireBurnOut(Vector3 ai, Vector3 bi, Vector3 ao, Vector3 bo, Vector3 n)
    {
        if (_fireSheet == null && _fireFlame == null) return;
        float u = Random.value;
        Vector3 pos = Vector3.Lerp((ai + bi) * 0.5f, (ao + bo) * 0.5f, u);
        Emit(_fireSheet, pos, Vector3.up * Random.Range(0.6f, 1.1f), Random.Range(0.35f, 0.6f), Random.Range(0.25f, 0.4f), FireColor(1f - u * 0.8f));
        if (Random.value < 0.5f)
            Emit(_fireEmber, pos, Random.insideUnitSphere * 1.2f + Vector3.up * 1.5f, Random.Range(0.04f, 0.08f), Random.Range(0.4f, 0.8f), FireColor(Random.Range(0.4f, 1f)));
    }

    /// <summary>毒の帯が垂れ始めた区間: 雫が下へ落ちる。</summary>
    void OnPoisonDrip(Vector3 ai, Vector3 bi, Vector3 ao, Vector3 bo, Vector3 n)
    {
        if (_poisonDrop == null) return;
        for (int k = 0; k < 2; k++)
        {
            float u = Random.Range(0.3f, 1f);
            Vector3 pos = Vector3.Lerp(Vector3.Lerp(ai, bi, Random.value), Vector3.Lerp(ao, bo, Random.value), u);
            Emit(_poisonDrop, pos, Vector3.down * Random.Range(0.2f, 0.8f) + Random.insideUnitSphere * 0.2f,
                Random.Range(0.05f, 0.1f), Random.Range(0.6f, 0.9f), Random.value < 0.5f ? PoisonStyle.Outer : new Color(0.6f, 0.9f, 1f));
        }
    }

    void OnRelease(Track tr)
    {
        SlashArcEffect fx = tr.Fx;
        if (tr.Mask.Has(ElementKind.Thunder))
        {
            // 振り終わり: 太い主の稲妻が弧を一気になぞり（霹靂一閃の残光）、黒い雷が絡む。切っ先で閃光
            for (int i = 0; i < 3; i++)
            {
                float t0 = i / 3f, t1 = (i + 1) / 3f;
                SpawnRealBolt(fx.ArcWorldPoint(t0, 1.04f), fx.ArcWorldPoint(t1, 1.04f), 0.2f, 0.22f, 0.07f, 1);
                SpawnRealBolt(fx.ArcWorldPoint(t0, BladeLane(fx, 0.5f)), fx.ArcWorldPoint(t1, BladeLane(fx, 0.55f)), 0.14f, 0.24f, 0.08f, 1);
                SpawnRealBolt(fx.ArcWorldPoint(t0, 1.1f), fx.ArcWorldPoint(t1, 1.1f), 0.05f, 0.2f, 0.06f, 0);
                SpawnRealBolt(fx.ArcWorldPoint(t0, BladeLane(fx, 0.1f)), fx.ArcWorldPoint(t1, BladeLane(fx, 0.15f)), 0.08f, 0.26f, 0.08f, 0);
            }
            ElementLightning.SpawnStar(fx.ArcWorldPoint(1f, 1f), 1.6f, 0.1f);
        }
        if (tr.Mask.Has(ElementKind.Fire))
        {
            EnsureFire();
            EmitFireAlong(fx, 0.5f, 1f, 0, 0, 12, 2);
        }
    }

    // ── 炎（ファイアボールの粒を複製して使う） ──────────

    void EnsureFire()
    {
        if (_fireRoot != null)
            return;

        ElementCatalog cat = ElementCatalog.Instance;
        _fireRoot = new GameObject("ElementFireSlashEmitters");
        _fireRoot.SetActive(false);
        CloneEmitters(cat.fireVfxSource);
        CloneEmitters(cat.fireFlipbookSource);
        _fireRoot.SetActive(true);
        foreach (ParticleSystem ps in _fireRoot.GetComponentsInChildren<ParticleSystem>(true))
            ps.Play(false);

        if (_fireSheet != null)
        {
            // 2026-10-12 写実寄りに切り替え: コマ打ち（12 コマ/秒）をやめ、寿命に合わせてなめらかにコマを送る
            var sheet = _fireSheet.textureSheetAnimation;
            if (sheet.enabled)
            {
                sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
                sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.3f * sheet.numTilesX * sheet.numTilesY);
            }
            // 写実の炎は加算ではなく半透明で重ねる（加算だと暗い赤・橙が白く飛ぶ。realtimevfx.com）。
            // 黒体の色の流れ: 出た瞬間は白熱、昇りながら橙→赤→煤になって消える（粒の色＝温度に、寿命の明るさを掛ける）
            var col = _fireSheet.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 0.3f), new GradientColorKey(new Color(0.75f, 0.4f, 0.3f), 0.7f), new GradientColorKey(new Color(0.25f, 0.2f, 0.2f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.85f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            // 炎を縁より手前に描く（小さいほど手前）
            var sheetR = _fireSheet.GetComponent<ParticleSystemRenderer>();
            sheetR.sortingFudge = -20f;
            // ファイアボールの材質は色が赤橙に決め打ち（_BaseColor 1.3, 0.42, 0.1）で、粒の色を何にしても赤くなる。
            // 白い材質に差し替え、色は粒ごとに決める（白熱〜黄〜橙〜赤の温度の並びを出すため）
            if (sheetR.sharedMaterial != null && sheetR.sharedMaterial.HasProperty("_BaseColor"))
            {
                // 炎の絵（8×8 コマ、明るさがそのまま透明度）を、半透明の粒の材質に載せ替える
                Texture flameTex = sheetR.sharedMaterial.GetTexture("_BaseMap");
                _fireSheetMat = new Material(ElementCatalog.Instance.particleAlpha) { hideFlags = HideFlags.DontSave };
                if (flameTex != null) _fireSheetMat.SetTexture("_BaseMap", flameTex);
                _fireSheetMat.SetColor("_BaseColor", new Color(1.6f, 1.6f, 1.6f, 1f));
                sheetR.sharedMaterial = _fireSheetMat;
            }
        }

        ElementFx.Recipe rim = ElementFx.Defaults;
        rim.rate = 0f; rim.alphaBlend = true; rim.max = 400; rim.fadeIn = 0.05f; rim.fadeOut = 0.5f; rim.sizeEnd = 0.6f;
        _fireRim = ElementFx.Build("ElementFireSlashRim", _fireRoot.transform, Vector3.zero, rim);
        _fireRim.GetComponent<ParticleSystemRenderer>().sortingFudge = 20f;

        // 刀身に張り付く白熱の芯と、根元の青い炎（加算の柔らかい光）
        ElementFx.Recipe glow = ElementFx.Defaults;
        glow.rate = 0f; glow.max = 400; glow.fadeIn = 0.03f; glow.fadeOut = 0.6f; glow.sizeEnd = 0.5f;
        _fireGlow = ElementFx.Build("ElementFireSlashGlow", _fireRoot.transform, Vector3.zero, glow);
        _fireGlow.GetComponent<ParticleSystemRenderer>().sortingFudge = -40f;
    }

    /// <summary>
    /// ファイアボールの粒をそのまま複製して、こちらから 1 粒ずつ出せるようにする（材質・色の変化・コマ送りはそのまま）。
    /// 止めた親の下に作るので、CFXR の自動で消える部品は Awake で動かない（その前に消す）。
    /// </summary>
    void CloneEmitters(GameObject src)
    {
        if (src == null)
            return;
        GameObject clone = Instantiate(src, _fireRoot.transform);
        clone.transform.localPosition = Vector3.zero;
        clone.transform.localRotation = Quaternion.identity;
        clone.transform.localScale = Vector3.one;
        foreach (MonoBehaviour mb in clone.GetComponentsInChildren<MonoBehaviour>(true))
            Destroy(mb);

        foreach (ParticleSystem ps in clone.GetComponentsInChildren<ParticleSystem>(true))
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Shape;
            main.maxParticles = Mathf.Max(main.maxParticles, 400);
            var em = ps.emission;
            em.enabled = false;
            var sub = ps.subEmitters;
            sub.enabled = false;
            switch (ps.name)
            {
                case "FlameTail": _fireFlame = ps; break;
                case "SunCore": _fireStreak = ps; break;
                case "Embers": if (_fireEmber == null) _fireEmber = ps; break;
                case "Smoke": _fireSmoke = ps; break;
                case "Core": if (_fireCore == null) _fireCore = ps; break;
                case "FlameShell": _fireSheet = ps; break;
            }
        }
    }

    void EmitFireAlong(SlashArcEffect fx, float from, float to, int flames, int streaks, int embers, int smoke)
    {
        // 主役: ファイアボール本体の炎（コマ送り）を、刀の軌道にぴったり沿わせて敷き詰める。
        // 散らさずに帯にするのが要点（鬼滅の刃の炎の型のように、軌道そのものが太い炎の帯になって、うねりながら後ろへ流れる）。
        // 帯の太さ方向に 2 列（外縁と少し内側）、速さは「振った向きの逆へ少し」と「上へ少し」だけ。
        int sheets = Mathf.CeilToInt(flames * 2.2f);
        for (int i = 0; i < sheets; i++)
        {
            float t = Mathf.Lerp(from, to, (i + Random.value) / Mathf.Max(1, sheets));
            // 刀身全体に敷く。つか寄り（内側）ほど熱く白〜黄、切っ先寄り（外側）ほど橙〜赤〜赤黒（資料: 内側が高温で黄、外側が赤。実物の炎の温度の並び）
            // 同じ位置でも粒ごとに温度を揺らして、色が混ざり合うようにする
            float u = Random.value;
            float heat = 1f - u * 0.8f + Random.Range(-0.25f, 0.2f);
            float lane = BladeLane(fx, u);
            float swirl = Mathf.Sin(t * 18f + i) * 0.35f;
            Vector3 pos = fx.ArcWorldPoint(t, lane);
            // 炎は熱で上へ昇る（写実）。大きくゆっくりの炎と小さく速い炎を混ぜる
            bool small = Random.value < 0.4f;
            Vector3 vel = -fx.ArcWorldTangent(t) * Random.Range(0.25f, 0.6f) + fx.ArcWorldOutward(t) * swirl * 0.5f + Vector3.up * (small ? Random.Range(1.2f, 2f) : Random.Range(0.5f, 0.9f));
            float size = small ? Random.Range(0.3f, 0.5f) : Random.Range(0.6f, 0.95f);
            float life = small ? Random.Range(0.22f, 0.32f) : Random.Range(0.4f, 0.6f);
            Emit(_fireSheet, pos, vel, size, life, FireColor(heat));
            // （2026-10-12 写実寄り: アニメ調の暗い輪郭はやめた）
        }
        // 白熱の芯（刀身に沿って細く）と、つか寄りに少しだけ青い炎
        int glows = Mathf.CeilToInt(flames * 0.8f);
        for (int i = 0; i < glows; i++)
        {
            float t = Mathf.Lerp(from, to, Random.value);
            float u = Random.value;
            bool blue = u < 0.3f && Random.value < 0.35f;
            Emit(_fireGlow, fx.ArcWorldPoint(t, BladeLane(fx, u)), -fx.ArcWorldTangent(t) * Random.Range(0.1f, 0.3f) + Vector3.up * 0.2f,
                blue ? Random.Range(0.18f, 0.3f) : Random.Range(0.22f, 0.4f), Random.Range(0.12f, 0.22f),
                blue ? ElementFx.WithAlpha(FireBlue, 0.7f) : ElementFx.WithAlpha(Color.Lerp(FireWhite, FireYellow, Random.value), 0.55f));
        }
        // CFXR の炎は色が黄緑に浮いて帯の色を濁らせたので、コマ送りの炎が無いときだけの代役にする
        for (int i = 0; _fireSheet == null && i < flames; i++)
        {
            float t = Mathf.Lerp(from, to, Random.value);
            Emit(_fireFlame, fx.ArcWorldPoint(t, Random.Range(0.88f, 1.04f)),
                fx.ArcWorldOutward(t) * Random.Range(0.1f, 0.4f) - fx.ArcWorldTangent(t) * Random.Range(0.3f, 0.9f) + Vector3.up * Random.Range(0.3f, 0.8f),
                Random.Range(0.35f, 0.6f), Random.Range(0.25f, 0.4f), FlameTint);
        }
        for (int i = 0; i < streaks; i++)
        {
            float t = Mathf.Lerp(from, to, Random.value);
            Emit(_fireStreak, fx.ArcWorldPoint(t, Random.Range(0.85f, 1f)),
                -fx.ArcWorldTangent(t) * Random.Range(1.5f, 3f) + Vector3.up * Random.Range(0.3f, 1f),
                Random.Range(0.25f, 0.45f), Random.Range(0.18f, 0.3f), FireColor(Random.Range(0.45f, 0.95f)));
        }
        for (int i = 0; i < embers; i++)
        {
            float t = Mathf.Lerp(from, to, Random.value);
            Emit(_fireEmber, fx.ArcWorldPoint(t, Random.Range(0.85f, 1.05f)),
                fx.ArcWorldOutward(t) * Random.Range(1f, 3.5f) - fx.ArcWorldTangent(t) * Random.Range(0.5f, 2f) + Vector3.up * Random.Range(0.5f, 2.5f),
                Random.Range(0.04f, 0.1f), Random.Range(0.4f, 0.9f), FireColor(Random.Range(0.3f, 1f)));
        }
        for (int i = 0; i < smoke; i++)
        {
            float t = Mathf.Lerp(from, to, Random.value);
            // 煙は灰色一色にせず、赤黒い煤〜茶色がかった灰で揺らす
            Emit(_fireSmoke, fx.ArcWorldPoint(t, Random.Range(0.7f, 0.95f)), Vector3.up * Random.Range(0.4f, 0.9f),
                Random.Range(0.45f, 0.75f), Random.Range(0.6f, 0.9f),
                Color.Lerp(new Color(0.42f, 0.2f, 0.16f, 0.75f), new Color(0.55f, 0.52f, 0.5f, 0.6f), Random.value));
        }
    }

    // ── 身にまとう斬撃（2026-10-12 太郎「入手エフェクトに斬撃のエフェクトをつけて」） ──────

    /// <summary>
    /// 鉱石の力を身にまとう瞬間: 属性の剣筋が体の周りを 3 回、らせん状に巻きつく（足元から上へ・胸・頭から下へ）。
    /// 剣筋はふつうの斬撃と同じ部品なので、属性の演出（炎の帯・稲妻・毒液・氷の板）もそのまま乗る。
    /// </summary>
    public void SpawnAura(ElementKind kind)
    {
        ElementCatalog cat = ElementCatalog.Instance;
        if (cat == null || cat.auraSlashProfile == null || cat.auraSlashProfile.arcMaterial == null)
            return;
        StartCoroutine(AuraRoutine(kind, cat.auraSlashProfile));
    }

    System.Collections.IEnumerator AuraRoutine(ElementKind kind, SlashArcProfile prof)
    {
        Transform owner = transform;
        // 高さ・傾き・上がり下がり・向き（左回り / 右回り）
        float[] heights = { 0.35f, 0.95f, 1.55f };
        float[] rises = { 0.55f, 0.15f, -0.5f };
        float[] tilts = { 12f, -8f, 15f };
        for (int i = 0; i < 3; i++)
        {
            var st = new SlashArcProfile.Stroke
            {
                label = "Aura" + i,
                center = new Vector3(0f, heights[i], 0f),
                euler = new Vector3(tilts[i], Random.Range(0f, 360f), i == 1 ? 180f : 0f),
                radius = 0.85f,
                innerRadius = 0.42f,
                spanDeg = 330f,
                drawSeconds = 0.12f,
                heightCoeffs = new Vector4(0f, 0f, rises[i], 0f),
                baked = false,
            };
            SlashArcEffect fx = SlashArcEffect.Create("ElementAura" + i);
            fx.Play(owner, prof, st, EdgeColorOf(kind), null, BodyColorOf(kind));
            _tracks.Add(new Track { Fx = fx, Mask = kind.ToMask() });
            Destroy(fx.gameObject, 2.5f);
            yield return new WaitForSeconds(0.13f);
        }
    }

    /// <summary>今の剣筋の色の属性（2 つ以上乗っていたら、輪郭光と同じ順番で切り替わる）。</summary>
    public static ElementKind PrimaryKind(ElementMask mask)
    {
        if (Instance != null && Instance._visuals != null && mask.Has(Instance._visuals.CurrentGlowElement))
            return Instance._visuals.CurrentGlowElement;
        return FirstOf(mask);
    }

    /// <summary>
    /// 属性の武器の当たり（2026-10-12）。剣筋と同じ材料・色で、斬った向き（<paramref name="dir"/>）へ抜けるように出す。
    /// ・炎: 白熱〜赤の炎が斬った向きへ噴き出し、火の粉が散る<br/>
    /// ・雷: 青白い稲妻が斬った向きへ走り、金と青白の火花（会心の稲妻は ElementWeaponEnchant が別に出す）<br/>
    /// ・毒: 黄緑・紫の毒液が斬った向きへ飛び散り、燐光と小さな毒の霧<br/>
    /// ・氷: 氷の塊が斬った向きへ砕け飛び、霜の粉と冷気
    /// </summary>
    public void EmitWeaponHit(ElementKind kind, Vector3 at, Vector3 dir, float scale)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) dir = transform.forward;
        dir.Normalize();
        switch (kind)
        {
            case ElementKind.Fire:
                EnsureFire();
                for (int i = 0; i < Mathf.RoundToInt(7 * scale); i++)
                    Emit(_fireSheet, at + Random.insideUnitSphere * 0.1f, (dir * Random.Range(1.2f, 2.6f) + Random.insideUnitSphere * 0.8f + Vector3.up * 0.9f) * scale,
                        Random.Range(0.45f, 0.75f) * scale, Random.Range(0.25f, 0.4f), FireColor(Random.Range(0.2f, 1f)));
                for (int i = 0; i < Mathf.RoundToInt(5 * scale); i++)
                    Emit(_fireGlow, at, dir * Random.Range(0.5f, 1.5f), Random.Range(0.3f, 0.5f) * scale, Random.Range(0.08f, 0.15f),
                        ElementFx.WithAlpha(Color.Lerp(FireWhite, FireYellow, Random.value), 0.7f));
                for (int i = 0; i < Mathf.RoundToInt(14 * scale); i++)
                    Emit(_fireEmber, at, (dir * Random.Range(2f, 5f) + Random.onUnitSphere * 2f + Vector3.up * 1.2f) * scale,
                        Random.Range(0.04f, 0.09f), Random.Range(0.4f, 0.8f), FireColor(Random.Range(0.3f, 1f)));
                if (_fireCore != null)
                    Emit(_fireCore, at, Vector3.zero, 0.8f * scale, 0.1f, null);
                break;

            case ElementKind.Thunder:
                for (int i = 0; i < 2; i++)
                {
                    Vector3 end = at + (dir + Random.insideUnitSphere * 0.6f).normalized * Random.Range(0.8f, 1.3f) * scale;
                    SpawnRealBolt(at, end, 0.06f, 0.2f, 0.08f, 1);
                }
                ElementLightning.SpawnSparks(at, Mathf.RoundToInt(8 * scale), false, 0.6f, BoltPale);
                break;

            case ElementKind.Grass:
                ElementHitVfx.SpawnElementBurst(ElementKind.Grass, at, 0.6f * scale);   // 草（2026-11-16）: 葉が散る
                break;

            case ElementKind.Poison:
                EnsurePoison();
                for (int i = 0; i < Mathf.RoundToInt(16 * scale); i++)
                    Emit(_poisonDrop, at, (dir * Random.Range(1.5f, 3.5f) + Random.insideUnitSphere * 1.2f + Vector3.up * 1.2f) * scale,
                        Random.Range(0.05f, 0.11f) * scale, Random.Range(0.5f, 0.9f), Pick(PoisonDrops));
                for (int i = 0; i < Mathf.RoundToInt(6 * scale); i++)
                    Emit(_poisonGlow, at + Random.insideUnitSphere * 0.15f, dir * Random.Range(0.3f, 0.9f) + Vector3.up * 0.3f,
                        Random.Range(0.08f, 0.16f), Random.Range(0.3f, 0.6f), Random.value < 0.6f ? new Color(0.6f, 1f, 0.2f) : new Color(0.85f, 0.4f, 1f));
                for (int i = 0; i < Mathf.RoundToInt(2 * scale); i++)
                    Emit(_poisonMist, at, dir * 0.3f + Vector3.up * 0.2f, Random.Range(0.4f, 0.6f) * scale, Random.Range(0.7f, 1f), PoisonMistColor());
                break;

            default:
                EnsureIce();
                for (int i = 0; i < Mathf.RoundToInt(7 * scale); i++)
                {
                    float sz = Random.Range(0.08f, 0.16f) * scale;
                    var ep = new ParticleSystem.EmitParams
                    {
                        position = at + Random.insideUnitSphere * 0.08f,
                        velocity = (dir * Random.Range(1.5f, 3.5f) + Random.insideUnitSphere * 1.2f + Vector3.up * 1.5f) * scale,
                        startSize3D = new Vector3(sz, sz * 1.3f, sz * 0.8f),
                        rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f)),
                        startLifetime = Random.Range(0.7f, 1f),
                        startColor = Color.white,
                        applyShapeToPosition = false,
                    };
                    _iceShard.Emit(ep, 1);
                }
                for (int i = 0; i < Mathf.RoundToInt(14 * scale); i++)
                    Emit(_iceGlint, at, (dir * Random.Range(1f, 3f) + Random.onUnitSphere * 1.5f) * scale,
                        Random.Range(0.025f, 0.06f), Random.Range(0.3f, 0.6f), Pick(IceGlints));
                for (int i = 0; i < Mathf.RoundToInt(2 * scale); i++)
                    Emit(_iceMist, at, dir * 0.3f + Vector3.down * 0.2f, Random.Range(0.35f, 0.55f) * scale, Random.Range(0.6f, 0.9f), IceMistColor());
                break;
        }
    }

    /// <summary>炎の武器で当たったときの小さな火の噴き出し（ファイアボールと同じ粒）。</summary>
    public void EmitFireBurst(Vector3 at, float scale = 1f)
    {
        EnsureFire();
        for (int i = 0; i < Mathf.RoundToInt(6 * scale); i++)
            Emit(_fireSheet, at + Random.insideUnitSphere * 0.12f * scale, Random.insideUnitSphere * 1.2f * scale + Vector3.up * 1.4f,
                Random.Range(0.5f, 0.8f) * scale, Random.Range(0.3f, 0.45f), FireColor(Random.Range(0.2f, 1f)));
        for (int i = 0; _fireSheet == null && i < Mathf.RoundToInt(9 * scale); i++)
            Emit(_fireFlame, at + Random.insideUnitSphere * 0.15f * scale, Random.insideUnitSphere * 1.6f * scale + Vector3.up * 1.2f,
                Random.Range(0.3f, 0.55f) * scale, Random.Range(0.25f, 0.4f), FlameTint);
        for (int i = 0; i < Mathf.RoundToInt(16 * scale); i++)
            Emit(_fireEmber, at, Random.onUnitSphere * Random.Range(2f, 5f) * scale + Vector3.up * 1.5f,
                Random.Range(0.04f, 0.09f), Random.Range(0.4f, 0.8f), FireColor(Random.Range(0.3f, 1f)));
        if (_fireCore != null)
            Emit(_fireCore, at, Vector3.zero, 0.9f * scale, 0.12f, null);
    }

    // ── 毒・氷の粒 ─────────────────────────────────────

    void EnsurePoison()
    {
        if (_poisonDrop != null)
            return;
        ElementFx.Recipe drop = ElementFx.Defaults;
        drop.rate = 0f; drop.alphaBlend = true; drop.gravity = 1.6f; drop.max = 400; drop.fadeIn = 0.02f; drop.fadeOut = 0.8f;
        _poisonDrop = ElementFx.Build("ElementPoisonSlashDrops", null, Vector3.zero, drop);
        var r = _poisonDrop.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.03f;
        r.lengthScale = 1.2f;

        ElementFx.Recipe mist = ElementFx.Defaults;
        mist.rate = 0f; mist.alphaBlend = true; mist.sizeEnd = 1.8f; mist.max = 200; mist.noise = 0.2f; mist.fadeIn = 0.15f;
        _poisonMist = ElementFx.Build("ElementPoisonSlashMist", null, Vector3.zero, mist);

        ElementFx.Recipe glow = ElementFx.Defaults;
        glow.rate = 0f; glow.max = 200; glow.fadeIn = 0.05f; glow.fadeOut = 0.6f; glow.gravity = -0.05f;
        _poisonGlow = ElementFx.Build("ElementPoisonSlashGlow", null, Vector3.zero, glow);
    }

    /// <summary>毒の霧: 紫・濁った緑・黒ずんだ紫を混ぜる。</summary>
    static Color PoisonMistColor()
    {
        float r = Random.value;
        if (r < 0.45f) return new Color(0.45f, 0.7f, 1f, 0.3f);
        if (r < 0.8f) return new Color(0.7f, 0.88f, 1f, 0.24f);
        return new Color(0.12f, 0.25f, 0.5f, 0.3f);
    }

    /// <summary>冷気: 白・水色・影の薄紫。</summary>
    static Color IceMistColor()
    {
        float r = Random.value;
        if (r < 0.5f) return new Color(0.92f, 0.97f, 1f, 0.3f);
        if (r < 0.8f) return new Color(0.6f, 0.85f, 1f, 0.28f);
        return new Color(0.72f, 0.7f, 0.95f, 0.26f);
    }

    void EnsureIce()
    {
        if (_iceGlint != null)
            return;
        ElementFx.Recipe glint = ElementFx.Defaults;
        glint.rate = 0f; glint.gravity = 0.5f; glint.max = 500; glint.fadeIn = 0.02f; glint.fadeOut = 0.7f; glint.randomRotation = true;
        _iceGlint = ElementFx.Build("ElementIceSlashGlints", null, Vector3.zero, glint);
        var lim = _iceGlint.limitVelocityOverLifetime;
        lim.enabled = true; lim.drag = 3f;

        ElementFx.Recipe mist = ElementFx.Defaults;
        mist.rate = 0f; mist.alphaBlend = true; mist.sizeEnd = 2f; mist.max = 200; mist.fadeIn = 0.15f;
        _iceMist = ElementFx.Build("ElementIceSlashMist", null, Vector3.zero, mist);
        _iceShard = BuildIceShards();
    }

    Material IceSolidMaterial()
    {
        ElementCatalog cat = ElementCatalog.Instance;
        Material m = cat.Get(ElementKind.Ice).crystalMaterial;
        return m != null ? m : cat.particleAdditive;
    }

    /// <summary>割れて落ちる氷の塊（最初から重力・回転、床で跳ねる）。</summary>
    ParticleSystem BuildIceShards()
    {
        var go = new GameObject("ElementIceSlashChunks");
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 800;
        main.startSize3D = true;
        main.startRotation3D = true;
        main.gravityModifier = 1.5f;
        var em = ps.emission;
        em.enabled = false;
        var sh = ps.shape;
        sh.enabled = false;

        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.separateAxes = true;
        rot.x = new ParticleSystem.MinMaxCurve(-8f, 8f);
        rot.y = new ParticleSystem.MinMaxCurve(-8f, 8f);
        rot.z = new ParticleSystem.MinMaxCurve(-8f, 8f);

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.75f, 1f), new Keyframe(1f, 0f)));

        var col = ps.collision;
        col.enabled = true;
        col.type = ParticleSystemCollisionType.World;
        col.mode = ParticleSystemCollisionMode.Collision3D;
        col.bounce = 0.3f;
        col.dampen = 0.45f;
        col.lifetimeLoss = 0f;
        col.quality = ParticleSystemCollisionQuality.Medium;
        col.collidesWith = ~0;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Mesh;
        r.mesh = ElementFx.ShardMesh;
        r.alignment = ParticleSystemRenderSpace.World;
        r.sharedMaterial = IceSolidMaterial();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ps.Play();
        return ps;
    }

    /// <summary>氷の板の 1 区間が割れた: その区間を氷の塊にして落とす（つか側ほど厚くて大きい塊）。</summary>
    void OnIceBroke(Vector3 ai, Vector3 bi, Vector3 ao, Vector3 bo, Vector3 n)
    {
        if (_iceShard == null)
            return;
        for (int k = 0; k < 4; k++)
        {
            float u = Random.value, s = Random.value;
            Vector3 pos = Vector3.Lerp(Vector3.Lerp(ai, bi, s), Vector3.Lerp(ao, bo, s), u);
            float sz = Mathf.Lerp(0.22f, 0.11f, u) * Random.Range(0.8f, 1.2f);
            var ep = new ParticleSystem.EmitParams
            {
                position = pos,
                velocity = n * Random.Range(-0.6f, 0.6f) + Random.insideUnitSphere * 0.5f + Vector3.down * 0.4f,
                startSize3D = new Vector3(sz * 1.1f, sz * 1f, sz * 0.85f),
                rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f)),
                startLifetime = Random.Range(0.9f, 1.3f),
                startColor = Color.white,
                applyShapeToPosition = false,
            };
            _iceShard.Emit(ep, 1);
        }
        // 割れ目から細かい粒と、ときどき小さな冷気
        Vector3 c = (ai + bi + ao + bo) * 0.25f;
        for (int k = 0; k < 2; k++)
            Emit(_iceGlint, c, Random.insideUnitSphere * 1.4f + Vector3.down * Random.Range(0.3f, 1f),
                Random.Range(0.02f, 0.05f), Random.Range(0.35f, 0.6f), Pick(IceGlints));
        if (Random.value < 0.2f)
            Emit(_iceMist, c, Vector3.down * 0.5f, Random.Range(0.15f, 0.25f), Random.Range(0.4f, 0.6f), IceMistColor());
    }

    static Color SampleStartColor(ParticleSystem ps)
    {
        ParticleSystem.MinMaxGradient g = ps.main.startColor;
        switch (g.mode)
        {
            case ParticleSystemGradientMode.Color: return g.color;
            case ParticleSystemGradientMode.TwoColors: return Color.Lerp(g.colorMin, g.colorMax, Random.value);
            case ParticleSystemGradientMode.Gradient: return g.gradient != null ? g.gradient.Evaluate(Random.value) : Color.white;
            case ParticleSystemGradientMode.TwoGradients: return g.gradientMin != null ? g.gradientMin.Evaluate(Random.value) : Color.white;
            default: return Color.white;
        }
    }

    /// <summary>1 粒出す。<paramref name="color"/> が null なら粒の元の色（ファイアボールの炎の色）のまま。</summary>
    static void Emit(ParticleSystem ps, Vector3 pos, Vector3 vel, float size, float life, Color? color)
    {
        if (ps == null)
            return;
        var ep = new ParticleSystem.EmitParams
        {
            position = pos,
            velocity = vel,
            startSize = size,
            startLifetime = life,
            applyShapeToPosition = false,
        };
        // 見やすさ A・D: プレイヤーの手前で体に重なる所は薄く、全体の濃さも倍率で
        float fade = ElementOcclusion.Fade(pos) * ElementCatalog.Instance.effectAlphaScale;
        if (color.HasValue || fade < 0.999f)
        {
            Color c = color ?? SampleStartColor(ps);
            c.a *= fade;
            ep.startColor = c;
        }
        ps.Emit(ep, 1);
    }
}
