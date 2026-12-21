using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// つらら1本。岩棚からぶら下がり、衝撃値が溜まると落ちる。
///
/// 体験の目標（Docs/IcicleRoom_Design.md §1）:
///   「今、走ったら死ぬ。でも走らないとアイツを止められない」と思わせたい。
///
/// 石球部屋との関係:
/// ・石球部屋は「走れ」を教える。つらら部屋は「走るな」を教える。**同じ軸で正解が真逆**になる。
/// ・猶予 0.6 秒は石球部屋の「着地から転がり出すまで」と意図的に同じ数字にしてある。
///   体が覚えた 0.6 秒が、そのまま逆の行動で試される。
///
/// 設計上の決めごと:
/// ・**揺れ値はつらら1本ごとに持つ。**（§3-3）部屋一括メーターにすると全部同時に落ちて理不尽になる。
///   さらに揺れ値がそのまま震え幅と発光になるので、**UI に数字を出さずにメーターが絵になる**。
/// ・**減衰があるから「歩く」に意味が出る。**（§3-4）歩くは「何もしないこと」ではなく「冷ます」になる。
/// ・**ノックバックを入れない。**（§4）飛ばされた先にまたつららがあると、
///   プレイヤーは自分の判断で死んだと思えなくなる。怯みだけにする。
/// ・**落ちたら復活しない。**（§5-4）有限だから「先に全部落として安全を買う」が選択肢になる。
/// ・**敵への与ダメージをプレイヤーへの与ダメージより大きくする。**（§5-1）
///   これは敵の企てに割り込むための道具なので、道具として効かないと意味がない。
/// </summary>
[DisallowMultipleComponent]
public class Icicle : MonoBehaviour, IDungeonVibrationReceiver
{
    [System.Serializable] public class FloatEvent : UnityEvent<float> { }

    enum Phase { Hanging, Cracking, Falling, Spent }

    // =====================================================================
    [Header("揺れ（衝撃値の受け皿）")]

    [Tooltip("この値に達すると落下シーケンスが始まる。1.0 固定で運用し、調整は衝撃側で行う。")]
    [SerializeField, Min(0.1f)] float fallThreshold = 1.0f;

    [Tooltip("毎秒この値だけ揺れが減る。歩いていれば冷める。" +
             "長すぎると部屋が一度で死に、短すぎると溜める判断が成立しない。")]
    [SerializeField, Min(0f)] float decayPerSecond = 0.35f;

    [Tooltip("この距離より遠いプレイヤーの衝撃は無視する。0 なら無制限。" +
             "部屋の反対側の足音で落ちると因果が読めなくなる。")]
    [SerializeField, Min(0f)] float maxVibrationDistance = 0f;

    // =====================================================================
    [Header("予兆")]

    [Tooltip("ヒビが入ってから落ちるまで。**猶予の本体。0 にすると理不尽になる。**")]
    [SerializeField, Range(0f, 1.5f)] float crackSeconds = 0.30f;

    [Tooltip("最大に揺れているときの震え幅（m）。大きすぎると氷が柔らかく見える。")]
    [SerializeField, Min(0f)] float trembleAmplitude = 0.035f;

    [Tooltip("震えの速さ。")]
    [SerializeField, Min(1f)] float trembleFrequency = 26f;

    [Tooltip("ヒビ中の震えを何倍にするか。ここだけ明確に強くして『来る』と分からせる。")]
    [SerializeField, Min(1f)] float crackTrembleMultiplier = 3.0f;

    // =====================================================================
    [Header("光（三人称で天井を見ないので、床に危険を落とす）")]

    [Tooltip("真下の床を照らすライト。揺れると強くなる。" +
             "**TopDown カメラでは岩棚が消えるので、これが唯一の情報チャンネルになる。**（§7-6）")]
    [SerializeField] Light glowLight;

    [Tooltip("落ち着いているときの明るさ。")]
    [SerializeField, Min(0f)] float glowIdleIntensity = 1.0f;

    [Tooltip("落ちる直前の明るさ。")]
    [SerializeField, Min(0f)] float glowMaxIntensity = 3.2f;

    [Tooltip("発光マテリアルを持つ Renderer。無ければ自分の Renderer を使う。")]
    [SerializeField] Renderer glowRenderer;

    [Tooltip("Emission の色プロパティ名。URP/Lit なら _EmissionColor。")]
    [SerializeField] string emissionColorProperty = "_EmissionColor";

    [SerializeField] Color emissionIdle = new Color(0.18f, 0.62f, 1.00f) * 2.0f;
    [SerializeField] Color emissionMax  = new Color(0.65f, 0.90f, 1.00f) * 6.0f;

    // =====================================================================
    [Header("落下")]

    [Tooltip("落下の加速度。実際の重力より速い。氷は軽いが、尖った物は鋭く落ちてほしい。")]
    [SerializeField, Min(1f)] float fallGravity = 22f;

    [Tooltip("つららの長さ（先端までの距離）。0 なら Renderer から自動で測る。")]
    [SerializeField, Min(0f)] float icicleLength = 0f;

    [Tooltip("床を探すレイの層。ここに当たった高さで着弾する。")]
    [SerializeField] LayerMask groundMask = ~0;

    // =====================================================================
    [Header("当たり")]

    [Tooltip("先端の当たり半径。")]
    [SerializeField, Min(0.05f)] float hitRadius = 0.42f;

    [Tooltip("プレイヤーへの与ダメージ。**回復薬より小さく、かつ複数刺さりうるので石球(30)の半分。**")]
    [SerializeField, Min(0f)] float playerDamage = 15f;

    [Tooltip("敵への与ダメージ。**プレイヤーへの値より大きくてよい。**道具として効かないと意味がない。")]
    [SerializeField, Min(0f)] float enemyDamage = 40f;

    [Tooltip("敵に刺さったときのスタン。剣の通常ヒットより長い。前に出た見返り。")]
    [SerializeField, Range(0f, 6f)] float enemyStunSeconds = 2.5f;

    [Tooltip("**全つらら共通**の、プレイヤーが連続で刺さらないための間隔。" +
             "同時落下の2本目3本目で即死させないための保険。")]
    [SerializeField, Range(0f, 3f)] float playerHitCooldown = 0.8f;

    // =====================================================================
    [Header("床の予兆（どこに落ちるかを敵の攻撃と同じ言語で見せる）")]

    [Tooltip("床に着弾範囲の輪を出す。**敵の攻撃と同じ EnemyExpandingRangeTelegraph を使う。**" +
             "同じ見た目にすることで、プレイヤーは新しい記号を覚えずに済む。")]
    [SerializeField] bool showGroundTelegraph = true;

    [Tooltip("揺れがこの値を超えたら輪を出す。0 にすると49本ぶん常時出て読めなくなるし重い。" +
             "**輪が出ている ＝ こいつは溜まっている**、という意味を持たせる。")]
    [SerializeField, Range(0f, 0.95f)] float telegraphShowAtShake01 = 0.35f;

    [Tooltip("輪の色（外周＝着弾範囲）。")]
    [SerializeField] Color telegraphOutlineColor = new Color(0.55f, 0.90f, 1.00f, 0.95f);

    [Tooltip("塗りの色。塗りが外周に追いつくと着弾。")]
    [SerializeField] Color telegraphFillColor = new Color(0.25f, 0.65f, 1.00f, 0.35f);

    [Tooltip("ぶら下がっている間、塗りをここまでしか進めない。" +
             "**満タンにするのは落下中だけ**にして、『まだ落ちていない』と『もう落ちた』を区別する。")]
    [SerializeField, Range(0.1f, 0.95f)] float telegraphHangingFillCap = 0.65f;

    // =====================================================================
    [Header("着弾")]

    [Tooltip("砕けた破片（Icicle_Broken）。空なら破片は出ない。")]
    [SerializeField] GameObject brokenPrefab;

    [Tooltip("床に刺さって残る残骸（Icicle_Stub_*）。空なら何も残らない。")]
    [SerializeField] GameObject stubPrefab;

    [Tooltip("残骸が溶けて消えるまで。**永久に残すと部屋が針山になって通行不能になる。**")]
    [SerializeField, Min(0f)] float stubLifetime = 20f;

    [Tooltip("着弾エフェクト。")]
    [SerializeField] GameObject impactVfxPrefab;

    [Tooltip("着弾が周囲のつららに与える衝撃。**0 でない場合、つららが連鎖する。**" +
             "大きくすると1歩で部屋が全部落ちるので小さく保つこと。")]
    [SerializeField, Range(0f, 1f)] float chainStrength = 0.22f;
    [SerializeField, Min(0f)] float chainRadius = 2.6f;

    // =====================================================================
    [Header("再生（落ちたつららが生え直す）")]

    [Tooltip("落ちてから生え直すまでの秒数。**0 にすると復活しない。**\n\n" +
             "設計書 §5-4 では『落ちたら復活しない』にしていた。\n" +
             "有限だからこそ『先に全部落として安全を買う』が選択肢になる、という理屈だった。\n" +
             "復活させると、その代わりに部屋が枯れなくなり、\n" +
             "何度でも同じ場所で駆け引きができる。どちらが良いかは触って決める。")]
    [SerializeField, Min(0f)] float regrowSeconds = 8f;

    [Tooltip("生えてくるのにかかる時間。0 にすると突然現れて、何が起きたか読めない。")]
    [SerializeField, Range(0f, 3f)] float regrowGrowSeconds = 0.7f;

    [Tooltip("生え直した直後、この秒数は衝撃を受け付けない。" +
             "生えた瞬間にまた落ちると、走り続けているだけで無限に降ってくる。")]
    [SerializeField, Range(0f, 5f)] float regrowSafeSeconds = 1.0f;

    // =====================================================================
    [Header("音")]
    [Tooltip("ヒビ・落下の音を鳴らす。無ければ自動で探す。着弾音はここでは鳴らさない（下記）。")]
    [SerializeField] AudioSource audioSource;

    [Tooltip("ヒビが入る音。AMP_Ice_Cast_06 など。")]
    [SerializeField] AudioClip crackClip;

    [Tooltip("落下しはじめる音。空でもよい。")]
    [SerializeField] AudioClip fallClip;

    [Tooltip("床や敵に当たる音。AMP_Ice_Impact_01。\n" +
             "**着弾音だけは切り離して鳴らす。**\n" +
             "つららは着弾と同時に消える（または隠れる）ので、\n" +
             "自分の AudioSource で鳴らすと音が途中で切れる。\n" +
             "さらに音源としても、鳴るべきは天井ではなく**砕けた床の位置**。")]
    [SerializeField] AudioClip impactClip;

    [SerializeField, Range(0f, 1f)] float impactVolume = 0.9f;

    [Tooltip("音程のばらつき。49本が同じ音だと機械的に聞こえる。")]
    [SerializeField] Vector2 impactPitchRange = new Vector2(0.90f, 1.14f);

    [Tooltip("着弾音が聞こえなくなる距離。部屋の対辺が32mなので、少し内側に収める。")]
    [SerializeField, Min(1f)] float impactSoundMaxDistance = 26f;

    // =====================================================================
    [Header("演出フック")]
    [Tooltip("揺れ 0〜1 を毎フレーム流す。水滴の速さなどを繋ぐ。")]
    [SerializeField] FloatEvent onShake01Changed;
    [SerializeField] UnityEvent onCrack;
    [SerializeField] UnityEvent onFallStart;
    [SerializeField] UnityEvent onImpact;
    [SerializeField] UnityEvent onHitPlayer;
    [SerializeField] UnityEvent onHitEnemy;
    [Tooltip("生え直した瞬間。氷が結晶化する演出などを繋ぐ。")]
    [SerializeField] UnityEvent onRegrow;

    // =====================================================================
    Phase phase = Phase.Hanging;
    float shake;                 // 0 〜 fallThreshold
    float timer;
    float fallVelocity;
    float lastReportedShake01 = -1f;

    Vector3 restLocalPosition;
    Vector3 restWorldPosition;
    float resolvedLength;
    float groundY;
    bool groundResolved;
    bool placementInitialized;

    EnemyExpandingRangeTelegraph telegraph;
    float dropStartTime;      // ヒビが入った時刻
    float impactEta;          // ヒビから着弾までの見込み秒数

    Transform originalParent;         // 落下時に親を外すので、生え直すために覚えておく
    Quaternion restLocalRotation;
    Vector3 restLocalScale;
    Renderer[] ownRenderers;
    float acceptVibrationAfter;       // 生え直した直後の無反応時間

    Transform player;
    Health playerHealth;
    MaterialPropertyBlock mpb;

    /// <summary>全つらら共通。1本刺さったら、しばらく他のつららもプレイヤーに当たらない。</summary>
    static float sharedPlayerHitUntil;

    static readonly List<Collider> ScratchPlayerColliders = new List<Collider>(8);

    public bool HasFallen => phase == Phase.Spent;

    /// <summary>0〜1 に正規化した揺れ。演出とデバッグ用。</summary>
    public float Shake01 => fallThreshold <= 0f ? 0f : Mathf.Clamp01(shake / fallThreshold);

    // ---------------------------------------------------------------- 生成
    void Awake()
    {
        // ローカル座標は親がどこへ動いても変わらないので、ここで取ってよい。
        restLocalPosition = transform.localPosition;
        restLocalRotation = transform.localRotation;
        restLocalScale    = transform.localScale;
        originalParent    = transform.parent;
        ownRenderers      = GetComponentsInChildren<Renderer>(true);

        resolvedLength = icicleLength;
        if (resolvedLength <= 0f)
        {
            var r = GetComponentInChildren<Renderer>();
            resolvedLength = r != null ? Mathf.Max(0.2f, r.bounds.size.y) : 1.2f;
        }

        if (glowRenderer == null) glowRenderer = GetComponentInChildren<Renderer>();
        if (audioSource == null) audioSource = GetComponent<AudioSource>();
        mpb = new MaterialPropertyBlock();

        ApplyVisuals(0f);

        // ★ ワールド座標と床の高さは Awake で確定させてはいけない。
        //
        // ダンジョン生成器はプレハブを生成してから所定の位置へ動かす。
        // Awake はその移動より前に走るので、ここで transform.position を掴むと
        // 「部屋が原点にあった時の座標」で固定される。
        // 実際、生成されたダンジョンで**判定位置が実位置から 30.86m ずれて**いて、
        // 真下で走っても衝撃が1本にも届かなかった。
        // 手で部屋を置いたテストシーンでは動いていたので、そこでは発覚しなかった。
        //
        // → 初回 Update まで遅らせる。そこまで来れば配置は必ず終わっている。
    }

    /// <summary>配置が終わってから1度だけ走る。<see cref="Awake"/> のコメント参照。</summary>
    void InitPlacementOnce()
    {
        if (placementInitialized) return;
        placementInitialized = true;
        restWorldPosition = transform.position;
        ResolveGround();
    }

    void OnEnable()  => DungeonVibration.Register(this);

    void OnDisable()
    {
        DungeonVibration.Unregister(this);
        DisposeTelegraph();   // 輪は自前の GameObject なので、消し忘れると床に残る
    }

    /// <summary>
    /// 落下の終点（床の高さ）を決める。毎フレーム Raycast しないよう1度だけ。
    ///
    /// **キャラクターに当たった分は捨てる。**
    /// 単純な Raycast だと、真下にたまたま敵やプレイヤーが立っていた瞬間に
    /// 「その頭が床」だと判定してしまい、つららが空中で着弾して消える。
    /// 床は動かないものであるべきなので、Health か CharacterController を持つ側は無視する。
    /// </summary>
    void ResolveGround()
    {
        Vector3 from = transform.position + Vector3.up * 0.2f;
        RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, 200f, groundMask,
                                               QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null) continue;
            if (c.GetComponentInParent<Health>() != null) continue;              // 敵・プレイヤー
            if (c.GetComponentInParent<CharacterController>() != null) continue; // 同上
            // 一番高い（＝一番手前の）床を採る
            if (hits[i].point.y > best) { best = hits[i].point.y; found = true; }
        }

        if (found)
        {
            groundY = best;
            groundResolved = true;
        }
        else
        {
            groundY = transform.position.y - 20f;   // 見つからなければ落ちきって消えるだけ
            groundResolved = false;
        }
    }

    // ------------------------------------------------------- 衝撃値の受け取り

    /// <summary>
    /// **キャッシュせず毎回 transform から取る。**
    /// 生成器がプレハブを後から動かすため、初期化時に固定すると位置がずれる（<see cref="Awake"/> 参照）。
    /// ぶら下がっている間は震え（最大 3.5cm）以外に動かないので、毎回読んでも結果は同じ。
    /// </summary>
    Vector3 IDungeonVibrationReceiver.VibrationWorldPosition => transform.position;

    bool IDungeonVibrationReceiver.WantsVibration => phase == Phase.Hanging;

    void IDungeonVibrationReceiver.ReceiveVibration(float amount, in DungeonVibration.Pulse pulse)
    {
        if (phase != Phase.Hanging) return;
        if (Time.time < acceptVibrationAfter) return;   // 生え直した直後は反応しない

        // バス側と同じく水平距離で見る。高さを混ぜると真上の足音が届かなくなる。
        // 位置はキャッシュせず transform から取る（生成器が後から部屋を動かすため）。
        if (maxVibrationDistance > 0f)
        {
            Vector3 d = pulse.Position - transform.position; d.y = 0f;
            if (d.sqrMagnitude > maxVibrationDistance * maxVibrationDistance) return;
        }

        shake += amount;
        if (shake >= fallThreshold) BeginCrack();
    }

    // ---------------------------------------------------------------- 更新
    void Update()
    {
        InitPlacementOnce();   // 配置が終わってから床とワールド座標を確定させる

        switch (phase)
        {
            case Phase.Hanging:  TickHanging();  break;
            case Phase.Cracking: TickCracking(); break;
            case Phase.Falling:  TickFalling();  break;
        }
    }

    void TickHanging()
    {
        if (shake > 0f)
            shake = Mathf.Max(0f, shake - decayPerSecond * Time.deltaTime);

        float s = Shake01;
        ApplyTremble(s, 1f);
        ApplyVisuals(s);

        // 溜まってきたら床に輪を出す。冷めたら消す。
        if (s >= telegraphShowAtShake01)
        {
            EnsureTelegraph();
            // 出はじめを 0 にすると、輪が出た瞬間だけ塗りが飛んで見える。
            // 表示閾値〜1.0 を 0〜上限 に伸ばして、連続に見せる。
            float t = Mathf.InverseLerp(telegraphShowAtShake01, 1f, s);
            SetTelegraphFill(t * telegraphHangingFillCap);
        }
        else DisposeTelegraph();
    }

    void TickCracking()
    {
        ApplyTremble(1f, crackTrembleMultiplier);
        ApplyVisuals(1f);
        UpdateFallTelegraph();

        timer -= Time.deltaTime;
        if (timer > 0f) return;

        phase = Phase.Falling;
        fallVelocity = 0f;
        transform.localPosition = restLocalPosition;   // 震えの残りを消してから落とす
        transform.SetParent(null, true);               // 岩棚が動いても落下が歪まないように外す
        PlayOneShot(fallClip);
        onFallStart.Invoke();
    }

    void TickFalling()
    {
        UpdateFallTelegraph();

        fallVelocity += fallGravity * Time.deltaTime;
        float step = fallVelocity * Time.deltaTime;

        Vector3 p = transform.position;
        p.y -= step;
        transform.position = p;

        if (TryHitCharacters()) return;

        if (TipY() <= groundY)
        {
            Vector3 impactPoint = new Vector3(p.x, groundY, p.z);
            Impact(impactPoint);
        }
        else if (!groundResolved && restWorldPosition.y - p.y > 40f)
        {
            Spend();   // 床が見つからなかった保険
        }
    }

    float TipY() => transform.position.y - resolvedLength;

    Vector3 TipPosition()
    {
        Vector3 p = transform.position;
        p.y -= resolvedLength;
        return p;
    }

    // ---------------------------------------------------------------- 見た目
    void ApplyTremble(float shake01, float multiplier)
    {
        if (trembleAmplitude <= 0f || shake01 <= 0f)
        {
            if (transform.localPosition != restLocalPosition)
                transform.localPosition = restLocalPosition;
            return;
        }

        // shake01 の2乗にして、溜まりはじめは静かに、直前で急に暴れさせる。
        // 線形だと「そろそろ落ちる」が読めない。
        float amp = trembleAmplitude * shake01 * shake01 * multiplier;
        float t = Time.time * trembleFrequency;
        transform.localPosition = restLocalPosition + new Vector3(
            (Mathf.PerlinNoise(t, 0.37f) - 0.5f) * 2f * amp,
            0f,
            (Mathf.PerlinNoise(0.71f, t) - 0.5f) * 2f * amp);
    }

    void ApplyVisuals(float shake01)
    {
        if (glowLight != null)
            glowLight.intensity = Mathf.Lerp(glowIdleIntensity, glowMaxIntensity, shake01);

        if (glowRenderer != null && !string.IsNullOrEmpty(emissionColorProperty))
        {
            // 初期化前に呼ばれることがある（生成器がプレハブを配置する順序、
            // 再生中のドメインリロード等）。null のまま GetPropertyBlock に渡すと
            // 毎フレーム ArgumentNullException(dest) が出てログが埋まる。
            if (mpb == null)
                mpb = new MaterialPropertyBlock();

            glowRenderer.GetPropertyBlock(mpb);
            mpb.SetColor(emissionColorProperty, Color.Lerp(emissionIdle, emissionMax, shake01));
            glowRenderer.SetPropertyBlock(mpb);
        }

        // 水滴の速さなどを繋ぐ。変化したときだけ流す。
        if (!Mathf.Approximately(shake01, lastReportedShake01))
        {
            lastReportedShake01 = shake01;
            onShake01Changed.Invoke(shake01);
        }
    }

    // ------------------------------------------------------------ 床の予兆
    //
    // 敵の攻撃と同じ EnemyExpandingRangeTelegraph を使う。
    // 外周＝着弾範囲 / 塗りが追いつく＝残り時間、という語彙は既にゲーム内に存在するので、
    // つらら専用の記号を新しく覚えさせずに済む。
    //
    // 輪の半径は **実際の当たり半径そのまま**にしてある。
    // 見やすさのために大きく描くと「避けたのに当たった」「当たる位置なのに当たらない」が起きて、
    // 背骨の「負けた理由が後から分かる」を壊す。

    Vector3 LandingPoint()
    {
        Vector3 p = transform.position;
        return new Vector3(p.x, groundY, p.z);
    }

    void EnsureTelegraph()
    {
        if (!showGroundTelegraph) return;
        if (telegraph != null) { telegraph.SetWorldCenter(LandingPoint()); return; }
        telegraph = EnemyExpandingRangeTelegraph.SpawnCircle(
            LandingPoint(), hitRadius, telegraphOutlineColor, telegraphFillColor);
    }

    void SetTelegraphFill(float fill01)
    {
        if (telegraph == null) return;
        telegraph.SetFill01(Mathf.Clamp01(fill01));
    }

    /// <summary>ヒビ〜落下中。塗りが外周に追いついた瞬間が着弾。</summary>
    void UpdateFallTelegraph()
    {
        if (telegraph == null) return;
        float t = impactEta <= 0.001f ? 1f : (Time.time - dropStartTime) / impactEta;
        // ぶら下がり中の上限から先を、着弾までの残り時間で埋める
        SetTelegraphFill(Mathf.Lerp(telegraphHangingFillCap, 1f, Mathf.Clamp01(t)));
    }

    void DisposeTelegraph()
    {
        if (telegraph == null) return;
        telegraph.Dispose();
        telegraph = null;
    }

    // ---------------------------------------------------------------- 落下開始
    void BeginCrack()
    {
        if (phase != Phase.Hanging) return;
        InitPlacementOnce();          // 強制落下が Update より先に来ても床を確定させる
        phase = Phase.Cracking;
        timer = crackSeconds;
        shake = fallThreshold;
        restWorldPosition = transform.position;

        // ヒビ〜着弾までの見込み時間。輪の塗りをこれで進める。
        // 自由落下 h = ½gt² を解いて t = √(2h/g)。
        float h = Mathf.Max(0.05f, TipY() - groundY);
        impactEta = crackSeconds + Mathf.Sqrt(2f * h / Mathf.Max(1f, fallGravity));
        dropStartTime = Time.time;

        EnsureTelegraph();
        PlayOneShot(crackClip);
        onCrack.Invoke();
    }

    /// <summary>外部（デバッグ・演出）から強制的に落とす。</summary>
    [ContextMenu("Drop Now")]
    public void DropNow() => BeginCrack();

    // ---------------------------------------------------------------- 当たり
    bool TryHitCharacters()
    {
        Vector3 tip = TipPosition();

        if (TryHitPlayer(tip)) return true;
        if (TryHitEnemy(tip)) return true;
        return false;
    }

    bool TryHitPlayer(Vector3 tip)
    {
        if (playerDamage <= 0f) return false;
        if (Time.time < sharedPlayerHitUntil) return false;

        ResolvePlayer();
        if (player == null || playerHealth == null || playerHealth.IsDead) return false;

        // 足元から頭までの線分に対して判定する。点で見ると高速落下で貫通する。
        Vector3 foot = player.position;
        Vector3 head = player.position + Vector3.up * 1.9f;
        if (SqrDistancePointSegment(tip, foot, head) > hitRadius * hitRadius) return false;

        sharedPlayerHitUntil = Time.time + playerHitCooldown;

        var ctx = DamageHitContext.AtPoint(tip, -1, transform);
        playerHealth.TakeDamage(playerDamage, in ctx);

        // **ノックバックは入れない。**（§4）
        // 吹き飛ばすと隣のつららの下に飛ばされて連鎖死し、
        // 「自分の判断で死んだ」と思えなくなる。

        onHitPlayer.Invoke();
        Impact(tip);
        return true;
    }

    bool TryHitEnemy(Vector3 tip)
    {
        if (enemyDamage <= 0f) return false;

        Collider[] hits = Physics.OverlapSphere(tip, hitRadius, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider col = hits[i];
            if (col == null) continue;
            if (EnemySolidBody.IsBlockingCollider(col)) continue;   // 押し出し用の胴体は無視
            if (!TryResolveEnemy(col, out Health health)) continue;

            var ctx = DamageHitContext.AtPoint(DamageHitContext.ResolveHitPoint(col, transform), -1, transform);
            if (health.WouldBlockIncomingDamage(in ctx)) continue;

            health.TakeDamage(enemyDamage, in ctx);

            // 敵の企てに割り込むのがこの装置の存在理由。刺さったら必ず止める。
            // ※ 突進中（EnemyTelegraphedSpinCharge の Dash 相当）の物理停止は
            //    今回のスコープ外。Dash ループはスタンを見ていないので滑り続ける。
            //    設計背骨の未決事項7「中断のシステム化」として別件で扱う。
            var vitality = health as EnemyCombatVitality ?? health.GetComponent<EnemyCombatVitality>();
            if (vitality != null && enemyStunSeconds > 0f)
                vitality.TryBeginForcedTimedStun(enemyStunSeconds);

            onHitEnemy.Invoke();
            Impact(tip);
            return true;
        }
        return false;
    }

    static bool TryResolveEnemy(Collider col, out Health health)
    {
        health = null;
        if (EnemyHurtVolume.IsWeaponDamageTarget(col))
        {
            health = col.GetComponentInParent<Health>();
            return health != null && !health.IsDead;
        }
        if (!CombatHitTagRules.PlayerAttackHitValidOnCollider(col)) return false;
        health = col.GetComponentOrNull<Health>() ?? col.GetComponentInParent<Health>();
        return health != null && !health.IsDead;
    }

    static float SqrDistancePointSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float len2 = ab.sqrMagnitude;
        if (len2 < 1e-6f) return (p - a).sqrMagnitude;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
        return (p - (a + ab * t)).sqrMagnitude;
    }

    void ResolvePlayer()
    {
        if (player != null) return;
        var go = GameObject.FindWithTag("Player");
        if (go == null) return;
        player = go.transform;
        playerHealth = go.GetComponent<Health>();
    }

    // ---------------------------------------------------------------- 着弾
    void Impact(Vector3 point)
    {
        if (phase == Phase.Spent) return;

        // 天井ではなく、砕けた床の位置から鳴らす
        PlayDetached(impactClip, point, impactVolume,
                     Random.Range(impactPitchRange.x, impactPitchRange.y),
                     impactSoundMaxDistance);

        if (impactVfxPrefab != null)
            Instantiate(impactVfxPrefab, point, Quaternion.identity);

        if (brokenPrefab != null)
        {
            GameObject debris = Instantiate(brokenPrefab, point + Vector3.up * 0.15f, transform.rotation);
            IgnoreCollisionWithPlayer(debris);
            Destroy(debris, 6f);
        }

        if (stubPrefab != null && stubLifetime > 0f)
        {
            // 先端が床に刺さり、折れた根元が上を向いて残る。
            // 「ここはもう安全」の記録が世界に残る（§5-3）。
            var stub = Instantiate(stubPrefab, point,
                Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            Destroy(stub, stubLifetime);
        }

        // 着弾が隣のつららを起こす。小さく保たないと1歩で部屋が全部落ちる。
        if (chainStrength > 0f)
            DungeonVibration.EmitDebrisImpact(point, chainStrength, chainRadius, transform);

        onImpact.Invoke();
        Spend();
    }

    /// <summary>落ちきった。**復活しない。**（§5-4 有限性）</summary>
    void Spend()
    {
        phase = Phase.Spent;
        DisposeTelegraph();
        DungeonVibration.Unregister(this);
        if (glowLight != null) glowLight.enabled = false;   // 消えた床＝今は安全

        if (regrowSeconds > 0f)
        {
            SetRenderersVisible(false);
            StartCoroutine(RegrowRoutine());
        }
        else
        {
            Destroy(gameObject);
        }
    }

    /// <summary>
    /// 落ちたつららを生やし直す。
    ///
    /// **生えた瞬間にまた落ちないよう <see cref="regrowSafeSeconds"/> の猶予を置く。**
    /// これが無いと、走り続けているだけで同じ場所から無限に降ってきて、
    /// 「走るな」ではなく「この部屋に入るな」になってしまう。
    /// </summary>
    System.Collections.IEnumerator RegrowRoutine()
    {
        yield return new WaitForSeconds(regrowSeconds);

        // 落下時に親を外してあるので戻す。ローカル値は Awake で控えてある。
        transform.SetParent(originalParent, false);
        transform.localPosition = restLocalPosition;
        transform.localRotation = restLocalRotation;
        transform.localScale    = restLocalScale;

        shake = 0f;
        timer = 0f;
        fallVelocity = 0f;
        lastReportedShake01 = -1f;
        phase = Phase.Hanging;
        acceptVibrationAfter = Time.time + regrowSafeSeconds;

        if (glowLight != null) glowLight.enabled = true;
        SetRenderersVisible(true);
        ApplyVisuals(0f);
        DungeonVibration.Register(this);
        onRegrow.Invoke();

        // 伸びながら生える。いきなり現れると何が起きたか読めない。
        if (regrowGrowSeconds > 0f)
        {
            float t = 0f;
            while (t < regrowGrowSeconds)
            {
                t += Time.deltaTime;
                float k = Mathf.SmoothStep(0.05f, 1f, t / regrowGrowSeconds);
                transform.localScale = new Vector3(restLocalScale.x,
                                                   restLocalScale.y * k,
                                                   restLocalScale.z);
                yield return null;
            }
            transform.localScale = restLocalScale;
        }
    }

    void SetRenderersVisible(bool visible)
    {
        if (ownRenderers == null) return;
        for (int i = 0; i < ownRenderers.Length; i++)
            if (ownRenderers[i] != null) ownRenderers[i].enabled = visible;
    }

    static void IgnoreCollisionWithPlayer(GameObject debrisRoot)
    {
        if (debrisRoot == null) return;
        var playerGo = GameObject.FindWithTag("Player");
        if (playerGo == null) return;

        ScratchPlayerColliders.Clear();
        playerGo.GetComponentsInChildren(true, ScratchPlayerColliders);
        var debrisCols = debrisRoot.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < debrisCols.Length; i++)
        {
            if (debrisCols[i] == null || debrisCols[i].isTrigger) continue;
            for (int k = 0; k < ScratchPlayerColliders.Count; k++)
            {
                var pc = ScratchPlayerColliders[k];
                if (pc == null || pc.isTrigger) continue;
                Physics.IgnoreCollision(debrisCols[i], pc, true);
            }
        }
    }

    void PlayOneShot(AudioClip clip)
    {
        if (clip == null || audioSource == null) return;
        audioSource.PlayOneShot(clip);
    }

    /// <summary>
    /// 発生源から切り離して1回だけ鳴らす。
    /// つらら本体は着弾と同時に消えるので、本体の AudioSource では最後まで鳴らせない。
    /// <c>AudioSource.PlayClipAtPoint</c> は 3D の設定を細かく指定できないので自前で作る。
    /// </summary>
    static void PlayDetached(AudioClip clip, Vector3 position, float volume,
                            float pitch, float maxDistance)
    {
        if (clip == null) return;

        var go = new GameObject("IcicleImpactSfx");
        go.transform.position = position;

        var src = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(src);
        src.clip = clip;
        src.volume = volume;
        src.pitch = pitch;
        src.spatialBlend = 1f;                       // 完全に3D。どこで割れたかを耳で分かるように
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = 2f;
        src.maxDistance = maxDistance;
        src.dopplerLevel = 0f;                       // 落下物にドップラーが乗ると不自然に鳴く
        src.playOnAwake = false;
        src.Play();

        // ピッチを下げると再生時間が伸びるので、その分待ってから消す。
        // Destroy の遅延は timeScale に従うため、スロー中・ポーズ中は実時間で数える方に任せる。
        go.AddComponent<CombatOneShotAudioAutoRelease>()
          .Arm(clip.length / Mathf.Max(0.05f, Mathf.Abs(pitch)) + 0.2f);
    }

    // ---------------------------------------------------------------- デバッグ
    void OnDrawGizmosSelected()
    {
        float len = icicleLength;
        if (len <= 0f)
        {
            var r = GetComponentInChildren<Renderer>();
            len = r != null ? r.bounds.size.y : 1.2f;
        }
        Vector3 tip = transform.position + Vector3.down * len;

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(tip, hitRadius);

        Gizmos.color = new Color(0.2f, 0.7f, 1f, 0.5f);
        Vector3 from = Application.isPlaying ? restWorldPosition : transform.position;
        Gizmos.DrawLine(from, new Vector3(from.x, Application.isPlaying ? groundY : from.y - 4f, from.z));

        if (Application.isPlaying)
        {
            Gizmos.color = Color.Lerp(Color.white, Color.red, Shake01);
            Gizmos.DrawWireCube(transform.position + Vector3.up * 0.35f,
                                new Vector3(0.5f * Shake01, 0.08f, 0.1f));
        }
    }
}
