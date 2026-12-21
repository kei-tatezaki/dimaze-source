using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// プレイヤー剣気。当たり判定は Hitbox 子、見た目は Free Slash VFX（Visuals/Trail 等）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public class PlayerSwordQiProjectile : MonoBehaviour, IMagicGuardCuttable
{
    const string DefaultSlashHeadName = "Flying 2";

    [SerializeField, Min(0.1f)] float defaultSpeed = 22f;
    [SerializeField, Min(0.2f)] float defaultLifetimeSeconds = 2.4f;
    [SerializeField, Min(0.05f)] float defaultDamage = 8f;
    [SerializeField, Min(0.01f)] float hitSweepRadius = 0.1f;
    [Tooltip("掃引半径の下限（拡大前）。剣気の細い判定を抜けさせないための床。\n\n"
        + "見た目が細い弾（氷槍）はここを下げないと、hitSweepRadius を絞っても判定が細くならない。")]
    [SerializeField, Min(0.01f)] float minSweepRadius = 0.2f;
    [Tooltip("判定を弾の前方へ伸ばす長さ（拡大前、m）。0 で従来どおり原点の球だけ。\n\n"
        + "氷槍は原点が根元で、見た目が前へ長く伸びる。『見た目の長さ − 半径』にすると判定が穂先まで届く。")]
    [SerializeField, Min(0f)] float hitSweepForwardLength;
    [SerializeField, Min(0f)] float minTravelBeforeDamage = 0.05f;
    [SerializeField, Range(5f, 90f)] float maxHitAngleDegrees = 28f;
    [Tooltip("この距離以内は広い扇で当たり判定（至近距離の取りこぼし防止）")]
    [SerializeField, Min(0f)] float closeRangeAssistRadius = 2.75f;
    [SerializeField, Range(15f, 180f)] float closeRangeMaxHitAngleDegrees = 80f;

    [Header("壁で消える")]
    [Tooltip("ON: 壁・地形に当たったらそこで消滅する。OFF にすると従来どおり地形を貫通する。")]
    [SerializeField] bool destroyOnEnvironmentHit = true;
    [Tooltip("壁を何メートル手前から先読みするか。弾の見た目の半径くらいにすると壁にめり込まない。")]
    [SerializeField, Min(0.01f)] float environmentHitRadius = 0.18f;
    [Tooltip("着弾点から壁を離す距離。0 だと VFX が壁にめり込む。")]
    [SerializeField, Min(0f)] float environmentHitSkin = 0.06f;

    [Tooltip("壁の先読み半径に掛ける肥大化倍率の<b>上限</b>。\n\n"
        + "この半径はレイの長さを延ばす値なので、弾を 5 倍にすると"
        + "壁の 1m 手前で消えることになる ―― 壁際の敵に届く前に弾が死ぬ。\n\n"
        + "メリットは『壁にめり込まない』だけなので、肥大化に乗せる必要はない。")]
    [SerializeField, Range(1f, 5f)] float environmentHitRadiusMaxScale = 2f;

    [Header("壁への着弾演出")]
    [Tooltip("壁に当たった瞬間に出す VFX。空なら出さない。")]
    [SerializeField] GameObject environmentHitVfxPrefab;
    [SerializeField, Min(0.1f)] float environmentHitVfxLifetimeSeconds = 2f;
    [Tooltip("壁に当たったとき鳴らす。複数入れるとランダムで選ばれる。空なら敵ヒット音を流用しない（無音）。")]
    [SerializeField] AudioClip[] environmentHitSfxClips;
    [SerializeField, Range(0f, 1f)] float environmentHitSfxVolume = 0.7f;

    [Header("敵への着弾演出")]
    [Tooltip("敵に当たった瞬間に出す VFX（爆発など）。空なら出さない。当たり判定は増えない、見た目だけ。")]
    [SerializeField] GameObject hitVfxPrefab;
    [SerializeField, Min(0.1f)] float hitVfxLifetimeSeconds = 2f;
    [Tooltip("敵に当たったとき鳴らす。複数入れるとランダムで選ばれる。")]
    [SerializeField] AudioClip[] hitSfxClips;
    [SerializeField, Range(0f, 1f)] float hitSfxVolume = 0.85f;
    [Tooltip("連射時の機械的な聞こえを防ぐピッチ揺らぎ。")]
    [SerializeField, Range(0.85f, 1.15f)] float hitSfxPitchMin = 0.95f;
    [SerializeField, Range(0.85f, 1.15f)] float hitSfxPitchMax = 1.05f;
    [Tooltip("ON: 敵に1体当たったら消滅する（着弾して爆発する弾）。\n" +
             "OFF: 当たっても飛び続けて複数の敵を貫く（剣気の従来挙動）。")]
    [SerializeField] bool destroyOnEnemyHit;
    [Header("育った弾の着弾（溜めのぶんだけ重くする）")]
    [Tooltip("溜めきった弾が着弾したときのピッチ倍率。1 未満で音が下がる＝重くなる。\n\n"
        + "弾だけ大きくして音が据え置きだと、大きさのほうが嘘に聞こえる ――"
        + " 『大きい＝痛い』は目より先に耳が受け取る。")]
    [SerializeField, Range(0.3f, 1f)] float heavyImpactPitchScale = 0.72f;

    [Tooltip("溜めきった弾が着弾したときの音量倍率。上げすぎると至近で割れるので 1.4 くらいまで。")]
    [SerializeField, Range(1f, 2f)] float heavyImpactVolumeScale = 1.3f;

    [Tooltip("溜めた弾のときだけ重ねる低音。空なら重ねない。\n\n"
        + "ピッチを下げただけの音は『遅い』に聞こえがちで、重さは別の低い成分が"
        + "同時に鳴ることで出る。")]
    [SerializeField] AudioClip[] heavyImpactLayerClips;
    [SerializeField, Range(0f, 1f)] float heavyImpactLayerVolume = 0.75f;

    [Tooltip("この溜め量を超えたら低音を重ねる。0.4 なら『少し溜めた』では鳴らない。")]
    [SerializeField, Range(0f, 1f)] float heavyImpactLayerThreshold = 0.4f;

    [Tooltip("溜めきった弾の着弾 VFX の大きさ倍率。1 で据え置き。\n\n"
        + "弾が膨らんだぶん爆発も膨らまないと、当たった瞬間だけ弾が縮んで見える。")]
    [SerializeField, Min(1f)] float heavyImpactVfxScale = 1.6f;

    /// <summary>この弾がどれだけ育っているか（0=素撃ち, 1=溜め上限）。着弾音と爆発の大きさに効く。</summary>
    float impactHeaviness01;


    [Header("着弾の範囲ダメージ")]
    [Tooltip("着弾点を中心にこの半径で巻き込む（m）。0 で従来どおりの点当たり。\n\n"
        + "<b>予兆の着弾サークルと同じ値を撃ち手から渡すこと。</b>輪を描いておいて"
        + "中に判定が無いのは、予兆が無いより悪い ―― 避ける側も当てる側も"
        + "その輪を信じて動くので、輪と判定が違うと何が起きたのか読めなくなる。")]
    [SerializeField, Min(0f)] float impactAreaRadius;

    [Tooltip("直撃しなかった相手へのダメージ倍率。1 で輪の中は全部同じ威力。\n\n"
        + "1 を既定にしてあるのは、輪の内側に強弱を作ると"
        + "『輪の中なのにあまり痛くなかった』が発生し、輪の意味がぼやけるため。")]
    [SerializeField, Range(0.05f, 1f)] float impactAreaDamageRatio = 1f;

    [Header("属性鉱石")]
    [Tooltip("属性鉱石（耐久 6）を 1 発でどれだけ削るか。0 なら削れない（弾かれる演出だけ）。\n\n"
        + "いまはアイススピアの弾だけが 1。火球・剣気は 0（属性鉱石_設計.md §2）。")]
    [SerializeField, Min(0)] int oreDamage;

    [Header("プレハブ構成（手配置）")]
    [SerializeField] Collider damageCollider;
    [SerializeField] Transform damageOrigin;
    [SerializeField] PlayerSwordQiVisuals visuals;
    [Tooltip("ON: Hitbox を Trail 内の Flying 2（斬撃先端）に追従させる")]
    [SerializeField] bool attachHitboxToSlashHead = true;
    [SerializeField] string slashHeadChildName = DefaultSlashHeadName;

    Transform ownerRoot;
    Transform slashHead;
    Transform hitboxHomeParent;
    Vector3 hitboxHomeLocalPosition;
    Quaternion hitboxHomeLocalRotation;
    Vector3 fireDirection = Vector3.forward;

    /// <summary>
    /// この弾がどの魔法か（宝物庫の松明が見分ける・2026-11-04）。撃つ技（火球・氷槍）が Launch の後に入れる。
    /// 合う松明の近くを通ると、松明へ吸い寄せられる（外れそうな弾でも届く）。
    /// </summary>
    [System.NonSerialized] public VaultSpell vaultSpell;
    Vector3 velocity;
    float damage;

    /// <summary>発射時に撃った側から受け取った貫通力。着弾時に DamageHitContext へ載せる。</summary>
    float penetration;
    float expireAt;
    float traveled;
    readonly HashSet<int> damagedHealthIds = new HashSet<int>();
    readonly RaycastHit[] hitSweepBuffer = new RaycastHit[16];

    /// <summary>
    /// 前進分の採り用。<b>16 では足りない。</b>
    ///
    /// 肥大化した弾（融合した氷槍なら半径1.2m）で拾うと、
    /// 床・壁・壺などのコライダーだけで簡単に埋まる。
    /// NonAlloc 系は<b>距離順ではない</b>ので、溢れたときに
    /// 落ちるのが敵のハートボックスであり得る ――
    /// 「当たって消えたのにダメージが入らない」の正体はこれ。
    /// </summary>
    readonly Collider[] hitOverlapBuffer = new Collider[64];
    /// <summary>プレハブ本来の大きさ（Awake 時点）。「何倍に膨らんだか」を解く基準。</summary>
    Vector3 _baseScale = Vector3.one;

    /// <summary>
    /// いまこの弾が基準の何倍に膨らんでいるか。
    ///
    /// <b>当たり判定の半径には必ずこれを掛ける。</b>
    /// hitSweepRadius は Collider ではなく SphereCast に渡す生の float なので、
    /// transform を拡大しても自動では大きくならない ――
    /// 溜めて育てた弾が素撃ちと同じ細さで判定され、擦ったのに抜ける。
    /// </summary>
    float ScaleGain => _baseScale.x > 1e-4f
        ? Mathf.Max(0.05f, transform.localScale.x / _baseScale.x)
        : 1f;


    void Awake()
    {
        // 拡大される前の寸法。Instantiate 直後に呼ばれるので、ここは必ずプレハブの値。
        _baseScale = transform.localScale;

        ResolvePrefabReferences();
        CacheHitboxHome();
    }

    /// <summary>
    /// 着弾で周囲を巻き込むようにする。<b>予兆の輪と同じ半径を渡すこと。</b>
    ///
    /// 撃つ側が渡すのは、輪の大きさを知っているのが撃つ側だけだから ――
    /// 弾側が固定値を持つと、溜めで輪が太った日に爆発だけが取り残される。
    /// </summary>
    /// <param name="radius">爆発の半径（m）。0 以下で範囲ダメージなし。</param>
    /// <param name="damageRatio">直撃以外への威力倍率。負ならプレハブの値を使う。</param>
    public void ConfigureImpactArea(float radius, float damageRatio = -1f)
    {
        impactAreaRadius = Mathf.Max(0f, radius);
        if (damageRatio >= 0f)
            impactAreaDamageRatio = Mathf.Clamp(damageRatio, 0.05f, 1f);
    }

    /// <summary>
    /// 着弾点を中心に輪の中を全部巻き込む。
    ///
    /// <b>ヒットコーンを見ないのが要点。</b>飛んでいる間の当たり判定は
    /// 「前方の扇」だが、爆発は全方向へ広がる ―― 輪を描いておいて
    /// 背後の敵だけ無傷だと、輪が何を意味するのか読めなくなる。
    ///
    /// 直撃した相手は <see cref="damagedHealthIds"/> に入っているので二重にはならない。
    /// </summary>
    // ── 溜め撃ちの手応え（2026-10-14） ──────────────────────────────
    int _chargeLevel = 1;

    /// <summary>
    /// 削り量。鉱石は武器種の表どおり（火球・剣気は 0）。魔法壁は魔法でも壊れる（2026-10-14 自分「魔法でも壊れるように」）:
    /// 最低 1、溜めた火球は段階ぶん多く削る（段階 3 なら 3）。
    /// </summary>
    int ResolveOreChip(IOreHittable target) =>
        target is MagicWall ? Mathf.Max(1, oreDamage) + Mathf.Max(0, _chargeLevel - 1) : oreDamage;
    float _chargeSize = 1f;
    Color _payoffColor = new Color(1f, 0.55f, 0.2f);
    float _lingerSeconds;
    float _lingerTickSeconds = 0.3f;
    float _lingerTickDamageRatio;
    bool _payoffPlayed;
    Material _lingerDomeMaterial;

    /// <summary>残る爆発を炎のドームにする材質（空なら小さな爆発だけ）。</summary>
    public void SetLingerDome(Material material) => _lingerDomeMaterial = material;

    AudioClip _lingerLoopClip;
    AudioClip _lingerIgniteClip;
    float _lingerAudioVolume = 0.8f;

    /// <summary>残る炎の音（点火と、燃え続けるループ）。</summary>
    public void SetLingerAudio(AudioClip loopClip, AudioClip igniteClip, float volume)
    {
        _lingerLoopClip = loopClip;
        _lingerIgniteClip = igniteClip;
        _lingerAudioVolume = volume;
    }

    /// <summary>
    /// 溜め撃ちの段階を渡す。着弾で、段階に比例した光・揺れ・衝撃の輪などを出す（ChargeImpactPayoff）。
    /// lingerSeconds が 0 より大きいと、着弾した場所に残って爆発し続け、範囲ダメージを与え続ける（LingeringExplosion）。
    /// </summary>
    public void ConfigureChargePayoff(int level, float size, Color color, float lingerSeconds, float lingerTickSeconds, float lingerTickDamageRatio)
    {
        _chargeLevel = Mathf.Max(1, level);
        _chargeSize = Mathf.Max(0.1f, size);
        _payoffColor = color;
        _lingerSeconds = Mathf.Max(0f, lingerSeconds);
        _lingerTickSeconds = Mathf.Max(0.08f, lingerTickSeconds);
        _lingerTickDamageRatio = Mathf.Max(0f, lingerTickDamageRatio);
    }

    /// <summary>着弾の手応えと、残る爆発。1 発につき 1 回だけ。</summary>
    // 壁・床・天井に当たったときの面の向き（敵に当たったときは無し）。残る炎のドームを面から生やすのに使う。
    Vector3 _impactSurfaceNormal;

    /// <summary>
    /// プレイヤーの火球で床を燃やすか（2026-11-18 本人「床に当たるとその床が燃えたりするのがうざすぎるから、ファイヤーボールでは床は燃えないようにしよう」→ 既定 false）。
    /// false の間は 3 つとも止める: 床に擦れた跡の燃える床・床に当たった所に残る炎（溜め撃ち）・着弾の「床で燃える部分」の見た目。
    /// 壁に当たった時と、敵に当たった時（敵の所で燃え続ける）はそのまま。
    /// </summary>
    public static bool BurnsFloor = false;

    /// <summary>面の上向き成分がこれ以上なら床。</summary>
    const float FloorNormalY = 0.7f;

    void TryPlayChargePayoff(Vector3 center)
    {
        if (_payoffPlayed)
            return;
        _payoffPlayed = true;

        AudioClip boom = heavyImpactLayerClips != null && heavyImpactLayerClips.Length > 0 ? heavyImpactLayerClips[0] : null;
        float radius = impactAreaRadius > 0.01f ? impactAreaRadius : 1f;
        if (_chargeLevel > 1 || _lingerSeconds > 0f)
            ChargeImpactPayoff.PlayImpact(center, _chargeLevel, radius, _payoffColor, boom);

        // 床に当たった時は、その場に残って燃え続けない
        bool hitFloor = _impactSurfaceNormal.y >= FloorNormalY;
        if (_lingerSeconds > 0f && _lingerTickDamageRatio > 0f && (BurnsFloor || !hitFloor))
        {
            GameObject burst = hitVfxPrefab != null ? hitVfxPrefab : environmentHitVfxPrefab;
            LingeringExplosion.Spawn(
                center, ownerRoot, radius, damage * _lingerTickDamageRatio, _lingerTickSeconds, _lingerSeconds,
                burst, Mathf.Max(0.4f, _chargeSize * 0.6f), _payoffColor, _lingerDomeMaterial, _impactSurfaceNormal,
                _lingerLoopClip, _lingerIgniteClip, _lingerAudioVolume);
        }
    }

    void ApplyImpactArea(Vector3 center)
    {
        TryPlayChargePayoff(center);

        if (impactAreaRadius <= 0.01f)
            return;

        float areaDamage = Mathf.Max(0.05f, damage * Mathf.Clamp01(impactAreaDamageRatio));

        Collider[] hits = Physics.OverlapSphere(
            center,
            impactAreaRadius,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < hits.Length; i++)
        {
            Collider other = hits[i];
            if (other == null)
                continue;

            if (ownerRoot != null && other.transform.root == ownerRoot)
                continue;

            if (EnemySolidBody.IsBlockingCollider(other))
                continue;

            // 壺も巻き込む。爆発の輪の中で壺だけ無傷だと、輪の側が嘘に見える。
            PotCrusherCore.PotBreakable pot = other.GetComponentInParent<PotCrusherCore.PotBreakable>();
            if (pot != null)
            {
                if (!damagedHealthIds.Add(pot.GetInstanceID()))
                    continue;

                Vector3 blast = pot.transform.position - center;
                if (blast.sqrMagnitude < 1e-4f)
                    blast = fireDirection;
                pot.ApplyDamage(areaDamage, center, blast.normalized, 1f);
                continue;
            }

            Health health = null;
            if (EnemyHurtVolume.IsWeaponDamageTarget(other))
                health = other.GetComponentInParent<Health>();
            else if (CombatHitTagRules.PlayerAttackHitValidOnCollider(other))
                health = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();

            if (health == null || health.IsDead)
                continue;

            if (!damagedHealthIds.Add(health.GetInstanceID()))
                continue;

            var areaContext = DamageHitContext.AtPoint(
                health.transform.position,
                -1,
                ownerRoot != null ? ownerRoot : transform).AsSkillDamage().WithPenetration(penetration).WithElements(_element);
            // 効いたときだけ反応と冷えを出す（CombatHit。反応は弾ごとに違うので ApplyHitReaction で）
            if (CombatHit.Apply(health, areaDamage, in areaContext, HitFeedback.DamageOnly))
            {
                ApplyHitReaction(health);
                if (frostChillOnHit > 0 && !health.IsDead)
                    FrostStatus.ApplyChill(health.gameObject, frostChillOnHit, frostFreezeScale);
            }
        }
    }

    void ResolvePrefabReferences()
    {
        if (visuals == null)
            visuals = GetComponent<PlayerSwordQiVisuals>();

        if (damageCollider == null)
        {
            Transform hitbox = transform.Find("Hitbox");
            if (hitbox != null)
                damageCollider = hitbox.GetComponent<Collider>();
        }

        if (damageOrigin == null)
            damageOrigin = damageCollider != null ? damageCollider.transform : transform;
    }

    void CacheHitboxHome()
    {
        if (damageOrigin == null)
            return;

        hitboxHomeParent = damageOrigin.parent;
        hitboxHomeLocalPosition = damageOrigin.localPosition;
        hitboxHomeLocalRotation = damageOrigin.localRotation;
    }

    /// <param name="launchPenetration">
    /// 相手の防御をこの値だけ無視する。既定 0＝従来どおり防御がそのまま効く。
    /// 杖など、装備の貫通力を弾に乗せたいときに渡す。
    /// </param>
    ElementMask _element;

    // ------------------------------------------------------------------ 床に擦れたら燃やす（2026-11-06）
    // 本人「床が燃えるのは、床にファイアボールが擦れるとか」。炎の属性の弾が、見た目の球（floorScrapeRadius × 膨らみ）で
    // 床に触れながら進んだら、その跡に燃える床（ElementRushTrail）を 0.7m ごとに置く。大きく溜めた弾ほど床に触れやすい。
    // 燃える床は地上の誰でも焼く（自分も）。炎タイプと浮いている者は焼けない（ElementTypeRules）。
    [Header("床に擦れたら燃やす（炎の弾だけ）")]
    [SerializeField] bool burnFloorOnScrape = true;
    [Tooltip("床に擦れたと見なす、弾の中心から下への距離（膨らみの倍率を掛ける）。")]
    [SerializeField, Min(0.05f)] float floorScrapeRadius = 0.55f;
    [SerializeField, Min(0f)] float scrapeTrailDamage = 12f;
    [SerializeField, Min(0.5f)] float scrapeTrailSeconds = 3.2f;
    /// <summary>プレイヤーの火球が擦った床の燃える時間の上限（2026-11-14・突進と同じく早く消す）。</summary>
    public static float ScrapeTrailMaxSeconds = 1.6f;
    Vector3 _lastScrapePos;
    bool _hasScrapePos;
    static readonly RaycastHit[] s_scrapeHits = new RaycastHit[8];

    void TickFloorScrape(Vector3 at)
    {
        if (!BurnsFloor || !burnFloorOnScrape || (_element & ElementMask.Fire) == 0)
            return;
        float reach = floorScrapeRadius * ScaleGain;
        int n = Physics.RaycastNonAlloc(at + Vector3.up * 0.05f, Vector3.down, s_scrapeHits, reach + 0.05f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        bool found = false;
        float best = float.MaxValue;
        Vector3 ground = default;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = s_scrapeHits[i];
            if (h.collider == null || h.normal.y < 0.6f) continue;
            if (ownerRoot != null && h.collider.transform.root == ownerRoot) continue;
            if (h.collider.GetComponentInParent<Health>() != null) continue;
            if (!CombatLineOfSightUtility.IsEnvironmentOccluder(h.collider)) continue;
            if (h.distance < best) { best = h.distance; ground = h.point; found = true; }
        }
        if (!found)
        {
            _hasScrapePos = false;
            return;
        }
        if (!_hasScrapePos)
        {
            _hasScrapePos = true;
            _lastScrapePos = ground;
            PlaceScrapeTrail(ground);
            return;
        }
        Vector3 d = ground - _lastScrapePos; d.y = 0f;
        float len = d.magnitude;
        if (len < 0.7f) return;
        int count = Mathf.Max(1, Mathf.FloorToInt(len / 0.7f));
        for (int i = 1; i <= count; i++)
            PlaceScrapeTrail(Vector3.Lerp(_lastScrapePos, ground, i / (float)count));
        _lastScrapePos = ground;
    }

    void PlaceScrapeTrail(Vector3 ground)
    {
        float r = Mathf.Clamp(0.55f * ScaleGain, 0.5f, 1.4f);
        ElementRushTrail.Spawn(ground + Vector3.up * 0.04f, ownerRoot != null ? ownerRoot : transform, true, scrapeTrailDamage, Mathf.Min(scrapeTrailSeconds, ScrapeTrailMaxSeconds), r);
    }

    /// <summary>この弾の属性（撃った技の属性）。</summary>
    public ElementMask Element => _element;

    public void Launch(
        Transform owner,
        Vector3 worldDirection,
        float launchDamage,
        float speed,
        float lifetimeSeconds,
        float launchPenetration = 0f)
    {
        ResolvePrefabReferences();

        ownerRoot = owner != null ? owner.root : null;
        // 撃った技の属性を持って飛ぶ（当たるのは後なので、ここで覚える）
        _element = PlayerSkillElementScope.Current;
        damage = Mathf.Max(0.05f, launchDamage > 0.01f ? launchDamage : defaultDamage);
        penetration = Mathf.Max(0f, launchPenetration);
        float useSpeed = speed > 0.01f ? speed : defaultSpeed;
        float useLifetime = lifetimeSeconds > 0.01f ? lifetimeSeconds : defaultLifetimeSeconds;

        // 渡された向きを<b>そのまま</b>使う。以前はここで y を捨てていたので、
        // 呼び出し側がどれだけ丁寧に上下を解いても、最後のこの1行で必ず水平に潰れていた。
        // 「どこへ飛ばすか」を決めるのは撃つ側の仕事で、弾の仕事ではない。
        Vector3 dir = worldDirection;
        if (dir.sqrMagnitude < 1e-6f)
            dir = Vector3.forward;
        else
            dir.Normalize();

        fireDirection = dir;
        velocity = dir * useSpeed;
        expireAt = Time.time + useLifetime;
        traveled = 0f;
        _path = default;

        // 真上・真下でも転ばない向きの作り方（LookRotation は上ベクトルが縮んで暴れる）。
        transform.rotation = PlayerAimUtility.BuildAimRotation(dir, Vector3.forward);
        damagedHealthIds.Clear();

        Rigidbody body = GetComponent<Rigidbody>();
        if (body != null)
        {
            body.isKinematic = true;
            body.useGravity = false;
        }

        visuals?.Play();
        ResolveSlashHead();
        AttachHitboxToSlashHead();
        SetDamageColliderEnabled(false);
        if (cuttableByMagicGuard)
            MagicGuardCuttableRegistry.Register(this);
        TryCloseRangeDamage();
    }

    /// <summary>
    /// 撃った側から「この弾はどれだけ育っているか」を伝える（0=素撃ち, 1=溜め上限）。
    ///
    /// <b>大きさは transform に出ているのに、なぜ別に渡すのか。</b>
    /// スケールから逆算するには、弾ごとに違う基準サイズ（visualScale）を弾側が知る必要がある ――
    /// 「1.7 倍」が素撃ちなのか溜め切りなのかは、撃った側にしか分からない。
    /// </summary>
    public void SetImpactHeaviness(float heaviness01) =>
        impactHeaviness01 = Mathf.Clamp01(heaviness01);


    // ── 曲線経路で飛ぶ（任意。撃ち手が SetBezierPath を呼んだ弾だけ） ──────────────
    // 呼ばれなければ従来どおりの直進。火球・剣気の挙動は何も変わらない。

    BezierFlightPath _path;

    /// <summary>
    /// 弾を3次ベジェ曲線に沿って飛ばす。<b>Launch の後</b>に呼ぶ
    /// （始点は呼んだ時点の位置、速さは Launch で渡した値をそのまま使う）。
    ///
    /// 終点に着いたあとは<b>終点での接線の向きへそのまま直進</b>する。
    /// 曲線を出た瞬間に向きが折れると、槍が角を曲がったように見える ――
    /// 終点側の制御点を「終点の手前、直進したい向きの延長線上」に置けば、
    /// 曲線から直線へ滑らかにつながる。
    /// </summary>
    public void SetBezierPath(Vector3 control1, Vector3 control2, Vector3 endPoint)
    {
        if (velocity.sqrMagnitude < 1e-6f
            || !BezierFlightPath.TryCreate(
                transform.position, control1, control2, endPoint, velocity.magnitude, out _path))
        {
            _path = default;
            return;
        }

        // 最初の1フレームから槍の向きを接線に合わせる（Update を待つと1フレームだけ照準線を向く）。
        SetHeading(_path.InitialHeading);
    }

    void SetHeading(Vector3 direction)
    {
        fireDirection = direction;
        velocity = direction * velocity.magnitude;
        transform.rotation = PlayerAimUtility.BuildAimRotation(direction, Vector3.forward);
    }

    /// <summary>
    /// 曲線上を<b>等速</b>で1フレーム進めた移動量を返す。
    ///
    /// ベジェは媒介変数 t を一定刻みで進めると、曲がりの強い所で速さが変わる。
    /// t の刻みを「そこでの接線の長さ」で割って決め、さらに区間の中点で測り直す ――
    /// 氷槍は速い弾なので、速さが揺れると『加速して見える』。
    /// 終点を過ぎたら、終点での向きへ直進する（<see cref="SetBezierPath"/>）。
    /// </summary>
    Vector3 StepAlongPath(float dt)
    {
        Vector3 step = _path.Advance(transform.position, dt, out Vector3 heading);
        SetHeading(heading);
        return step;
    }

    void ResolveSlashHead()
    {
        slashHead = null;
        if (visuals == null || visuals.TrailRoot == null)
            return;

        slashHead = PlayerSwordQiVisuals.FindSlashHead(visuals.TrailRoot);
        if (slashHead == null && !string.IsNullOrEmpty(slashHeadChildName))
            slashHead = visuals.TrailRoot.Find(slashHeadChildName);
    }

    void AttachHitboxToSlashHead()
    {
        if (!attachHitboxToSlashHead || damageOrigin == null)
            return;

        if (slashHead == null)
            return;

        damageOrigin.SetParent(slashHead, false);
        damageOrigin.localPosition = Vector3.zero;
        damageOrigin.localRotation = Quaternion.identity;
    }

    void RestoreHitboxParent()
    {
        if (damageOrigin == null || hitboxHomeParent == null)
            return;

        if (damageOrigin.parent == hitboxHomeParent)
            return;

        // Wave ごと破棄されるときは親復帰不要（SetParent がエラーになる）
        if (hitboxHomeParent == transform || hitboxHomeParent.IsChildOf(transform))
            return;

        damageOrigin.SetParent(hitboxHomeParent, false);
        damageOrigin.localPosition = hitboxHomeLocalPosition;
        damageOrigin.localRotation = hitboxHomeLocalRotation;
    }

    void OnDestroy()
    {
        MagicGuardCuttableRegistry.Unregister(this);
        RestoreHitboxParent();
    }

    // ── 敵の構えに斬られる（魔法の弾だけ） ───────────────────────

    bool cuttableByMagicGuard;
    bool cutByGuard;

    /// <summary>
    /// 魔法の弾（氷槍・火球）として撃つ側が立てる。立っていない弾（剣気）は構えに斬られない。
    /// <see cref="Launch"/> の前でも後でもよい。
    /// </summary>
    /// <summary>当たった敵に付ける冷えの段数（FrostStatus）。奪った氷槍が使う。</summary>
    int frostChillOnHit;

    /// <summary>この弾が凍らせたときの凍結時間の倍率（1 で標準）。大槍が長く凍らせるのに使う。</summary>
    float frostFreezeScale = 1f;

    /// <summary>
    /// 当たると冷えが付く弾にする（2 段で凍結）。直撃にも着弾の範囲にも同じ値で付く。
    /// <paramref name="freezeSecondsScale"/> は、この弾が凍らせたときの凍結時間の倍率（1 で標準）。
    /// </summary>
    public void SetFrostChill(int stacks, float freezeSecondsScale = 1f)
    {
        frostChillOnHit = Mathf.Max(0, stacks);
        frostFreezeScale = Mathf.Max(1f, freezeSecondsScale);
    }

    /// <summary>1 体に当たったらそこで消えるか（着弾で爆発する弾）。撃ち手から上書きする。</summary>
    public void SetDestroyOnEnemyHit(bool destroy) => destroyOnEnemyHit = destroy;

    /// <summary>着弾（敵・壁・床）の瞬間に呼ぶ処理（着弾点）。氷槍が地面に氷を生やすのに使う。1 回だけ呼ぶ。</summary>
    System.Action<Vector3> _onImpact;
    public void SetImpactCallback(System.Action<Vector3> onImpact) => _onImpact = onImpact;

    /// <summary>
    /// 着弾点と<b>当たった面の向き</b>を受け取る版。壁・床・天井に当たったときは面の外向きの法線、
    /// 敵に当たったときなど面が無いときは <see cref="Vector3.zero"/>。氷槍が壁からも氷を生やすのに使う。
    /// </summary>
    public void SetImpactCallback(System.Action<Vector3, Vector3> onImpact) => _onImpactWithNormal = onImpact;
    System.Action<Vector3, Vector3> _onImpactWithNormal;

    void InvokeImpactCallback(Vector3 worldPosition, Vector3 surfaceNormal = default)
    {
        System.Action<Vector3> cb = _onImpact;
        System.Action<Vector3, Vector3> cbNormal = _onImpactWithNormal;
        _onImpact = null;
        _onImpactWithNormal = null;

        if (cb != null)
        {
            try { cb(worldPosition); }
            catch (System.Exception e) { Debug.LogException(e, this); }
        }

        if (cbNormal != null)
        {
            try { cbNormal(worldPosition, surfaceNormal); }
            catch (System.Exception e) { Debug.LogException(e, this); }
        }
    }

    public void MarkCuttableByMagicGuard(bool cuttable)
    {
        cuttableByMagicGuard = cuttable;
        if (cuttable && velocity.sqrMagnitude > 1e-6f)
            MagicGuardCuttableRegistry.Register(this);
        else if (!cuttable)
            MagicGuardCuttableRegistry.Unregister(this);
    }

    public Vector3 GuardProbePosition =>
        slashHead != null ? slashHead.position
        : damageOrigin != null ? damageOrigin.position
        : transform.position;

    public Vector3 GuardVelocity => velocity;

    public bool IsCuttableNow => cuttableByMagicGuard && !cutByGuard && this != null && isActiveAndEnabled;

    public void CutByMagicGuard(Vector3 cutPoint)
    {
        if (cutByGuard)
            return;
        cutByGuard = true;
        MagicGuardCuttableRegistry.Unregister(this);
        // 爆発も当たりも出さない。斬られた弾は「届かなかった」ことが一番大事な情報。
        SetDamageColliderEnabled(false);
        Destroy(gameObject);
    }

    void Update()
    {
        if (cutByGuard)
            return;

        if (Time.time >= expireAt)
        {
            Destroy(gameObject);
            return;
        }

        // 合う松明の近くでは、松明へ曲がる（しっかり届くように）。弧の軌道は捨てて、まっすぐ寄せる。
        if (vaultSpell != VaultSpell.None
            && DungeonGen.VaultTorch.TryGetPull(transform.position, velocity, vaultSpell, out Vector3 pullTarget))
        {
            _path = default;
            float spd = Mathf.Max(velocity.magnitude, 6f);
            Vector3 want = (pullTarget - transform.position).normalized * spd;
            velocity = Vector3.RotateTowards(velocity, want, 9f * Time.deltaTime, spd);
            fireDirection = velocity.normalized;
            transform.rotation = PlayerAimUtility.BuildAimRotation(fireDirection, Vector3.forward);
        }

        Vector3 step = _path.IsActive
            ? StepAlongPath(Time.deltaTime)
            : velocity * Time.deltaTime;

        // 魔法壁は跳ね返さない（2026-10-14 自分「反射は強すぎる。ただの壁に」）。壁として止まり、鉱石と同じく削る（TryStopAtEnvironment）。

        // ダメージ判定を先に済ませる。壁を背にした敵にもちゃんと当たる。
        if (traveled >= minTravelBeforeDamage)
        {
            SetDamageColliderEnabled(true);
            SweepDamage(step);
        }
        else if (closeRangeAssistRadius > 0f)
        {
            TryCloseRangeDamage();
        }

        if (TryStopAtEnvironment(step))
            return;

        transform.position += step;
        traveled += step.magnitude;
        TickFloorScrape(transform.position);
    }

    /// <summary>
    /// この 1 フレームの移動中に壁・地形へ当たるなら、着弾点まで進めて消滅させる。
    /// 敵・壺・味方・プレイヤーは <see cref="CombatLineOfSightUtility.IsEnvironmentOccluder"/> 側で除外される。
    /// </summary>
    bool TryStopAtEnvironment(Vector3 step)
    {
        if (!destroyOnEnvironmentHit)
            return false;

        if (!CombatLineOfSightUtility.TryGetEnvironmentBlockAlongMove(
                transform.position,
                step,
                environmentHitRadius * Mathf.Min(ScaleGain, environmentHitRadiusMaxScale),
                ownerRoot,
                out RaycastHit blockHit))
            return false;

        // 属性鉱石は壁として止まる（敵ではないので）。当たり判定が届く前にここで止まるので、止まった相手が鉱石ならここで削る。
        IOreHittable blockOre = blockHit.collider != null ? blockHit.collider.GetComponentInParent<IOreHittable>() : null;
        if (blockOre != null && !blockOre.IsBroken && damagedHealthIds.Add(blockOre.GetInstanceID()))
            using (OreHitContext.Push(_element, vaultSpell))
                blockOre.ApplyOreHit(ResolveOreChip(blockOre), blockHit.point, ownerRoot);

        Vector3 impactPoint = blockHit.point;
        Vector3 impactNormal = blockHit.normal.sqrMagnitude > 1e-6f
            ? blockHit.normal.normalized
            : -fireDirection;

        transform.position = impactPoint + impactNormal * environmentHitSkin;
        PlayEnvironmentImpact(impactPoint, impactNormal);
        Destroy(gameObject);
        return true;
    }

    void PlayEnvironmentImpact(Vector3 worldPosition, Vector3 surfaceNormal)
    {
        // 壁に当たっても爆発は起きる。敵の足元の地面へ撃ち込むのは
        // 範囲攻撃の正当な使い方なので、ここを押さえると輪が半分死になる。
        _impactSurfaceNormal = surfaceNormal;
        ApplyImpactArea(worldPosition);
        PlayImpactVisuals(worldPosition, surfaceNormal);
    }

    /// <summary>着弾の見た目と音だけ（範囲ダメージは無し）。魔法壁に跳ね返された後の砕け方にも使う。</summary>
    void PlayImpactVisuals(Vector3 worldPosition, Vector3 surfaceNormal)
    {
        // 壁・床・天井の向きも渡す（氷槍は当たった面から氷を生やす）。
        InvokeImpactCallback(worldPosition, surfaceNormal);

        if (environmentHitVfxPrefab != null && environmentHitVfxPrefab.GetComponentInChildren<GroundSnap>(true) != null)
        {
            // 燃える部分（GroundSnap）を持つ爆発（火球）: 敵の火球と同じく、当たった所に触れている床・壁を面ごとに燃やす。
            // そのまま出すと燃える部分が真下の床へ落ち、壁に当たっても床でしか燃えない（2026-10-08 自分）。
            float heavy = heavyImpactVfxScale > 1.001f ? Mathf.Lerp(1f, heavyImpactVfxScale, Mathf.Clamp01(impactHeaviness01)) : 1f;
            heavy *= Mathf.Max(1f, _chargeSize);
            PrefabImpactVfx.SpawnOnSurface(environmentHitVfxPrefab, worldPosition, surfaceNormal, heavy, environmentHitVfxLifetimeSeconds, BurnsFloor);
        }
        else if (environmentHitVfxPrefab != null)
        {
            GameObject vfx = Instantiate(
                environmentHitVfxPrefab,
                worldPosition + surfaceNormal * environmentHitSkin,
                Quaternion.LookRotation(surfaceNormal, Vector3.up));
            if (vfx != null)
            {
                ApplyHeavyImpactVfxScale(vfx);
                Destroy(vfx, environmentHitVfxLifetimeSeconds);
            }
        }

        PlayImpactSfx(environmentHitSfxClips, worldPosition, environmentHitSfxVolume);
    }

    /// <summary>
    /// 着弾音を鳴らす。<b>育った弾ほどピッチを下げ、音量を上げる。</b>
    /// 同じクリップでも下げれば体格が付くので、溜め用に別素材を用意しなくても
    /// 「小さい弾は乾いた音、大きい弾は腹に来る音」が作れる。
    /// </summary>
    void PlayImpactSfx(AudioClip[] clips, Vector3 worldPosition, float volume)
    {
        if (clips == null || clips.Length == 0)
            return;

        float t = Mathf.Clamp01(impactHeaviness01);
        float pitchScale = Mathf.Lerp(1f, heavyImpactPitchScale, t);
        float volumeScale = Mathf.Lerp(1f, heavyImpactVolumeScale, t);

        AudioClip clip = clips.Length == 1
            ? clips[0]
            : clips[Random.Range(0, clips.Length)];

        CombatOneShotAudio.PlayAtPoint(
            clip,
            worldPosition,
            Mathf.Clamp01(volume * volumeScale),
            hitSfxPitchMin * pitchScale,
            hitSfxPitchMax * pitchScale);

        PlayHeavyImpactLayer(worldPosition, t);
    }

    /// <summary>
    /// 溜めた弾にだけ重ねる低音。しきい値を超えたぶんだけ立ち上げる ――
    /// 境目で急に鳴り出すと、重さではなく不具合に聞こえる。
    /// </summary>
    void PlayHeavyImpactLayer(Vector3 worldPosition, float heaviness01)
    {
        if (heavyImpactLayerClips == null || heavyImpactLayerClips.Length == 0)
            return;

        if (heaviness01 <= heavyImpactLayerThreshold)
            return;

        AudioClip clip = heavyImpactLayerClips.Length == 1
            ? heavyImpactLayerClips[0]
            : heavyImpactLayerClips[Random.Range(0, heavyImpactLayerClips.Length)];

        float t = Mathf.InverseLerp(heavyImpactLayerThreshold, 1f, heaviness01);
        CombatOneShotAudio.PlayAtPoint(
            clip, worldPosition, Mathf.Clamp01(heavyImpactLayerVolume * t), 0.88f, 0.98f);
    }

    /// <summary>育った弾の爆発は、弾と同じだけ大きく出す。</summary>
    void ApplyHeavyImpactVfxScale(GameObject vfx)
    {
        if (vfx == null || (heavyImpactVfxScale <= 1.001f && _chargeSize <= 1.001f))
            return;

        float scale = Mathf.Lerp(1f, heavyImpactVfxScale, Mathf.Clamp01(impactHeaviness01)) * Mathf.Max(1f, _chargeSize);
        if (!Mathf.Approximately(scale, 1f))
            vfx.transform.localScale *= scale;
    }


    void SetDamageColliderEnabled(bool enabled)
    {
        if (damageCollider == null)
            return;

        damageCollider.isTrigger = true;
        damageCollider.enabled = enabled;
    }

    Vector3 DamageSweepOrigin =>
        damageOrigin != null ? damageOrigin.position : transform.position;

    /// <summary>
    /// この1フレームの移動区間を拾う。
    ///
    /// <b>SphereCast ではなくカプセルの重なりで見る理由。</b>
    /// SphereCast は<b>開始時点で既に重なっている相手</b>を取りこぼすことがある。
    /// 弾速 62m/s の氷槍は 1 フレームで 1m 進む上に、融合すると半径が 1.2m になるので、
    /// 「気づいたらもう体の中」が普通に起きる。
    /// 採りこぼしを一番嫌うのはこの弾なので、掛け値の安い重なり判定を採る。
    /// </summary>
    void SweepDamage(Vector3 step)
    {
        float distance = step.magnitude;
        if (distance <= 1e-5f)
            return;

        // 膨らんだ分だけ判定も太る。ここを固定にしておくと、
        // 画面の上では当たっている大きな火球がすり抜ける。
        float sweepRadius = Mathf.Max(hitSweepRadius, minSweepRadius) * ScaleGain;

        Vector3 from = DamageSweepOrigin;
        // 長い弾は穂先まで判定を伸ばす。原点の球だけだと、穂先が体を貫いてから根元が届くまで当たらない。
        Vector3 to = from + step + fireDirection * (hitSweepForwardLength * ScaleGain);

        int hitCount = Physics.OverlapCapsuleNonAlloc(
            from,
            to,
            sweepRadius,
            hitOverlapBuffer,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < hitCount; i++)
            TryDamage(hitOverlapBuffer[i]);

        if (closeRangeAssistRadius > 0f)
        {
            int backHits = Physics.SphereCastNonAlloc(
                from,
                Mathf.Max(sweepRadius, 0.35f),
                -fireDirection,
                hitSweepBuffer,
                closeRangeAssistRadius,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Collide);

            for (int i = 0; i < backHits; i++)
                TryDamage(hitSweepBuffer[i].collider);
        }
    }

    void TryCloseRangeDamage()
    {
        if (closeRangeAssistRadius <= 0f)
            return;

        Vector3 origin = ownerRoot != null
            ? ownerRoot.position + Vector3.up * 1f
            : DamageSweepOrigin;

        float radius = Mathf.Max(hitSweepRadius, 0.45f);
        Collider[] hits = Physics.OverlapSphere(
            origin + fireDirection * (closeRangeAssistRadius * 0.35f),
            closeRangeAssistRadius,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Collide);

        for (int i = 0; i < hits.Length; i++)
            TryDamage(hits[i], forceCloseRange: true);
    }

    // 魔法の弾（構えで斬れる弾）は、敵によっては怯ませない（バンジャ）。剣気は従来どおり
    void ApplyHitReaction(Health health)
    {
        if (cuttableByMagicGuard)
            EnemyPlayerSwordHitReaction.ApplyAfterPlayerMagicHit(health);
        else
            EnemyPlayerSwordHitReaction.ApplyAfterPlayerMeleeHit(health, 0f);

        ApplyHitImpactFeel(health);
    }

    static float s_lastHitStopAtUnscaled = -10f;

    /// <summary>
    /// 当たった手応え。<b>弾の向きへ押す（のけぞり）</b>。重い弾は、当たった瞬間に一瞬だけ時を止める。
    /// 小さな弾（細い氷槍・連射）は押しも小さく、時は止めない ―― 毎発止めると、連射がカクついて見える。
    /// 魔法で怯まない敵（StaggerFromPlayerMagic が OFF）は押さない。
    /// </summary>
    void ApplyHitImpactFeel(Health health)
    {
        if (health == null || health.IsDead)
            return;

        float heavy = Mathf.Clamp01(impactHeaviness01);
        EnemyCombatVitality vitality = health as EnemyCombatVitality ?? health.GetComponent<EnemyCombatVitality>();
        bool staggers = vitality != null && (!cuttableByMagicGuard || vitality.StaggerFromPlayerMagic);
        if (staggers)
        {
            float distance = Mathf.Lerp(0.08f, 0.6f, heavy);
            float duration = Mathf.Lerp(0.07f, 0.18f, heavy);
            vitality.TryApplyPlayerMagicKnockback(fireDirection, distance, duration);
        }

        // 重い弾だけ、ごく短く時を止める（立て続けには止めない）。
        if (heavy >= 0.6f && Time.unscaledTime - s_lastHitStopAtUnscaled > 0.15f)
        {
            s_lastHitStopAtUnscaled = Time.unscaledTime;
            GameplayHitStop.Play(Mathf.Lerp(0.025f, 0.045f, (heavy - 0.6f) / 0.4f));
        }
    }

    void OnTriggerEnter(Collider other) => TryDamage(other);

    void TryDamage(Collider other) => TryDamage(other, forceCloseRange: false);

    void TryDamage(Collider other, bool forceCloseRange)
    {
        if (other == null)
            return;

        if (!forceCloseRange && traveled < minTravelBeforeDamage)
            return;

        if (damageCollider != null && other == damageCollider)
            return;

        if (ownerRoot != null && other.transform.root == ownerRoot)
            return;

        if (EnemySolidBody.IsBlockingCollider(other))
            return;

        Transform source = damageOrigin != null ? damageOrigin : (ownerRoot != null ? ownerRoot : transform);

        // 属性鉱石。削れるのはアイススピア（oreDamage 1）だけで、他の弾は弾かれる演出だけ出る。
        IOreHittable ore = other.GetComponentInParent<IOreHittable>();
        if (ore != null)
        {
            if (ore.IsBroken || !IsWithinHitCone(ore.transform.position, forceCloseRange))
                return;
            if (!damagedHealthIds.Add(ore.GetInstanceID()))
                return;
            using (OreHitContext.Push(_element, vaultSpell))
                ore.ApplyOreHit(ResolveOreChip(ore), DamageHitContext.ResolveHitPoint(other, source), ownerRoot);
            return;
        }

        PotCrusherCore.PotBreakable pot = other.GetComponentInParent<PotCrusherCore.PotBreakable>();
        if (pot != null)
        {
            if (!IsWithinHitCone(pot.transform.position, forceCloseRange))
                return;

            if (!damagedHealthIds.Add(pot.GetInstanceID()))
                return;

            Vector3 hitPoint = DamageHitContext.ResolveHitPoint(other, source);
            Vector3 impactDirection = hitPoint - source.position;
            if (impactDirection.sqrMagnitude < 0.0001f)
                impactDirection = fireDirection;
            pot.ApplyDamage(damage, hitPoint, impactDirection.normalized, 1f);
            return;
        }

        Health health = null;
        if (EnemyHurtVolume.IsWeaponDamageTarget(other))
            health = other.GetComponentInParent<Health>();
        else if (CombatHitTagRules.PlayerAttackHitValidOnCollider(other))
            health = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();

        if (health == null || health.IsDead)
            return;

        if (!IsWithinHitCone(health.transform.position, forceCloseRange))
            return;

        int id = health.GetInstanceID();
        if (!damagedHealthIds.Add(id))
            return;

        var hitContext = DamageHitContext.AtPoint(
            DamageHitContext.ResolveHitPoint(other, source),
            -1,
            ownerRoot != null ? ownerRoot : source).AsSkillDamage().WithPenetration(penetration).WithElements(_element);
        bool applied = CombatHit.Apply(health, damage, in hitContext, HitFeedback.DamageOnly);

        Vector3 impactPoint = hitContext.WorldHitPoint ?? health.transform.position;
        PlayEnemyImpact(impactPoint);
        // 効いたときだけ反応と冷えを出す（弾かれた一撃でのけぞらせない）
        if (applied)
        {
            ApplyHitReaction(health);
            if (frostChillOnHit > 0 && !health.IsDead)
                FrostStatus.ApplyChill(health.gameObject, frostChillOnHit, frostFreezeScale);
        }

        // 着弾して爆発する弾は、1体当てたらそこで消える。
        if (destroyOnEnemyHit)
            Destroy(gameObject);
    }

    /// <summary>
    /// 敵への着弾演出。VFX と音を出すだけで、当たり判定は増やさない（範囲ダメージではない）。
    /// </summary>
    /// <summary>
    /// 敵への着弾演出。VFX と音を出すだけで、当たり判定は増やさない（範囲ダメージではない）。
    /// </summary>
    /// <summary>
    /// 敵への着弾。VFX・音と、設定されていれば<b>輪の中への範囲ダメージ</b>を出す。
    /// </summary>
    void PlayEnemyImpact(Vector3 worldPosition)
    {
        // 直撃した1体はもうダメージ済み。ここは「その隣」を拾う。
        ApplyImpactArea(worldPosition);
        InvokeImpactCallback(worldPosition);

        if (hitVfxPrefab != null)
        {
            // 弾の進行方向を背にして出すと、爆発が手前に開いて見える。
            Quaternion rot = fireDirection.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(-fireDirection, Vector3.up)
                : Quaternion.identity;

            GameObject vfx = Instantiate(hitVfxPrefab, worldPosition, rot);
            if (vfx != null)
            {
                ApplyHeavyImpactVfxScale(vfx);
                Destroy(vfx, hitVfxLifetimeSeconds);
            }
        }

        PlayImpactSfx(hitSfxClips, worldPosition, hitSfxVolume);
    }


    /// <summary>
    /// 進行方向の扇の中か。後ろの敵を巻き込まないための判定。
    ///
    /// <b>両方を同じ平面へ落とすこと。</b>以前は相手への向きだけを水平に潰し、
    /// 進行方向は 3D のまま比べていた ―― これだと<b>俯角がそのまま見込み角に足される</b>。
    /// 45° 見下ろして撃てば、真正面の敵でも 45° のハンデを背負うことになる。
    /// 魔術を頭上から放つようにしてからは毎発見下ろすので、
    /// 「体に当たって消えたのにダメージが入らない」がここから出ていた。
    /// </summary>
    bool IsWithinHitCone(Vector3 targetWorldPosition, bool forceCloseRange = false)
    {
        Vector3 origin = forceCloseRange && ownerRoot != null
            ? ownerRoot.position + Vector3.up * 1f
            : DamageSweepOrigin;

        Vector3 toTarget = targetWorldPosition - origin;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 1e-4f)
            return true;

        Vector3 forward = fireDirection;
        forward.y = 0f;
        // ほぼ真下・真上へ撃った弾には「前」が無い。
        // ここで falseを返すと、足元へ撃ち下ろした一発が必ず素通りになる。
        if (forward.sqrMagnitude < 1e-6f)
            return true;
        forward.Normalize();

        float dist = toTarget.magnitude;
        float maxAngle = forceCloseRange || dist <= closeRangeAssistRadius
            ? closeRangeMaxHitAngleDegrees
            : maxHitAngleDegrees;
        float angle = Vector3.Angle(forward, toTarget / dist);
        return angle <= maxAngle;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        ResolvePrefabReferences();
        CacheHitboxHome();
    }
#endif
}
