using UnityEngine;

/// <summary>
/// <see cref="Health.TakeDamage"/> に渡すヒット位置などの付帯情報。
/// 表示数字は Health 内で防御計算後の実ダメージが使われる。
/// </summary>
public readonly struct DamageHitContext
{
    public Vector3? WorldHitPoint { get; }
    public bool SuppressFloatingNumber { get; }
    /// <summary>0=1段目…2=3段目。-1=不明。</summary>
    public int ComboStageIndex { get; }
    /// <summary>ダメージを与えた側（敵のヘイト先解決用）。</summary>
    public Transform DamageSource { get; }
    /// <summary>
    /// スキル（および将来の爆弾・魔法など非物理アイテム）由来のダメージなら true。
    /// 幽霊系など「スキルでしか倒せない」敵の被ダメージ判定に使う。通常の武器攻撃は false。
    /// </summary>
    public bool IsSkillDamage { get; }

    /// <summary>
    /// このヒットの貫通力。防御側の実効防御が max(0, 防御 - 貫通) になる。
    /// 攻撃側の装備（<see cref="ItemData.weaponPenetration"/>）由来。既定 0＝従来どおり防御がそのまま効く。
    /// </summary>
    public float Penetration { get; }

    /// <summary>
    /// 毒・火傷など、状態異常が時間経過で刻んでいるダメージなら true。
    ///
    /// <para>
    /// <b>被弾演出をここで分岐させるために要る。</b>殴られたのと毒で削れたのは、
    /// プレイヤーにとって別の出来事だ。前者は「今この瞬間、何かが当たった」で、
    /// 反応すべきは回避。後者は「さっきもらったものがまだ効いている」で、
    /// 反応すべきは解毒なり離脱なりで、今フレームに慌てても意味がない。
    /// 同じ赤フラッシュで両方を出すと、毒のティックのたびに
    /// 「殴られた」と誤読させることになる。
    /// </para>
    /// </summary>
    public bool IsDamageOverTime { get; }

    /// <summary>
    /// 会心の一撃なら true（雷纏いの武器攻撃など。属性鉱石_設計.md §4）。
    /// ダメージ数字を大きく・黄色く出すのに使う。倍率はもう掛かった後の値が渡ってくる。
    /// </summary>
    public bool IsCritical { get; }

    /// <summary>
    /// 会心の倍率（2026-10-12）。会心は 1 種類: ダウン中の敵への一撃と、雷纏いの武器攻撃。
    /// ダウン中は <see cref="EnemyDownStateController"/> の倍率（既定 2）を使い、こちらはそれ以外の会心（雷）で使う。同じ値にそろえておく。
    /// </summary>
    public const float CriticalMultiplier = 2f;

    /// <summary>
    /// この一撃の属性（2026-10-21 属性の鎧）。剣は鉱石のバフ、技は技の属性（<see cref="PlayerSkillDefinition.element"/>）。
    /// None ＝ 無属性。
    /// </summary>
    public ElementMask Elements { get; }

    public DamageHitContext(
        Vector3? worldHitPoint,
        bool suppressFloatingNumber,
        int comboStageIndex = -1,
        Transform damageSource = null,
        bool isSkillDamage = false,
        float penetration = 0f,
        bool isDamageOverTime = false,
        bool isCritical = false,
        ElementMask elements = ElementMask.None)
    {
        WorldHitPoint = worldHitPoint;
        SuppressFloatingNumber = suppressFloatingNumber;
        ComboStageIndex = comboStageIndex;
        DamageSource = damageSource;
        IsSkillDamage = isSkillDamage;
        Penetration = Mathf.Max(0f, penetration);
        IsDamageOverTime = isDamageOverTime;
        IsCritical = isCritical;
        Elements = elements;
    }

    public static DamageHitContext AtPoint(Vector3 worldPoint, int comboStageIndex = -1, Transform damageSource = null) =>
        new DamageHitContext(worldPoint, false, comboStageIndex, damageSource);

    public static DamageHitContext Suppressed =>
        new DamageHitContext(null, true, -1);

    /// <summary>
    /// 状態異常の 1 ティック分。既定では数字を出さない。
    /// 継続ダメージの「いくら削れたか」は HP バーと HUD アイコンで見せる担当で、
    /// 敵に与えたダメージと同じ跳ねる数字を混ぜると読み分けができなくなる。
    /// </summary>
    public static DamageHitContext DamageOverTime(Vector3 worldPoint, bool suppressFloatingNumber = true) =>
        new DamageHitContext(worldPoint, suppressFloatingNumber, -1, null, false, 0f, true);

    /// <summary>このヒット文脈をスキルダメージ扱いにしたコピーを返す（他フィールドは保持）。</summary>
    /// 属性がまだ無ければ、いま撃っている技の属性（<see cref="PlayerSkillElementScope"/>）を付ける。
    public DamageHitContext AsSkillDamage() =>
        new DamageHitContext(WorldHitPoint, SuppressFloatingNumber, ComboStageIndex, DamageSource, true, Penetration, IsDamageOverTime, IsCritical,
            Elements != ElementMask.None ? Elements : PlayerSkillElementScope.Current);

    /// <summary>属性を差し替えたコピーを返す（他フィールドは保持）。</summary>
    public DamageHitContext WithElements(ElementMask elements) =>
        new DamageHitContext(WorldHitPoint, SuppressFloatingNumber, ComboStageIndex, DamageSource, IsSkillDamage, Penetration, IsDamageOverTime, IsCritical, elements);

    /// <summary>貫通力を差し替えたコピーを返す（他フィールドは保持）。</summary>
    public DamageHitContext WithPenetration(float penetration) =>
        new DamageHitContext(WorldHitPoint, SuppressFloatingNumber, ComboStageIndex, DamageSource, IsSkillDamage, penetration, IsDamageOverTime, IsCritical, Elements);

    /// <summary>会心の印を差し替えたコピーを返す（他フィールドは保持）。</summary>
    public DamageHitContext WithCritical(bool critical) =>
        new DamageHitContext(WorldHitPoint, SuppressFloatingNumber, ComboStageIndex, DamageSource, IsSkillDamage, Penetration, IsDamageOverTime, critical, Elements);

    /// <summary>
    /// コライダー表面の近似ヒット点（攻撃元から最近傍）。
    ///
    /// 注意: <paramref name="damageSource"/> にキャラのルートを渡すと、その原点は**足元**なので
    /// ClosestPoint が相手コライダーの底面を返す＝ヒット演出が全部地面に出る。
    /// 近接攻撃からは <see cref="ResolveHitPoint(Collider, Vector3)"/> に
    /// 「実際に振っている高さ」を渡すこと。
    /// </summary>
    public static Vector3 ResolveHitPoint(Collider hitCollider, Transform damageSource)
    {
        if (hitCollider == null)
            return damageSource != null ? damageSource.position : Vector3.zero;

        Vector3 from = damageSource != null ? damageSource.position : hitCollider.bounds.center;
        return ResolveHitPoint(hitCollider, from);
    }

    /// <summary>
    /// コライダー表面の近似ヒット点。基準点をワールド座標で直接渡す版。
    ///
    /// 求めた点の高さは相手のバウンズの上下25%を除いた範囲へ丸める。
    /// 足元や頭の上でエフェクトが出るのを防ぐためで、真横から殴った見た目に近づく。
    /// </summary>
    public static Vector3 ResolveHitPoint(Collider hitCollider, Vector3 fromWorldPoint)
    {
        if (hitCollider == null)
            return fromWorldPoint;

        Vector3 point = hitCollider.ClosestPoint(fromWorldPoint);

        // ClosestPoint は基準点が相手の内側にあると、その点をそのまま返す。
        // 密着して殴ったときや、跳び込んで相手に重なったときにこれが起きて、
        // ヒットエフェクト・血・ダメージ数字が「殴った側の体」から出てしまう。
        // 内側だったときは、相手の胴の表面へ押し出す。
        Bounds body = hitCollider.bounds;
        if ((point - fromWorldPoint).sqrMagnitude < 1e-6f)
        {
            Vector3 outward = fromWorldPoint - body.center;
            outward.y = 0f;
            if (outward.sqrMagnitude < 1e-6f)
            {
                outward = Vector3.forward;
            }

            outward.Normalize();
            float radius = Mathf.Max(0.15f, Mathf.Min(body.extents.x, body.extents.z) * 0.9f);
            point = new Vector3(body.center.x, fromWorldPoint.y, body.center.z) + outward * radius;
        }

        Bounds bounds = hitCollider.bounds;
        float height = bounds.size.y;
        if (height > 0.4f)
        {
            float margin = height * 0.25f;
            point.y = Mathf.Clamp(point.y, bounds.min.y + margin, bounds.max.y - margin);
        }

        return point;
    }
}
