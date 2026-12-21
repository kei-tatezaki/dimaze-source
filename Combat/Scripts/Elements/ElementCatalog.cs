using UnityEngine;

/// <summary>
/// 属性ごとの数値と見た目をまとめた表。Resources/Combat/ElementCatalog に置く。
///
/// <para>
/// <b>数値は全部ここ。</b>コードに直書きしない ―― ステータスの見直し（ステータス設計_見直し_引き継ぎ.md）で
/// 差し替えるとき、ここだけ触れば済むようにしておく。
/// </para>
///
/// <para>
/// アセットが見つからなくても落ちない。<see cref="Instance"/> はコード上の既定値で作った表を返す
/// （見た目の素材だけ空になる）。
/// </para>
/// </summary>
[CreateAssetMenu(fileName = "ElementCatalog", menuName = "Combat/Element Catalog")]
public sealed class ElementCatalog : ScriptableObject
{
    public const string ResourcesPath = "Combat/ElementCatalog";

    [System.Serializable]
    public sealed class Entry
    {
        public ElementKind kind;

        [Header("名前")]
        public string oreName = "";
        public string coreName = "";
        public string buffName = "";

        [Header("色")]
        [Tooltip("結晶・HUD アイコンの色。")]
        public Color color = Color.white;
        [Tooltip("プレイヤーの輪郭光・体のエフェクトの色。")]
        public Color glowColor = Color.white;
        [Tooltip("エフェクトの差し色（雷の芯の白、毒の芯の緑など）。")]
        public Color accentColor = Color.white;

        [Header("プレイヤーのバフ")]
        [Tooltip("鉱石を壊したときに付く時間（秒）。属性ごとに違う。")]
        [Min(1f)] public float buffSeconds = 30f;
        public Sprite hudIcon;
        public AudioClip gainClip;
        [Range(0f, 1f)] public float gainVolume = 0.75f;

        [Header("雷: 武器の攻撃が全部会心")]
        [Tooltip("使っていない（2026-10-12 から会心はダウン中の一撃と同じ。倍率は DamageHitContext.CriticalMultiplier / ダウンの倍率）")]
        [Min(1f)] public float critMultiplier = 1.5f;

        [Header("炎: 確率で燃焼（固定ダメージ）")]
        [Range(0f, 1f)] public float igniteChance = 0.3f;
        [Min(0f)] public float burnTickDamage = 3f;
        [Min(0.05f)] public float burnTickInterval = 0.5f;
        [Min(0.1f)] public float burnSeconds = 4f;

        [Header("毒: 確率で毒（最大HPの割合）")]
        [Range(0f, 1f)] public float poisonChance = 0.35f;
        [Range(0f, 0.5f)] public float poisonMaxHpRatio = 0.02f;
        [Min(0.05f)] public float poisonTickInterval = 2f;
        [Min(0.1f)] public float poisonSeconds = 8f;
        [Tooltip("ボスに掛ける倍率。割合ダメージはボスの大きな HP にそのまま効くと強すぎる。")]
        [Range(0f, 1f)] public float poisonBossScale = 0.25f;

        [Header("氷: 確率で冷え（既存の FrostStatus の凍結）")]
        [Range(0f, 1f)] public float iceChance = 0.3f;
        [Min(0)] public int chillStacksPerHit = 1;

        [Header("当たったときの音")]
        public AudioClip procClip;
        [Range(0f, 1f)] public float procVolume = 0.5f;

        [Header("鉱石が割れたときの音（属性ごと）")]
        public AudioClip breakClip;
        [Range(0f, 1f)] public float breakVolume = 0.85f;

        [Header("鉱石の見た目")]
        public Material crystalMaterial;
        public Material rockMaterial;
        public Material puddleMaterial;
    }

    [Header("属性（雷・炎・毒・氷の順）")]
    public Entry[] entries = new Entry[0];

    [Header("見やすさ（エフェクトでキャラが隠れないように。2026-10-12）")]
    [Tooltip("A: 画面の上でプレイヤーの体に重なる所だけ、エフェクトを薄くする（プレイヤーより手前のものだけ）")]
    public bool fadeAroundPlayer = true;
    [Range(0f, 1f), Tooltip("体に重なる所の濃さ（0 = 消す、1 = 薄くしない）")]
    public float fadeAroundPlayerMinAlpha = 0.25f;
    [Range(0.5f, 2f), Tooltip("薄くする範囲（体の大きさ × これ）")]
    public float fadeAroundPlayerRadius = 1f;
    [Range(0f, 0.9f), Tooltip("B: 属性の演出を刀身のどこから出すか（0 = つかから、0.5 = 刀身の半分から先）。キャラの近くを空ける")]
    public float bladeStart = 0.3f;
    [Tooltip("C: エフェクトに隠れたプレイヤーの輪郭を上に描く（属性の演出が出ている間だけ）")]
    public bool silhouette = true;
    [Tooltip("風の属性の印（スキルアイコンの左上。鉱石に風は無いのでここに置く）2026-10-22")]
    public Sprite windIcon;

    public Color silhouetteColor = new Color(1f, 0.97f, 0.9f, 0.85f);
    [Range(0f, 0.5f), Tooltip("輪郭の内側の塗り（体の形が分かる程度）")]
    public float silhouetteFill = 0.12f;
    public Shader silhouetteShader;
    [Range(0.2f, 1f), Tooltip("D: 形のある帯が残る時間の倍率")]
    public float trailHoldScale = 0.8f;
    [Range(0.2f, 1f), Tooltip("D: 属性の演出の濃さの倍率")]
    public float effectAlphaScale = 0.85f;

    [Header("入手（2026-10-12）")]
    [Tooltip("鉱石の力を身にまとうとき、体の周りを巻く斬撃の剣筋の設定（刀の剣筋を使う）")]
    public SlashArcProfile auraSlashProfile;

    [Header("共通のエフェクト素材")]
    [Tooltip("加算の柔らかい丸（火の粉・火花・光）。")]
    public Material particleAdditive;
    [Tooltip("半透明の柔らかい丸（霧・毒の雫・煙）。")]
    public Material particleAlpha;
    [Tooltip("稲妻の線（LineRenderer 用・加算）。")]
    public Material lineAdditive;

    [Header("炎の素材（ファイアボールのものを使う）")]
    [Tooltip("炎の剣筋に使う粒の元（FX_CFXR_FireBall）。中の FlameTail / SunCore / Embers / Smoke / Core を複製して使う。")]
    public GameObject fireVfxSource;
    [Tooltip("炎の剣筋の主役の炎（FX_ZZZ_FireBallBody の FlameShell。8×8 コマの炎のパラパラ漫画）。")]
    public GameObject fireFlipbookSource;
    [Tooltip("燃え移ったとき・焔晶石が割れたときの爆発（ファイアボールの着弾 VFX_ZZZ_FireExplosion）。")]
    public GameObject fireExplosionPrefab;

    [Header("属性の鎧（2026-10-21）")]
    [Tooltip("鎧の炎（縦長のしずく形の炎。CFXR の cfxr fire blur fade hdr ab）。")]
    public Material armorFlameMaterial;
    [Tooltip("鎧の炎の舌（速さの向きに伸ばす炎。CFXR の cfxr stretch fire crisp fade hdr ab）。")]
    public Material armorFlameStretchMaterial;
    [Tooltip("鎧の水の殻（DIMAZE/WaterShell。屈折・流れ落ちる水・きらめき）2026-10-22")]
    public Material armorWaterShellMaterial;
    [Tooltip("炎の膜（DIMAZE/FireShell。加算で光る炎の面）2026-10-22: 炎の鎧の殻・炎の突進の泡・炎の当たりの王冠")]
    public Material fireShellMaterial;
    [Tooltip("水の雫のテクスチャ（垂れる雫・しぶき）")]
    public Texture2D waterDropletTexture;
    [Tooltip("水の鎧が割れたときの水しぶき（プレハブ）")]
    public GameObject armorWaterBreakVfx;
    [Tooltip("氷の鎧の殻（DIMAZE/IceShell。結晶の面・ひび・霜・きらめき）2026-10-28 水 → 氷")]
    public Material armorIceShellMaterial;

    [Header("鉱石の音")]
    public AudioClip[] oreHitClips;
    public AudioClip[] oreCrystalClips;
    public AudioClip[] oreBreakClips;
    [Tooltip("削れない攻撃（杖・魔法）が当たったときの音。")]
    public AudioClip[] oreClinkClips;
    public AudioClip[] absorbClips;

    [Header("その他")]
    [Tooltip("残りこの秒数になったら見た目を点滅させる。")]
    [Min(0f)] public float blinkWarningSeconds = 3f;

    static ElementCatalog s_instance;
    static bool s_loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_instance = null;
        s_loaded = false;
    }

    public static ElementCatalog Instance
    {
        get
        {
            if (s_instance != null)
                return s_instance;

            if (!s_loaded)
            {
                s_loaded = true;
                s_instance = Resources.Load<ElementCatalog>(ResourcesPath);
            }

            if (s_instance == null)
            {
                s_instance = CreateInstance<ElementCatalog>();
                s_instance.name = "ElementCatalog (fallback)";
                s_instance.entries = CreateDefaultEntries();
                Debug.LogWarning($"[ElementCatalog] Resources/{ResourcesPath} が無いので既定値で動かします（見た目の素材は空）。");
            }

            return s_instance;
        }
    }

    public Entry Get(ElementKind kind)
    {
        if (entries != null)
        {
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i] != null && entries[i].kind == kind)
                    return entries[i];
            }
        }

        // 表に抜けがあっても落とさない。抜けた分は既定値を一度だけ作って覚えておく（草は表に無いのでここを通る）。
        _fallback ??= new Entry[ElementKinds.Count];
        int k = (int)kind;
        if (_fallback[k] == null)
        {
            _fallback[k] = CreateDefaultEntries()[k];
            if (kind == ElementKind.Grass && _fallback[k].hudIcon == null)
                _fallback[k].hudIcon = windIcon;   // 草の印は風の印（緑）を借りる
        }
        return _fallback[k];
    }

    [System.NonSerialized] Entry[] _fallback;

    /// <summary>設計書（属性鉱石_設計.md §1・§3・§4）の叩き台の値。</summary>
    public static Entry[] CreateDefaultEntries()
    {
        return new[]
        {
            new Entry
            {
                kind = ElementKind.Thunder,
                oreName = "雷晶石", coreName = "雷晶核", buffName = "雷纏い",
                color = new Color(1f, 0.9f, 0.45f),
                // 電光石火の雷に合わせた金色（2026-10-11）
                glowColor = new Color(1f, 0.72f, 0.18f),
                accentColor = new Color(1f, 0.95f, 0.75f),
                buffSeconds = 20f,
                critMultiplier = 1.5f,
            },
            new Entry
            {
                kind = ElementKind.Fire,
                oreName = "焔晶石", coreName = "焔晶核", buffName = "焔纏い",
                color = new Color(1f, 0.42f, 0.12f),
                glowColor = new Color(1f, 0.5f, 0.14f),
                accentColor = new Color(1f, 0.85f, 0.35f),
                buffSeconds = 40f,
                igniteChance = 0.3f, burnTickDamage = 3f, burnTickInterval = 0.5f, burnSeconds = 4f,
            },
            new Entry
            {
                kind = ElementKind.Poison,
                oreName = "蝕晶石", coreName = "蝕晶核", buffName = "蝕纏い",
                color = new Color(0.62f, 0.26f, 0.88f),
                glowColor = new Color(0.55f, 0.9f, 0.32f),
                accentColor = new Color(0.45f, 1f, 0.35f),
                buffSeconds = 35f,
                poisonChance = 0.35f, poisonMaxHpRatio = 0.02f, poisonTickInterval = 2f, poisonSeconds = 8f, poisonBossScale = 0.25f,
            },
            new Entry
            {
                kind = ElementKind.Ice,
                oreName = "氷晶石", coreName = "氷晶核", buffName = "氷纏い",
                color = new Color(0.58f, 0.88f, 1f),
                glowColor = new Color(0.62f, 0.9f, 1f),
                accentColor = new Color(0.95f, 1f, 1f),
                buffSeconds = 30f,
                iceChance = 0.3f, chillStacksPerHit = 1,
            },
            new Entry
            {
                // 草（2026-11-16）。鉱石は無く、草ゴロツキの魂でだけ付く。効果はまだ無い
                kind = ElementKind.Grass,
                oreName = "", coreName = "草の魂", buffName = "草纏い",
                color = new Color(0.36f, 0.82f, 0.3f),
                glowColor = new Color(0.45f, 1f, 0.38f),
                accentColor = new Color(0.85f, 1f, 0.55f),
                buffSeconds = 30f,
            },
        };
    }
}
