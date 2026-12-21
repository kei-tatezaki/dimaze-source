using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// 状態異常「冷え → 凍結」。プレイヤーにも敵にも同じ部品を付ける（実行時に AddComponent しない）。
///
/// 流れ（design/数値の作り直し_敵・武器・スキル_設計.md §5.5）:
///   冷えの付く攻撃（氷槍）が当たる → 冷え 1 段（プレイヤーは移動が少し遅くなる。霜が舞う）
///   冷えが <see cref="chillToFreeze"/> 段たまる → 凍結（氷に包まれて動けない）
///   凍結中に冷えの無い攻撃で殴られる → 氷が割れて解ける
///   凍結が解けたあと <see cref="immunitySeconds"/> 秒は冷えが付かない（はめ殺し防止）
///   プレイヤーはボタン連打で早く解ける
///
/// 動けなくする仕組みは既存のものを借りる:
///   プレイヤー … <see cref="PlayerKnockbackController.TryBeginFreeze"/>（のけぞりの止め方。
///                 攻撃・回避・スキル・ドレインホールは全部ここを見て止まる）
///   敵         … <see cref="EnemyCombatVitality.TryBeginForcedTimedStun"/>（全 AI が見るスタン。
///                 詠唱中なら切れ、転移もしない）＋ Animator を止めて固まった絵にする
///
/// 同じ一斉射の 3 本目が凍った相手に当たっても割らないよう、
/// 「冷えの付く当たり」は割る判定から外す（<see cref="ApplyChill"/> が同じフレームの被弾を打ち消す）。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)]
public sealed class FrostStatus : MonoBehaviour
{
    [Header("冷え")]
    [Tooltip("凍結までに要る冷えの段数。")]
    [SerializeField, Min(1)] int chillToFreeze = 2;
    [Tooltip("最後に冷えが付いてから、この秒数で冷えが消える。")]
    [SerializeField, Min(0.1f)] float chillDecaySeconds = 1.5f;
    [Tooltip("冷え 1 段以上のときの移動速度（プレイヤーだけ）。")]
    [SerializeField, Range(0.1f, 1f)] float chillMoveSpeedMultiplier = 0.7f;

    [Header("凍結")]
    [Tooltip("凍結の秒数。プレイヤー 1.0 / 敵 2.0 / ボス 1.0 が設計の値。")]
    [SerializeField, Min(0.1f)] float freezeSeconds = 1f;
    [Tooltip("凍結が解けてから、冷えが付かない秒数。")]
    [SerializeField, Min(0f)] float immunitySeconds = 1.5f;

    [Tooltip("凍った直後、この秒数だけは冷えの当たり（凍らせた一斉射の同じ弾など）で割れない。過ぎたら何で殴られても割れる。")]
    [SerializeField, Min(0f)] float freezeHitGraceSeconds = 0.15f;

    [Header("連打で早く解く（プレイヤーだけ）")]
    [SerializeField, Min(0f)] float mashSecondsPerPress = 0.1f;
    [SerializeField, Min(0f)] float maxMashSeconds = 0.5f;

    [Header("見た目")]
    [Tooltip("凍結中に体を包む氷の材質（半透明の水色）。空なら殻を出さない。")]
    [SerializeField] Material shellMaterial;
    [Tooltip("体の大きさに対する氷の殻の大きさ。")]
    [SerializeField, Min(0.5f)] float shellPadding = 1.12f;
    [SerializeField] Color frostColor = new(0.72f, 0.9f, 1f, 1f);
    [Tooltip("霜・霧・粉の粒の材質（柔らかい丸の半透明。FX_IceSpearImpact の FrostPuff と同じ物）。空なら実行時に作る。")]
    [SerializeField] Material particleMaterial;

    [Header("見た目 ― 氷の結晶（凍結中に体から生える）")]
    [Tooltip("体の周りに生やす氷柱のメッシュ（Icicle_Set の Stub など）。空なら結晶なし。")]
    [SerializeField] Mesh[] crystalMeshes;
    [SerializeField] Material crystalMaterial;
    [SerializeField, Range(0, 32)] int crystalCount = 16;
    [Tooltip("結晶 1 本の長さ（体の高さに対する割合）。")]
    [SerializeField, Range(0.05f, 0.8f)] float crystalLengthRatio = 0.45f;

    [Header("見た目 ― 大きな氷の塊（2026-10-03）")]
    [Tooltip("ON: 体を大きなギザギザの氷の塊に閉じ込める（太い氷の柱を何本も束ねた形）。OFF なら従来のカプセルの殻。")]
    [SerializeField] bool useIceBlock = true;
    [Tooltip("氷の塊の幅（体の幅に対する倍率）。")]
    [SerializeField, Min(0.5f)] float blockWidthScale = 1.7f;
    [Tooltip("氷の塊の高さ（体の高さに対する倍率）。頂のギザギザはこの上に少し出る。")]
    [SerializeField, Min(0.5f)] float blockHeightScale = 1.3f;
    [Tooltip("塊を作る氷の柱の本数。")]
    [SerializeField, Range(4, 24)] int blockPillarCount = 13;
    [Tooltip("砕けたときに飛び散る氷の塊の数。")]
    [SerializeField, Range(4, 60)] int blockShardCount = 28;

    [Header("見た目 ― 砕ける（時間で解けても、殴られて割れても同じ）")]
    [Tooltip("砕けたときに出す氷の破片の演出（FX_IceSpearImpact など）。体の大きさに合わせて拡大する。")]
    [SerializeField] GameObject shatterVfxPrefab;
    [SerializeField, Min(0.1f)] float shatterVfxScale = 1.6f;
    [SerializeField, Range(0, 60)] int shatterChunkCount = 22;

    [Header("音")]
    [SerializeField] AudioClip chillClip;
    [SerializeField, Range(0f, 1f)] float chillVolume = 0.45f;
    [SerializeField] AudioClip freezeClip;
    [SerializeField, Range(0f, 1f)] float freezeVolume = 0.85f;
    [SerializeField] AudioClip shatterClip;
    [Tooltip("割れる音の候補（毎回ランダム）。空でなければ shatterClip より優先。")]
    [SerializeField] AudioClip[] shatterClipVariants;
    [SerializeField, Range(0f, 1f)] float shatterVolume = 0.9f;

    [Header("参照（空なら自動取得）")]
    [SerializeField] Health health;
    [SerializeField] PlayerKnockbackController playerKnockback;
    [SerializeField] EnemyCombatVitality enemyVitality;

    [SerializeField] bool logState;

    int _chill;
    float _chillUntil;
    bool _frozen;
    float _frozenAtTime;
    int _frozenAtFrame;
    float _freezeRemaining;
    float _immuneUntil;
    float _mashedSeconds;
    bool _damagedThisFrame;
    bool _frostHitThisFrame;

    /// <summary>次に凍るときの凍結時間の倍率。冷えを積んでいる間に当たった槍のうち、いちばん大きい倍率を採る。</summary>
    float _pendingFreezeScale = 1f;

    /// <summary>今の凍結の全長（秒）。倍率を掛けた後の値。アニメを止める判定の基準にする。</summary>
    float _freezeTotal;

    // 凍った瞬間にぱっと光り、あとは氷の中でゆっくり脈打つ（2026-10-04）
    readonly System.Collections.Generic.List<MeshRenderer> _blockRenderers = new System.Collections.Generic.List<MeshRenderer>();
    MaterialPropertyBlock _shellGlowBlock;
    float _glowFlash;
    static readonly int ShellEmissionColorId = Shader.PropertyToID("_EmissionColor");

    Animator[] _animators;
    float[] _animatorSpeeds;
    GameObject _shell;        // 殻と結晶をまとめた根（拡大縮小しない）
    Transform _shellBody;     // 半透明の殻（カプセル）
    float _shellGrow;
    Vector3 _shellTargetScale;
    Bounds _shellBounds;
    ParticleSystem _frostMotes;

    static FrostStatus s_player;

    /// <summary>プレイヤーの移動速度に掛ける倍率（冷え中は 1 未満）。SimplePlayerController が読む。</summary>
    public static float PlayerMoveSpeedMultiplier =>
        PlayerSlowMultiplier
        * RunBoons.MoveSpeedMul();                  // 恵み「速い足」（掛け算で共存）

    /// <summary>減速だけの倍率（冷え・草）。走れなくする判定はこちらを読む（恵みで判定がずれないように）。</summary>
    public static float PlayerSlowMultiplier =>
        (s_player != null && s_player.isActiveAndEnabled && s_player._chill > 0 && !s_player._frozen
            ? s_player.chillMoveSpeedMultiplier
            : 1f)
        * GrassEntangle.PlayerMoveSpeedMultiplier;   // 草にからまっている間も遅く（2026-11-16）

    public bool IsPlayer => playerKnockback != null;
    public bool IsFrozen => _frozen;
    public int ChillStacks => _chill;
    public bool IsImmune => Time.time < _immuneUntil;

    /// <summary>凍結した瞬間・解けた瞬間（割れた＝true）。演出やログ用。</summary>
    public event System.Action Frozen;
    public event System.Action<bool> Thawed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_player = null;

    /// <summary>
    /// 相手に冷えを付ける。相手に <see cref="FrostStatus"/> が無ければ何もしない。
    /// <b>ダメージを入れた後に呼ぶこと</b>（同じフレームの被弾を「冷えの当たり」として扱い、氷を割らないため）。
    /// </summary>
    public static bool ApplyChill(GameObject target, int stacks, float freezeSecondsScale = 1f)
    {
        if (target == null || stacks <= 0)
            return false;

        FrostStatus status = target.GetComponentInParent<FrostStatus>();
        if (status == null)
            status = target.GetComponentInChildren<FrostStatus>();
        return status != null && status.AddChill(stacks, freezeSecondsScale);
    }

    void Awake()
    {
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>();
        if (playerKnockback == null)
            playerKnockback = this.GetComponentOrNull<PlayerKnockbackController>()
                ?? GetComponentInChildren<PlayerKnockbackController>(true);
        if (enemyVitality == null)
            enemyVitality = health as EnemyCombatVitality ?? GetComponent<EnemyCombatVitality>();

        if (IsPlayer)
            s_player = this;
    }

    void OnEnable()
    {
        if (health != null)
        {
            health.DamageApplied -= HandleDamageApplied;
            health.DamageApplied += HandleDamageApplied;
        }
    }

    void OnDisable()
    {
        if (health != null)
            health.DamageApplied -= HandleDamageApplied;

        if (_frozen)
            EndFreeze(shattered: false, silent: true);
        _chill = 0;
        StopFrostMotes();
    }

    void OnDestroy()
    {
        if (s_player == this)
            s_player = null;
    }

    void HandleDamageApplied(float dealt, DamageHitContext context)
    {
        if (dealt <= 0f || context.IsDamageOverTime)
            return;
        _damagedThisFrame = true;
    }

    bool AddChill(int stacks, float freezeSecondsScale)
    {
        if (!isActiveAndEnabled || health == null || health.IsDead)
            return false;

        // 凍っている相手への冷えの当たりは、割らないだけで何も足さない。
        if (_frozen)
        {
            _frostHitThisFrame = true;
            return false;
        }

        if (IsImmune)
            return false;

        // 冷えを積み始めたときに倍率を取り直す。積んでいる途中で太い槍が当たったら、大きいほうを採る
        // （細槍 → 大槍の順でも、大槍 → 細槍の順でも、凍結時間が大槍のものになる）。
        if (_chill <= 0)
            _pendingFreezeScale = 1f;
        _pendingFreezeScale = Mathf.Max(_pendingFreezeScale, Mathf.Max(1f, freezeSecondsScale));

        _chill += stacks;
        _chillUntil = Time.time + chillDecaySeconds;
        _frostHitThisFrame = true;

        if (_chill >= chillToFreeze)
        {
            BeginFreeze();
            return true;
        }

        PlayClip(chillClip, chillVolume);
        StartFrostMotes();
        Log($"冷え {_chill}/{chillToFreeze}");
        return true;
    }

    void BeginFreeze()
    {
        // 凍結の全長。倍率は 1 回使い切り（次の凍結に持ち越さない）。
        float seconds = freezeSeconds * Mathf.Max(1f, _pendingFreezeScale);
        _pendingFreezeScale = 1f;
        _freezeTotal = seconds;

        _chill = 0;
        _frozen = true;
        _frozenAtTime = Time.time;
        _frozenAtFrame = Time.frameCount;
        _freezeRemaining = seconds;
        _mashedSeconds = 0f;
        StopFrostMotes();

        if (IsPlayer)
        {
            playerKnockback.TryBeginFreeze(seconds);
        }
        else if (enemyVitality != null)
        {
            enemyVitality.TryBeginForcedTimedStun(seconds);
            CaptureAnimators();
        }

        SpawnShell();
        PlayClip(freezeClip, freezeVolume);
        Log($"凍結 {seconds:0.00} 秒");
        _glowFlash = 1f;
        Frozen?.Invoke();
    }

    void LateUpdate()
    {
        if (_frozen)
            TickFrozen();
        else if (_chill > 0 && Time.time >= _chillUntil)
        {
            _chill = 0;
            StopFrostMotes();
        }

        TickShell();

        _damagedThisFrame = false;
        _frostHitThisFrame = false;
    }

    void TickFrozen()
    {
        if (health == null || health.IsDead)
        {
            EndFreeze(shattered: false, silent: true);
            return;
        }

        // 凍ったあとに殴られた → 氷が割れる（2026-10-03: 冷えの当たりでも割れる。
        // 凍った瞬間だけは、凍らせた弾そのものや同じ瞬間の当たりで割らない）。
        // 凍った次のフレームまでは必ず猶予（重いフレームで時間だけ飛んでも、凍らせた弾で割らない）。
        bool inGrace = Time.frameCount - _frozenAtFrame <= 1 || Time.time - _frozenAtTime < freezeHitGraceSeconds;
        if (_damagedThisFrame && (!_frostHitThisFrame || !inGrace))
        {
            EndFreeze(shattered: true);
            return;
        }

        if (IsPlayer)
        {
            if (playerKnockback.IsFrozen)
            {
                TickMash();
                _freezeRemaining = playerKnockback.FrozenRemainingSeconds;
                return;
            }

            // 冷えの当たり（同じ一斉射の残り）でのけぞりに上書きされた → 残り時間で凍り直す。
            if (_frostHitThisFrame && _freezeRemaining > 0.05f)
            {
                playerKnockback.TryBeginFreeze(_freezeRemaining);
                return;
            }

            // のけぞり側が時間切れで凍結を終えた（自然に解けた）か、吹っ飛ばされた。
            EndFreeze(shattered: _damagedThisFrame);
            return;
        }

        _freezeRemaining -= Time.deltaTime;
        if (_freezeRemaining <= 0f)
        {
            EndFreeze(shattered: false);
            return;
        }

        // 魔法の怯みなどでスタンが短く掛け直されても、凍っている間は止め続ける。
        if (enemyVitality != null && !enemyVitality.IsStunned)
            enemyVitality.TryBeginForcedTimedStun(_freezeRemaining);

        HoldAnimators();
    }

    void TickMash()
    {
        if (mashSecondsPerPress <= 0f || _mashedSeconds >= maxMashSeconds)
            return;
        if (!WasAnyButtonPressedThisFrame())
            return;

        float step = Mathf.Min(mashSecondsPerPress, maxMashSeconds - _mashedSeconds);
        _mashedSeconds += step;
        playerKnockback.ShortenFreeze(step);
    }

    static bool WasAnyButtonPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        Keyboard k = Keyboard.current;
        if (k != null && k.anyKey.wasPressedThisFrame)
            return true;
        Mouse m = Mouse.current;
        if (m != null && (m.leftButton.wasPressedThisFrame || m.rightButton.wasPressedThisFrame))
            return true;
        Gamepad g = Gamepad.current;
        if (g != null && (g.buttonSouth.wasPressedThisFrame || g.buttonEast.wasPressedThisFrame
                          || g.buttonWest.wasPressedThisFrame || g.buttonNorth.wasPressedThisFrame
                          || g.rightShoulder.wasPressedThisFrame || g.leftShoulder.wasPressedThisFrame))
            return true;
        return false;
#else
        return Input.anyKeyDown;
#endif
    }

    void EndFreeze(bool shattered, bool silent = false)
    {
        if (!_frozen)
            return;

        _frozen = false;
        _chill = 0;
        _freezeRemaining = 0f;
        _immuneUntil = Time.time + immunitySeconds;

        if (IsPlayer)
        {
            if (playerKnockback.IsFrozen)
                playerKnockback.EndFreeze();
        }
        else
        {
            // 割れたときは殴った側ののけぞりを生かす。自然に解けたときだけ、凍結中に溜まったのけぞりを捨てる。
            if (!shattered && enemyVitality != null)
                enemyVitality.ClearPendingStunTrigger();
            ReleaseAnimators();
            // 自然に解けたときはスタンも一緒に終える（殴られて割れたときは、殴った側の怯みに任せる）。
            if (!shattered && enemyVitality != null && enemyVitality.IsStunned && !enemyVitality.IsDead)
                enemyVitality.CancelStunImmediately();
        }

        DestroyShell(burst: !silent);
        if (!silent)
            PlayClip(CombatOneShotAudio.PickRandom(shatterClip, shatterClipVariants), shatterVolume);
        Log(shattered ? "割れた" : "解けた");
        Thawed?.Invoke(shattered);
    }

    // ───────────────────────────── 敵の Animator ─────────────────────────────

    void CaptureAnimators()
    {
        _animators = GetComponentsInChildren<Animator>(false);
        _animatorSpeeds = new float[_animators.Length];
        for (int i = 0; i < _animators.Length; i++)
            _animatorSpeeds[i] = ResolveRestoreSpeed(_animators[i] != null ? _animators[i].speed : 1f);
        HoldAnimators();
    }

    /// <summary>
    /// 戻す速度が 0 近いなら 1 にする。敵の AI は攻撃の溜めや当たったときの間で一瞬 Animator.speed を 0 にするが、
    /// 凍結で AI が打ち切られると戻す処理が走らず、その 0 を拾って解けたあとも固まったままになる。
    /// </summary>
    static float ResolveRestoreSpeed(float speed) => speed < 0.05f ? 1f : speed;

    void HoldAnimators()
    {
        if (_animators == null)
            return;
        // スタンの絵に入った直後で止めると「固まった」に見える。最初の数フレームだけ少し流す。
        // 基準は倍率を掛けた後の全長（freezeSeconds のままだと、伸ばした凍結の間ずっと少し流れ続ける）。
        float hold = _freezeRemaining > _freezeTotal - 0.08f ? 0.4f : 0f;
        for (int i = 0; i < _animators.Length; i++)
            if (_animators[i] != null)
                _animators[i].speed = hold;
    }

    void ReleaseAnimators()
    {
        if (_animators == null)
            return;
        for (int i = 0; i < _animators.Length; i++)
            if (_animators[i] != null)
                _animators[i].speed = _animatorSpeeds != null && i < _animatorSpeeds.Length ? ResolveRestoreSpeed(_animatorSpeeds[i]) : 1f;
        _animators = null;
        _animatorSpeeds = null;
    }

    // ───────────────────────────── 氷の殻 ─────────────────────────────

    void SpawnShell()
    {
        DestroyShell(burst: false);

        _shellBounds = ResolveBodyBounds();
        Bounds bounds = _shellBounds;

        _shell = new GameObject("FrostEncase");
        _shell.transform.SetParent(transform, false);
        _shell.transform.position = bounds.center;
        _shell.transform.rotation = Quaternion.identity;

        float width = Mathf.Max(bounds.size.x, bounds.size.z) * shellPadding;
        // 杖や腕が横へ張り出していても、殻は体の太さに合わせる（横長の樽にしない）
        width = Mathf.Min(width, Mathf.Max(0.8f, bounds.size.y * 0.75f));
        float height = Mathf.Max(width, bounds.size.y * shellPadding);
        _shellTargetScale = new Vector3(width, height, width);

        if (useIceBlock && shellMaterial != null)
        {
            SpawnIceBlock(bounds);
            SpawnBurst(bounds.center, _shellTargetScale.x * 0.5f, 34, 0.8f, 2.6f, 0.3f, 0.7f, -0.2f, false);
            _shellGrow = 0f;
            ApplyShellGrow(0f);
            return;
        }

        // 半透明の殻（Unity のカプセルは直径 1・高さ 2）
        if (shellMaterial != null)
        {
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Shell";
            Collider c = body.GetComponent<Collider>();
            if (c != null)
                Destroy(c);
            var r = body.GetComponent<MeshRenderer>();
            r.sharedMaterial = shellMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            body.transform.SetParent(_shell.transform, false);
            body.transform.localScale = new Vector3(width, height * 0.5f, width);
            _shellBody = body.transform;
        }

        SpawnCrystals(width, height);

        // 凍った瞬間の白い息（短い霧の破裂）
        SpawnBurst(bounds.center, width * 0.5f, 26, 0.6f, 2.2f, 0.25f, 0.55f, -0.2f, false);

        _shellGrow = 0f;
        ApplyShellGrow(0f);
    }

    /// <summary>体の表面から外向き・やや上向きに氷柱を生やす。下半身ほど多く、足元は地面を這うように。</summary>
    void SpawnCrystals(float width, float height)
    {
        if (crystalMeshes == null || crystalMeshes.Length == 0 || crystalMaterial == null || crystalCount <= 0)
            return;

        var rng = new System.Random(GetInstanceID() ^ Time.frameCount);
        float radius = width * 0.5f * 0.92f;
        float length = Mathf.Max(0.12f, height * crystalLengthRatio);

        for (int i = 0; i < crystalCount; i++)
        {
            Mesh mesh = crystalMeshes[rng.Next(crystalMeshes.Length)];
            if (mesh == null)
                continue;

            // 黄金角で周りに散らす。半分以上は足元から突き上がる氷柱（床から凍りついた感じ）、残りは体に貼りつく。
            float angle = i * 137.5f + (float)rng.NextDouble() * 30f;
            bool ground = i % 3 != 2;
            float h01 = ground ? (float)rng.NextDouble() * 0.12f : Mathf.Lerp(0.25f, 0.8f, (float)rng.NextDouble());
            float y = (h01 - 0.5f) * height;
            // 根元は体の内側へ埋める（浮いて見えないように）
            float r = radius * (ground ? Mathf.Lerp(0.45f, 0.95f, (float)rng.NextDouble()) : 0.55f);
            Vector3 normal = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            Vector3 pos = normal * r + Vector3.up * y;
            // 足元は上へ（少し外へ開く）、体の結晶は外へ
            float upBias = ground ? Mathf.Lerp(1.6f, 3.2f, (float)rng.NextDouble()) : 0.35f;
            Vector3 dir = (normal + Vector3.up * upBias + Random.insideUnitSphere * 0.2f).normalized;

            var go = new GameObject("Crystal");
            go.transform.SetParent(_shell.transform, false);
            go.transform.localPosition = pos;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = crystalMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // メッシュの長い軸を dir へ向ける（氷柱は根元が原点で、穂先が伸びている側を向ける）
            Bounds mb = mesh.bounds;
            Vector3 axis = LongestAxis(mb);
            float meshLength = Mathf.Max(1e-3f, Vector3.Scale(mb.size, Abs(axis)).magnitude);
            go.transform.localRotation = Quaternion.FromToRotation(axis, dir) * Quaternion.AngleAxis((float)rng.NextDouble() * 360f, axis);
            float size = length * Mathf.Lerp(0.5f, 1.2f, (float)rng.NextDouble()) * (ground ? 1f : 0.6f) / meshLength;
            go.transform.localScale = Vector3.one * size;
        }
    }

    static Vector3 Abs(Vector3 v) => new(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

    /// <summary>メッシュの一番長い軸。符号は「原点から遠い側」＝穂先の向き。</summary>
    static Vector3 LongestAxis(Bounds b)
    {
        Vector3 e = b.extents;
        if (e.y >= e.x && e.y >= e.z)
            return b.center.y >= 0f ? Vector3.up : Vector3.down;
        if (e.x >= e.z)
            return b.center.x >= 0f ? Vector3.right : Vector3.left;
        return b.center.z >= 0f ? Vector3.forward : Vector3.back;
    }

    void TickShell()
    {
        if (_shell == null)
            return;
        if (_shellGrow < 1f)
        {
            _shellGrow = Mathf.Min(1f, _shellGrow + Time.deltaTime / (_blockPillars.Count > 0 ? 0.22f : 0.14f));
            // 少し行き過ぎてから戻る（パキッと張る）
            float t = _shellGrow;
            float e = 1f + 2.2f * Mathf.Pow(t - 1f, 3f) + 1.2f * Mathf.Pow(t - 1f, 2f);
            ApplyShellGrow(e);
        }

        TickShellGlow();
    }

    /// <summary>
    /// 凍結の氷の発光。凍った瞬間にぱっと光り（0.4 秒で落ち着く）、そのあとは氷の中でゆっくり脈打つ。
    /// 材質の発光色に倍率を掛けるだけなので、色は材質（M_FrostShell）で決まる。
    /// </summary>
    void TickShellGlow()
    {
        if (_blockRenderers.Count == 0 || shellMaterial == null || !shellMaterial.HasProperty(ShellEmissionColorId))
            return;

        if (_glowFlash > 0f)
            _glowFlash = Mathf.Max(0f, _glowFlash - Time.deltaTime / 0.4f);

        float k = 1f + _glowFlash * 2.2f + 0.10f * Mathf.Sin(Time.time * 3.2f);
        Color glow = shellMaterial.GetColor(ShellEmissionColorId) * k;
        glow.a = 1f;

        if (_shellGlowBlock == null)
            _shellGlowBlock = new MaterialPropertyBlock();

        for (int i = 0; i < _blockRenderers.Count; i++)
        {
            MeshRenderer r = _blockRenderers[i];
            if (r == null)
                continue;
            r.GetPropertyBlock(_shellGlowBlock);
            _shellGlowBlock.SetColor(ShellEmissionColorId, glow);
            r.SetPropertyBlock(_shellGlowBlock);
        }
    }

    void ApplyShellGrow(float e)
    {
        if (_shell == null)
            return;
        if (_blockPillars.Count > 0)
        {
            ApplyBlockGrow(_shellGrow);
            Vector3 lp = transform.lossyScale;
            _shell.transform.localScale = new Vector3(
                1f / Mathf.Max(1e-4f, lp.x), 1f / Mathf.Max(1e-4f, lp.y), 1f / Mathf.Max(1e-4f, lp.z));
            return;
        }
        Vector3 lossyParent = transform.lossyScale;
        _shell.transform.localScale = new Vector3(
            1f / Mathf.Max(1e-4f, lossyParent.x),
            1f / Mathf.Max(1e-4f, lossyParent.y),
            1f / Mathf.Max(1e-4f, lossyParent.z)) * Mathf.Max(0f, e);
    }

    /// <summary>
    /// 殻を消す。<paramref name="burst"/> のときは砕ける演出（時間で解けても、殴られて割れても同じ絵と音）。
    /// </summary>
    void DestroyShell(bool burst)
    {
        if (_shell == null)
            return;
        if (burst)
        {
            if (_blockPillars.Count > 0)
                ShatterIceBlock();
            Shatter(_shell.transform.position, _shellTargetScale);
        }
        for (int i = 0; i < _blockPillars.Count; i++)
        {
            Transform t = _blockPillars[i].transform;
            MeshFilter mf = t != null ? t.GetComponent<MeshFilter>() : null;
            if (mf != null && mf.sharedMesh != null)
                Destroy(mf.sharedMesh);
        }
        _blockPillars.Clear();
        _blockRenderers.Clear();
        Destroy(_shell);
        _shell = null;
        _shellBody = null;
    }

    void Shatter(Vector3 center, Vector3 size)
    {
        float bodyScale = Mathf.Max(size.x, size.y * 0.5f);

        // 用意された氷の破片の演出（大きさを体に合わせる）
        if (shatterVfxPrefab != null)
        {
            GameObject fx = Instantiate(shatterVfxPrefab, center, Quaternion.identity);
            fx.transform.localScale = Vector3.one * shatterVfxScale * Mathf.Max(0.6f, bodyScale);
            foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                ps.Play(true);
            }
            Destroy(fx, 3f);
        }

        // 氷の塊（結晶のメッシュ）が飛び散る（大きな塊のときは ShatterIceBlock が本物の破片を出すので小粒だけ）
        if (!useIceBlock || shellMaterial == null)
            SpawnChunks(center, size);
        // 細かい粉と白い霧
        SpawnBurst(center, size.x * 0.45f, 36, 2f, 6f, 0.06f, 0.2f, 1.4f, true);
        SpawnBurst(center, size.x * 0.5f, 18, 0.4f, 1.6f, 0.35f, 0.8f, -0.1f, false);
    }

    void SpawnChunks(Vector3 center, Vector3 size)
    {
        if (crystalMeshes == null || crystalMeshes.Length == 0 || crystalMaterial == null || shatterChunkCount <= 0)
            return;

        var host = new GameObject("FrostShatterChunks");
        host.transform.position = center;
        ParticleSystem ps = host.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        float bodyScale = Mathf.Max(0.5f, Mathf.Max(size.x, size.y * 0.5f));
        var main = ps.main;
        main.loop = false;
        main.duration = 0.1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.1f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f * bodyScale, 6.5f * bodyScale);
        main.startSize3D = false;
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f * bodyScale, 0.32f * bodyScale);
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = 2.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 80;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)shatterChunkCount) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = Mathf.Max(0.25f, size.x * 0.4f);

        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.separateAxes = true;
        rot.x = new ParticleSystem.MinMaxCurve(-6f, 6f);
        rot.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
        rot.z = new ParticleSystem.MinMaxCurve(-6f, 6f);

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(0.7f, 0.9f), new Keyframe(1f, 0f)));

        var collision = ps.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.bounce = 0.25f;
        collision.dampen = 0.4f;
        collision.collidesWith = Physics.DefaultRaycastLayers;
        collision.quality = ParticleSystemCollisionQuality.Low;

        var renderer = host.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        var meshes = new Mesh[Mathf.Min(4, crystalMeshes.Length)];
        for (int i = 0; i < meshes.Length; i++)
            meshes[i] = crystalMeshes[i];
        renderer.SetMeshes(meshes);
        renderer.sharedMaterial = crystalMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        ps.Play(true);
        Destroy(host, 1.8f);
    }

    // ───────────────────────────── 大きな氷の塊 ─────────────────────────────
    //
    // 太い氷の柱（とがった多角柱）を何本も束ねて、体をまるごと閉じ込める塊にする。
    // 大きさは体の当たり判定／見た目の大きさから決める ―― 小さい敵は小さい塊、大きい敵は大きい塊。
    // 柱は床から突き上がるように伸び（少しずつずらして）、砕けるときは柱ごとに割れて飛び散る。

    struct BlockPillar
    {
        public Transform transform;
        public float delay;      // 伸び始めるまでの遅れ（0..1 の成長度で）
        public float height;
        public float radius;
    }

    readonly System.Collections.Generic.List<BlockPillar> _blockPillars = new();

    void SpawnIceBlock(Bounds bounds)
    {
        _blockPillars.Clear();
        _blockRenderers.Clear();

        float bodyWidth = Mathf.Max(bounds.size.x, bounds.size.z);
        // 杖などで横に張り出した分は使わない（高さに対して太すぎる塊にしない）
        bodyWidth = Mathf.Min(bodyWidth, Mathf.Max(0.55f, bounds.size.y * 0.6f));
        float width = Mathf.Max(0.9f, bodyWidth * blockWidthScale);
        float height = Mathf.Max(1.1f, bounds.size.y * blockHeightScale);
        _shellTargetScale = new Vector3(width, height, width);

        float floorY = bounds.min.y - 0.05f;
        Vector3 basePos = new(bounds.center.x, floorY, bounds.center.z);
        _shell.transform.position = basePos;

        var rng = new System.Random(GetInstanceID() ^ (Time.frameCount * 7919));
        float R() => (float)rng.NextDouble();

        // 毎回同じ束にしない: 本数・中心の太い柱の数・全体の高さと広がりをぶらす。
        int count = Mathf.Max(4, Mathf.RoundToInt(blockPillarCount * Mathf.Lerp(0.75f, 1.25f, R())));
        int coreCount = 2 + rng.Next(3);                       // 2〜4 本
        float heightJitter = Mathf.Lerp(0.9f, 1.15f, R());
        float spreadJitter = Mathf.Lerp(0.9f, 1.2f, R());
        for (int i = 0; i < count; i++)
        {
            // 中心寄りの太い柱が数本、外側にやや細い柱が輪のように並ぶ
            bool core = i < coreCount;
            float angle = i * 137.5f + R() * 40f;
            float dist = (core ? width * Mathf.Lerp(0.02f, 0.16f, R()) : width * Mathf.Lerp(0.26f, 0.42f, R())) * spreadJitter;
            Vector3 offset = Quaternion.Euler(0f, angle, 0f) * Vector3.forward * dist;

            float radius = core ? width * Mathf.Lerp(0.3f, 0.38f, R()) : width * Mathf.Lerp(0.16f, 0.26f, R());
            // 中ほどが一番高く、外ほど低い（スケッチの山形）。外側は少し外へ傾ける
            float h01 = core ? Mathf.Lerp(0.95f, 1.12f, R()) : Mathf.Lerp(0.55f, 1.02f, R());
            float pillarHeight = height * h01 * heightJitter;
            float tilt = core ? R() * 6f : Mathf.Lerp(6f, 18f, R());

            Mesh mesh = BuildCrystalPillarMesh(radius, pillarHeight, rng);
            var go = new GameObject(core ? "IceBlockCore" : "IceBlockPillar");
            go.transform.SetParent(_shell.transform, false);
            go.transform.localPosition = offset;
            Vector3 outward = offset.sqrMagnitude > 1e-4f ? offset.normalized : Vector3.forward;
            Vector3 tiltAxis = Vector3.Cross(Vector3.up, outward);
            go.transform.localRotation = Quaternion.AngleAxis(tilt, tiltAxis) * Quaternion.Euler(0f, R() * 360f, 0f);

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = shellMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _blockRenderers.Add(mr);

            _blockPillars.Add(new BlockPillar
            {
                transform = go.transform,
                delay = core ? R() * 0.15f : Mathf.Lerp(0.05f, 0.45f, R()),
                height = pillarHeight,
                radius = radius,
            });
        }
    }

    /// <summary>柱を床から突き上げる。少し行き過ぎてから戻る（パキッと張る）。</summary>
    void ApplyBlockGrow(float grow01)
    {
        for (int i = 0; i < _blockPillars.Count; i++)
        {
            BlockPillar p = _blockPillars[i];
            if (p.transform == null)
                continue;
            float t = Mathf.Clamp01((grow01 - p.delay) / Mathf.Max(0.05f, 1f - p.delay));
            float e = t <= 0f ? 0f : 1f + 2.2f * Mathf.Pow(t - 1f, 3f) + 1.2f * Mathf.Pow(t - 1f, 2f);
            float xz = Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(t * 1.6f));
            p.transform.localScale = new Vector3(xz, Mathf.Max(0.0001f, e), xz);
        }
    }

    /// <summary>
    /// 塊を割る。柱ひとつにつき 2〜3 個の氷塊に割って、外へ・上へ飛ばす。
    /// 床で一度跳ねて、回りながら縮んで消える（FrostShard）。
    /// </summary>
    void ShatterIceBlock()
    {
        if (_shell == null || shellMaterial == null)
            return;

        Vector3 center = _shell.transform.position + Vector3.up * _shellTargetScale.y * 0.45f;
        float floorY = _shell.transform.position.y;
        var rng = new System.Random(GetInstanceID() ^ (Time.frameCount * 104729));
        float R() => (float)rng.NextDouble();

        int total = Mathf.Max(4, blockShardCount);
        float size = Mathf.Max(_shellTargetScale.x, _shellTargetScale.y * 0.6f);
        for (int i = 0; i < total; i++)
        {
            // 塊の中から割れ口を拾う（柱の位置を優先して、形が塊のまま崩れて見えるように）
            Vector3 pos;
            if (_blockPillars.Count > 0)
            {
                BlockPillar p = _blockPillars[i % _blockPillars.Count];
                Vector3 up = p.transform != null ? p.transform.up : Vector3.up;
                Vector3 root = p.transform != null ? p.transform.position : _shell.transform.position;
                pos = root + up * p.height * Mathf.Lerp(0.1f, 0.95f, R())
                      + new Vector3(R() - 0.5f, 0f, R() - 0.5f) * p.radius;
            }
            else
            {
                pos = center + new Vector3(R() - 0.5f, R() - 0.3f, R() - 0.5f) * size;
            }

            float chunk = size * Mathf.Lerp(0.12f, 0.3f, R());
            Mesh mesh = BuildShardMesh(chunk, rng);
            var go = new GameObject("FrostShard");
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(R() * 360f, R() * 360f, R() * 360f));
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = ResolveShardMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            Vector3 outward = pos - center; outward.y = 0f;
            if (outward.sqrMagnitude < 1e-4f) outward = Random.insideUnitSphere; outward.y = 0f;
            outward.Normalize();
            float speed = Mathf.Lerp(2.2f, 6.5f, R()) * Mathf.Clamp(size, 0.8f, 2.2f);
            Vector3 vel = outward * speed + Vector3.up * Mathf.Lerp(1.5f, 5.5f, R());
            Vector3 spin = new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f) * 900f;

            var shard = go.AddComponent<FrostShard>();
            shard.Init(vel, spin, floorY, Mathf.Lerp(0.9f, 1.5f, R()), mesh);
        }
    }

    static Material s_shardMaterial;
    static Material s_shardSource;

    /// <summary>破片だけ殻より濃く明るくする（薄い殻と同じ透け方だと、飛び散っても見えない）。</summary>
    Material ResolveShardMaterial()
    {
        if (shellMaterial == null)
            return null;
        if (s_shardMaterial != null && s_shardSource == shellMaterial)
            return s_shardMaterial;

        s_shardSource = shellMaterial;
        s_shardMaterial = new Material(shellMaterial) { name = shellMaterial.name + "_Shard" };
        if (s_shardMaterial.HasProperty("_BaseColor"))
        {
            Color c = s_shardMaterial.GetColor("_BaseColor");
            s_shardMaterial.SetColor("_BaseColor", new Color(Mathf.Min(1f, c.r + 0.15f), Mathf.Min(1f, c.g + 0.08f), c.b, Mathf.Max(c.a, 0.72f)));
        }
        if (s_shardMaterial.HasProperty("_EmissionColor"))
            s_shardMaterial.SetColor("_EmissionColor", s_shardMaterial.GetColor("_EmissionColor") * 1.8f);
        return s_shardMaterial;
    }

    internal static Mesh BuildCrystalPillarMesh(float radius, float height, System.Random rng)
    {
        float R() => (float)rng.NextDouble();
        int sides = 5 + rng.Next(3);
        float tip = height * Mathf.Lerp(0.18f, 0.32f, R());
        float shoulder = height - tip;
        var bottom = new Vector3[sides];
        var top = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float a = (i + R() * 0.35f) / sides * Mathf.PI * 2f;
            float rb = radius * Mathf.Lerp(0.85f, 1.1f, R());
            float rt = rb * Mathf.Lerp(0.78f, 0.95f, R());
            bottom[i] = new Vector3(Mathf.Cos(a) * rb, 0f, Mathf.Sin(a) * rb);
            top[i] = new Vector3(Mathf.Cos(a) * rt, shoulder * Mathf.Lerp(0.9f, 1f, R()), Mathf.Sin(a) * rt);
        }
        Vector3 apex = new Vector3((R() - 0.5f) * radius * 0.4f, height, (R() - 0.5f) * radius * 0.4f);

        var v = new System.Collections.Generic.List<Vector3>();
        var t = new System.Collections.Generic.List<int>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) { int n = v.Count; v.Add(a); v.Add(b); v.Add(c); t.Add(n); t.Add(n + 1); t.Add(n + 2); }
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            Tri(bottom[i], top[i], top[j]);
            Tri(bottom[i], top[j], bottom[j]);
            Tri(top[i], apex, top[j]);
            Tri(bottom[j], Vector3.zero, bottom[i]);
        }
        return FinishFlatMesh(v, t, "IceBlockPillar");
    }

    /// <summary>割れた氷のひとかけ。ゆがんだ八面体を平らな面で。</summary>
    internal static Mesh BuildShardMesh(float size, System.Random rng)
    {
        float R() => (float)rng.NextDouble();
        float s = size * 0.5f;
        Vector3 J(Vector3 d) => d * s * Mathf.Lerp(0.55f, 1.25f, R()) + new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f) * s * 0.25f;
        Vector3 px = J(Vector3.right), nx = J(Vector3.left), py = J(Vector3.up) * 1.4f, ny = J(Vector3.down),
                pz = J(Vector3.forward), nz = J(Vector3.back);
        var v = new System.Collections.Generic.List<Vector3>();
        var t = new System.Collections.Generic.List<int>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) { int n = v.Count; v.Add(a); v.Add(b); v.Add(c); t.Add(n); t.Add(n + 1); t.Add(n + 2); }
        Tri(py, pz, px); Tri(py, px, nz); Tri(py, nz, nx); Tri(py, nx, pz);
        Tri(ny, px, pz); Tri(ny, nz, px); Tri(ny, nx, nz); Tri(ny, pz, nx);
        return FinishFlatMesh(v, t, "FrostShard");
    }

    static Mesh FinishFlatMesh(System.Collections.Generic.List<Vector3> v, System.Collections.Generic.List<int> t, string name)
    {
        var mesh = new Mesh { name = name };
        mesh.SetVertices(v);
        mesh.SetTriangles(t, 0);
        // 面ごとに頂点を分けてあるので、法線はそのまま平らな面になる（氷の切り口）
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    Bounds ResolveBodyBounds()
    {
        if (TryGetComponent(out CharacterController cc))
        {
            Vector3 center = transform.TransformPoint(cc.center);
            float h = cc.height * transform.lossyScale.y;
            float w = cc.radius * 2f * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z);
            return new Bounds(center, new Vector3(w * 1.25f, h, w * 1.25f));
        }

        bool has = false;
        Bounds b = new(transform.position + Vector3.up, Vector3.one);
        foreach (Renderer r in GetComponentsInChildren<Renderer>(false))
        {
            if (!(r is SkinnedMeshRenderer || r is MeshRenderer) || !r.enabled)
                continue;
            string n = r.name;
            if (n.Contains("Vfx") || n.Contains("VFX") || n.Contains("Shadow") || n.Contains("Ring") || n.Contains("Frost")
                || n.Contains("Crystal") || n.Contains("Shell"))
                continue;
            if (r.GetComponentInParent<Canvas>() != null)
                continue;
            if (!has) { b = r.bounds; has = true; }
            else b.Encapsulate(r.bounds);
        }
        return b;
    }

    /// <summary>粒の破裂（粉・霧）。<paramref name="sparkle"/> は白く光る粉。</summary>
    void SpawnBurst(Vector3 center, float radius, int count, float speedMin, float speedMax,
                    float sizeMin, float sizeMax, float gravity, bool sparkle)
    {
        var host = new GameObject(sparkle ? "FrostShatterDust" : "FrostMist");
        host.transform.position = center;
        ParticleSystem ps = host.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = false;
        main.duration = 0.1f;
        main.startLifetime = sparkle ? new ParticleSystem.MinMaxCurve(0.35f, 0.8f) : new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(frostColor, Color.white);
        main.gravityModifier = gravity;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.Max(8, count * 2);

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = Mathf.Max(0.2f, radius);

        if (!sparkle)
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.6f));
            var vel = ps.limitVelocityOverLifetime;
            vel.enabled = true;
            vel.limit = 0.6f;
            vel.dampen = 0.15f;
        }

        var fade = ps.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(frostColor, 1f) },
            sparkle
                ? new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) }
                : new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.55f, 0.15f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        ApplyParticleMaterial(host.GetComponent<ParticleSystemRenderer>());
        ps.Play(true);
        Destroy(host, 2f);
    }
    // ───────────────────────────── 冷えの霜 ─────────────────────────────

    void StartFrostMotes()
    {
        if (_frostMotes != null)
            return;

        Bounds b = ResolveBodyBounds();
        var host = new GameObject("FrostMotes");
        host.transform.SetParent(transform, false);
        host.transform.position = b.center;
        _frostMotes = host.AddComponent<ParticleSystem>();
        _frostMotes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = _frostMotes.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
        main.startColor = new ParticleSystem.MinMaxGradient(frostColor);
        main.gravityModifier = -0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 60;

        var emission = _frostMotes.emission;
        emission.rateOverTime = 28f;

        var shape = _frostMotes.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(Mathf.Max(0.4f, b.size.x * 0.8f), Mathf.Max(0.6f, b.size.y * 0.9f), Mathf.Max(0.4f, b.size.z * 0.8f));

        var fade = _frostMotes.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(frostColor, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.9f, 0.3f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        ApplyParticleMaterial(host.GetComponent<ParticleSystemRenderer>());
        _frostMotes.Play(true);
    }

    void StopFrostMotes()
    {
        if (_frostMotes == null)
            return;
        _frostMotes.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        Destroy(_frostMotes.gameObject, 1f);
        _frostMotes = null;
    }

    static Material s_particleMaterial;

    void ApplyParticleMaterial(ParticleSystemRenderer renderer)
    {
        if (renderer == null)
            return;
        if (particleMaterial != null)
        {
            renderer.sharedMaterial = particleMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return;
        }
        if (s_particleMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default");
            s_particleMaterial = new Material(shader) { name = "FrostParticles (runtime)" };
            // 丸い光の絵と加算。無いと霜の粒が不透明の四角に見える。
            VfxSoftParticle.Configure(s_particleMaterial);
        }
        renderer.sharedMaterial = s_particleMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    void PlayClip(AudioClip clip, float volume)
    {
        if (clip == null || volume <= 0f)
            return;
        CombatOneShotAudio.PlayAtPoint(clip, transform.position + Vector3.up, volume, 0.95f, 1.05f);
    }

    void Log(string message)
    {
        if (logState)
            Debug.Log($"[Frost] {name}: {message}", this);
    }
}

/// <summary>
/// 砕けた氷のひとかけ。外へ飛んで、床で一度跳ねて、回りながら縮んで消える。
/// 物理（Rigidbody）は使わない ―― 何十個も出るので、当たり判定や他の物とのぶつかりで重くしないため。
/// </summary>
public sealed class FrostShard : MonoBehaviour
{
    Vector3 _velocity;
    Vector3 _spin;
    float _floorY;
    float _life;
    float _age;
    Vector3 _baseScale;
    Mesh _mesh;
    bool _bounced;

    public void Init(Vector3 velocity, Vector3 spinDegPerSec, float floorY, float lifeSeconds, Mesh mesh)
    {
        _velocity = velocity;
        _spin = spinDegPerSec;
        _floorY = floorY;
        _life = Mathf.Max(0.2f, lifeSeconds);
        _baseScale = transform.localScale;
        _mesh = mesh;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        _age += dt;
        _velocity += Physics.gravity * 1.6f * dt;
        Vector3 p = transform.position + _velocity * dt;
        if (p.y < _floorY + 0.03f && _velocity.y < 0f)
        {
            p.y = _floorY + 0.03f;
            if (!_bounced) { _velocity = new Vector3(_velocity.x * 0.45f, -_velocity.y * 0.3f, _velocity.z * 0.45f); _bounced = true; }
            else { _velocity = new Vector3(_velocity.x * 0.8f, 0f, _velocity.z * 0.8f); }
            _spin *= 0.5f;
        }
        transform.position = p;
        transform.Rotate(_spin * dt, Space.Self);

        float u = _age / _life;
        float shrink = u < 0.65f ? 1f : Mathf.Clamp01(1f - (u - 0.65f) / 0.35f);
        transform.localScale = _baseScale * shrink;
        if (u >= 1f)
            Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (_mesh != null)
            Destroy(_mesh);
    }
}
