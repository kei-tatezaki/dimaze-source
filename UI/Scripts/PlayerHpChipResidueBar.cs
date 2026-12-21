using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HP バーの「今さっき削られた分」を、本体の後ろに色付きで残す（いわゆる chip / 残像バー）。
///
/// <para>
/// これが要るのは、<b>継続ダメージには数字を出さないと決めたから</b>。
/// 数字を消したぶん「いくら削られたか」を言う担当が空くので、ここが引き取る。
/// 削れた瞬間にバーの右端へ属性色の帯が現れ、少し置いてから引いていく。
/// 帯の長さがそのままダメージ量で、色がそのまま原因になる。
/// </para>
///
/// <para>
/// 殴られた場合も同じ仕組みで出すが、色は赤にする。
/// 仕組みを分けないのは、<b>同じ場所で違う色</b>が一番読み分けやすいから。
/// 帯が出る位置まで変えると、プレイヤーは 2 つの別々のルールを覚えることになる。
/// </para>
///
/// <para>
/// ただし<b>継続ダメージは殴られたときより速く引かせる</b>。毒は 0.8〜1 秒ごとに刻むので、
/// 被弾と同じ待ち（0.35 秒）＋同じ速さで引くと、次のティックが来るまでに消えきらず
/// 帯が繋がってしまう。結果、毒の間じゅう「削られたところが緑」に見える。
/// 帯は<b>刻まれた瞬間だけ</b>光ればよく、居座る必要はない。
/// </para>
///
/// <para>
/// 敷くバーは実行時に <see cref="PlayerHpGaugeHud.GaugeImage"/> を複製して作る。
/// Canvas 側に空の Image を用意させないのは、ゲージの形（平行四辺形）と
/// マテリアルが変わったときに、複製なら黙って追従するから。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerHpGaugeHud))]
public class PlayerHpChipResidueBar : MonoBehaviour
{
    // 状態異常のティックのときは PlayerStatusAilmentPalette の属性色に差し替わる。
    // 通常の被弾は生成り（UiTheme.HpResidue）。赤いゲージの後ろに赤を残すと、
    // どこまでが今の HP か読めない。
    static Color hitChipColor => UiTheme.HpResidue;

    [Header("色")]
    [Tooltip("帯の濃さ。ゲージ本体より薄くする。同じ濃さだと、どちらが今の HP か分からなくなる。")]
    [SerializeField, Range(0.1f, 1f)] float chipAlpha = 0.75f;

    [Header("時間（被弾）")]
    [Tooltip("削れてから帯が引き始めるまでの待ち（秒）。"
        + "0 にすると帯を読む前に消える。長すきると連続ヒット中ずっと出たままで意味が薄れる。")]
    [SerializeField, Min(0f)] float holdSeconds = 0.35f;

    [Tooltip("帯が引く速さ（1 秒あたりの HP 割合）。0.5 なら最大 HP の半分ぶんを 1 秒で詰める。")]
    [SerializeField, Min(0.02f)] float drainRatioPerSecond = 0.45f;

    [Header("時間（継続ダメージ）")]
    [Tooltip("状態異常のティックで出した帯が引き始めるまでの待ち（秒）。"
        + "被弾より短くする。毒は 0.8〜1 秒ごとに刻むので、被弾と同じ待ちだと帯が繋がって "
        + "「削られたところが緑」に見える。")]
    [SerializeField, Min(0f)] float ailmentHoldSeconds = 0.1f;

    [Tooltip("状態異常の帯が引く速さ（1 秒あたりの HP 割合）。"
        + "次のティックが来る前に消えきる速さにする。")]
    [SerializeField, Min(0.02f)] float ailmentDrainRatioPerSecond = 1.8f;

    PlayerHpGaugeHud hud;
    ShapedGradientGaugeImage chipGauge;

    Health subscribedHealth;
    PlayerStatusAilmentController subscribedAilments;

    /// <summary>帯の右端。実 HP 表示より右にある間だけ帯が見える。</summary>
    float chipRatio = -1f;
    float holdUntil;
    Color chipColor;

    /// <summary>今出ている帯が継続ダメージ由来か。待ちと引く速さの切り替えに使う。</summary>
    bool chipFromAilment;

    /// <summary>
    /// 直前フレームの表示 HP。「このフレームで減ったか」を見るためだけに持つ。
    /// chipRatio と比べても、帯が出ている間はずっと減っていることになってしまう。
    /// </summary>
    float lastDisplayed = -1f;

    /// <summary>表示 HP の微小な揺れを「減った」と誤認しないための下限。</summary>
    const float DisplayedEpsilon = 0.0001f;

    /// <summary>今マテリアルに差してある色。無駄なリビルドを避けるための控え。</summary>
    Color appliedChipColor = new(-1f, -1f, -1f, -1f);

    void Awake()
    {
        hud = GetComponent<PlayerHpGaugeHud>();
        chipColor = hitChipColor;
    }

    void OnDisable()
    {
        UnsubscribeHealth();
        UnsubscribeAilments();
        chipRatio = -1f;
        lastDisplayed = -1f;

        if (chipGauge != null)
            chipGauge.SetRatio(0f);
    }

    void LateUpdate()
    {
        if (hud == null)
            return;

        Health health = hud.BoundHealth;
        SyncSubscriptions(health);

        if (health == null)
            return;

        if (!EnsureChipGauge())
            return;

        float displayed = Mathf.Clamp01(health.DisplayedHealthRatio01);

        if (chipRatio < 0f)
        {
            // 初回。いきなり満タンから帯を引かせない。
            chipRatio = displayed;
        }
        else if (displayed > chipRatio)
        {
            // 回復。帯は残さない。「増えた」の演出はゲージ本体の発光が担当している。
            chipRatio = displayed;
        }
        else if (lastDisplayed >= 0f && displayed < lastDisplayed - DisplayedEpsilon)
        {
            // このフレームで実際に減った。帯は据え置きで、待ち時間だけ入れ直す。
            //
            // 比較相手は chipRatio ではなく直前フレームの表示値。chipRatio と比べると
            // 「帯が出ている間ずっと減り続けている」ことになり、待ちが毎フレーム先送りされて
            // 帯が永久に消えない。表示 HP は数フレームかけて下がるので、その間はここが
            // 繰り返し真になり、下がりきってから待ちが始まる。
            holdUntil = Time.unscaledTime + CurrentHoldSeconds;
        }

        lastDisplayed = displayed;

        if (Time.unscaledTime >= holdUntil)
        {
            chipRatio = Mathf.MoveTowards(
                chipRatio, displayed, CurrentDrainRatioPerSecond * Time.unscaledDeltaTime);
        }

        // 帯とゲージ本体が同じ長さになったら、帯は完全に隠れている。
        // それでも SetRatio は毎フレーム呼ぶ（本体が動いたときに置いていかれないため）。
        chipGauge.SetRatio(chipRatio);

        // 色はマテリアルを汚すので、変わったときだけ差す。毎フレーム呼ぶと
        // Canvas のリビルドが常時走る。
        if (!ColorsApproximatelyEqual(chipColor, appliedChipColor))
        {
            appliedChipColor = chipColor;

            Color c = chipColor;
            c.a = 1f;
            Color dim = Color.Lerp(UiTheme.Ink, c, chipAlpha);
            chipGauge.SetGradientEndpoints(dim, c);
        }
    }

    /// <summary>今出ている帯の待ち時間。継続ダメージは短い。</summary>
    float CurrentHoldSeconds => chipFromAilment ? ailmentHoldSeconds : holdSeconds;

    /// <summary>今出ている帯が引く速さ。継続ダメージは速い。</summary>
    float CurrentDrainRatioPerSecond =>
        chipFromAilment ? ailmentDrainRatioPerSecond : drainRatioPerSecond;

    static bool ColorsApproximatelyEqual(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.01f
        && Mathf.Abs(a.g - b.g) < 0.01f
        && Mathf.Abs(a.b - b.b) < 0.01f;

    void SyncSubscriptions(Health health)
    {
        if (subscribedHealth != health)
        {
            UnsubscribeHealth();
            subscribedHealth = health;
            if (subscribedHealth != null)
                subscribedHealth.DamageApplied += HandleDamageApplied;
        }

        PlayerStatusAilmentController ailments = ResolveAilments(health);
        if (subscribedAilments != ailments)
        {
            UnsubscribeAilments();
            subscribedAilments = ailments;
            if (subscribedAilments != null)
                subscribedAilments.AilmentTickDamage += HandleAilmentTick;
        }
    }

    static PlayerStatusAilmentController ResolveAilments(Health health)
    {
        if (health == null)
            return null;

        return health.GetComponentOrNull<PlayerStatusAilmentController>()
            ?? health.GetComponentInParent<PlayerStatusAilmentController>(true)
            ?? health.GetComponentInChildren<PlayerStatusAilmentController>(true);
    }

    void UnsubscribeHealth()
    {
        if (subscribedHealth != null)
            subscribedHealth.DamageApplied -= HandleDamageApplied;
        subscribedHealth = null;
    }

    void UnsubscribeAilments()
    {
        if (subscribedAilments != null)
            subscribedAilments.AilmentTickDamage -= HandleAilmentTick;
        subscribedAilments = null;
    }

    /// <summary>
    /// 継続ダメージのティックはここでは色を決めない。
    /// <see cref="HandleAilmentTick"/> が種別つきで先に呼ばれるので、
    /// ここで赤に戻すと属性色が 1 フレームで潰れる。
    /// </summary>
    void HandleDamageApplied(float amount, DamageHitContext context)
    {
        if (amount <= 0f || context.IsDamageOverTime)
            return;

        chipColor = hitChipColor;
        chipFromAilment = false;
    }

    void HandleAilmentTick(PlayerStatusAilmentKind kind, int level, float amount)
    {
        if (amount <= 0f)
            return;

        chipColor = PlayerStatusAilmentPalette.Resolve(kind);
        chipFromAilment = true;
    }

    /// <summary>ゲージ本体を複製して、その 1 つ後ろ（＝先に描かれる側）へ差し込む。</summary>
    bool EnsureChipGauge()
    {
        if (chipGauge != null)
            return true;

        ShapedGradientGaugeImage source = hud.GaugeImage;
        if (source == null)
            return false;

        Transform sourceTf = source.transform;
        Transform parent = sourceTf.parent;
        if (parent == null)
            return false;

        GameObject clone = Instantiate(source.gameObject, parent, false);
        clone.name = "HpChipResidue";

        // 複製元に付いていた他のスクリプトまで一緒に動かすと、
        // 「ゲージが 2 本ある」ことを前提にしていない処理が二重に走る。
        //
        // Graphic（Image など）は残す。UGUI では MonoBehaviour だが、これは描画そのもので、
        // 消すと帯が出なくなる。ShapedGradientGaugeImage も [RequireComponent(Image)] なので
        // どのみち消せない。
        var behaviours = clone.GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < behaviours.Length; i++)
        {
            MonoBehaviour b = behaviours[i];
            if (b == null || b is ShapedGradientGaugeImage || b is Graphic)
                continue;
            Destroy(b);
        }

        // 元と同じ並び順を奪う＝元より先に描かれる＝後ろに回る。
        clone.transform.SetSiblingIndex(sourceTf.GetSiblingIndex());

        chipGauge = clone.GetComponent<ShapedGradientGaugeImage>();
        if (chipGauge == null)
        {
            Destroy(clone);
            return false;
        }

        Image image = chipGauge.Image;
        if (image != null)
            image.raycastTarget = false;

        // 削れ跡は本体の後ろの帯。先端の光る線は本体だけに出す。
        chipGauge.SetFrontEdgeGlow(0f);
        chipGauge.SetRatio(0f);
        return true;
    }
}
