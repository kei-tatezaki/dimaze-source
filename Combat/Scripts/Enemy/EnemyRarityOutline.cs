using LineworkLite.FreeOutline;
using UnityEngine;

/// <summary>
/// 敵の個体レア度をアウトラインの色で示す。Common も含めて全レア度に付く。
///
/// 重要:
///   - Linework の Outline は「色がエントリ単位の共有設定」で、オブジェクトごとには変えられない。
///     そこでレア度ごとに専用エントリと Rendering Layer を1つずつ用意し、
///     敵は自分のレア度のレイヤーに乗るだけにしている。
///   - エントリはレア度ごとに全個体で共有される。1体が消えたときに素直に
///     SetActive(false) すると、同じレア度で生き残っている敵の縁取りまで一緒に消える。
///     そのためレア度ごとの生存数を数えて、最後の1体が消えたときだけ OFF にする。
///   - 設定アセットは PlayerFreeOutlineSettings を共有するが、対象は Rendering Layer で
///     分かれているのでプレイヤーの縁取り（黒）と武器（白）には影響しない。
///   - コストはエントリ数（最大5パス）に比例し、敵の数には依存しない。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyRarityOutline : CharacterMeshOutline
{
    /// <summary>
    /// Uncommon 用 Rendering Layer の開始ビット（bit8 = 256）。Rare/Epic/Legendary が続く。
    /// bit4/bit5 は血痕デカールが使っており CharacterMeshOutline 側で付け外しされるため衝突する。
    /// </summary>
    const uint UncommonLayerBit = 256u;

    /// <summary>Common 用 Rendering Layer（bit12 = 4096）。後から足したのでレア度側の連番の外にある。</summary>
    const uint CommonLayerBit = 4096u;

    /// <summary>共有アセット内で Uncommon エントリが始まる番号。</summary>
    const int UncommonEntryIndex = 2;

    /// <summary>Common エントリの番号。既存の番号をずらさないよう末尾に足してある。</summary>
    const int CommonEntryIndex = 6;

    const int RarityCount = 5;

    /// <summary>レア度ごとの「いま縁取りを出している個体数」。0 になったときだけ共有エントリを OFF にする。</summary>
    static readonly int[] s_activeCounts = new int[RarityCount];

    [Header("レア度")]
    [SerializeField] ItemRarity rarity = ItemRarity.Common;
    [Tooltip("縁取りの太さ。共有エントリへ書き込まれるので同じレア度の全個体で同じ値になる。")]
    [SerializeField, Range(0f, 20f)] float rarityOutlineWidth = 3f;

    /// <summary>いま数えられているレア度。-1 は未カウント。</summary>
    int _countedRarity = -1;

    public ItemRarity Rarity => rarity;

    /// <summary>
    /// 共有アセット PlayerFreeOutlineSettings のエントリ番号。
    /// [0]=プレイヤー本体 [1]=武器 は既存。[2]〜[5]=Uncommon〜Legendary、[6]=Common。
    /// Free Outline は Renderer に1つしか置けないため、設定アセットも1枚しか使えない。
    /// ただし対象は Rendering Layer で分かれるので、プレイヤーには影響しない。
    /// </summary>
    protected override int OutlineEntryIndex => ResolveEntryIndex(rarity);

    protected override uint ActiveRendererLayerMask =>
        DefaultRenderingLayerMask | ResolveLayerBit(rarity);

    /// <summary>
    /// 共有エントリを OFF にしてよいのは、そのレア度の敵が誰もいなくなったときだけ。
    /// </summary>
    protected override bool ShouldDeactivateSharedEntry => s_activeCounts[RarityIndex(rarity)] <= 0;

    /// <summary>
    /// ドメインリロードを切って Play に入り直しても数え上げが持ち越されないようにする。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCounts() => System.Array.Clear(s_activeCounts, 0, s_activeCounts.Length);

    protected override void OnEnable()
    {
        Acquire();
        base.OnEnable();
    }

    protected override void OnDisable()
    {
        // 先に自分の分を引いてから ClearOutline させる。
        // これで「最後の1体か？」の判定が自分を含まない正しい数になる。
        Release();
        base.OnDisable();
    }

    public void ApplyRarity(ItemRarity value)
    {
        rarity = WeaponRarityRules.Clamp(value);
        outlineEnabled = true;
        outlineColor = ItemRarityPalette.GetAccentColor(rarity);
        outlineWidth = rarityOutlineWidth;

        if (isActiveAndEnabled)
            Acquire();

        Refresh();
    }

    /// <summary>敵専用の設定アセットを差し込む（プレハブで割り当て済みなら不要）。</summary>
    public void BindSettings(FreeOutlineSettings settings)
    {
        if (settings != null)
            outlineSettings = settings;
    }

    /// <summary>
    /// 装備武器のメッシュへ「武器の」レア度色の縁取りを付ける。
    /// プレイヤー側の <see cref="WeaponCharacterOutline.EnsureOnWeapon"/> と同じ役割。
    ///
    /// 本体の縁取りは GetComponentsInChildren で武器メッシュまで掴んでいるため、
    /// 付けた瞬間にレイヤービットが残って二重に乗る。その貼り直し手順もここに閉じ込める。
    /// 太さ（rarityOutlineWidth）は共有エントリへ書き込まれるので本体と揃えたままにする。
    /// </summary>
    /// <param name="bodyOutline">敵本体の縁取り。設定アセットの供給元 兼 貼り直し対象。</param>
    public static EnemyRarityOutline EnsureOnWeapon(
        GameObject weaponRoot,
        ItemRarity rarity,
        EnemyRarityOutline bodyOutline = null)
    {
        if (weaponRoot == null)
            return null;

        EnemyRarityOutline outline = weaponRoot.GetComponent<EnemyRarityOutline>();
        if (outline != null)
        {
            outline.ApplyRarity(rarity);
            return outline;
        }

        // 先に本体の縁取りを解く → 武器へ足す → 本体を貼り直す。
        bodyOutline?.ClearOutline();

        outline = weaponRoot.AddComponent<EnemyRarityOutline>();

        // ランタイム追加だと設定アセットを持てないので、本体の縁取りから借りる。
        if (bodyOutline != null)
            outline.BindSettings(bodyOutline.OutlineSettings);

        outline.ApplyRarity(rarity);
        bodyOutline?.Refresh();
        return outline;
    }

    /// <summary>
    /// 入れ子になった <see cref="EnemyRarityOutline"/>（＝装備武器）の配下は、そちらに任せる。
    ///
    /// 敵本体の縁取りは GetComponentsInChildren で集めるため、放っておくと武器メッシュにも
    /// 本体のレア度レイヤーが乗る。武器が別のレア度を持つと2色ぶんの縁取りが重なって濁るので、
    /// 「一番近い親のアウトラインが持ち主」というルールで振り分ける。
    /// </summary>
    protected override bool ShouldIncludeRenderer(Renderer renderer)
    {
        if (!base.ShouldIncludeRenderer(renderer))
            return false;

        // パーティクルや妖気の加算スプライトに縁取りは要らない。
        // 常時 VFX は名前に Vfx を含める規約にしてある。
        if (renderer is ParticleSystemRenderer or TrailRenderer or LineRenderer)
            return false;

        if (renderer.name.IndexOf("Vfx", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return false;

        EnemyRarityOutline owner = renderer.GetComponentInParent<EnemyRarityOutline>(true);
        return owner == null || owner == this;
    }

    void Acquire()
    {
        int index = RarityIndex(rarity);
        if (_countedRarity == index)
            return;

        Release();
        s_activeCounts[index]++;
        _countedRarity = index;
    }

    void Release()
    {
        if (_countedRarity < 0)
            return;

        s_activeCounts[_countedRarity] = Mathf.Max(0, s_activeCounts[_countedRarity] - 1);
        _countedRarity = -1;
    }

    static int RarityIndex(ItemRarity r) =>
        Mathf.Clamp((int)r, 0, RarityCount - 1);

    /// <summary>
    /// レア度 → エントリ番号。
    ///
    /// 下限を UncommonEntryIndex でクランプしているのは事故防止のため。
    /// [0] はプレイヤー本体（黒）、[1] は武器（白）で、設定アセットが共有である以上
    /// ここへ書き込むとプレイヤーの見た目を壊す。計算がどう転んでも
    /// レア度エントリより手前には絶対に届かないようにしてある。
    /// </summary>
    static int ResolveEntryIndex(ItemRarity r)
    {
        if (r <= ItemRarity.Common)
            return CommonEntryIndex;

        int index = UncommonEntryIndex + ((int)r - (int)ItemRarity.Uncommon);
        return Mathf.Max(UncommonEntryIndex, index);
    }

    static uint ResolveLayerBit(ItemRarity r)
    {
        if (r <= ItemRarity.Common)
            return CommonLayerBit;

        return UncommonLayerBit << ((int)r - (int)ItemRarity.Uncommon);
    }
}
