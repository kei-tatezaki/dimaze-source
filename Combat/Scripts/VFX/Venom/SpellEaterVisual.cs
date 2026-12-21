using System.Collections.Generic;
using DungeonGen;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// スペルイーター（2026-11-05）。ドレインホールの見た目を、腕の寄生生物の「触手で編んだ口」に差し替える。
/// 判定・操作・音・時間はドレインホール（<see cref="PlayerDrainHoleSkill"/>）のまま。見た目だけ。
///
/// <para>
/// 本人 11/05 02:18「テストシーンで使えるようにして？それでいつでも切り替えれるようにして」→ 技と取得演出の両方・切り替えは Inspector のチェック。
/// 形と動きは構図の仮組み（<see cref="DrainMawAnim"/>・<see cref="DrainMawConcept"/>。記録 claude/drain_maw_concept_1104.md）を毎フレーム組み立てて使う。
/// Blender のモデルができたら差し替える前提（毎フレーム作るので重い。テスト用）。
/// </para>
///
/// <list type="bullet">
/// <item>いつもの V: 渦が出ている間は口を構えて待つ（首の長さ＝手から口の判定まで）。飲めたら噛む → 絡め取る → 吸いながら閉じる → ゴクン → 光が肩へ → しまう</item>
/// <item>取得演出: 演出用の渦（puppet）も同じく差し替える。妖精を飲むたびに噛んで食べる。台座の球は眠っている紫のつぼみ（<see cref="budModel"/>）に差し替える</item>
/// <item>空振り: 口を手首へしまう</item>
/// </list>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(32100)]   // 取得演出の体の上書き（32000）より後
public sealed class SpellEaterVisual : MonoBehaviour
{
    [Header("切り替え")]
    [Tooltip("ON でドレインホールの見た目をスペルイーターに差し替える。遊んでいる途中でも切り替えられる。")]
    public bool useSpellEater = true;
    [Tooltip("ON なら TestScene だけで差し替える（ダンジョン・ビルドは今までのドレインホールのまま）。")]
    public bool testSceneOnly = true;

    [Header("取得演出のテスト（TestScene）")]
    [Tooltip("TestScene を始めたとき、プレイヤーの前に取得の球（つぼみ）を置く。F で触れると取得演出が流れる。")]
    public bool spawnAcquireOrbInTestScene = true;
    [Tooltip("ON にした瞬間に球を置き直す（何度でも見られるように）。置いたら自動で OFF に戻る。")]
    public bool respawnAcquireOrbNow;
    [Tooltip("プレイヤーの前、何 m に置くか。")]
    [Min(1f)] public float orbDistance = 4f;

    [Header("見た目")]
    [Tooltip("喉の渦の材質（M_DrainMouth_Throat）。")]
    [SerializeField] Material throatMaterial;
    [Tooltip("口の花びら（Tripo で作ったモデル SpellEater_Petal）。OFF か空なら手続きで作る平たい花びら。")]
    public bool usePetalModel = true;
    [SerializeField] GameObject petalModel;
    [SerializeField] Material petalMaterial;
    [Tooltip("花びらの付け根の開き角 = A + B × 反り（ラジアン）。")]
    public float petalHingeA = 0.35f, petalHingeB = 0.4f;
    [Tooltip("眠っているつぼみ（Tripo で作ったモデル）。取得の球の代わりに出す。空なら球のまま。")]
    [SerializeField] GameObject budModel;
    [Tooltip("つぼみの高さ ＝ 球の直径 × この倍率（球が手へ縮むと、つぼみも一緒に縮む）。")]
    [Min(0.1f)] public float budScaleToOrb = 0.75f;
    [Tooltip("取得演出の主人公のクリップ（hero_spellEaterAcquire）。空なら古い取得演出のまま。")]
    [SerializeField] AnimationClip acquireClip;
    [Tooltip("ON なら取得演出を新しいもの（SpellEaterAcquireCinematic）にする。OFF なら古い演出に見た目だけ差し替える。")]
    public bool useNewAcquireCinematic = true;
    [Tooltip("待つ間の首の長さの上限（m）。判定がこれより遠いときは、ここで止める。")]
    [Min(0.5f)] public float maxNeckLength = 4.5f;

    [Header("確認用")]
    [Tooltip("0 以上なら、その時刻（秒）の形で止めて見せる（0〜0.35 は構えて待つ、0.35〜1.65 は食べる）。口は手の前 previewReach m。-1 で普段どおり。")]
    public float previewTime = -1f;
    [Min(0.3f)] public float previewReach = 2.2f;
    public Color previewColor = new Color(1f, 0.45f, 0.1f, 1f);
    [Tooltip("ON にすると V を 1 回出し（離した扱い）、debugEatDelay 秒後に飲んだことにして、2.4 秒の間 0.08 秒おきに画面を保存する（Assets/ClaudeTmp~/spell_eater_capture）。終わると OFF に戻る。")]
    public bool debugCastAndCapture;
    [Tooltip("ON にすると、取得の球の前へ移って F で触れたことにし、13 秒の間 0.25 秒おきに画面を保存する（Assets/ClaudeTmp~/spell_eater_capture/ritual）。")]
    public bool debugRitualAndCapture;
    [Tooltip("V を出してから飲んだことにするまで（秒）。負なら飲まない（空振り）。")]
    public float debugEatDelay = 0.3f;
    /// <summary>直前のコマの組み立てにかかった時間（ms）。</summary>
    public float LastBuildMs { get; private set; }

    enum State { Hidden, Wait, Eat, Retract, Snap }

    // ─────────────── 取得演出（SpellEaterAcquireCinematic）から動かす口
    /// <summary>true の間は、自分では口を出さない（演出が毎フレーム組み立てる）。前のコマの分は毎フレーム消す。</summary>
    public bool ExternalDrive { get; set; }
    public Transform HandBone => _hand;
    public Transform ElbowBone => _elbow;
    public Transform ShoulderBone => _shoulder;
    public GameObject BudPrefab => budModel;
    public AnimationClip AcquireClip => acquireClip;
    readonly List<GameObject> _external = new List<GameObject>();

    /// <summary>材質・花びらのモデルを用意する（演出が組み立てる前に呼ぶ）。</summary>
    public void PrepareForExternal()
    {
        EnsureMaterials();
        ApplyPetalSettings();
    }

    /// <summary>演出が作った物を登録する（次のコマの頭で消す）。</summary>
    public void RegisterExternal(GameObject go)
    {
        if (go == null) return;
        go.layer = _layer;
        Camera cam = Camera.main;
        foreach (Transform c in go.transform)
        {
            c.gameObject.layer = _layer;
            if (cam != null && c.name == "halo")
                c.rotation = Quaternion.LookRotation(c.position - cam.transform.position, cam.transform.up);
        }
        _external.Add(go);
    }

    /// <summary>
    /// 口を 1 コマ組み立てる。root＝手首、target＝狙う所。待つ間の首の長さ restLen、噛みつく先の長さ lungeLen。
    /// t &gt;= tBite なら噛んだ場所 biteFrame に口を残し、caught なら絡め取った粒も描く。
    /// </summary>
    public void BuildMawExternal(float t, Vector3 root, Vector3 target, float restLen, float lungeLen, Color color, DrainMawConcept.Frame biteFrame, Vector3 bitePoint, bool caught)
    {
        PrepareForExternal();
        Vector3 d = target - root;
        Vector3 f = d.sqrMagnitude > 1e-4f ? d.normalized : transform.forward;
        var frame = MakeFrame(root, f);
        DrainMawAnim.RestLen = restLen;
        DrainMawAnim.RetractFrom = 0.78f;
        DrainMawAnim.TintOverride = t < DrainMawAnim.tBite ? 0f : -1f;
        DrainMawAnim.AbsorbColor = color;
        DrainMawAnim.HasRest = t >= 0.30f;
        DrainMawAnim.Rest = t >= DrainMawAnim.tBite ? biteFrame : frame;
        DrainMawAnim.FireSpeed = 10f;
        DrainMawAnim.FireStart = lungeLen + 3.75f;
        DrainMawAnim.Shoulder = _shoulder != null ? _shoulder.position : root;
        Vector3 elbow = _elbow != null ? _elbow.position : root;
        var g = DrainMawAnim.Build(t, frame, elbow, root, out _, out _);
        RegisterExternal(g);
        if (caught && t >= DrainMawAnim.tBite && t < DrainMawAnim.tShut1 + 0.1f)
        {
            DrainMawMagic.ColorOverride = (Color?)BrightColor(color);
            DrainMawMagic.RealT = t;
            DrainMawMagic.SizeScale = DrainMawAnim.HeadScale;
            var m = DrainMawMagic.Build(DrainMawMagic.Kind.Fire, t, DrainMawAnim.Rest, bitePoint);
            DrainMawMagic.SizeScale = 1f;
            DrainMawMagic.ColorOverride = null;
            RegisterExternal(m);
        }
    }

    PlayerDrainHoleSkill _skill;
    Transform _shoulder, _elbow, _hand;
    GameObject _built;
    State _state = State.Hidden;
    float _waitT, _t;
    // 吸っている間は噛みついたまま（2026-11-10 本人「吸ってる間スペルイーター出したままにしない？今なんか動きとやってることが同期してないよ。
    // ルイージマンションとかを参考にして」「スペルイーターはあの掃除機から出てる渦だからね」）。
    // 前は噛んでから決まった尺（約 1.2 秒）でしまっていたので、敵の魔力がまだ流れている途中で渦が手元へ帰っていた。
    // Latch を呼ぶと、噛んだ形のまま freeze 秒止まり（画面ごと止めと揃える）、掴んで踏ん張り・締め・吸いながら閉じる段
    // （tClose〜tWiggleEnd）を drain 秒に引き伸ばす。閉じきった瞬間＝吸い終わり、そこから引き戻し→ゴクン→しまう。
    bool _latchSet;
    float _latchFreeze, _latchDrain;

    /// <summary>今の噛みつきを、敵の吸い取りに合わせて引き伸ばす（freeze: 噛んだ形で止める秒、drain: 吸い取る秒）。</summary>
    public static void Latch(float freezeSeconds, float drainSeconds)
    {
        foreach (var v in s_all)
        {
            if (v == null || !v.isActiveAndEnabled) continue;
            v._latchSet = true;
            v._latchFreeze = Mathf.Max(0f, freezeSeconds);
            v._latchDrain = Mathf.Max(0f, drainSeconds);
        }
    }
    Vector3 _eatMouth;
    int _eatMouthFrame = -10;
    // 綱引き（2026-11-11 本人「ずっと直線だから引っ張ってる感じにしたい。ルイージマンションの吸い込みを参考にして」・SpellEaterTug）
    Vector3 _tugSmooth, _tugVel;
    int _tugPulls;
    float _tugClock, _bulgeT0 = -99f;
    /// <summary>
    /// 噛んでから引き戻すまでの間、スペルイーターの口の奥（吸い込み口）の位置を返す。吸った物の粒はここへ吸い込まれる
    /// （2026-11-10 本人「スペルイーターの先に吸われて欲しいのに、なんかプレイヤーの手に吸われてる感じがする」）。
    /// </summary>
    public static bool TryGetEatingMouth(out Vector3 mouth)
    {
        foreach (var v in s_all)
            if (v != null && v._state == State.Eat && v._t < DrainMawAnim.tPullEnd && Time.frameCount - v._eatMouthFrame <= 2)
            {
                mouth = v._eatMouth;
                return true;
            }
        mouth = Vector3.zero;
        return false;
    }
    /// <summary>
    /// 吸い取りの途中で引きちぎられた（2026-11-12）: 噛みついたままの口を、その場で手元へ跳ね戻す。
    /// 前は吸い取りの尺が終わるまで相手に噛みついたまま見えていて、「外れた」のに口が離れなかった。
    /// </summary>
    public static void TearOff()
    {
        foreach (var v in s_all)
        {
            if (v == null || !v.isActiveAndEnabled || v._state != State.Eat) continue;
            v._latchSet = false;
            v._restLen = Mathf.Max(0.3f, v._biteLen * 0.5f);   // 千切れて短くなった首から戻す
            v._state = State.Retract;
            v._retractAfterSnap = false;
            v._t = DrainMawAnim.tRetract0;
        }
    }

    // ── 機嫌の演出（SpellEaterMoodFx）が使う位置 ──
    static Vector3 s_lastRetractMouth;
    static float s_lastRetractAt = -99f;
    static Vector3 s_budPos, s_budUp = Vector3.up;
    static bool s_budValid;
    /// <summary>手の甲のつぼみが今見えているか。</summary>
    public static bool HandBudVisible { get; private set; }
    /// <summary>手の甲のつぼみが続けて見えている秒（見えていなければ 0）。</summary>
    public static float HandBudShownFor { get; private set; }

    /// <summary>口が最後に手元へ戻り始めた所（seconds 秒以内なら true）。外した瞬間の粒を出す場所。</summary>
    public static bool TryGetLastRetractMouth(float seconds, out Vector3 at)
    {
        at = s_lastRetractMouth;
        return Time.unscaledTime - s_lastRetractAt <= seconds;
    }

    /// <summary>主人公の手の甲のつぼみの位置と上向き（つぼみが隠れていても手があれば返す）。</summary>
    public static bool TryGetHandBud(out Vector3 pos, out Vector3 up)
    {
        pos = s_budPos; up = s_budUp;
        return s_budValid;
    }

    /// <summary>噛みついたまま吸っている最中か（引き伸ばしている段）。</summary>
    public static bool AnyLatched
    {
        get
        {
            foreach (var v in s_all) if (v != null && v._state == State.Eat && v._latchSet && v._t < DrainMawAnim.tWiggleEnd) return true;
            return false;
        }
    }
    /// <summary>
    /// 食べている途中か（食べた知らせを受けてから、ふくらみが手元に着く＝ゴクンの終わりまで）。
    /// 妖精の回復・魂の力が、この間は待ってゴクンが着いた瞬間に入る（2026-11-19）。
    /// </summary>
    public static bool AwaitingGulp
    {
        get
        {
            foreach (var v in s_all)
                if (v != null && v.isActiveAndEnabled && (v._eatPending || (v._state == State.Eat && v._t < DrainMawAnim.tGulpEnd))) return true;
            return false;
        }
    }
    /// <summary>口が食べている途中（噛んでから、しまい始めるまで）。歩く速さを落とすのに使う。</summary>
    public static bool EatInProgress
    {
        get
        {
            foreach (var v in s_all)
                if (v != null && v.isActiveAndEnabled && (v._eatPending || (v._state == State.Eat && v._t < DrainMawAnim.tRetract0))) return true;
            return false;
        }
    }

    // ── 首のやわらかさ（2026-11-19 本人「動きが硬い」）──
    // 前は手元と口をまっすぐ結んで毎コマ作り直していたので、体が動くと首全体が棒のように一緒に振れた。
    // 口の先は手元の動きに遅れてついてきて、首の真ん中はさらに遅れてたわむ。長い首は重さで少し垂れる。
    public static bool SoftNeck = true;
    /// <summary>口の先が遅れる時間（秒）。長い首ほど長くなる。</summary>
    public static float SoftNeckLag = 0.11f;
    /// <summary>首の真ん中のたわみの強さ。</summary>
    public static float SoftNeckBow = 1f;
    /// <summary>長い首が重さで垂れる量（長さ 1m あたりの m）。</summary>
    public static float SoftNeckSag = 0.035f;
    /// <summary>口を開けて待っている間、口が首を振る大きさ（度）。0 で止まったまま。</summary>
    public static float SoftIdleDegrees = 6f;
    /// <summary>ON: 口がカメラのすぐ前に来たら小さくする。</summary>
    /// <summary>食べた後、体の前で止まっている間（ゴクン・開花）を流す速さ。1 = 前のまま 0.42 秒、3 = 0.14 秒。</summary>
    public static float EatTailSpeed = 3f;
    public static bool NearCameraShrink = true;
    public static float NearCameraNear = 1.1f, NearCameraFar = 2.8f, NearCameraMinScale = 0.3f;
    float _camShrink = 1f;
    Vector3 _softTip, _softTipVel, _softMid, _softMidVel;
    int _softFrame = -100;

    void ApplySoftNeck(ref DrainMawConcept.Frame frame, Vector3 root, float dt, float t)
    {
        if (!SoftNeck) return;
        float L = DrainMawAnim.Length(t);
        if (L < 0.15f || dt <= 0f) { _softFrame = -100; return; }
        bool fresh = Time.frameCount - _softFrame > 2;
        _softFrame = Time.frameCount;
        // 噛みついている間は、口は噛んだ場所に留まる（先は遅らせない。真ん中だけたわむ）
        bool pinned = _state == State.Eat && t < DrainMawAnim.tPullEnd;
        // 口は体の後ろへは出ない（23:25 検証: カメラと逆へ走りながら出すと、体が振り向き終わる前の 1〜2 コマ、首が体を突き抜けて後ろへ伸びた）。
        // 体の正面から 80° までに収め、体が振り向くのに合わせて回り込む
        if (!pinned)
        {
            Vector3 bf = transform.forward; bf.y = 0f;
            Vector3 ff = frame.f; ff.y = 0f;
            if (bf.sqrMagnitude > 1e-4f && ff.sqrMagnitude > 1e-4f && Vector3.Angle(bf, ff) > 80f)
            {
                Vector3 lim = Vector3.RotateTowards(bf.normalized, ff.normalized, 80f * Mathf.Deg2Rad, 0f);
                lim.y = frame.f.y * 0.5f;
                frame = MakeFrame(root, lim.normalized);
            }
        }
        Vector3 axis = frame.f;
        Vector3 midIdeal;
        // 口を開けて待っている間のゆらぎ（22:55 自分で歩いて撮って確認: 妖精が届くまでの 0.8 秒、絵が 1 枚も変わらず止まって見えた）。
        // 口がゆっくり 8 の字に首を振り、首が波打つ
        Vector3 idleBow = Vector3.zero;
        if (_state == State.Wait && SoftIdleDegrees > 0f)
        {
            float c = Time.unscaledTime * 6.2832f;
            float a = Mathf.Tan(SoftIdleDegrees * Mathf.Deg2Rad);
            Vector3 wob = frame.r * Mathf.Sin(c * 0.85f) + frame.u * (Mathf.Sin(c * 1.7f + 1.3f) * 0.6f);
            frame = MakeFrame(root, (frame.f + wob * a).normalized);
            axis = frame.f;
            idleBow = (frame.r * Mathf.Sin(c * 0.85f + 1.9f) + frame.u * Mathf.Cos(c * 1.25f)) * (0.05f * Mathf.Min(L, 4f) * (SoftIdleDegrees / 6f));
        }
        if (!pinned)
        {
            Vector3 tipIdeal = root + frame.f * L;
            if (fresh) { _softTip = tipIdeal; _softTipVel = Vector3.zero; }
            float lag = SoftNeckLag * Mathf.Clamp(L / 1.5f, 0.6f, 2.5f);
            _softTip = Vector3.SmoothDamp(_softTip, tipIdeal, ref _softTipVel, lag, Mathf.Infinity, dt);
            Vector3 d = _softTip - root;
            if (d.sqrMagnitude > 1e-4f)
            {
                // 長さは変えず、向きだけ遅らせる（振り遅れは 35° まで）
                Vector3 nf = Vector3.RotateTowards(frame.f, d.normalized, 35f * Mathf.Deg2Rad, 0f);
                frame = MakeFrame(root, nf);
                axis = nf;
            }
            midIdeal = root + axis * (L * 0.5f);
        }
        else
        {
            Vector3 to = _biteMouth - root;
            if (to.sqrMagnitude > 1e-4f) axis = to.normalized;
            midIdeal = root + to * 0.5f;
            _softTip = _biteMouth; _softTipVel = Vector3.zero;
        }
        if (fresh) { _softMid = midIdeal; _softMidVel = Vector3.zero; }
        _softMid = Vector3.SmoothDamp(_softMid, midIdeal, ref _softMidVel, SoftNeckLag * 1.7f, Mathf.Infinity, dt);
        Vector3 bow = (_softMid - midIdeal) * SoftNeckBow;
        bow -= axis * Vector3.Dot(bow, axis);   // 首の向きの成分は要らない（横と上下だけ）
        bow += Vector3.down * Mathf.Clamp((L - 1.2f) * SoftNeckSag, 0f, 0.4f);
        bow += idleBow;
        DrainMawAnim.NeckBow += Vector3.ClampMagnitude(bow, Mathf.Min(0.7f, L * 0.3f));
    }

    float _restLen = 0.78f;

    // ── 枝の「長さ」（SpellEaterTree・2026-11-13 本人「最初は手のひらに蕾があるくらい」）──
    // 最初（口の大きさ ×0.25）は首をほとんど伸ばさず、口も小さい。段を上げると前の形（首 0.3〜・口 1 倍）に戻る
    static float TreeSize => SpellEaterMinimalRules.Enabled ? SpellEaterTree.SizeScale : 1f;
    static float TreeHeadScale => Mathf.Lerp(1f, 1.1f, Mathf.InverseLerp(0.25f, 1f, TreeSize));   // 最初も花びらは大きめに見せる（本人 16:15「そんなに見えないっけ？なら花びらを大きくしよう」）。食べる範囲は小さいまま
    // 首が短すぎると、構えた手が頭の横にあるので口が頭の陰に隠れた（16:15 の写真）→ 少しだけ首を出す
    static float TreeMinRestLen => Mathf.Lerp(0.26f, 0.3f, Mathf.InverseLerp(0.25f, 0.8f, TreeSize));
    static float TreeMinBiteLen => Mathf.Lerp(0.32f, 0.78f, Mathf.InverseLerp(0.25f, 0.8f, TreeSize));
    bool _eatPending;
    Color _eatColor = new Color(1f, 0.45f, 0.1f, 1f);
    DrainMawConcept.Frame _biteFrame;
    Vector3 _biteMouth;
    GameObject _builtMagic;
    float _biteLen;
    bool _materialsReady;
    Mesh _petalMesh;
    Material _petalMat;
    uint _layerMask = 1;
    int _layer;
    bool _wasActive;
    readonly List<Renderer> _hidden = new List<Renderer>();
    // 渦の口の円盤・流れ込む帯（別の部品）。差し替えている間は止める
    readonly List<Behaviour> _paused = new List<Behaviour>();

    // 取得の球 → つぼみ
    readonly List<DrainHoleOrbPickup> _orbs = new List<DrainHoleOrbPickup>();
    readonly Dictionary<DrainHoleOrbPickup, Transform> _buds = new Dictionary<DrainHoleOrbPickup, Transform>();
    readonly Dictionary<DrainHoleOrbPickup, float> _budBaseSize = new Dictionary<DrainHoleOrbPickup, float>();
    float _nextOrbScan;

    public bool IsActive => useSpellEater && (!testSceneOnly || IsTestScene);
    /// <summary>TestScene と、演出の確認用の SpellEaterShowcase（スタート部屋だけのシーン）と、ゴロツキ 1 対 1 の GorotsukiDuel。</summary>
    static bool IsTestScene
    {
        get { string n = SceneManager.GetActiveScene().name; return n == "TestScene" || n == "SpellEaterShowcase" || n == "GorotsukiDuel"; }   // GorotsukiDuel: ゴロツキ 1 対 1（2026-11-10）
    }

    static readonly List<SpellEaterVisual> s_all = new List<SpellEaterVisual>();
    /// <summary>どれかのプレイヤーでスペルイーターに差し替えているか（取得演出の名前の表示などが読む）。</summary>
    public static bool AnyActive
    {
        get
        {
            foreach (var v in s_all) if (v != null && v.isActiveAndEnabled && v.IsActive) return true;
            return false;
        }
    }

    void Awake()
    {
        _skill = this.GetComponentOrNull<PlayerDrainHoleSkill>() ?? GetComponentInChildren<PlayerDrainHoleSkill>(true);
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "upper_arm.L") _shoulder = t;
            else if (t.name == "forearm.L") _elbow = t;
            else if (t.name == "hand.L") _hand = t;
        }
        _layer = _hand != null ? _hand.gameObject.layer : gameObject.layer;
    }

    void OnEnable()
    {
        if (!s_all.Contains(this)) s_all.Add(this);
        if (Application.isPlaying)
        {
            DrainMawConcept.UseMeshPool = true;   // ゲーム中は管・光を使い回す（毎コマ作って消すと重い）
            DrainMawAnim.UseSpringCache = true;   // ばねは前のコマの続きから積分する
        }
        if (_skill != null) _skill.SpellEaten += OnSpellEaten;
    }

    void OnDisable()
    {
        s_all.Remove(this);
        if (_skill != null) _skill.SpellEaten -= OnSpellEaten;
        ClearBuilt();
        RestoreHidden();
        foreach (var kv in _buds) if (kv.Value != null) Destroy(kv.Value.gameObject);
        _buds.Clear();
        if (_handBud != null) { Destroy(_handBud.gameObject); _handBud = null; _handBudDeform = null; }
        if (_vineGo != null) { Destroy(_vineGo); _vineGo = null; }
        if (_vineGlowGo != null) { Destroy(_vineGlowGo); _vineGlowGo = null; }
        Bloom = 0f; BloomAge = -1f; _bloomRaw = 0f;
        _state = State.Hidden;
    }

    void Start()
    {
        if (spawnAcquireOrbInTestScene && IsTestScene && IsActive)
            SpawnAcquireOrb();
    }

    void OnSpellEaten(Color c)
    {
        if (!IsActive) return;
        // 2 個目以降はつぼみが食べる。1 つ目の口は今の物を噛み続ける（やり直すと、噛んでいる途中の口が次の物へ飛んだ）
        if (PlayerDrainHoleSkill.BudMultiEat && SpellEaterTree.MouthCount > 1 && _state == State.Eat && _t < DrainMawAnim.tGulpEnd)
        {
            SpellEaterExtraMouths.ReleaseBud();
            return;
        }
        _eatPending = true;
        _eatColor = c;
    }

    void EnsureMaterials()
    {
        if (_materialsReady) return;
        Material template = null;
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer) continue;
            var m = r.sharedMaterial;
            if (m != null && m.shader != null && m.shader.name == "DIMAZE/Character")
            {
                template = m;
                _layerMask = r.renderingLayerMask;
                break;
            }
        }
        DrainMawConcept.templateCharacterMat = template;
        DrainMawConcept.renderingLayerMask = _layerMask;
        DrainMawConcept.throatMat = throatMaterial;
        DrainMawConcept.InitMaterials();
        var pmf = petalModel != null ? petalModel.GetComponentInChildren<MeshFilter>() : null;
        _petalMesh = pmf != null ? pmf.sharedMesh : null;
        if (petalMaterial != null) _petalMat = new Material(petalMaterial) { name = petalMaterial.name + " (spell eater)" };
        _materialsReady = true;
    }

    void Update()
    {
        if (respawnAcquireOrbNow)
        {
            respawnAcquireOrbNow = false;
            SpawnAcquireOrb();
        }
#if UNITY_EDITOR
        // 画面写真をファイルへ書く検証用（製品ビルド・開発ビルドでは起動しない）
        if (debugRitualAndCapture)
        {
            debugRitualAndCapture = false;
            StartCoroutine(CoDebugRitual());
        }
        if (debugCastAndCapture)
        {
            debugCastAndCapture = false;
            StartCoroutine(CoDebugCapture());
        }
#endif
    }

    void LateUpdate()
    {
        LateUpdateMain();
        TickHandBud();
    }

    // ── 吸える魔法に気づく（2026-11-11 本人「吸えはいらない。プレイヤーが選択した様に感じないと思う」→ 案 1「手の甲のつぼみが反応する」）──
    // 「Drain it!」の文字の代わりに、相棒が反応する。吸える魔法（魔法陣の溜め・飛んでくる弾・魔法の壁）が近くに出ると、
    // 手の甲からスペルイーターが小さく顔を出し、そちらを向いて花びらを開き、うずうず震える。気づいた瞬間はピクッと跳ねる。
    // 押すかどうかはプレイヤーが決める（今押せば出る時だけ反応する。クールダウン中・溜め中は眠ったまま）。
    [Header("吸える魔法に気づく（手の甲から顔を出す）")]
    public bool peekAtAbsorbable = false;   // 11/11 本人「もう出ちゃってるじゃん」→ 顔を出すのはやめ、HUD のアイコンと手のつぼみの開花で知らせる
    [Min(1f)] public float peekRange = 14f;
    [Min(0.05f)] public float peekNeckLength = 0.6f;   // 0.34 では腕の巻きつきに埋もれて、魔法の方を向いて見えなかった
    [Range(0.2f, 1f)] public float peekHeadScale = 0.65f;
    float _peek, _peekT, _peekPop = -9f;
    Vector3 _peekDir;
    readonly List<UnityEngine.Object> _threats = new List<UnityEngine.Object>();

    /// <summary>今押せば出るときに、近くの吸える魔法の位置を返す（無ければ false）。</summary>
    bool FindPeekTarget(out Vector3 at)
    {
        at = Vector3.zero;
        if (!peekAtAbsorbable || _skill == null) return false;
        return TryFindNearAbsorbable(_skill, _hand.position, peekRange, out at);
    }

    // ── 吸えるものが近い（HUD のつぼみのアイコン・腕のつぼみ・蔓が同じ答えを使う）──
    /// <summary>吸えるものに気づく距離（m）。</summary>
    public const float NearAbsorbableRange = 14f;
    static readonly List<UnityEngine.Object> s_threats = new List<UnityEngine.Object>();

    /// <summary>
    /// 今押せば吸える（技が使える・溜め中でない・出ていない・クールダウン 0・戦闘の入力が効く）ときに、
    /// range 以内の一番近い吸える魔法の位置を返す。
    /// </summary>
    public static bool TryFindNearAbsorbable(PlayerDrainHoleSkill skill, Vector3 from, float range, out Vector3 at)
    {
        at = Vector3.zero;
        if (skill == null || !AbsorbableThreatSignal.IsActive) return false;
        if (!skill.isActiveAndEnabled || !skill.IsUsable || skill.IsCharging || skill.IsNetActive || skill.CooldownRemainingSeconds > 0.001f) return false;
        if (PlayerInputModeState.IsCinematicBlockActive || !PlayerInputModeState.AllowsCombatInput) return false;
        AbsorbableThreatSignal.CopySources(s_threats);
        float best = range * range;
        bool found = false;
        foreach (var o in s_threats)
        {
            var c = o as Component;
            if (c == null) continue;
            Vector3 p = c.transform.position + Vector3.up * 0.8f;
            float d = (p - from).sqrMagnitude;
            if (d < best) { best = d; at = p; found = true; }
        }
        return found;
    }

    /// <summary>
    /// 開花の度合い（0＝閉じている、1＝開いている）。主人公のスペルイーターの値。HUD のアイコンもこれに合わせて開く。
    /// 吸えるものが近いと 0.18 秒で開き、離れると 0.35 秒で閉じる。
    /// </summary>
    public static float Bloom { get; private set; }
    /// <summary>確認用: 0 以上なら近さに関係なく開く（0.5 より大）／閉じる。普段は -1。</summary>
    public static float DebugBloom = -1f;
    /// <summary>開き始めた瞬間からの秒（開いていない間は負）。気づいた瞬間のピクッに使う。</summary>
    public static float BloomAge { get; private set; } = -1f;

    /// <summary>手の甲から小さく顔を出す。出ている間はつぼみを隠す。顔を出していれば true。</summary>
    bool TickPeek(bool allowed)
    {
        float dt = Mathf.Min(HitStopClock.Delta, 1f / 20f);
        Vector3 at = Vector3.zero;
        bool want = allowed && FindPeekTarget(out at);
        if (want)
        {
            Vector3 d = at - _hand.position;
            if (_peek <= 0.01f) { _peekPop = 0f; _peekT = 0f; _peekDir = d.normalized; }   // 気づいた瞬間
            _peekDir = Vector3.Slerp(_peekDir, d.normalized, 1f - Mathf.Exp(-dt * 10f));
        }
        _peek = Mathf.MoveTowards(_peek, want ? 1f : 0f, dt / (want ? 0.12f : 0.25f));
        if (_peek <= 0.01f || !allowed) { _peek = allowed ? _peek : 0f; return false; }

        _peekT += dt;
        _peekPop += dt;
        // ピクッ: 頭が一瞬ふくらんで戻る
        float pop = _peekPop < 0.22f ? Mathf.Sin(_peekPop / 0.22f * Mathf.PI) * 0.45f : 0f;
        float t = _peekT < 0.08f ? _peekT : 0.10f + Mathf.PingPong(_peekT - 0.08f, 0.17f);   // 開く → 待つ（呼吸）
        // 手の甲の外側・斜め上へ首を伸ばし、肩の横から顔を出して魔法の方を向く。
        // まっすぐ魔法の方へ伸ばすと、後ろのカメラからは主人公の体に隠れて見えなかった
        Vector3 outward = SpellEaterAcquireCinematic.HandBackUp(_hand); outward.y = 0f;
        outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : -transform.right;
        Vector3 f = (_peekDir * 0.9f + outward * 0.5f + Vector3.up * 0.45f).normalized;   // 横に出しつつ、口は魔法の方へ
        var frame = MakeFrame(_hand.position, f);

        ApplyPetalSettings();
        DrainMawAnim.HasRest = false;
        DrainMawAnim.TintOverride = 0f;
        DrainMawAnim.RestLen = Mathf.Max(0.02f, peekNeckLength * _peek);
        DrainMawAnim.RetractFrom = DrainMawAnim.RestLen;
        DrainMawAnim.FireSpeed = 10f;
        DrainMawAnim.FireStart = DrainMawAnim.RestLen + 3.75f;
        DrainMawAnim.Shoulder = _shoulder != null ? _shoulder.position : _hand.position;
        DrainMawAnim.HeadScale = peekHeadScale * _peek * (1f + pop);
        DrainMawAnim.NeckTremble = 0.55f * _peek;   // うずうず
        BuildAt(t, frame, _elbow != null ? _elbow.position : _hand.position, _hand.position);
        DrainMawAnim.HeadScale = 1f;
        DrainMawAnim.NeckTremble = 0f;
        return true;
    }

    // ── 手の甲のつぼみ: 取得したあとは、技を出していない間ずっと左手の甲で眠っている（取得演出の最後と同じ場所） ──
    Transform _handBud;
    void TickHandBud()
    {
        bool idleOnHand = IsActive && _skill != null && _hand != null && _elbow != null
            && _skill.IsGranted && !ExternalDrive && !SpellEaterAcquireCinematic.IsPlaying
            && _state == State.Hidden && !_skill.IsNetActive && !_skill.IsCharging
            && !(_skill.VisualInstance != null && _skill.VisualInstance.activeInHierarchy)
            && !(_skill.PuppetInstance != null && _skill.PuppetInstance.activeInHierarchy);
        bool peeking = TickPeek(idleOnHand);
        bool show = !peeking && IsActive && _skill != null && _hand != null && _elbow != null && budModel != null
            && _skill.IsGranted && !ExternalDrive && !SpellEaterAcquireCinematic.IsPlaying
            && _state == State.Hidden && !_skill.IsNetActive && !_skill.IsCharging
            && !(_skill.VisualInstance != null && _skill.VisualInstance.activeInHierarchy)
            && !(_skill.PuppetInstance != null && _skill.PuppetInstance.activeInHierarchy);
        TickBloom();
        if (IsActive && _hand != null && _elbow != null)
        {
            s_budPos = SpellEaterAcquireCinematic.HandBack(_hand, _hand.position, _elbow.position);
            s_budUp = SpellEaterAcquireCinematic.HandBackUp(_hand);
            s_budValid = true;
        }
        if (IsActive)
        {
            HandBudVisible = show;
            HandBudShownFor = show ? HandBudShownFor + Time.unscaledDeltaTime : 0f;
        }
        if (!show)
        {
            if (_handBud != null && _handBud.gameObject.activeSelf) _handBud.gameObject.SetActive(false);
            HideArmVine();
            return;
        }
        if (_handBud == null)
        {
            _handBud = Instantiate(budModel).transform;
            _handBud.name = "SpellEaterBud_Hand";
            foreach (var c in _handBud.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var r in _handBud.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _handBudDeform = _handBud.gameObject.AddComponent<SpellEaterBudDeformer>();   // 吸えるものが近いと花びらが開く
        }
        if (!_handBud.gameObject.activeSelf) _handBud.gameObject.SetActive(true);
        Vector3 c0 = SpellEaterAcquireCinematic.HandBack(_hand, _hand.position, _elbow.position);
        Vector3 up = SpellEaterAcquireCinematic.HandBackUp(_hand);
        float e = Bloom * Bloom * (3f - 2f * Bloom);
        float pop = BloomAge >= 0f && BloomAge < 0.22f ? Mathf.Sin(BloomAge / 0.22f * Mathf.PI) * 0.25f : 0f;   // 気づいた瞬間ピクッ
        TickPulse(e);
        float throb = VinePulse(-0.02f, 0f) * 0.35f;   // 脈が届くとつぼみがふくらむ
        // 機嫌（SpellEaterMoodFx・2026-11-12）: 外した後はしおれて垂れ、生え直すほど持ち上がる。生え直したらポン、食べた後はカチカチ
        float wilt = SpellEaterMoodFx.Enabled ? SpellEaterMoodFx.WiltAmount : 0f;
        float wiltE = wilt * wilt * (3f - 2f * wilt);
        float ra = SpellEaterMoodFx.ReadyAge;
        float readyPop = ra >= 0f && ra < 0.32f ? Mathf.Sin(ra / 0.32f * Mathf.PI) : 0f;
        float aa = SpellEaterMoodFx.AteAge;
        float since = HandBudShownFor;
        // 食べた後、つぼみが手に戻ってから 2 回だけ口をカチカチ鳴らす（音は SpellEaterMoodFx と同じ時刻）
        float chomp = 0f;
        if (aa >= 0f && aa < 3f && since < 0.45f)
        {
            float c1 = since - 0.06f, c2 = since - 0.2f;
            if (c1 >= 0f && c1 < 0.12f) chomp = Mathf.Sin(c1 / 0.12f * Mathf.PI);
            else if (c2 >= 0f && c2 < 0.12f) chomp = Mathf.Sin(c2 / 0.12f * Mathf.PI) * 0.8f;
        }
        float h = handBudSize * (1f + 0.15f * e + pop + throb) * (1f - 0.38f * wiltE) * (1f + 0.35f * readyPop + 0.12f * chomp);
        // しおれ: 下（重さの向き）へ首を垂れる。生え直すにつれて起き上がる。腕を下ろしていても上げていても「垂れて」見えるよう、世界の下へ倒す
        Vector3 side = Vector3.Cross(up, Vector3.down);
        if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(up, _hand.forward);
        float droopDeg = Mathf.Min(70f * wiltE, Vector3.Angle(up, Vector3.down) - 5f);
        Vector3 budUp = Quaternion.AngleAxis(Mathf.Max(0f, droopDeg), side.normalized) * up;
        _handBud.SetPositionAndRotation(c0 - up * h * 0.35f, Quaternion.FromToRotation(Vector3.up, budUp));
        _handBud.localScale = Vector3.one * h;
        if (_handBudDeform != null)
        {
            float open = e * (0.9f + 0.08f * Mathf.Sin(Time.time * 7f)) - 0.12f * (1f - e);   // 普段は少しすぼめて眠る
            open = Mathf.Lerp(open, -0.45f, wiltE);           // しおれて閉じこもる（拗ねる）
            open = Mathf.Max(open, readyPop * 1.0f, chomp * 0.85f);   // ポン・カチカチで開く
            _handBudDeform.Open = open;
            _handBudDeform.Shiver = Mathf.Max(0.45f * e, 0.6f * chomp) * (1f - wiltE);
        }
        TickArmVine(c0, up, e);
    }

    // ── 腕輪（2026-11-11 本人が「蔓が腕に巻きつく腕輪型」を選んだ）──
    // 手の甲のつぼみから、蔓が前腕に巻きついて肘の手前まで伸びる。吸えるものが近いと、蔓を光が肘から手のつぼみへ走り、つぼみが開く。
    [Header("腕輪（手の甲のつぼみ＋前腕の蔓）")]
    [Min(0.02f)] public float handBudSize = 0.1f;   // 6cm では見えなかった
    [Range(1, 5)] public int armVineCount = 3;
    [Min(0.002f)] public float armVineThickness = 0.012f;
    [Min(0f)] public float armVineTurns = 1.2f;
    [Range(0.3f, 1f)] public float armVineReach = 0.9f;   // 手首から肘までのどこまで巻くか
    [Tooltip("ON: 前からある胸〜手の触手（DrainHoleArmCoil）を、腕輪を出している間は描かない。")]
    public bool hideOldArmCoil = true;
    SpellEaterBudDeformer _handBudDeform;
    float _bloomRaw;
    Mesh _vineMesh, _vineGlowMesh;
    GameObject _vineGo, _vineGlowGo;
    Material _vineGlowMat;
    readonly List<Vector3> _vv = new List<Vector3>(2048), _vn = new List<Vector3>(2048);
    readonly List<int> _vt = new List<int>(8192);
    readonly List<Vector3> _gv = new List<Vector3>(1024), _gn = new List<Vector3>(1024);
    readonly List<int> _gt = new List<int>(4096);
    readonly List<Vector3> _pts = new List<Vector3>(64);

    void TickBloom()
    {
        if (!IsActive || _skill == null) return;   // 主人公のスペルイーターだけが書く
        float dt = Mathf.Min(HitStopClock.Delta, 1f / 20f);
        bool usable = _hand != null && _skill.IsGranted;
        bool out_ = usable && (_skill.IsNetActive || _skill.IsCharging);   // 出ている・溜めている間は開いたまま
        bool near = usable && TryFindNearAbsorbable(_skill, _hand.position, NearAbsorbableRange, out _);
        bool want = out_ || near;
        if (DebugBloom >= 0f) want = DebugBloom > 0.5f;   // 確認用
        float prev = _bloomRaw;
        _bloomRaw = Mathf.MoveTowards(_bloomRaw, want ? 1f : 0f, dt / (want ? 0.18f : 0.35f));
        if (prev <= 0.001f && _bloomRaw > 0.001f) BloomAge = 0f;
        else if (_bloomRaw <= 0.001f) BloomAge = -1f;
        else BloomAge += dt;
        Bloom = _bloomRaw;
    }

    void HideArmVine()
    {
        SetOldCoilHidden(false);
        if (_vineGo != null && _vineGo.activeSelf) _vineGo.SetActive(false);
        if (_vineGlowGo != null && _vineGlowGo.activeSelf) _vineGlowGo.SetActive(false);
    }

    GameObject MakeVineObj(string name, Mesh mesh, Material mat)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { hideFlags = HideFlags.DontSave };
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.renderingLayerMask = DrainMawConcept.renderingLayerMask;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    // 前腕の表面（袖の外側）: 腕の骨の線に沿って 8 段、中心のずれ（前腕の骨から見た向き）と半径。最初に 1 回、体のメッシュから測る。
    // 11/11 最初は骨の線のまわりに決め打ちの半径で巻いたら、袖（hero.009・半径 5cm・中心が骨から 2cm ずれている）の中に半分埋もれて見えなかった。
    const int ArmBins = 8;
    readonly Vector3[] _armCenterLocal = new Vector3[ArmBins];
    readonly float[] _armRadius = new float[ArmBins];
    bool _armCalibrated;
    float _armCalibrateAt;
    DrainHoleArmCoil _oldCoil;
    float _oldCoilLookup;

    void CalibrateForearm()
    {
        _armCalibrated = true;
        Vector3 a = _hand.position, b = _elbow.position;
        Vector3 ax = b - a; float len = ax.magnitude;
        for (int i = 0; i < ArmBins; i++) { _armCenterLocal[i] = Vector3.zero; _armRadius[i] = 0.035f; }
        if (len < 1e-3f) return;
        ax /= len;
        var offs = new List<Vector3>[ArmBins];
        for (int i = 0; i < ArmBins; i++) offs[i] = new List<Vector3>();
        var baked = new Mesh();
        var verts = new List<Vector3>();
        foreach (var smr in transform.root.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (!smr.enabled || smr.sharedMesh == null || smr.GetComponent<DrainHoleArmCoil>() != null) continue;
            smr.BakeMesh(baked, true);
            baked.GetVertices(verts);
            var tr = smr.transform;
            foreach (var v0 in verts)
            {
                Vector3 v = tr.TransformPoint(v0);
                float t = Vector3.Dot(v - a, ax) / len;
                if (t < 0f || t >= 1f) continue;
                Vector3 off = (v - a) - ax * (t * len);
                if (off.sqrMagnitude > 0.085f * 0.085f) continue;
                offs[Mathf.Min(ArmBins - 1, (int)(t * ArmBins))].Add(off);
            }
        }
        Destroy(baked);
        var rs = new List<float>();
        for (int i = 0; i < ArmBins; i++)
        {
            var l = offs[i];
            if (l.Count < 8) continue;
            Vector3 c = Vector3.zero;
            foreach (var o in l) c += o;
            c /= l.Count;
            rs.Clear();
            foreach (var o in l) rs.Add(Vector3.ProjectOnPlane(o - c, ax).magnitude);
            rs.Sort();
            _armRadius[i] = rs[Mathf.Min(rs.Count - 1, (int)(rs.Count * 0.9f))];   // いちばん外の面（袖）
            _armCenterLocal[i] = _elbow.InverseTransformVector(c);
        }
        // 段どうしをならす
        var r2 = (float[])_armRadius.Clone();
        for (int i = 0; i < ArmBins; i++)
            _armRadius[i] = (r2[Mathf.Max(0, i - 1)] + r2[i] * 2f + r2[Mathf.Min(ArmBins - 1, i + 1)]) * 0.25f;
    }

    void SampleArm(float t, out Vector3 centerOff, out float radius)
    {
        float x = Mathf.Clamp(t * ArmBins - 0.5f, 0f, ArmBins - 1.001f);
        int i = (int)x; float f = x - i;
        int j = Mathf.Min(ArmBins - 1, i + 1);
        centerOff = _elbow.TransformVector(Vector3.Lerp(_armCenterLocal[i], _armCenterLocal[j], f));
        radius = Mathf.Lerp(_armRadius[i], _armRadius[j], f);
    }

    /// <summary>前からある「胸から手まで巻きつく触手」（DrainHoleArmCoil）は、腕輪を出している間は描かない（重なって汚く見えた）。</summary>
    void SetOldCoilHidden(bool hide)
    {
        if (_oldCoil == null && Time.unscaledTime >= _oldCoilLookup)
        {
            _oldCoilLookup = Time.unscaledTime + 1f;
            _oldCoil = transform.root.GetComponentInChildren<DrainHoleArmCoil>(true);
        }
        if (_oldCoil == null) return;
        var r = _oldCoil.GetComponent<Renderer>();
        if (r != null && r.forceRenderingOff != hide) r.forceRenderingOff = hide;
    }

    // ── 脈（2026-11-11 本人「水色に光らせなくていい。脈打つようにしたい。血が通ってるみたいに見せたい」）──
    // 心臓のようにドクン・ドクンと 2 回ずつ打ち、そのたびに蔓のふくらみが肘の方から手のつぼみへ流れる。
    // 届いた瞬間につぼみがふくらむ。普段はゆっくり小さく、吸えるものが近いと速く大きく打つ。
    [Header("腕輪の脈")]
    public float armPulseBpmIdle = 52f, armPulseBpmBloom = 112f;
    [Range(0f, 1.5f)] public float armPulseAmpIdle = 0.14f, armPulseAmpBloom = 0.7f;
    [Min(0.05f)] public float armPulseTravelSeconds = 0.38f;   // 肘から手まで流れる秒
    [Range(0.02f, 0.4f)] public float armPulseWidth = 0.1f;     // ふくらみの長さ（蔓の長さに対する割合）
    float _beatPhase, _pulseBpm = 52f, _pulseAmp;

    void TickPulse(float bloom)
    {
        float dt = Mathf.Min(HitStopClock.Delta, 1f / 20f);
        float bpmT = Mathf.Lerp(armPulseBpmIdle, armPulseBpmBloom, bloom);
        _pulseBpm = Mathf.Lerp(_pulseBpm, bpmT, 1f - Mathf.Exp(-dt * 4f));
        _pulseAmp = Mathf.Lerp(armPulseAmpIdle, armPulseAmpBloom, bloom);
        _beatPhase += dt * _pulseBpm / 60f;
        if (_beatPhase > 1000f) _beatPhase -= 1000f;
    }

    /// <summary>蔓の s（0＝手のつぼみ、1＝肘の方）での脈のふくらみ（太さに足す割合）。</summary>
    float VinePulse(float s, float delay)
    {
        float period = 60f / Mathf.Max(1f, _pulseBpm);
        float tIn = Mathf.Repeat(_beatPhase, 1f) * period - delay;
        float sum = 0f;
        // ドクン（大）とドクン（小・0.16 拍あと）。前の拍の波がまだ流れていれば、それも足す
        for (int k = 0; k < 2; k++)
            for (int beat = 0; beat < 2; beat++)
            {
                float e = tIn + k * period - (beat == 0 ? 0f : 0.16f * period);
                if (e < 0f || e > armPulseTravelSeconds * 1.25f) continue;
                float c = 1f - e / armPulseTravelSeconds;   // 1 → 0（手へ）。0 を過ぎた分はつぼみに吸い込まれる
                float d = (s - c) / armPulseWidth;
                sum += (beat == 0 ? 1f : 0.55f) * Mathf.Exp(-d * d);
            }
        return _pulseAmp * sum;
    }

    void TickArmVine(Vector3 budBase, Vector3 budUp, float glow)
    {
        EnsureMaterials();
        if (DrainMawConcept.Body == null) return;
        SetOldCoilHidden(hideOldArmCoil && !SpellEaterAcquireCinematic.IsPlaying);
        if (_vineMesh == null)
        {
            _vineMesh = new Mesh { name = "SpellEaterArmVine", hideFlags = HideFlags.DontSave }; _vineMesh.MarkDynamic();
            _vineGlowMesh = new Mesh { name = "SpellEaterArmVineGlow", hideFlags = HideFlags.DontSave }; _vineGlowMesh.MarkDynamic();
            _vineGlowMat = new Material(DrainMawConcept.GlowMat(Color.white)) { hideFlags = HideFlags.DontSave };
        }
        if (_vineGo == null) _vineGo = MakeVineObj("SpellEaterArmVine", _vineMesh, DrainMawConcept.Body);
        if (_vineGlowGo == null) _vineGlowGo = MakeVineObj("SpellEaterArmVineGlow", _vineGlowMesh, _vineGlowMat);
        if (!_vineGo.activeSelf) _vineGo.SetActive(true);
        // 最初の数コマはまだ姿勢が落ち着かないので、0.3 秒待ってから測る
        if (!_armCalibrated) { if (_armCalibrateAt <= 0f) _armCalibrateAt = Time.unscaledTime + 0.3f; else if (Time.unscaledTime >= _armCalibrateAt) CalibrateForearm(); }

        Vector3 wrist = _hand.position, elbow = _elbow.position;
        Vector3 ax = elbow - wrist;
        float len = ax.magnitude;
        if (len < 1e-3f) { HideArmVine(); return; }
        ax /= len;
        // 巻きの基準は前腕の骨に固定する（手首をひねっても蔓は回らない）
        Vector3 b1 = Vector3.ProjectOnPlane(_elbow.forward, ax);
        if (b1.sqrMagnitude < 1e-4f) b1 = Vector3.ProjectOnPlane(_elbow.up, ax);
        b1.Normalize();
        Vector3 b2 = Vector3.Cross(ax, b1);
        float tt = Time.time;

        _vv.Clear(); _vn.Clear(); _vt.Clear();
        _gv.Clear(); _gn.Clear(); _gt.Clear();
        const int N = 48;
        float th = armVineThickness * (1f + 0.25f * glow);
        for (int i = 0; i < armVineCount; i++)
        {
            float ph = i * Mathf.PI * 2f / armVineCount + 0.5f;
            float turns = armVineTurns * (1f + 0.15f * i) * (i % 2 == 0 ? 1f : -1f);
            float reach = armVineReach * (1f - 0.12f * i);
            float thI = th * (i == 0 ? 1.15f : 0.9f);
            _pts.Clear();
            for (int k = 0; k <= N; k++)
            {
                float s = k / (float)N;   // 0＝手の甲のつぼみの付け根 → 1＝蔓の先（肘の方）
                float t = Mathf.Lerp(0.06f, reach, s);
                Vector3 cOff = Vector3.zero; float rr = 0.035f;
                if (_armCalibrated) SampleArm(t, out cOff, out rr);
                float a = ph + turns * Mathf.PI * 2f * s;
                rr = rr + thI * 0.55f;   // 面にのせる（埋もれない・浮かない）
                Vector3 onArm = wrist + ax * (t * len) + cOff + (b1 * Mathf.Cos(a) + b2 * Mathf.Sin(a)) * rr;
                float j = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(s / 0.14f));   // 付け根はつぼみの根元から出る
                _pts.Add(Vector3.Lerp(budBase, onArm, j));
            }
            // 脈: 心臓の拍に合わせて、ふくらみが肘の方から手のつぼみへ流れる（血が通っているように）
            float delay = i * 0.035f;
            AppendTube(_vv, _vn, _vt, _pts, s => thI * Mathf.Lerp(1f, 0.3f, s * s) * (1f + VinePulse(s, delay)), 6);
        }
        _vineMesh.Clear(); _vineMesh.SetVertices(_vv); _vineMesh.SetNormals(_vn); _vineMesh.SetTriangles(_vt, 0); _vineMesh.RecalculateBounds();
        bool g = false;   // 11/11 本人「水色に光らせなくていい。その代わり脈打つように」→ 光は出さない
        if (_vineGlowGo.activeSelf != g) _vineGlowGo.SetActive(g);
        if (g)
        {
            _vineGlowMesh.Clear(); _vineGlowMesh.SetVertices(_gv); _vineGlowMesh.SetNormals(_gn); _vineGlowMesh.SetTriangles(_gt, 0); _vineGlowMesh.RecalculateBounds();
            var col = new Color(0.3f, 0.75f, 1f) * (1.4f * glow); col.a = 1f;   // 吸える合図と同じ青（強すぎると白く飛んで包帯に見えた）
            _vineGlowMat.SetColor("_BaseColor", col);
        }
    }

    /// <summary>折れ線に沿った管を足す（自前のメッシュ用。DrainMawConcept の使い回しの管は毎コマ他で上書きされるので使わない）。</summary>
    static void AppendTube(List<Vector3> v, List<Vector3> n, List<int> tri, List<Vector3> pts, System.Func<float, float> radius, int sides)
    {
        int count = pts.Count;
        if (count < 2) return;
        int start = v.Count;
        Vector3 prevN = Vector3.zero;
        for (int k = 0; k < count; k++)
        {
            Vector3 f = (pts[Mathf.Min(count - 1, k + 1)] - pts[Mathf.Max(0, k - 1)]);
            if (f.sqrMagnitude < 1e-10f) f = Vector3.forward;
            f.Normalize();
            Vector3 nn = k == 0 ? Vector3.Cross(f, Mathf.Abs(f.y) < 0.95f ? Vector3.up : Vector3.right).normalized
                                : Vector3.ProjectOnPlane(prevN, f).normalized;
            if (nn.sqrMagnitude < 1e-6f) nn = Vector3.Cross(f, Vector3.right).normalized;
            prevN = nn;
            Vector3 bb = Vector3.Cross(f, nn);
            float r = radius(k / (float)(count - 1));
            for (int j = 0; j < sides; j++)
            {
                float a = j / (float)sides * Mathf.PI * 2f;
                Vector3 d = nn * Mathf.Cos(a) + bb * Mathf.Sin(a);
                v.Add(pts[k] + d * r);
                n.Add(d);
            }
        }
        for (int k = 0; k < count - 1; k++)
            for (int j = 0; j < sides; j++)
            {
                int a = start + k * sides + j, b = start + k * sides + (j + 1) % sides;
                int c = a + sides, d = b + sides;
                tri.Add(a); tri.Add(c); tri.Add(b);
                tri.Add(b); tri.Add(c); tri.Add(d);
            }
    }

    Vector3 _mouthWorld;
    int _mouthFrame = -100;
    /// <summary>見えている口の位置（直前のコマで組み立てた物）。口が出ていなければ fallback。筋・輪・吸い込む先に使う（2026-11-19）。</summary>
    public static Vector3 MouthOr(Vector3 fallback)
    {
        foreach (var v in s_all)
            if (v != null && v.isActiveAndEnabled && Time.frameCount - v._mouthFrame <= 2) return v._mouthWorld;
        return fallback;
    }

    PlayerProceduralBodyMotion _bodyMotion;
    /// <summary>体の小さな反応（既存の「殴られた時の揺れ」を弱く使う）。from は力が来た向き。</summary>
    void BodyReact(Vector3 from, float strength)
    {
        if (!SpellEaterSuctionFx.BodyReactEnabled) return;
        if (_bodyMotion == null) _bodyMotion = GetComponentInParent<PlayerProceduralBodyMotion>() ?? GetComponentInChildren<PlayerProceduralBodyMotion>(true);
        from.y = 0f;
        if (_bodyMotion != null && from.sqrMagnitude > 1e-4f) _bodyMotion.ApplyHitRecoil(from.normalized, strength);
    }

    /// <summary>手元の位置を返す関数。この物が壊れた後も落ちず、最後に分かった位置を返す。</summary>
    System.Func<Vector3> MakeHandGetter()
    {
        Vector3 last = _hand != null ? _hand.position : transform.position;
        return () =>
        {
            if (this != null) last = _hand != null ? _hand.position : transform.position;
            return last;
        };
    }

    void LateUpdateMain()
    {
        bool active = IsActive && _skill != null && _hand != null;
        if (!active)
        {
            if (_wasActive)
            {
                ClearBuilt();
                RestoreHidden();
                foreach (var kv in _buds) if (kv.Value != null) kv.Value.gameObject.SetActive(false);
                RestoreOrbRenderers();
                _state = State.Hidden;
            }
            _wasActive = false;
            return;
        }
        if (!_wasActive) PauseOldParts();
        _wasActive = true;
        EnsureMaterials();
        TickOrbs();
        if (ExternalDrive)
        {
            HideRenderers(_skill.VisualInstance);
            HideRenderers(_skill.PuppetInstance);
            ClearBuilt();
            _state = State.Hidden;
            return;
        }

        // ── 元の渦を隠す（判定・音・光はそのまま） ──
        GameObject visual = _skill.VisualInstance;
        GameObject puppet = _skill.PuppetInstance;
        HideRenderers(visual);
        HideRenderers(puppet);

        bool puppetOn = puppet != null && puppet.activeInHierarchy;
        bool visualOn = visual != null && visual.activeInHierarchy;
        bool src = puppetOn || visualOn;

        // ── 根元（手）と口 ──
        Vector3 root = _hand.position;
        Vector3 mouth;
        if (puppetOn)
            mouth = _skill.PuppetVortexMouth;
        else if (visualOn)
            mouth = _skill.VisualMouthCenter;
        else
            mouth = root + transform.forward * _restLen;
        Vector3 dir = mouth - root;
        float reach = dir.magnitude;
        Vector3 f = reach > 0.05f ? dir / reach : transform.forward;
        var frame = MakeFrame(root, f);

        // 実時間（コマ撮り中は 1 コマ = 1/fps。画面ごと止めと同じ時計で、動画でも本当の速さで写る）
        float dt = Mathf.Min(HitStopClock.Delta, 1f / 20f);

        // ── 状態 ──
        if (_eatPending)
        {
            _eatPending = false;
            _state = State.Eat;
            _t = DrainMawAnim.tBite;
            _biteFrame = frame;
            _biteLen = Mathf.Clamp(reach, TreeMinBiteLen, maxNeckLength);
            _biteMouth = root + f * _biteLen;
            BodyReact(-f, 0.55f);   // 口に入った瞬間、体が口の方へぐっと引かれる（2026-11-19。前は腕の口だけが動いて体が無反応だった）
        }

        switch (_state)
        {
            case State.Hidden:
                _latchSet = false;   // 噛んでいないときの引き伸ばしは持ち越さない
                if (src) { _state = State.Wait; _waitT = 0f; _sawNetActive = false; }
                break;
            case State.Wait:
                // 判定が閉じた（何も食べずに技が終わった）瞬間に、その場で空を噛む。
                // 元の渦はこのあと 0.3 秒ほどかけて手元へ縮むので、それを待つと口が手元に戻ってから噛むことになり、見えなかった
                if (!src || (!puppetOn && _sawNetActive && !_skill.IsNetActive && !_skill.AteThisCast)) { _sawNetActive = false; BeginSnap(f); break; }
                if (_skill.IsNetActive) _sawNetActive = true;
                _waitT += dt;
                break;
            case State.Snap:
                // 外した: 開いて待っていた口が、何もない所でパクッと閉じてから戻る（2026-11-12「口が空を噛む」）
                if (_skill.IsNetActive) { _state = State.Wait; _waitT = 0f; _sawNetActive = true; break; }   // 次の技
                _snapT += dt;
                if (_snapT >= SnapSeconds + SnapHoldSeconds && (!src || _snapT >= SnapSeconds + SnapHoldSeconds + 0.4f)) BeginRetract();
                break;
            case State.Eat:
                {
                    float rate = 1f;
                    if (_latchSet)
                    {
                        if (_latchFreeze > 0f) { _latchFreeze -= dt; rate = 0f; }   // 噛んだ形で止まる
                        else if (SpellEaterTug.Pulling && SpellEaterTug.Duration > 0.01f)
                        {
                            // 綱引きの進み（逆に引くと速い）に合わせて、締めて閉じていく（2026-11-11）
                            float tgt = DrainMawAnim.tClose + (DrainMawAnim.tWiggleEnd - DrainMawAnim.tClose) * Mathf.Clamp01(SpellEaterTug.Elapsed / SpellEaterTug.Duration);
                            _t = Mathf.Max(_t, Mathf.Min(tgt, DrainMawAnim.tWiggleEnd - 0.001f));
                            rate = 0f;
                        }
                        else if (_t >= DrainMawAnim.tClose && _t < DrainMawAnim.tWiggleEnd && _latchDrain > 0.05f)
                            rate = (DrainMawAnim.tWiggleEnd - DrainMawAnim.tClose) / _latchDrain;   // 吸い取る間、踏ん張って締め続ける
                    }
                    // 引き戻した後、体の前で止まってゴクン・開花する間（0.42 秒）を速く流す
                    // （11-20 本人「吸収してしまう時、プレイヤーの前で一瞬止まるのいらないかも」）。1 = 前のまま
                    if (_t >= DrainMawAnim.tPullEnd && _t < DrainMawAnim.tRetract0 && EatTailSpeed > 1f)
                        rate *= EatTailSpeed;
                    float prevT = _t;
                    _t += dt * rate;
                    // 結果の合図は時刻をまたいだ瞬間に 1 回だけ（2026-11-19）。ラムダは壊れた後も落ちないよう、最後に分かった位置を控える
                    if (prevT < DrainMawAnim.tGulpEnd && _t >= DrainMawAnim.tGulpEnd)
                    {
                        SpellEaterSuctionFx.GulpArrive(MakeHandGetter(), _eatColor);
                        BodyReact(_hand != null ? (_hand.position - transform.position) : transform.forward, 0.4f);   // 飲み込んだ物が腕から体へ入って、体が少し押される
                    }
                    if (prevT < DrainMawAnim.tBloom1 && _t >= DrainMawAnim.tBloom1 && SpellEaterSuctionFx.BloomPuffEnabled)
                    {
                        Vector3 lastMouth = _eatMouth;
                        Color puff = SpellEaterSuctionFx.Ldr(_eatColor); puff.a = 0.7f;
                        SpellEaterSuctionFx.Ring(() => { if (this != null) lastMouth = _eatMouth; return lastMouth; }, null, 0.10f, 0.42f, 0.2f, puff, 0.06f, 0.01f);
                    }
                }
                if (_t >= DrainMawAnim.tRetract1)
                {
                    if (SpellEaterSuctionFx.RetractPuffEnabled)
                    {
                        Color pc = SpellEaterSuctionFx.Ldr(_eatColor); pc.a = 0.8f;
                        SpellEaterSuctionFx.Ring(MakeHandGetter(), null, 0.05f, 0.3f, 0.16f, pc, 0.07f, 0.01f);
                    }
                    _latchSet = false;
                    if (src) { _state = State.Wait; _waitT = 0.08f; }
                    else _state = State.Hidden;
                }
                break;
            case State.Retract:
                if (src) { _state = State.Wait; _waitT = 0f; break; }
                _t += dt;
                if (_t >= DrainMawAnim.tRetract1) _state = State.Hidden;
                break;
        }

        ClearBuilt();
        if (previewTime >= 0f)
        {
            BuildPreview(root);
            return;
        }
        if (_state == State.Hidden)
            return;

        ApplyPetalSettings();
        // ── 組み立て ──
        float t;
        DrainMawAnim.HasRest = false;
        DrainMawAnim.TintOverride = -1f;
        DrainMawAnim.RetractFrom = 0.78f;
        if (_state == State.Wait)
        {
            _restLen = Mathf.Clamp(reach, TreeMinRestLen, maxNeckLength);
            t = _waitT < 0.27f ? _waitT : 0.10f + Mathf.PingPong(_waitT - 0.27f, 0.17f);
            DrainMawAnim.RestLen = _restLen;
            DrainMawAnim.TintOverride = 0f;
        }
        else if (_state == State.Snap)
        {
            frame = MakeFrame(root, _snapDir);   // 噛んだ向きのまま（元の渦が縮んでも口は付いていかない）
            // 待っていた形（首の長さもそのまま）で、花びらだけが噛み合わさって閉じる。噛む瞬間に首が少し前へ突き出る
            float k = Mathf.Clamp01(_snapT / SnapSeconds);
            t = _snapFrom;
            DrainMawAnim.PetalSnap = k;
            DrainMawAnim.RestLen = _restLen + 0.16f * Mathf.Sin(Mathf.Min(1f, _snapT / (SnapSeconds + SnapHoldSeconds)) * Mathf.PI);
            DrainMawAnim.TintOverride = 0f;
        }
        else if (_state == State.Retract)
        {
            t = _t;
            DrainMawAnim.RestLen = _restLen;
            DrainMawAnim.RetractFrom = _restLen;
            DrainMawAnim.TintOverride = 0f;
            if (_retractAfterSnap)
            {
                DrainMawAnim.PetalSnap = 1f;   // 空を噛んだら閉じたまましおしおと戻る（開き直さない）
                frame = MakeFrame(root, _snapDir);
            }
        }
        else
        {
            t = _t;
            DrainMawAnim.RestLen = _biteLen;
            DrainMawAnim.Rest = _biteFrame;
            DrainMawAnim.HasRest = true;
            DrainMawAnim.AbsorbColor = _eatColor;
        }
        // 首を伸ばした先（LungeL）＝待つ長さ（判定の位置で噛む）
        DrainMawAnim.FireSpeed = 10f;
        DrainMawAnim.FireStart = DrainMawAnim.RestLen + 3.75f;
        DrainMawAnim.Shoulder = _shoulder != null ? _shoulder.position : root;
        Vector3 elbow = _elbow != null ? _elbow.position : root;

        ApplyTug(dt);
        ApplySoftNeck(ref frame, root, dt, t);
        float retractScale = (_state == State.Eat || _state == State.Retract) ? DrainMawAnim.RetractHeadScale(t) : 1f;   // しまう時は手元へ小さくなって消える（2026-11-19）
        DrainMawAnim.HeadScale = TreeHeadScale * PlayerDrainHoleSkill.GiantVisualScale * retractScale;   // 枝の「長さ」: 最初は手のひらのつぼみくらいの小さな口（暴食で巨大化・2026-11-14）
        BuildAt(t, frame, elbow, root);
        // 首がまだ出ていないコマは LastMouth が前回の場所のまま残っている（23:10 検証で発見: 発動の最初の 1 コマ、筋と輪の行き先が前に食べた場所へ飛んでいた）
        if ((_state == State.Wait || _state == State.Eat) && DrainMawAnim.Length(t) > 0.02f) { _mouthWorld = DrainMawAnim.LastMouth; _mouthFrame = Time.frameCount; }
        // カメラのすぐ前に口が来たら、手元へ縮める（11-19 検証: カメラを速く回すと、開いた花がカメラの目の前を横切って画面を覆った）
        if (NearCameraShrink && _built != null)
        {
            float target = 1f;
            Camera cam = Camera.main;
            if (cam != null && DrainMawAnim.Length(t) > 0.05f)
            {
                float d = Vector3.Distance(cam.transform.position, DrainMawAnim.LastMouth);
                target = Mathf.Lerp(NearCameraMinScale, 1f, Mathf.InverseLerp(NearCameraNear, NearCameraFar, d));
            }
            _camShrink = Mathf.MoveTowards(_camShrink, target, dt * 7f);
            if (_camShrink < 0.995f)
            {
                foreach (Transform c in _built.transform)
                {
                    if (c.name.StartsWith("body")) continue;   // 腕の巻きつきはそのまま
                    c.position = root + (c.position - root) * _camShrink;
                    c.localScale = c.localScale * _camShrink;
                }
            }
        }
        BuildExtraMouths(t, frame, root);   // つぼみの数だけ口（2026-11-13 夜）
        DrainMawAnim.HeadScale = 1f;
        DrainMawAnim.PetalSnap = -1f;
        ClearTug();
        if (_state == State.Eat)
        {
            // 口の縁から少し奥（首の側）を吸い込み口にする
            _eatMouth = DrainMawAnim.LastMouth - DrainMawAnim.LastMouthF * 0.12f;
            _eatMouthFrame = Time.frameCount;
            BuildCaught(t, _biteFrame, _biteMouth);
        }
    }

    /// <summary>
    /// 綱引き: 口を相手の体についていかせ、首を張らせる（震え）・たわませる（相手の動きに遅れてついてくる）。
    /// 引き戻すたびに、ふくらみが口から手元へ走る（「ズズッ」）。組み立ての直前に入れ、直後に戻す。
    /// </summary>
    void ApplyTug(float dt)
    {
        _tugClock += dt;
        if (_state == State.Eat && SpellEaterTug.TryGetDisplacement(out Vector3 disp))
        {
            DrainMawAnim.RestOffset = disp;
            _tugSmooth = Vector3.SmoothDamp(_tugSmooth, disp, ref _tugVel, 0.1f, Mathf.Infinity, Mathf.Max(1e-4f, dt));
            // たわみ・震えは噛みついている間だけ（引き戻しで首が縮んでから足すと、短い首が大きくしなって振り回された）
            float latchK = _latchSet ? 1f - Mathf.Clamp01((_t - (DrainMawAnim.tWiggleEnd - 0.03f)) / 0.06f) : 0f;
            float slack = Mathf.Max(0f, -SpellEaterTug.Tension);
            Vector3 bow = (_tugSmooth - disp) * 1.2f + Vector3.down * slack * 0.22f;
            DrainMawAnim.NeckBow = Vector3.ClampMagnitude(bow, 0.5f) * latchK;
            DrainMawAnim.NeckTremble = Mathf.Max(SpellEaterTug.PlayerPulling ? 0.7f : 0f, SpellEaterTug.Tension) * latchK;
            // 逆に引けている間は、ふくらみが次々に手元へ走る（ズズズッ）
            if (SpellEaterTug.PlayerPulling && _tugClock - _bulgeT0 > 0.17f) _bulgeT0 = _tugClock;
            if (SpellEaterTug.Pulls != _tugPulls)
            {
                if (SpellEaterTug.Pulls > _tugPulls) _bulgeT0 = _tugClock;
                _tugPulls = SpellEaterTug.Pulls;
            }
        }
        else
        {
            _tugSmooth = Vector3.zero;
            _tugVel = Vector3.zero;
            _tugPulls = SpellEaterTug.Active ? SpellEaterTug.Pulls : 0;
        }
        float bu = (_tugClock - _bulgeT0) / 0.38f;
        if (_state == State.Eat && bu >= 0f && bu < 1f)
        {
            DrainMawAnim.ExtraBulgeAt = Mathf.Lerp(0.95f, 0.05f, bu * bu * (3f - 2f * bu));
            DrainMawAnim.ExtraBulgeAmp = 0.6f * Mathf.Sin(Mathf.PI * Mathf.Min(1f, bu * 1.4f + 0.15f));
        }
    }

    static void ClearTug()
    {
        DrainMawAnim.RestOffset = Vector3.zero;
        DrainMawAnim.NeckBow = Vector3.zero;
        DrainMawAnim.NeckTremble = 0f;
        DrainMawAnim.ExtraBulgeAt = -1f;
        DrainMawAnim.ExtraBulgeAmp = 0f;
    }

    /// <summary>
    /// 噛んだ魔法: その場で止まって触手に絡め取られ、粒にほどけて口へ吸われる（構図の仮組み DrainMawMagic の火球の作り）。
    /// 本物の弾はもう消えているので、飲んだ物の色で代わりを描く。
    /// </summary>
    void BuildCaught(float t, DrainMawConcept.Frame rest, Vector3 bite)
    {
        if (t >= DrainMawAnim.tShut1 + 0.1f) return;
        DrainMawMagic.ColorOverride = (Color?)BrightColor(DrainMawAnim.AbsorbColor);
        DrainMawMagic.RealT = t;
        _builtMagic = DrainMawMagic.Build(DrainMawMagic.Kind.Fire, t, rest, bite);
        DrainMawMagic.ColorOverride = null;
        _builtMagic.layer = _layer;
        Camera cam = Camera.main;
        foreach (Transform c in _builtMagic.transform)
        {
            c.gameObject.layer = _layer;
            if (cam != null && c.name == "halo")
                c.rotation = Quaternion.LookRotation(c.position - cam.transform.position, cam.transform.up);
        }
    }

    static Color BrightColor(Color c)
    {
        float mx = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        if (mx > 1e-4f) c /= mx;
        c *= 1.3f; c.a = 1f;
        return c;
    }

    void ApplyPetalSettings()
    {
        bool on = usePetalModel && _petalMesh != null && _petalMat != null;
        DrainMawConcept.PetalModelMesh = on ? _petalMesh : null;
        DrainMawConcept.PetalModelMaterial = on ? _petalMat : null;
        DrainMawConcept.PetalHingeA = petalHingeA;
        DrainMawConcept.PetalHingeB = petalHingeB;
    }

    void BuildPreview(Vector3 root)
    {
        ApplyPetalSettings();
        Vector3 f = transform.forward;
        var frame = MakeFrame(root, f);
        float t = previewTime;
        DrainMawAnim.HasRest = false;
        DrainMawAnim.RetractFrom = 0.78f;
        DrainMawAnim.RestLen = previewReach;
        DrainMawAnim.TintOverride = t < DrainMawAnim.tBite ? 0f : -1f;
        DrainMawAnim.AbsorbColor = previewColor;
        if (t >= DrainMawAnim.tBite) { DrainMawAnim.Rest = frame; DrainMawAnim.HasRest = true; }
        DrainMawAnim.FireSpeed = 10f;
        DrainMawAnim.FireStart = previewReach + 3.75f;
        DrainMawAnim.Shoulder = _shoulder != null ? _shoulder.position : root;
        BuildAt(t, frame, _elbow != null ? _elbow.position : root, root);
        if (t >= DrainMawAnim.tBite)
            BuildCaught(t, frame, root + f * previewReach);
    }

    /// <summary>
    /// 口が 2 つ以上（つぼみ 2〜4）なら、首の根元から扇に広がった口を足す（本人 21:36「蕾が増えるごとに開く口が増える」）。
    /// 1 つ目（本物・噛みつく口）はそのまま。足した口は同じ時間で伸び縮みするが、噛みつきはしない（食べる判定は横に広げた箱が持つ）。
    /// 腕に巻くつるは 1 つ目だけ（足した口は根元から生える）。
    /// </summary>
    void BuildExtraMouths(float t, DrainMawConcept.Frame frame, Vector3 root)
    {
        if (_built == null || !SpellEaterMinimalRules.Enabled) return;
        int n = SpellEaterTree.MouthCount;
        if (n <= 1) return;
        bool sHas = DrainMawAnim.HasRest, sSpring = DrainMawAnim.UseSpringCache;
        float sHead = DrainMawAnim.HeadScale, sSnap = DrainMawAnim.PetalSnap, sRest = DrainMawAnim.RestLen;
        Vector3 sShoulder = DrainMawAnim.Shoulder, sBow = DrainMawAnim.NeckBow;
        float sTremble = DrainMawAnim.NeckTremble;
        Vector3 sLastMouth = DrainMawAnim.LastMouth, sLastMouthF = DrainMawAnim.LastMouthF;
        float sLastSq = DrainMawAnim.LastSqueeze, sLastRim = DrainMawAnim.LastRimR;
        try
        {
            DrainMawAnim.UseSpringCache = false;
            // 噛みついている間（Eat）は、足した口は構えた形で待つ（噛んだ先へは行かない）
            // 2026-11-15: 口ごとに向き・長さ・大きさ・拍をずらす（SpellEaterExtraMouths。本人「規則的すぎる」）
            bool waiting = sHas || (_state == State.Wait && _waitT >= 0.27f);
            float baseRest = sHas ? Mathf.Max(sRest * 0.85f, 0.3f) : sRest;
            if (sHas) DrainMawAnim.HasRest = false;
            float clock = Time.time;
            Camera cam = Camera.main;
            for (int i = 1; i < n; i++)
            {
                var pose = SpellEaterExtraMouths.Get(i, frame, clock);
                float tx = SpellEaterExtraMouths.Time01(i, t, waiting, clock, DrainMawAnim.tRetract1);
                DrainMawAnim.HeadScale = sHead * SpellEaterTree.MouthScale(n) * pose.sizeK;
                DrainMawAnim.RestLen = Mathf.Max(baseRest * pose.lenK, 0.22f);
                if (pose.aimBlend > 0f)
                {
                    // 別の物を食べに行くつぼみ: 口を開けて伸びきった姿で、物まで首を伸ばす
                    DrainMawAnim.RestLen = Mathf.Lerp(DrainMawAnim.RestLen, Mathf.Max(pose.aimLen, 0.22f), pose.aimBlend);
                    tx = Mathf.Lerp(tx, DrainMawAnim.tBite - 0.01f, pose.aimBlend);
                }
                DrainMawAnim.NeckBow = pose.bowPerMeter * DrainMawAnim.RestLen;
                DrainMawAnim.NeckTremble = sTremble * 0.4f;   // 1 つ目が綱引きで震えると、つられて少しだけ震える
                Vector3 elbow = pose.root - frame.f * 0.04f;
                DrainMawAnim.Shoulder = pose.root - frame.f * 0.08f;
                var fr = pose.frame;
                var go = DrainMawAnim.Build(tx, fr, elbow, pose.root, out _, out _);
                go.transform.SetParent(_built.transform, true);
                go.layer = _layer;
                foreach (Transform c in go.transform)
                {
                    c.gameObject.layer = _layer;
                    if (cam != null && c.name == "halo")
                        c.rotation = Quaternion.LookRotation(c.position - cam.transform.position, cam.transform.up);
                }
            }
        }
        finally
        {
            DrainMawAnim.HasRest = sHas; DrainMawAnim.UseSpringCache = sSpring; DrainMawAnim.HeadScale = sHead;
            DrainMawAnim.PetalSnap = sSnap; DrainMawAnim.RestLen = sRest; DrainMawAnim.Shoulder = sShoulder;
            DrainMawAnim.NeckBow = sBow; DrainMawAnim.NeckTremble = sTremble;
            DrainMawAnim.LastMouth = sLastMouth; DrainMawAnim.LastMouthF = sLastMouthF;   // 1 つ目の口の位置（噛みつき・吸い込み口）を上書きしない
            DrainMawAnim.LastSqueeze = sLastSq; DrainMawAnim.LastRimR = sLastRim;
        }
    }

    void BuildAt(float t, DrainMawConcept.Frame frame, Vector3 elbow, Vector3 root)
    {
        float t0 = Time.realtimeSinceStartup;
        _built = DrainMawAnim.Build(t, frame, elbow, root, out _, out _);
        LastBuildMs = (Time.realtimeSinceStartup - t0) * 1000f;
        _built.layer = _layer;
        Camera cam = Camera.main;
        foreach (Transform c in _built.transform)
        {
            c.gameObject.layer = _layer;
            if (cam != null && c.name == "halo")
                c.rotation = Quaternion.LookRotation(c.position - cam.transform.position, cam.transform.up);
        }
    }

    System.Collections.IEnumerator CoDebugCapture()
    {
        string dir = Application.dataPath + "/ClaudeTmp~/spell_eater_capture";
        System.IO.Directory.CreateDirectory(dir);
        if (_skill != null) _skill.TryCast();
        float t0 = Time.unscaledTime;
        bool ate = false;
        int n = 0;
        float next = 0f;
        while (Time.unscaledTime - t0 < 2.4f)
        {
            float e = Time.unscaledTime - t0;
            if (!ate && debugEatDelay >= 0f && e >= debugEatDelay)
            {
                ate = true;
                OnSpellEaten(previewColor);
            }
            if (e >= next)
            {
                next += 0.08f;
                ScreenCapture.CaptureScreenshot(dir + "/f_" + (n++).ToString("000") + "_" + Mathf.RoundToInt(e * 1000f) + "ms.png");
            }
            yield return null;
        }
        Debug.Log($"[SpellEater] 撮影 {n} 枚 → {dir}（最後の組み立て {LastBuildMs:0.0}ms）");
    }

    /// <summary>確かめ用: 今から seconds 秒の間、interval 秒おきに画面を Assets/ClaudeTmp~/{folder} へ保存する（時間が止まっていても実時間で撮る）。</summary>
    public void DebugCaptureFor(float seconds, float interval, string folder)
    {
        StartCoroutine(CoDebugCapture(seconds, interval, folder));
    }

    System.Collections.IEnumerator CoDebugCapture(float seconds, float interval, string folder)
    {
        string dir = Application.dataPath + "/ClaudeTmp~/" + folder;
        System.IO.Directory.CreateDirectory(dir);
        float t0 = Time.unscaledTime, next = 0f;
        int n = 0;
        while (Time.unscaledTime - t0 < seconds)
        {
            float e = Time.unscaledTime - t0;
            if (e >= next)
            {
                next += interval;
                ScreenCapture.CaptureScreenshot(dir + "/c_" + (n++).ToString("000") + "_" + Mathf.RoundToInt(e * 1000f) + "ms.png");
            }
            yield return null;
        }
    }

    /// <summary>
    /// 確かめ用: 一番近い見張り（照射ビームを撃つ敵）の前に立ち、照射が始まったら単押しで噛みつく。
    /// その間を 1/30 秒刻みで毎コマ Assets/ClaudeTmp~/{folder} へ保存する（動画用）。
    /// </summary>
    /// <summary>
    /// 確かめ用（2026-11-05）: 名前に nameHint を含む詠唱する敵の前 4m に立ち、魔法陣が出たらドレインホールを出して吸う。
    /// 主人公の肩越しのカメラで、押してから 3 秒を実時間のまま毎コマ Assets/ClaudeTmp~/{folder} へ保存する。
    /// </summary>
    public void DebugCircleAbsorbTest(string folder, string nameHint = "IceSpear", float standDist = 4f)
    {
        StartCoroutine(CoCircleAbsorbTest(folder, nameHint, standDist));
    }

    System.Collections.IEnumerator CoCircleAbsorbTest(string folder, string nameHint, float standDist)
    {
        WizardFireBoltAttack caster = null;
        foreach (var w in FindObjectsByType<WizardFireBoltAttack>(FindObjectsSortMode.None))
            if (w.name.Contains(nameHint)) { caster = w; break; }
        if (caster == null) { Debug.LogWarning("[CircleTest] 敵が見つからない"); yield break; }
        Transform wt = caster.transform;
        Vector3 wf = -wt.position; wf.y = 0f; if (wf.sqrMagnitude < 1e-4f) wf = Vector3.back; wf.Normalize();
        Vector3 stand = wt.position + wf * standDist; stand.y = transform.position.y;
        var cc = GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        transform.SetPositionAndRotation(stand, Quaternion.LookRotation(-wf));
        if (cc != null) cc.enabled = true;
        Physics.SyncTransforms();
        var aimField = typeof(PlayerDrainHoleSkill).GetField("aimWithCrosshair", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        object aimPrev = aimField != null ? aimField.GetValue(_skill) : null;
        if (aimField != null) aimField.SetValue(_skill, false);
        var circleField = typeof(WizardFireBoltAttack).GetField("_circle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        Camera main = Camera.main;
        var camGo = new GameObject("CircleAbsorbTestCam");
        var cam = camGo.AddComponent<Camera>();
        if (main != null)
        {
            cam.depth = main.depth + 60f;
            cam.cullingMask = main.cullingMask;
            cam.clearFlags = main.clearFlags;
            cam.backgroundColor = main.backgroundColor;
            var src = main.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            var dst = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam);
            if (src != null && dst != null) { dst.renderPostProcessing = src.renderPostProcessing; dst.volumeLayerMask = src.volumeLayerMask; }
        }
        cam.fieldOfView = 55f;
        // アイコンの位置などが Camera.main で決まるので、確かめの間はこのカメラを主カメラにする
        string mainTagPrev = main != null ? main.tag : null;
        if (main != null) main.tag = "Untagged";
        camGo.tag = "MainCamera";
        Vector3 right = Vector3.Cross(Vector3.up, -wf).normalized;
        camGo.transform.position = stand + wf * 3.2f + Vector3.up * 2.1f + right * 0.9f;
        camGo.transform.rotation = Quaternion.LookRotation((wt.position + Vector3.up * 1.2f) - camGo.transform.position, Vector3.up);

        string dir = Application.dataPath + "/ClaudeTmp~/" + folder;
        System.IO.Directory.CreateDirectory(dir);
        float t0 = Time.unscaledTime, pressAt = -1f;
        int n = 0;
        while (Time.unscaledTime - t0 < 20f)
        {
            Vector3 to = wt.position - transform.position; to.y = 0f;
            if (pressAt < 0f && to.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(to.normalized);
            var circle = circleField != null ? circleField.GetValue(caster) as MagicCircleController : null;
            if (pressAt < 0f && circle != null && circle.IsVisible)
            {
                // 転移で離れていることがあるので、陣が出た瞬間に敵の前 standDist へ立ち直す
                // 敵の体ではなく魔法陣そのものを基準に立つ（呪文の部品は体と別の所にあることがある）
                Vector3 cpos = circle.CenterWorld;
                Vector3 f2 = transform.position - cpos; f2.y = 0f; if (f2.sqrMagnitude < 1e-4f) f2 = wf; f2.Normalize();
                Vector3 st2 = cpos + f2 * Mathf.Min(standDist, 2.2f); st2.y = transform.position.y;
                if (cc != null) cc.enabled = false;
                transform.SetPositionAndRotation(st2, Quaternion.LookRotation(-f2));
                if (cc != null) cc.enabled = true;
                Physics.SyncTransforms();
                // 横から: 主人公と魔法陣の真ん中を、横 4.5m・斜め後ろから
                Vector3 r2 = Vector3.Cross(Vector3.up, -f2).normalized;
                Vector3 mid = Vector3.Lerp(st2 + Vector3.up * 1.2f, cpos, 0.5f);
                camGo.transform.position = mid + r2 * 4.5f + f2 * 1.6f + Vector3.up * 0.9f;
                camGo.transform.rotation = Quaternion.LookRotation(mid - camGo.transform.position, Vector3.up);
            }
            if (pressAt < 0f && circle != null && circle.IsVisible && _skill.TryBeginCharge())
            {
                pressAt = Time.unscaledTime;
                Debug.Log("[CircleTest] 魔法陣が出たので押した");
            }
            if (pressAt >= 0f)
            {
                float e = Time.unscaledTime - pressAt;
                ScreenCapture.CaptureScreenshot(dir + "/a_" + (n++).ToString("0000") + "_" + Mathf.RoundToInt(e * 1000f).ToString("0000") + "ms.png");
                if (e > 3f) break;
            }
            yield return null;
        }
        if (main != null && mainTagPrev != null) main.tag = mainTagPrev;
        Destroy(camGo);
        if (aimField != null) aimField.SetValue(_skill, aimPrev);
        Debug.Log($"[CircleTest] 終わり: {n} 枚 press={(pressAt >= 0f)}");
    }

    /// <summary>
    /// 確かめ用（2026-11-05）: 名前に nameHint を含む敵の前 standDist に立ち、飛んでくる弾が pressDist まで来たらドレインホールを出して吸う。
    /// 横からのカメラで、押してから seconds 秒を毎コマ Assets/ClaudeTmp~/{folder} へ保存する。
    /// </summary>
    public void DebugProjectileAbsorbTest(string folder, string nameHint = "FireBall", float standDist = 7f, float pressDist = 3.5f, float seconds = 2.5f)
    {
        StartCoroutine(CoProjectileAbsorbTest(folder, nameHint, standDist, pressDist, seconds));
    }

    /// <summary>撮らずに、押してからの弾と口の位置を毎コマ記録してログに出す（撮ると 4 コマ/秒まで落ちて弾が口を飛び越すため。2026-11-15）。</summary>
    public static bool ProjTestNoCapture;
    public void DebugProjectileAbsorbTestNoCapture(string nameHint = "FireBall", float standDist = 7f, float pressDist = 3.5f, float seconds = 1.2f)
    {
        ProjTestNoCapture = true;
        StartCoroutine(CoProjectileAbsorbTest("nocap", nameHint, standDist, pressDist, seconds));
    }

    System.Collections.IEnumerator CoProjectileAbsorbTest(string folder, string nameHint, float standDist, float pressDist, float seconds)
    {
        WizardFireBoltAttack caster = null;
        foreach (var w in FindObjectsByType<WizardFireBoltAttack>(FindObjectsSortMode.None))
            if (w.name.Contains(nameHint)) { caster = w; break; }
        if (caster == null) { Debug.LogWarning("[ProjTest] 敵が見つからない"); yield break; }
        var rw = caster.GetComponentInParent<EnemySkillRewardOnDeath>();
        Transform wt = rw != null ? rw.transform : caster.transform;
        var aimField = typeof(PlayerDrainHoleSkill).GetField("aimWithCrosshair", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        object aimPrev = aimField != null ? aimField.GetValue(_skill) : null;
        if (aimField != null) aimField.SetValue(_skill, false);
        var cc = GetComponent<CharacterController>();
        Camera main = Camera.main;
        var camGo = new GameObject("ProjAbsorbTestCam");
        var cam = camGo.AddComponent<Camera>();
        if (main != null)
        {
            cam.depth = main.depth + 60f; cam.cullingMask = main.cullingMask; cam.clearFlags = main.clearFlags; cam.backgroundColor = main.backgroundColor;
            var src = main.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            var dst = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam);
            if (src != null && dst != null) { dst.renderPostProcessing = src.renderPostProcessing; dst.volumeLayerMask = src.volumeLayerMask; }
        }
        cam.fieldOfView = 50f;
        string mainTagPrev = main != null ? main.tag : null;
        if (main != null) main.tag = "Untagged";
        camGo.tag = "MainCamera";
        string dir = Application.dataPath + "/ClaudeTmp~/" + folder;
        System.IO.Directory.CreateDirectory(dir);
        float t0 = Time.unscaledTime, pressAt = -1f;
        int n = 0;
        while (Time.unscaledTime - t0 < 25f)
        {
            if (pressAt < 0f)
            {
                // 敵の前に立ち続ける（転移しても付いていく）
                Vector3 f2 = transform.position - wt.position; f2.y = 0f; if (f2.sqrMagnitude < 1e-4f) f2 = Vector3.back; f2.Normalize();
                Vector3 st = wt.position + f2 * standDist; st.y = transform.position.y;
                if ((transform.position - st).sqrMagnitude > 0.25f)
                {
                    if (cc != null) cc.enabled = false;
                    transform.SetPositionAndRotation(st, Quaternion.LookRotation(-f2));
                    if (cc != null) cc.enabled = true;
                    Physics.SyncTransforms();
                }
                else transform.rotation = Quaternion.LookRotation(-f2);
                Vector3 r2 = Vector3.Cross(Vector3.up, -f2).normalized;
                Vector3 mid = transform.position + Vector3.up * 1.3f - f2 * 1.8f;
                camGo.transform.position = mid + r2 * 4.2f + f2 * 1.2f + Vector3.up * 0.6f;
                camGo.transform.rotation = Quaternion.LookRotation(mid - camGo.transform.position, Vector3.up);
                foreach (var pr in FindObjectsByType<EnemyRangedProjectile>(FindObjectsSortMode.None))
                {
                    if (!pr.isActiveAndEnabled) continue;
                    if ((pr.transform.position - (transform.position + Vector3.up)).sqrMagnitude < pressDist * pressDist && _skill.TryBeginCharge())
                    {
                        pressAt = Time.unscaledTime;
                        Debug.Log("[ProjTest] 弾が来たので押した");
                        break;
                    }
                }
            }
            if (pressAt >= 0f)
            {
                float e = Time.unscaledTime - pressAt;
                if (!ProjTestNoCapture)
                    ScreenCapture.CaptureScreenshot(dir + "/p_" + (n++).ToString("0000") + "_" + Mathf.RoundToInt(e * 1000f).ToString("0000") + "ms.png");
                else
                {
                    n++;
                    var hp = GetComponent<Health>();
                    foreach (var pr in FindObjectsByType<EnemyRangedProjectile>(FindObjectsSortMode.None))
                    {
                        if (!pr.isActiveAndEnabled || (pr.transform.position - transform.position).sqrMagnitude > 36f) continue;
                        Debug.Log($"[ProjTest] {e:F2}s 弾={pr.transform.position - transform.position:F2} 窓={PlayerAbsorbState.IsAbsorbWindowActive()} 箱={(PlayerAbsorbState.HasAbsorbBox ? (PlayerAbsorbState.AbsorbBoxBounds.center - transform.position).ToString("F2") + " " + PlayerAbsorbState.OrientedCastBoxSize.ToString("F2") : "なし")} 口={_skill.IsNetActive} HP={(hp != null ? hp.CurrentHealth : -1f):F0}");
                        break;
                    }
                }
                if (e > seconds) break;
            }
            yield return null;
        }
        if (main != null && mainTagPrev != null) main.tag = mainTagPrev;
        Destroy(camGo);
        if (aimField != null) aimField.SetValue(_skill, aimPrev);
        Debug.Log($"[ProjTest] 終わり: {n} 枚 press={(pressAt >= 0f)}");
        ProjTestNoCapture = false;
    }

    /// <summary>
    /// 確かめ用（2026-11-05）: 口を出し、0.15 秒後から「弾が口で粘っている」状態を作り続けて、
    /// 見た目の口（VisualMouthCenter）が押し出し方向の軸から横へどれだけぶれるかを測ってログに出す。
    /// </summary>
    public void DebugSwayProbe(float seconds = 1.0f)
    {
        StartCoroutine(CoSwayProbe(seconds));
    }

    System.Collections.IEnumerator CoSwayProbe(float seconds)
    {
        var aimField = typeof(PlayerDrainHoleSkill).GetField("aimWithCrosshair", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        object aimPrev = aimField != null ? aimField.GetValue(_skill) : null;
        if (aimField != null) aimField.SetValue(_skill, false);
        var swallowField = typeof(EnemyRangedProjectile).GetField("s_lastVortexSwallowUnscaled", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (!_skill.TryBeginCharge()) { Debug.Log("[SwayProbe] 出せなかった"); yield break; }
        float t0 = Time.unscaledTime;
        float maxSide = 0f, sumSide = 0f, maxJump = 0f; int n = 0;
        Vector3 prev = Vector3.zero; bool hasPrev = false;
        while (Time.unscaledTime - t0 < seconds)
        {
            float e = Time.unscaledTime - t0;
            if (e > 0.15f && swallowField != null) swallowField.SetValue(null, Time.unscaledTime - 0.05f);
            if (e > 0.25f && _skill.IsNetActive && !_skill.IsCollapsing)
            {
                Vector3 m = _skill.VisualMouthCenter;
                Vector3 o = _skill.CurrentBoxCenter;   // 判定の箱の中心（押し出し方向の軸の上）
                Vector3 f = _skill.CastRotation * Vector3.forward;
                Vector3 d = m - o; d -= f * Vector3.Dot(d, f);
                float side = d.magnitude;
                maxSide = Mathf.Max(maxSide, side); sumSide += side; n++;
                if (hasPrev) maxJump = Mathf.Max(maxJump, (m - prev).magnitude);
                prev = m; hasPrev = true;
            }
            yield return null;
        }
        if (aimField != null) aimField.SetValue(_skill, aimPrev);
        Debug.Log($"[SwayProbe] calm={PlayerDrainHoleSkill.CalmMaw} 横ぶれ 最大={maxSide:0.000}m 平均={(n > 0 ? sumSide / n : 0f):0.000}m 1コマの最大移動={maxJump:0.000}m n={n}");
    }

    public void DebugBeamBiteTest(string folder, float biteDelay = 0.3f)
    {
        StartCoroutine(CoBeamBiteTest(folder, biteDelay));
    }

    System.Collections.IEnumerator CoBeamBiteTest(string folder, float biteDelay)
    {
        WizardFireBoltAttack watcher = null;
        float best = float.MaxValue;
        foreach (var w in FindObjectsByType<WizardFireBoltAttack>(FindObjectsSortMode.None))
        {
            float d = (w.transform.position - transform.position).sqrMagnitude;
            if (d < best) { best = d; watcher = w; }
        }
        if (watcher == null) { Debug.LogWarning("[SpellEater] 見張りが見つからない"); yield break; }
        Transform wt = watcher.transform;
        // 立つ所: 見張りから、開けた方（場の真ん中＝原点の方）へ 8m
        Vector3 wf = -wt.position; wf.y = 0f; if (wf.sqrMagnitude < 1e-4f) wf = wt.forward; wf.y = 0f; wf.Normalize();
        Vector3 stand = wt.position + wf * 8f; stand.y = transform.position.y;
        var cc = GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        transform.position = stand;
        if (cc != null) cc.enabled = true;
        Physics.SyncTransforms();
        var aimField = typeof(PlayerDrainHoleSkill).GetField("aimWithCrosshair", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        object aimPrev = aimField != null ? aimField.GetValue(_skill) : null;
        if (aimField != null) aimField.SetValue(_skill, false);   // 体の正面へ出す（カメラの向きに頼らない）

        // 横から見る確かめ用のカメラ（光線と主人公と見張りが一画面に入る）
        Camera main = Camera.main;
        var sideGo = new GameObject("SpellEaterBeamTestCam");
        var side = sideGo.AddComponent<Camera>();
        if (main != null)
        {
            side.depth = main.depth + 60f;
            side.cullingMask = main.cullingMask;
            side.clearFlags = main.clearFlags;
            side.backgroundColor = main.backgroundColor;
            var src = main.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            var dst = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(side);
            if (src != null && dst != null) { dst.renderPostProcessing = src.renderPostProcessing; dst.volumeLayerMask = src.volumeLayerMask; }
        }
        side.fieldOfView = 50f;
        Vector3 midW = Vector3.Lerp(stand, wt.position, 0.5f) + Vector3.up * 1.4f;
        Vector3 perpW = Vector3.Cross(Vector3.up, wf).normalized;
        sideGo.transform.position = midW + perpW * 5f + Vector3.up * 0.8f - wf * 1.5f;
        sideGo.transform.rotation = Quaternion.LookRotation(midW - sideGo.transform.position, Vector3.up);

        string dir = Application.dataPath + "/ClaudeTmp~/" + folder;
        System.IO.Directory.CreateDirectory(dir);
        Time.captureDeltaTime = 1f / 30f;
        int n = 0;
        float game = 0f, sinceBeam = -1f, sinceBite = -1f;
        while (game < 25f)
        {
            game += Time.captureDeltaTime;
            Vector3 to = wt.position - transform.position; to.y = 0f;
            if (to.sqrMagnitude > 1e-4f && sinceBite < 0f) transform.rotation = Quaternion.LookRotation(to.normalized);
            bool beamOn = watcher.IsSustainingBeam;
            if (beamOn && sinceBeam < 0f) sinceBeam = 0f;
            if (sinceBeam >= 0f) sinceBeam += Time.captureDeltaTime;
            if (sinceBeam >= biteDelay && sinceBite < 0f)
            {
                // 最初の一撃でのけぞっている間は出せないので、出せるまで毎コマ押し直す
                bool ok = _skill.TryBeginCharge();
                if (ok) { sinceBite = 0f; Debug.Log($"[SpellEater] ビームへ単押し（照射から {sinceBeam:0.00} 秒）"); }
            }
            if (sinceBite >= 0f) sinceBite += Time.captureDeltaTime;
            if (sinceBeam >= 0f && sinceBeam < 7f || game > 22f)
                ScreenCapture.CaptureScreenshot(dir + "/b_" + (n++).ToString("0000") + ".png");
            if (sinceBite > 3.5f) break;
            yield return null;
        }
        Time.captureDeltaTime = 0f;
        Destroy(sideGo);
        if (aimField != null) aimField.SetValue(_skill, aimPrev);
        Debug.Log($"[SpellEater] ビームの確かめ終わり: {n} 枚 beam={sinceBeam:0.00} bite={sinceBite:0.00}");
    }

    System.Collections.IEnumerator CoDebugRitual()
    {
        DrainHoleOrbPickup orb = null;
        foreach (var o in FindObjectsByType<DrainHoleOrbPickup>(FindObjectsSortMode.None)) { orb = o; break; }
        if (orb == null) { SpawnAcquireOrb(); yield return null; foreach (var o in FindObjectsByType<DrainHoleOrbPickup>(FindObjectsSortMode.None)) { orb = o; break; } }
        if (orb == null) yield break;
        Vector3 to = orb.transform.position - transform.position; to.y = 0f;
        Vector3 stand = orb.transform.position - to.normalized * 2f; stand.y = transform.position.y;
        var cc = GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        transform.SetPositionAndRotation(stand, Quaternion.LookRotation(to.normalized));
        if (cc != null) cc.enabled = true;
        Physics.SyncTransforms();
        float wait = 0f;
        while (!orb.TryExecute(transform) && wait < 5f) { wait += Time.unscaledDeltaTime; yield return null; }
        string dir = Application.dataPath + "/ClaudeTmp~/spell_eater_capture/ritual";
        System.IO.Directory.CreateDirectory(dir);
        float t0 = Time.unscaledTime, next = 0f;
        int n = 0;
        while (Time.unscaledTime - t0 < 17f)
        {
            float e = Time.unscaledTime - t0;
            if (e >= next)
            {
                next += 0.25f;
                ScreenCapture.CaptureScreenshot(dir + "/r_" + (n++).ToString("000") + "_" + Mathf.RoundToInt(e * 1000f) + "ms.png");
            }
            yield return null;
        }
        Debug.Log($"[SpellEater] 取得演出を {n} 枚撮影 → {dir}");
    }

    // ── 外した: 空を噛む ──
    const float SnapSeconds = 0.09f, SnapHoldSeconds = 0.08f;
    float _snapT, _snapFrom;
    Vector3 _snapDir = Vector3.forward;
    bool _sawNetActive;
    void BeginSnap(Vector3 dir)
    {
        _snapDir = dir.sqrMagnitude > 1e-4f ? dir.normalized : transform.forward;
        _snapFrom = _waitT < 0.27f ? _waitT : 0.10f + Mathf.PingPong(_waitT - 0.27f, 0.17f);
        if (_snapFrom < 0.05f) { BeginRetract(); return; }   // まだ開いていない（出した直後に止めた）ならそのまま戻す
        _snapT = 0f;
        _state = State.Snap;
        if (IsActive) { s_lastRetractMouth = DrainMawAnim.LastMouth; s_lastRetractAt = Time.unscaledTime; }   // 空を噛む所（機嫌の演出の粒）
    }

    bool _retractAfterSnap;
    void BeginRetract()
    {
        _retractAfterSnap = _state == State.Snap;
        _state = State.Retract;
        _t = DrainMawAnim.tRetract0;
        if (IsActive) { s_lastRetractMouth = DrainMawAnim.LastMouth; s_lastRetractAt = Time.unscaledTime; }   // 空を噛んだ所（機嫌の演出）
    }

    static DrainMawConcept.Frame MakeFrame(Vector3 o, Vector3 f)
    {
        Vector3 r = Vector3.Cross(Vector3.up, f);
        if (r.sqrMagnitude < 1e-4f) r = Vector3.right;
        r.Normalize();
        return new DrainMawConcept.Frame { o = o, f = f, r = r, u = Vector3.Cross(f, r) };
    }

    void ClearBuilt()
    {
        if (_built != null) Destroy(_built);
        _built = null;
        if (_builtMagic != null) Destroy(_builtMagic);
        _builtMagic = null;
        foreach (var g in _external) if (g != null) Destroy(g);
        _external.Clear();
        // メッシュ・材質は 1 コマごとの使い捨て（DrainMawConcept.Temp）。前のコマの分を消す
        foreach (var o in DrainMawConcept.Temp) if (o != null) Destroy(o);
        DrainMawConcept.Temp.Clear();
    }

    void HideRenderers(GameObject go)
    {
        if (go == null) return;
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (r.forceRenderingOff) continue;
            r.forceRenderingOff = true;
            _hidden.Add(r);
        }
    }

    void RestoreHidden()
    {
        foreach (var r in _hidden) if (r != null) r.forceRenderingOff = false;
        _hidden.Clear();
        foreach (var b in _paused) if (b != null) b.enabled = true;
        _paused.Clear();
    }

    void PauseOldParts()
    {
        foreach (var b in GetComponentsInChildren<Behaviour>(true))
        {
            if (b == null || !b.enabled) continue;
            if (b is DrainHoleMouthVisual || b is DrainHoleInflowRibbons)
            {
                b.enabled = false;
                _paused.Add(b);
            }
        }
    }

    // ─────────────────────────────── 取得の球 → 眠っているつぼみ

    void SpawnAcquireOrb()
    {
        Vector3 fwd = transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 pos = transform.position + fwd * orbDistance + Vector3.up * 1.2f;
        if (Physics.Raycast(pos + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore))
            pos = hit.point + Vector3.up * 1.2f;
        foreach (var o in FindObjectsByType<DrainHoleOrbPickup>(FindObjectsSortMode.None))
            if (o != null && o.name == "DrainHoleOrbPickup_SpellEaterTest") Destroy(o.gameObject);
        var orb = DrainHoleOrbPickup.Spawn(pos, null, this);
        orb.name = "DrainHoleOrbPickup_SpellEaterTest";
        orb.Configure(DrainHoleOrbPickup.Settings.Default, null);
        _nextOrbScan = 0f;
    }

    void TickOrbs()
    {
        if (Time.unscaledTime >= _nextOrbScan)
        {
            _nextOrbScan = Time.unscaledTime + 0.5f;
            _orbs.Clear();
            _orbs.AddRange(FindObjectsByType<DrainHoleOrbPickup>(FindObjectsSortMode.None));
        }
        if (budModel == null) return;
        // 2026-11-06: 球が消えた（取り終えた）のに、つぼみだけ宙に残っていた。持ち主のいないつぼみは片付ける
        if (_buds.Count > 0)
        {
            List<DrainHoleOrbPickup> dead = null;
            foreach (var kv in _buds)
                if (kv.Key == null || kv.Key.IsGrantedNow)
                {
                    if (kv.Value != null) Destroy(kv.Value.gameObject);
                    (dead ??= new List<DrainHoleOrbPickup>()).Add(kv.Key);
                }
            if (dead != null)
                foreach (var k in dead) { _buds.Remove(k); _budBaseSize.Remove(k); }
        }
        foreach (var orb in _orbs)
        {
            if (orb == null || orb.IsGrantedNow) continue;
            // 球が今見えているか（演出で隠されたら、つぼみも隠す）と、その大きさ
            bool any = false;
            Bounds b = default;
            foreach (var r in orb.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                if (!r.enabled || !r.gameObject.activeInHierarchy) { continue; }
                if (!r.forceRenderingOff) r.forceRenderingOff = true;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (!_buds.TryGetValue(orb, out Transform bud) || bud == null)
            {
                bud = Instantiate(budModel).transform;
                bud.name = "SpellEaterBud";
                foreach (var c in bud.GetComponentsInChildren<Collider>(true)) Destroy(c);
                _buds[orb] = bud;
            }
            bud.gameObject.SetActive(any);
            if (!any) continue;
            // 眠って呼吸する（ゆっくり膨らむ・少し揺れる）
            float tt = Time.unscaledTime;
            float breathe = 1f + 0.04f * Mathf.Sin(tt * 1.6f);
            // 大きさは、最初に見えた球の大きさを基準にした比（取得演出で球が手へ縮むと、つぼみも縮む）
            // 大きさは球の芯（Core）の今の大きさ ÷ 最初の大きさ。床の輪・粒は数えない
            float core = -1f;
            foreach (var r in orb.GetComponentsInChildren<Renderer>(true))
                if (r.name == "Core" && r.enabled && r.gameObject.activeInHierarchy) { core = r.bounds.size.y; b = r.bounds; break; }
            if (core <= 0f) core = Mathf.Max(0.01f, b.size.y);
            if (!_budBaseSize.TryGetValue(orb, out float baseSize)) { baseSize = core; _budBaseSize[orb] = core; }
            float h = Mathf.Max(0.1f, orb.BaseDiameter) * budScaleToOrb * Mathf.Clamp(core / baseSize, 0.15f, 1.5f);
            bud.position = b.center + Vector3.down * h * 0.45f + Vector3.up * 0.05f * Mathf.Sin(tt * 1.1f);
            bud.rotation = Quaternion.Euler(3f * Mathf.Sin(tt * 0.9f), tt * 8f, 3f * Mathf.Cos(tt * 0.7f));
            bud.localScale = Vector3.one * h * breathe;
        }
    }

    void RestoreOrbRenderers()
    {
        foreach (var orb in _orbs)
        {
            if (orb == null) continue;
            foreach (var r in orb.GetComponentsInChildren<Renderer>(true))
                r.forceRenderingOff = false;
        }
    }
}
