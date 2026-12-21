using System.Collections;
using UnityEngine;

/// <summary>
/// 火の弾。ウィザードの基本呪文。
///
/// 設計上の要点:
/// - 弾は必ず EnemyRangedProjectile 経由で撃つ。これで s_activeThreats に登録され、
///   プレイヤー側の「!」警告・ジャストドッジ成立判定・スキル強奪の対象になる。
///   自前で当たり判定を書くと、この報酬ループから外れてしまう。
/// - 詠唱は「遅く・1発・見間違えようがない」。速い連射はジャストドッジが安くなり、
///   スキルをタダで配る結果になるため避ける。
/// </summary>
[DisallowMultipleComponent]
public sealed class WizardFireBoltAttack : WizardAttackBase
{
    [Header("詠唱")]
    [Tooltip("Animator の Attack ステート長に合わせること（Attack02Start / speed 0.583 → 約1.14秒）。")]
    [SerializeField, Min(0.2f)] float chargeSeconds = 1.0f;
    [SerializeField, Min(0.02f)] float releaseDelaySeconds = 0.14f;
    [SerializeField] string attackTriggerName = "Attack";

    [Header("弾")]
    [Tooltip("飛んでいく弾の見た目。パーティクル系（FX_Fireball 等）を想定。")]
    [SerializeField] GameObject boltVisualPrefab;
    [Tooltip("ON: 外れて床に当たったとき・射程の端まで飛んだときも着弾として爆ぜる（火球）。OFF: 床はすり抜け、射程の端で黙って消える（矢など）。")]
    [SerializeField] bool explodeOnFloorAndRangeEnd;

    [Header("着弾の炎のドーム（プレイヤーの火球と同じ絵・10/16）")]
    [Tooltip("空でなければ、着弾した所に炎のドームを残す（見た目と音だけ。持続ダメージなし）。M_FireDome。")]
    [SerializeField] Material impactDomeMaterial;
    [SerializeField] GameObject impactDomeBurstPrefab;
    [SerializeField] AudioClip impactDomeLoopClip;
    [SerializeField] AudioClip impactDomeIgniteClip;
    [SerializeField, Min(0.1f)] float impactDomeSeconds = 0.9f;
    [SerializeField, Min(0.1f)] float impactDomeRadius = 0.85f;
    [SerializeField] Color impactDomeColor = new Color(1f, 0.55f, 0.18f);
    [Tooltip("詠唱中の溜め球。拡大と色変更をかけるので、スケールの効く単純なメッシュを推奨。空なら boltVisualPrefab を流用。")]
    [SerializeField] GameObject chargeVisualPrefab;
    [SerializeField, Min(0.1f)] float projectileSpeed = 7.5f;
    [SerializeField, Min(0.2f)] float projectileLifetimeSeconds = 4.5f;
    [SerializeField, Min(0.1f)] float boltVisualScale = 0.65f;
    [SerializeField, Min(0.05f)] float boltHitRadius = 0.18f;
    [Tooltip("プレイヤーの体に当たる半径（溜め倍率を掛ける前）。見た目の芯の大きさに合わせる。0 なら上の判定球だけ。\n\n"
        + "火球は見た目（半径 約 1m）が判定球（0.375m）よりずっと大きく、体の横を通ると炎に包まれているのに当たらなかった。\n"
        + "壁・床には今までどおり小さい判定球で当たる（大きくすると着弾点の手前で床に触れて潰れる）。")]
    [SerializeField, Min(0f)] float boltBodyHitRadius;
    [Tooltip("判定球を弾の前へずらす距離（溜め倍率を掛ける前）。0 で原点。\n\n"
        + "氷槍の見た目は原点（根元）から前へ伸びるので、『見た目の長さ − 判定半径』にして穂先に判定を置く。")]
    [SerializeField, Min(0f)] float boltHitForwardOffset;
    [SerializeField, Min(0.5f)] float fallbackDamage = 5f;
    [Tooltip("プレイヤーの少し上を狙う。足元に吸い込まれるのを防ぐ。")]
    [SerializeField] float aimVerticalOffset = 0.35f;
    [Tooltip("ON: 弾が消えた理由（何に当たったか・飛距離・位置）を Console へ出す。調査用。\n\n"
        + "弾は実行時に AddComponent で作るので、弾側のチェックボックスを押しても効かない。ここから渡す。")]
    [SerializeField] bool logProjectileDespawn;
    [Header("溜め段階（プレイヤーの杖と同じ肥大化）")]
    [Tooltip("何段階まで溜めた状態で撃つか。0 で素撃ち、1 で『一段階溜まった』呪文。\n\n"
        + "<b>奪ったスキルの売り文句がここに乗っている。</b>プレイヤーが杖で押し続けて育てる"
        + "あの肥大化を、敵は最初からその段で撃ってくる ―― だから『溜め済みの1発を"
        + "タダで即撃てる』が成立する。ここが 0 だと、奪っても素撃ちを貰うだけになる。\n\n"
        + "倍率は PlayerStaffProjectileSpell の overchargeDamageMultiplier /"
        + " overchargeScaleMultiplier と揃えてある。手元で育てた火球と敵が撃つ火球で"
        + "大きさの意味が変わると、どちらの絵も信用されなくなる。")]
    [SerializeField, Min(0f)] float chargeStages;

    [Tooltip("1段階ぶんの与ダメージ倍率。杖側の overchargeDamageMultiplier と同値にすること。")]
    [SerializeField, Min(1f)] float stageDamageMultiplier = 2.2f;

    [Tooltip("1段階ぶんの大きさ倍率。弾の見た目・当たり判定・溜め球に同じ値が掛かる。\n"
        + "見た目だけ膨らませると『当たっていないのに当たった』が起きる。")]
    [SerializeField, Min(1f)] float stageScaleMultiplier = 1.7647f;

    [Header("狙いを固定するタイミング")]
    [Tooltip("詠唱のどこで狙いを確定するか（0〜1）。\n\n"
        + "<b>放つ瞬間まで追従させてはいけない。</b>最後まで向きを直し続ける敵の弾は、"
        + "どれだけ予兆を出しても原理的に避けられない ―― 避けた先へ弾が曲がってくるので、"
        + "プレイヤーには『当たる時は当たる』としか読めなくなる。\n\n"
        + "ここで止めた以降は、体の向き・予兆・実弾が全部その1点を指す。"
        + "残りの詠唱時間（既定なら約45%＋releaseDelaySeconds）が、そのまま回避の猶予になる。")]
    [SerializeField, Range(0f, 1f)] float aimLockNormalizedTime = 0.55f;

    [Tooltip("ON: 狙いを固定する瞬間に、相手の動きを読んで<b>先の位置</b>を狙う。\n\n"
        + "<b>これが無いと、固定した時点で完全に当たらなくなる。</b>"
        + " 固定から発射まで（約0.6秒）と、発射から着弾まで（弾速13なら10mで30.8秒）を"
        + "足すと約1.4秒 ―― 歩いているだけの相手でも 7m 先へ行っている。\n\n"
        + "読んだ先は予兆の輪がそのまま示すので、理不尽にはならない ――"
        + " 直進を続ければ当たり、輪を見て進路を変えれば避けられる。")]
    [SerializeField] bool leadTargetOnLock = true;

    [Tooltip("読む量の倍率。1 で『発射までの残り＋飛行時間』をそのまま読む。\n"
        + "0.7 くらいに下げると『少し手前を狙う』になり、歩くだけでも半分避けられる。")]
    [SerializeField, Range(0f, 1.5f)] float aimLeadStrength = 1f;

    [Tooltip("読んで置ける最大距離（m）。\n\n"
        + "遠距離で弾が遅いと飛行時間が伸び、読みが際限なく伸びて"
        + "輪が相手から遠く離れた場所に出る。見て分かる範囲に頭打ちする。")]
    [SerializeField, Min(0f)] float maxAimLeadDistance = 8f;

    [Tooltip("読みに使う相手の速度の上限（m/s）。\n\n"
        + "<b>回避ダッシュをそのまま読むと壊れる。</b>ダッシュ中の速度は歩行の何倍もあるのに"
        + "数フレームで終わるので、その瞬間に固定すると"
        + "『ダッシュし続けたらここ』という、誰も行かない場所を撃つ。\n\n"
        + "歩き〜走りの速度帯に抑えると、『そのまま進めば当たる』に収まる。")]
    [SerializeField, Min(0.5f)] float maxTargetSpeedForLead = 6f;

    [Tooltip("相手の現位置から、最大で何度までずらして狙ってよいか。\n\n"
        + "<b>近距離では読みの距離がそのまま大きな角度になる。</b>"
        + " 5m 先の相手を 7m 読めば 54° も向きが変わり、『いない方へ撃った』にしか見えない。\n\n"
        + "距離ではなく角度で切るのが要点 ―― 遠い相手はしっかり読め、"
        + "近い相手には向きを大きく外さない。")]
    [SerializeField, Range(0f, 90f)] float maxAimLeadAngleDegrees = 45f;

    [Tooltip("読んだ先へ狙いを移すのにかける秒数。\n\n"
        + "0 だと固定したフレームで狙いが瞬間移動し、体の向きも一瞬で振れるので"
        + "『急に明後日を向いた』に見える。少しかけると『先を読んで振った』になる。")]
    [SerializeField, Range(0f, 0.6f)] float aimLeadBlendSeconds = 0.25f;



    [Header("詠唱の溜め表示")]
    [SerializeField, Min(0.02f)] float chargeStartScale = 0.10f;
    [SerializeField, Min(0.02f)] float chargeEndScale = 0.42f;
    [SerializeField] Color chargeColor = new Color(1f, 0.45f, 0.12f, 0.9f);

    [Header("予兆")]
    [Tooltip("スライムキノコの突進と同じ予兆表示。空なら本体から自動取得。")]
    [SerializeField] EnemyCastTelegraph telegraph;
    [SerializeField] bool useTelegraph = true;

    [Header("照準線（ガーディアン風）")]
    [Tooltip("ON: 溜め中に目から標的へ赤い照準線と輪を出し、狙いが固定された瞬間に白く点滅させる。撃った瞬間は同じ線の上に太いビームが走る。")]
    [SerializeField] bool useLaserSight;
    [Tooltip("ビームの見た目（プレイヤーのレーザーと同じ SkillEffect_WatcherLaser を指す）。空なら線だけ出てビームは出ない。")]
    [SerializeField] FireLaserBeamSkillEffect beamLook;
    [SerializeField, Min(1f)] float beamMaxRange = 45f;
    [Tooltip("照準線と輪のマテリアル（長さ方向に均一な帯）。空ならビームの縁用マテリアルで代用する。")]
    [SerializeField] Material sightLineMaterial;

    [Header("照射（数秒出続けるビーム・2026-10-15）")]
    [Tooltip("0 より大きいと、弾ではなく光線をこの秒数だけ出し続ける（照準線とビームの見た目が要る）。\n" +
             "出ている間ずっと当たり判定があり、魔法壁はバンバン削れて割れる。割れたら光線はその先へ伸びる。")]
    [SerializeField, Min(0f)] float sustainBeamSeconds;
    [Tooltip("照射中、プレイヤーに当たっている間のダメージ間隔（秒）。")]
    [SerializeField, Min(0.05f)] float sustainTickSeconds = 0.2f;
    [Tooltip("1 回のダメージ（弾 1 発の威力に対する割合）。")]
    [SerializeField, Min(0f)] float sustainDamagePerTickRatio = 0.15f;
    [Tooltip("魔法壁を 1 削る間隔（秒）。0.12 なら耐久 8 の壁が約 1 秒で割れる。")]
    [SerializeField, Min(0.02f)] float sustainWallChipSeconds = 0.12f;
    [Tooltip("照射中に照準がプレイヤーを追う速さ（度/秒）。遅いほど走って逃げられる。0 なら撃った向きのまま。")]
    [SerializeField, Min(0f)] float sustainTurnDegreesPerSecond = 14f;
    [Tooltip("当たった所に出す爆発の間隔（秒）と大きさ（laserImpactScale に掛ける）。")]
    [SerializeField, Min(0.05f)] float sustainImpactVfxSeconds = 0.22f;
    [SerializeField, Min(0.05f)] float sustainImpactVfxScale = 0.6f;
    [Tooltip("ドレインホールの口で光線を受けている間、1 秒あたりに入る魔力（2026-10-28）。\n" +
             "最初に口へ掛かった瞬間は普通の吸収（手応え・手に含む・魔力）。そのあとは照射が続く間、口で受け続けてこの量が入る。")]
    [SerializeField, Min(0f)] float sustainDrainManaPerSecond = 12f;
    [Tooltip("受け続けている間の魔力をまとめて入れる間隔（秒）。")]
    [SerializeField, Min(0.05f)] float sustainDrainManaChunkSeconds = 0.25f;

    /// <summary>照射中か（吸われても攻撃を畳まないかの判断に使う）。</summary>
    public bool IsSustainingBeam { get; private set; }
    Vector3 _lastBeamOrigin, _lastBeamMouth;

    [Header("レーザーの被弾エフェクト")]
    [Tooltip("壁・床に当たったとき（面の向きに合わせて出る）。空なら beamLook の impactPrefab。")]
    [SerializeField] GameObject laserImpactSurfacePrefab;
    [Tooltip("プレイヤーの体に当たったとき。空なら beamLook の impactPrefab。")]
    [SerializeField] GameObject laserImpactBodyPrefab;
    [SerializeField, Min(0.05f)] float laserImpactScale = 1f;
    [SerializeField, Min(0.1f)] float laserImpactBodyScale = 1.8f;
    [Tooltip("光線が届いてから、細り始めるまで残す秒数。")]
    [SerializeField, Min(0f)] float laserBeamHoldSeconds = 0.3f;
    [Tooltip("溜め球と弾の出る位置を、詠唱位置から狙う向きへこれだけ前に出す（m）。0 なら詠唱位置のまま。魔法陣（スタイルの forwardOffset）より前に置くと「魔法陣の前で溜めて撃つ」になる。")]
    [SerializeField, Min(0f)] float muzzleForwardOffset = 0f;
    [Tooltip("ON: レーザーが床でも止まって着弾する（既定の直線弾は床をすり抜ける）。")]
    [SerializeField] bool laserStopsOnFloor = true;

    LaserSightTelegraph _sight;
    WizardAttackContext _sightCtx;
    [Tooltip("ON: 予兆の地面マーカーと<b>同じ半径</b>で着弾の範囲ダメージを出す。\n\n"
        + "輪を描いておいて中に判定が無いのは、予兆が無いより悪い ――"
        + " プレイヤーはその輪を見て逃げ先を決めるので、輪と判定が違うと"
        + " 何が起きたのか読めなくなる。\n\n"
        + "直撃しなくても、弾が壁や地面で潰れた地点の近くにいれば浴びる。")]
    [SerializeField] bool impactAreaFromTelegraph = true;

    [Tooltip("直撃しなかった相手への威力倍率。1 で輪の中は全部同じ。")]
    [SerializeField, Range(0.1f, 1f)] float impactAreaDamageMultiplier = 1f;

    [Header("予兆どおりの着弾（2026-10-03）")]
    [Tooltip("ON: 弾は途中の体に当たらず、狙った点まで飛んで<b>予兆の輪の中だけ</b>に当たる。\n"
        + "撃った瞬間の輪をその場に残し（次の輪が動き出しても見える）、着弾で地面から氷を生やす。")]
    [SerializeField] bool landOnMarker;

    [Header("魔法陣")]
    [Tooltip("溜めている間、魔法を出す位置（MagicCastAnchor）に出す魔法陣。プレイヤーの同じ魔法と同じ見た目にする。空なら出さない。\n\n"
        + "溜めるほど回って明るくなり、撃った瞬間に強く光って消える。プレイヤーの方を向く。")]
    [SerializeField] MagicCircleStyle magicCircle;

    MagicCircleController _circle;

    [Header("詠唱中の魔法陣を吸う（2026-10-14）")]
    [Tooltip("ON: 溜めている間（1 発目を撃つまで）、手元の魔法陣をドレインホールで吸える。吸うと詠唱は潰れ、castStealSkill が手に入る。\n"
        + "吸えるものの印は魔法陣、のルールどおり。撃った後の弾を吸ったときとは別の技にできる（氷槍: 詠唱を吸う = 3 本、弾を吸う = 1 本）。")]
    [SerializeField] bool castCircleAbsorbable = true;
    [Tooltip("詠唱中の魔法陣を吸ったときに手に入る技。空なら、弾を吸ったときと同じ技。")]
    [SerializeField] PlayerSkillDefinition castStealSkill;
    [Tooltip("魔法陣を吸える距離の余裕（m）。ドレインホールの口の箱から、この距離まで魔法陣の中心が近づけば吸える。")]
    [SerializeField, Min(0f)] float castCatchRadius = 0.55f;
    [Tooltip("渦の口から先、この距離（m）まで魔法陣を吸い込む。渦の口の板だけだと、ウィザードにかなり近づかないと吸えない。")]
    [SerializeField, Min(0f)] float castPullReach = 4.0f;

    static PlayerDrainHoleSkill s_drainHole;
    static float s_nextDrainHoleLookup;

    /// <summary>詠唱中の魔法陣を吸ったときの攻撃 ID（弾の ID と分ける）。</summary>
    string CastStealAttackId => AttackId + "_Cast";

    [Tooltip("撃つこの秒数前に、魔法陣を一段強く光らせる（「今来る」の合図）。0 で出さない。")]
    [SerializeField, Min(0f)] float magicCircleWarnLeadSeconds = 0.25f;

    bool _circleWarned;
    [Tooltip("着弾で生やす氷の材質（空なら氷は生やさない）。")]
    [SerializeField] Material landingIceMaterial;
    [Tooltip("氷の広さ（予兆の輪の半径に対する倍率）。")]
    [SerializeField, Range(0.3f, 1.5f)] float landingIceRadiusScale = 1f;
    [SerializeField, Range(3, 24)] int landingIceSpikeCount = 11;
    [Tooltip("氷が立っている秒数（伸び切ってから砕けるまで）。")]
    [SerializeField, Min(0.1f)] float landingIceHoldSeconds = 0.9f;
    [SerializeField] AudioClip[] landingIceRiseClips;
    [SerializeField, Range(0f, 1f)] float landingIceRiseVolume = 0.8f;
    [SerializeField] AudioClip[] landingIceShatterClips;
    [SerializeField, Range(0f, 1f)] float landingIceShatterVolume = 0.45f;


    [Header("詠唱の音")]
    [Tooltip("詠唱開始と同時に鳴らし、発射で止める。chargeSeconds に近い長さのクリップを入れること。\n" +
             "溜め球と同じく詠唱位置に付くので、距離で減衰する。空なら無音。")]
    [SerializeField] AudioClip chargeClip;
    [SerializeField, Range(0f, 1f)] float chargeVolume = 0.7f;
    [Tooltip("この距離を超えると詠唱が聞こえない。予兆表示より少し広く取ると、\n" +
             "画面外の敵の詠唱に気づけるようになる。")]
    [SerializeField, Min(1f)] float chargeMaxDistance = 22f;

    [Tooltip("弾を放つ瞬間。詠唱音を断ち切る役なので、立ち上がりの速いクリップが向く。")]
    [SerializeField] AudioClip castClip;
    [SerializeField, Range(0f, 1f)] float castVolume = 0.9f;

    [Tooltip("詠唱が中断された時（怯み・死亡・見失い）。空なら無音。\n" +
             "「撃たれずに済んだ」ことを音で返すと、怯ませる価値が伝わる。")]
    [SerializeField] AudioClip fizzleClip;
    [SerializeField, Range(0f, 1f)] float fizzleVolume = 0.55f;

    [Header("弾の音")]
    [Tooltip("弾が飛んでいる間ずっと鳴らす。空なら無音。\n" +
             "複数の弾が重なると濁るので音量は控えめに。")]
    [SerializeField] AudioClip flightLoopClip;
    [SerializeField, Range(0f, 1f)] float flightLoopVolume = 0.22f;
    [Tooltip("壁など環境に当たって消える時。複数入れるとランダムで選ばれる。")]
    [SerializeField] AudioClip[] wallImpactClips;
    [Tooltip("プレイヤー・仲間に当たった時。複数入れるとランダムで選ばれる。")]
    [SerializeField] AudioClip[] hitImpactClips;
    [SerializeField, Range(0f, 1f)] float impactVolume = 0.85f;

    /// <summary>
    /// この詠唱で撃つ先。<see cref="aimLockNormalizedTime"/> を越えた時点で凍結する。
    /// 凍結後は体の向き・予兆・実弾が全部ここを参照するので、三者がズレようがない。
    /// </summary>
    Vector3 _aimPoint;
    bool _aimLocked;
    /// <summary>
    /// 相手の水平速度（m/s）。偏差射撃のために詠唱中だけ測る。
    ///
    /// 1フレームの差分をそのまま使うと、ノックバックや段差で跡が跳ねた瞬間に
    /// とんでもない先を狙うので、指数平均で均す。
    /// </summary>
    Vector3 _targetVelocity;
    Vector3 _lastTargetPosition;
    bool _hasLastTargetPosition;

    /// <summary>速度の平滑化の時定数（秒）。短すぎると手ブレを拾い、長すぎると方向転換に遅れる。</summary>
    const float TargetVelocitySmoothingSeconds = 0.12f;
    /// <summary>固定した瞬間の相手の位置（読みをかける前）。</summary>
    Vector3 _aimLeadFrom;
    /// <summary>読みをかけた先。ここへ向けて少しずつ振る。</summary>
    Vector3 _aimLeadTo;
    float _aimLeadElapsed;



    GameObject _chargeOrb;
    Renderer _chargeOrbRenderer;
    /// <summary>
    /// 溜め表示が自前で進行度を絵にする場合の受け口。非 null のとき、
    /// この攻撃はスケールも色も書かない ―― 二重に書くとプレハブ側の
    /// 多段アニメが毎フレーム球の式で潰される（アイススピアの氷槍形成など）。
    /// </summary>
    IChargeProgressVfx _chargeProgressVfx;    /// <summary>
    /// 溜め表示が<b>段階（融合）</b>を絵にできる場合の口。
    /// 氷槍は本数で溜まるので、「一段階溜まった状態」を進行度だけでは語れない ――
    /// 段階を渡さないと、出てくる弾は大槍なのに手元には細槍が1本浮くだけになる。
    /// </summary>
    IChargeStageVfx _chargeStageVfx;

    MaterialPropertyBlock _mpb;
    AudioSource _chargeAudio;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    [Header("撃ち下ろし")]
    [Tooltip("ON: 狙いの上下を潰さずに撃つ。宙に浮いた敵（見張り）用。\nOFF: 従来どおり水平に撃つ（地上のウィザード）。")]
    [SerializeField] bool aimIn3D;

    [Tooltip("ON: 弾の見た目の発光を底上げする（従来）。OFF: 見た目プレハブの光り方をそのまま使う（加算で作り込んだレーザー弾など）。")]
    [SerializeField] bool boostBoltEmission = true;

    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [Header("一斉射（氷槍）")]
    [Tooltip("1 回の詠唱で撃つ弾の数。2 以上なら小さい弾を少しずつずらして続けて撃つ（融合した大槍ではなくなる）。\n"
        + "詠唱中に浮かぶ槍の本数もこの数になる（IceSpearFormationVfx）。")]
    [SerializeField, Min(1)] int volleyCount = 1;
    [Tooltip("一斉射の弾と弾の間（秒）。")]
    [SerializeField, Min(0f)] float volleyIntervalSeconds = 0.12f;
    [Tooltip("一斉射の扇の開き（度・隣の弾との角度）。")]
    [SerializeField, Range(0f, 30f)] float volleySpreadDegrees = 6f;
    [Tooltip("ON: 一斉射を扇に開かず、予兆の輪の中へ平行に撃ち込む（輪の中心から左右へ volleyLateralSpacing ずつ）。\n"
        + "扇だと遠いほど外側の槍が輪の外へ出て、予兆どおりに飛ばない。")]
    [SerializeField] bool volleyIntoMarker = true;
    [Tooltip("輪の中で隣の槍との間隔（m）。外側の槍が輪の半径の 7 割を超えないように自動で詰める。")]
    [SerializeField, Min(0f)] float volleyLateralSpacing = 0.6f;
    [Tooltip("ON: 一斉射の 2 本目以降も、撃つ前にもう一度プレイヤーを狙い直す（1 本ごとに予兆の輪が付いてくる）。\n"
        + "OFF だと最初に決めた場所へ全部撃つので、初弾を避ければ全部避けられる（2026-10-03 自分）。")]
    [SerializeField] bool volleyReaimEachShot = true;
    [Tooltip("狙い直す 1 本ごとの間（volleyIntervalSeconds）のうち、追いかける割合。残りは輪を止めて見せる（避ける猶予）。")]
    [SerializeField, Range(0.1f, 0.95f)] float volleyReaimLockNormalized = 0.5f;
    [Tooltip("一斉射で狙う高さ（m・輪の地面から）。低いほど輪の中に刺さる。aimIn3D のときだけ効く。")]
    [SerializeField] float volleyAimHeight = 0.15f;
    [Tooltip("当たった相手に付ける冷えの段数（FrostStatus。2 段で凍結）。0 なら付けない。")]
    [SerializeField, Min(0)] int frostChillOnHit;
    /// <summary>ON: 名前に Fire が付いた弾（業火のウィザードの火球）は当たると火傷にする（2026-11-16）。</summary>
    public static bool FireBallBurns = true;

    [Tooltip("1 発のダメージに掛ける倍率。一斉射で 1 本を軽くするのに使う（杖の強さ × 溜め段階の上に掛かる）。")]
    [SerializeField, Range(0.05f, 2f)] float shotDamageMultiplier = 1f;

    [Tooltip("1 発の基本ダメージ（杖が Common のとき）。0 より大きいと、杖の力（weaponPower）と溜め段階の倍率は使わず、\n"
        + "『基本ダメージ × 杖のレア度の倍率（WeaponRarityRules.GetAttackMultiplierV2: 1.00〜1.35）× shotDamageMultiplier』で決まる。\n"
        + "0 なら従来どおり（敵の攻撃力 × 溜め段階）。")]
    [SerializeField, Min(0f)] float spellBaseDamage;

    /// <summary>今の詠唱の一斉射の印（同じ詠唱の弾は 1 回しか奪えない）。</summary>
    object _volleyToken;

    [Header("弧を描く軌道")]
    [Tooltip("ON: 槍が直線ではなく、1 本ごとにランダムな弧を描いて飛ぶ（氷槍用。プレイヤーの氷槍と同じ弧）。\n\n"
        + "<b>弧は必ず狙点（予兆の輪の中の着弾点）で元の照準線へ戻る。</b>横へ膨らむのは撃ち出しから"
        + "狙点までの間だけなので、予兆どおりに着弾する。火の弾は OFF のまま。")]
    [SerializeField] bool arcFlight;

    [Tooltip("弧の膨らみの大きさ。<b>狙点までの距離に対する比</b>で、1 本ごとにこの範囲から選ぶ。")]
    [SerializeField] Vector2 arcBulgeRatioRange = new Vector2(0.04f, 0.10f);

    [Tooltip("弧の膨らみの上限（m）。")]
    [SerializeField, Min(0f)] float arcMaxBulgeMeters = 1.6f;

    [Tooltip("膨らむ向きの縦成分。0 なら真横（左右）だけ。aimIn3D が OFF の詠唱では常に 0 として扱う。")]
    [SerializeField, Range(0f, 1f)] float arcVerticalRatio = 0.35f;

    [Tooltip("狙点がこれより近いと弧を描かず直進する（m）。")]
    [SerializeField, Min(0f)] float arcMinDistanceMeters = 3f;

    IceSpearFormationVfx _formationVfx;

    bool IsVolley => volleyCount > 1;

    /// <summary>
    /// 弾を放った瞬間（引数は飛ぶ向き）。撃ち手側が反動などの演出を合わせるための口。
    /// 詠唱が中断されたときは鳴らない。
    /// </summary>
    public event System.Action<Vector3> Fired;

    protected override float GetDistanceSelectionBias(float planarDistance) => planarDistance * 0.5f;

    public override IEnumerator Execute(WizardAttackContext ctx, Transform target)
    {
        if (ctx == null || target == null)
            yield break;

        // 撃てたか。中断で終わった時だけ不発音を鳴らすため、finally へ持ち越す。
        bool fired = false;
        _volleyToken = new object();

        _aimLocked = false;
        _aimPoint = target.position;
        // 前回の詠唱の速度を持ち越さない。前の詠唱で走っていた分を読んでしまう。
        _targetVelocity = Vector3.zero;
        _hasLastTargetPosition = false;

        try
        {
            TriggerCastAnimation(ctx);
            SpawnChargeOrb(ctx);
            BeginChargeAudio(ctx);
            BeginTelegraph(ctx);

            float elapsed = 0f;
            float charge = Mathf.Max(0.2f, chargeSeconds / Mathf.Max(0.1f, DungeonGen.FloorTraits.CastSpeedMul));   // 層の性質「早口」で速くなる（2026-11-14）
            while (elapsed < charge)
            {
                if (ctx.IsInterrupted || target == null)
                    yield break;

                // 詠唱中の魔法陣をドレインホールに吸われた。詠唱は畳まれる（WizardCombatAI が受け取る）。
                if (TryAbsorbCastCircle(ctx))
                    yield break;

                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / charge);
                float eased = u * u * (3f - 2f * u);
                float pulse = 1f + 0.08f * Mathf.Sin(Time.time * 14f);

                // このフレームから弾が出るまでの残り時間。偏差を読むのに使う。
                float untilRelease = Mathf.Max(0f, charge - elapsed) + Mathf.Max(0f, releaseDelaySeconds);
                TrackOrLockAim(ctx, target, u, untilRelease, Time.deltaTime);
                TickAimLead(Time.deltaTime);

                // 向くのは<b>狙点</b>であって、プレイヤーの現在地ではない。
                // 固定後も体だけ追い続けると「こっちを向いているのに逸れた」になる。
                ctx.FaceTarget(_aimPoint);
                UpdateChargeOrb(ctx, Mathf.Lerp(chargeStartScale, ResolveChargeEndScale(), eased) * pulse, u);
                TickTelegraph(u, _aimPoint);
                yield return null;
            }

            if (ctx.IsInterrupted || target == null)
                yield break;

            UpdateChargeOrb(ctx, ResolveChargeEndScale(), 1f);

            if (releaseDelaySeconds > 0f)
            {
                float wait = 0f;
                while (wait < releaseDelaySeconds)
                {
                    if (ctx.IsInterrupted || target == null)
                        yield break;
                    if (TryAbsorbCastCircle(ctx))
                        yield break;
                    wait += Time.deltaTime;
                    // 読みへの振りが残っていればここで終わらせる。
                    TickAimLead(Time.deltaTime);
                    // ここはもう狙いが決まっている区間。追従は一切しない ――
                    // 溜め球が満ちてから放つまでの猶予は、避ける側のものだ。
                    ctx.FaceTarget(_aimPoint);
                    TickTelegraph(1f, _aimPoint);
                    yield return null;
                }
            }

            if (ctx.IsInterrupted || target == null)
                yield break;

            // 照射モード: 弾ではなく、光線を数秒出し続ける。
            if (UsesSustainedBeam)
            {
                fired = true;
                IEnumerator beamRun = RunSustainedBeam(ctx, target);
                while (beamRun.MoveNext())
                    yield return beamRun.Current;
                yield break;
            }

            int shots = Mathf.Max(1, volleyCount);
            for (int shot = 0; shot < shots; shot++)
            {
                if (shot > 0)
                {
                    // 2 本目以降は 1 本ごとに狙い直す: 前半はプレイヤーを追い、後半は輪を止めて見せる。
                    bool reaim = IsVolley && volleyReaimEachShot;
                    float lockAt = volleyIntervalSeconds * volleyReaimLockNormalized;
                    float gap = 0f;
                    while (gap < volleyIntervalSeconds)
                    {
                        if (ctx.IsInterrupted || target == null)
                            yield break;
                        gap += Time.deltaTime;
                        if (reaim)
                        {
                            if (gap < lockAt)
                                _aimPoint = target.position;
                            TickTelegraph(Mathf.Clamp01(gap / Mathf.Max(0.01f, volleyIntervalSeconds)), _aimPoint);
                            OrientFormationTowardAim(ctx);
                        }
                        ctx.FaceTarget(_aimPoint);
                        yield return null;
                    }
                }

                if (IsVolley && volleyIntoMarker)
                    FireBolt(ctx, 0f, ResolveVolleyLateral(shot, shots), true);
                else
                    FireBolt(ctx, ResolveVolleyYaw(shot, shots));
                fired = true;

                // 撃った分だけ手元の槍を減らす（浮かんでいる本数＝これから来る本数）。
                if (_formationVfx != null && shot < shots - 1)
                    _formationVfx.SetFormationSpearCount(Mathf.Max(1, shots - shot - 1));
            }

            // 一斉射は、最後の槍が届くまで予兆の輪を残す。撃った瞬間に輪が消えると、
            // 飛んでくる 0.5 秒ほどのあいだ「どこに来るか」が見えなくなる（2026-10-03 自分「予兆どおりじゃない」）。
            if (landOnMarker)
            {
                // 着弾点の輪は弾ごとに地面へ残してある。手元の槍と動く輪はここで片付ける。
                ClearChargeOrb();
                EndTelegraph();
            }
            else if (IsVolley && volleyIntoMarker)
            {
                // 手元の槍はもう撃ち尽くしたので、浮かんでいる予告は先に消す（輪だけ残す）。
                ClearChargeOrb();
                float dist = Vector3.Distance(ctx.ResolveCastPosition(), _aimPoint);
                float flight = Mathf.Min(1.2f, dist / Mathf.Max(1f, projectileSpeed));
                float waited = 0f;
                while (waited < flight)
                {
                    if (ctx.IsInterrupted)
                        break;
                    waited += Time.deltaTime;
                    TickTelegraph(1f, _aimPoint);
                    yield return null;
                }
            }
        }
        finally
        {
            // 中断で抜けた場合だけ不発音。ClearChargeOrb より先に、詠唱位置を保ったまま鳴らす。
            if (!fired)
                PlayFizzle(ctx);

            ClearChargeOrb();
            EndTelegraph();
        }
    }

    /// <summary>
    /// 溜めている魔法陣がドレインホールの口に入ったら吸わせる。吸えたら true（呼ぶ側は詠唱を抜ける）。
    /// 奪取は PlayerSkillAbsorbSteal が、詠唱の中断は WizardCombatAI.OnPlayerAbsorbedMyAttack が受け持つ ――
    /// 弾を吸ったときと同じ道を通す（演出・ストック・敵の離脱まで同じになる）。
    /// </summary>
    bool TryAbsorbCastCircle(WizardAttackContext ctx)
    {
        if (!castCircleAbsorbable || _circle == null || ctx == null || ctx.Self == null)
            return false;

        PlayerDrainHoleSkill hole = ResolveDrainHole();
        if (hole == null || !hole.IsNetActive)
            return false;

        Vector3 center = ctx.ResolveCastPosition();
        Vector3 local = Quaternion.Inverse(hole.CastRotation) * (center - hole.CurrentBoxCenter);
        Vector3 half = hole.CurrentBoxSize * 0.5f;
        float r = castCatchRadius;
        // 横・縦は渦の口の大きさ。奥行きは「口の板」だけでなく、その先 castPullReach まで吸い込む（2026-10-16）。
        // 以前は口の板（厚さ 0.6m・プレイヤーから約 2.8m）の前後 0.55m だけだったので、
        // ウィザードに 2〜3.5m まで近づかないと魔法陣を吸えなかった。弾は飛んできて板を通るので吸えていた。
        if (Mathf.Abs(local.x) > half.x + r || Mathf.Abs(local.y) > half.y + r
            || local.z < -half.z - r || local.z > half.z + r + castPullReach)
            return false;
        // 壁越しには吸わない
        if (local.z > half.z + r)
        {
            Vector3 mouth = hole.CurrentBoxCenter;
            Vector3 d = center - mouth;
            bool prevBf = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            bool blocked = Physics.Raycast(mouth, d.normalized, out RaycastHit hit, d.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && !hit.transform.IsChildOf(ctx.Self.transform)
                && hit.collider.attachedRigidbody == null
                && CombatLineOfSightUtility.IsEnvironmentOccluder(hit.collider);
            Physics.queriesHitBackfaces = prevBf;
            if (blocked)
                return false;
        }

        return AbsorbCastCircleNow(ctx, hole);
    }

    /// <summary>
    /// 魔法陣を吸わせる（口の位置の判定は済ませた後）。スペルイーターがビームを這い上がって魔法陣を掴んだときは、
    /// 判定なしでここを直接呼ぶ（2026-11-05）。
    /// </summary>
    bool AbsorbCastCircleNow(WizardAttackContext ctx, PlayerDrainHoleSkill hole)
    {
        if (_circle == null || ctx == null || ctx.Self == null || hole == null)
            return false;
        EnemySkillRewardOnDeath reward = EnemySkillRewardOnDeath.FindOn(ctx.Self);
        if (reward == null)
            return false;

        // 詠唱を吸ったときの技を、この呪文の ID とは別の ID で登録する（空なら弾と同じ技）。
        PlayerSkillDefinition skill = castStealSkill;
        if (skill == null && !reward.TryResolveStolenSkill(AttackId, out skill))
            skill = null;
        if (skill == null)
            return false;
        reward.RegisterStealSkill(CastStealAttackId, skill);

        // 吸える時間（判定ウィンドウ）は弾を待つ短い窓なので、切れていたら開き直してから成立させる。
        if (!PlayerAbsorbState.IsAbsorbWindowActive())
        {
            PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
                AbsorbCastSource.DrainHole, hole.CurrentBoxCenter, hole.CastRotation, hole.CurrentBoxSize);
        }

        // 溜め球も、魔法陣と同じく止めの瞬間に粒になって口へ（2026-10-28 本人「全ての魔法に対応」）
        if (_chargeOrb != null)
        {
            Color orbColor = skill.chargedCast != null ? skill.chargedCast.chargeColor : Color.clear;
            hole.ShatterObjectIntoMouth(_chargeOrb, orbColor, AbsorbDissolveFx.ShatterPointCount / 2);
        }

        Debug.Log($"[WizardCast] 詠唱中の魔法陣を吸われた: {ctx.Self.name} → {skill.displayName}", this);
        PlayerAbsorbState.NotifyAbsorbSuccess(ctx.Self, CastStealAttackId, this, AbsorbKind.Circle);
        return true;
    }

    static PlayerDrainHoleSkill ResolveDrainHole()
    {
        if (s_drainHole != null && s_drainHole.isActiveAndEnabled)
            return s_drainHole;
        if (Time.unscaledTime < s_nextDrainHoleLookup)
            return null;
        s_nextDrainHoleLookup = Time.unscaledTime + 1f;
        s_drainHole = FindFirstObjectByType<PlayerDrainHoleSkill>();
        return s_drainHole;
    }

    public override void Cancel(WizardAttackContext ctx)
    {
        // 中断（吸収・怯みなど）は余韻なしですぐ消す。
        _circle?.EndCharge(true);

        ClearChargeOrb();
        EndTelegraph();
    }

    /// <summary>溜め段階ぶんの与ダメージ倍率。0 段なら 1 倍。</summary>
    float StageDamageGain => Mathf.LerpUnclamped(1f, stageDamageMultiplier, chargeStages);

    /// <summary>
    /// 溜め段階ぶんの大きさ倍率。弾の見た目・当たり判定・溜め球で<b>同じ値を使う</b>。
    /// どれか1つでも別の倍率にすると、「見えている大きさ＝当たる範囲＝痛さ」が崩れる。
    /// </summary>
    float StageScaleGain => Mathf.LerpUnclamped(1f, stageScaleMultiplier, chargeStages);

    /// <summary>溜めきった球の大きさ。段階ぶん膨らんだ状態が、そのまま出てくる弾の大きさになる。</summary>
    float ResolveChargeEndScale() => chargeEndScale * StageScaleGain;

    /// <summary>
    /// 狙点を更新するか、確定する。
    /// <see cref="aimLockNormalizedTime"/> を越えた最初のフレームで <see cref="_aimPoint"/> を凍結し、
    /// 以降は体の向き・予兆・実弾がすべてその1点を指す。
    ///
    /// 凍結したことをプレイヤーに告げる必要はない ―― 敵が首を振るのをやめるのがその合図だ。
    /// </summary>
    /// <summary>
    /// 狙点を更新するか、確定する。
    /// <see cref="aimLockNormalizedTime"/> を越えた最初のフレームで <see cref="_aimPoint"/> を凍結し、
    /// 以降は体の向き・予兆・実弾がすべてその1点を指す。
    ///
    /// <b>凍結する場所は「今相手がいる場所」ではない。</b>
    /// それだと固定から着弾までの約1.4秒ぶん、丸々後ろを撃つことになり、
    /// 歩いているだけの相手にも完全に当たらなくなる。
    /// 読んだ先を予兆の輪が示すので、回避の約束は守られる。
    /// </summary>
    /// <param name="secondsUntilRelease">このフレームから弾が出るまでの秒数。</param>
    void TrackOrLockAim(
        WizardAttackContext ctx, Transform target, float progress01, float secondsUntilRelease, float dt)
    {
        if (_aimLocked || target == null)
            return;

        Vector3 position = target.position;

        if (_hasLastTargetPosition && dt > 1e-4f)
        {
            Vector3 raw = (position - _lastTargetPosition) / dt;
            raw.y = 0f;
            float k = 1f - Mathf.Exp(-dt / TargetVelocitySmoothingSeconds);
            _targetVelocity = Vector3.Lerp(_targetVelocity, raw, k);
        }

        _lastTargetPosition = position;
        _hasLastTargetPosition = true;

        _aimPoint = position;

        if (progress01 < aimLockNormalizedTime)
            return;

        _aimLocked = true;
        _aimLeadFrom = position;
        _aimLeadTo = position + ResolveAimLead(ctx, position, secondsUntilRelease);
        _aimLeadElapsed = 0f;
        _aimPoint = _aimLeadFrom;
    }

    /// <summary>
    /// 凍結の瞬間にどれだけ先へ置くか。
    ///
    /// 読むのは<b>発射までの残り時間＋弾が届くまでの時間</b>の両方。
    /// 片方だけだと、遅い弾ほど当たらない差が残る。
    /// </summary>
    /// <summary>
    /// 凍結の瞬間にどれだけ先へ置くか。
    ///
    /// 読むのは<b>発射までの残り時間 ＋ 弾が届くまでの時間</b>の両方。
    /// 片方だけだと、遅い弾ほど当たらない差が残る。
    ///
    /// ただし制限が3つある。どれも「読みが不具合に見える境界」を押さえるためのもの:
    /// <list type="number">
    /// <item>速度の上限 ―― 回避ダッシュの瞬間速度を読むと、誰も行かない先を撃つ</item>
    /// <item>角度の上限 ―― 近距離では同じ読み距離が巨大な角度になる</item>
    /// <item>距離の上限 ―― 遠距離＋遅い弾で際限なく伸びる</item>
    /// </list>
    /// </summary>
    Vector3 ResolveAimLead(WizardAttackContext ctx, Vector3 targetPosition, float secondsUntilRelease)
    {
        if (!leadTargetOnLock || aimLeadStrength <= 0.001f)
            return Vector3.zero;

        Vector3 castPosition = ctx != null && ctx.Self != null
            ? ctx.ResolveCastPosition()
            : targetPosition;

        float flightSeconds = 0f;
        if (ctx != null && ctx.Self != null)
        {
            float distance = Vector3.Distance(castPosition, targetPosition);
            flightSeconds = distance / Mathf.Max(0.1f, projectileSpeed);
        }

        float seconds = (Mathf.Max(0f, secondsUntilRelease) + flightSeconds) * aimLeadStrength;

        // 回避ダッシュの瞬間速度をそのまま使わない。
        Vector3 velocity = Vector3.ClampMagnitude(_targetVelocity, maxTargetSpeedForLead);

        Vector3 lead = velocity * seconds;
        lead.y = 0f;
        lead = Vector3.ClampMagnitude(lead, maxAimLeadDistance);

        return ClampLeadAngle(castPosition, targetPosition, lead);
    }

    /// <summary>
    /// 読みのずらしを、撃ち手から見た<b>角度</b>で切る。
    ///
    /// 距離でだけ切っても近距離を抜けられない ―― 5m 先の相手を 7m 読めば
    /// 向きは 54° 変わる。そこまで行くと「先を読んだ」ではなく
    /// 「いない方へ撃った」にしか見えない。
    /// </summary>
    Vector3 ClampLeadAngle(Vector3 castPosition, Vector3 targetPosition, Vector3 lead)
    {
        if (maxAimLeadAngleDegrees >= 89.9f || lead.sqrMagnitude < 1e-6f)
            return lead;

        Vector3 toTarget = targetPosition - castPosition;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 1e-4f)
            return lead;

        Vector3 toLead = toTarget + lead;
        toLead.y = 0f;
        if (toLead.sqrMagnitude < 1e-4f)
            return lead;

        float angle = Vector3.Angle(toTarget, toLead);
        if (angle <= maxAimLeadAngleDegrees)
            return lead;

        // 上限角まで戻す。距離（読んだ先の遠さ）は保ったまま向きだけ寄せるので、
        // 「前へ置いている」という意図は残る。
        float sign = Vector3.Dot(Vector3.Cross(toTarget, toLead), Vector3.up) >= 0f ? 1f : -1f;
        Vector3 clampedDirection =
            Quaternion.AngleAxis(maxAimLeadAngleDegrees * sign, Vector3.up) * toTarget.normalized;

        return clampedDirection * toLead.magnitude - toTarget;
    }

    /// <summary>
    /// 読んだ先へ狙いを少しずつ移す。
    ///
    /// 固定したフレームで狙点を瞬間移動させると、体の向きも一瞬で振れる
    /// （AngularSpeed 720°/s なら 45° を 0.06 秒）ので、
    /// 見ている側には「急に明後日を向いた」としか読めない。
    /// 少しかけて振ると「先を読んで向きを変えた」になる。
    /// </summary>
    void TickAimLead(float dt)
    {
        if (!_aimLocked)
            return;

        if (aimLeadBlendSeconds <= 0.001f)
        {
            _aimPoint = _aimLeadTo;
            return;
        }

        _aimLeadElapsed += dt;
        float u = Mathf.Clamp01(_aimLeadElapsed / aimLeadBlendSeconds);
        _aimPoint = Vector3.Lerp(_aimLeadFrom, _aimLeadTo, u * u * (3f - 2f * u));
    }

    /// <summary>
    /// 着弾で巻き込む半径。<b>予兆の地面マーカーがそのまま判定になる。</b>
    /// 予兆を出していない・マーカーを切っている場合は 0（従来の単体命中）。
    /// </summary>
    float ResolveImpactAreaRadius()
    {
        if (!impactAreaFromTelegraph || !useTelegraph || telegraph == null)
            return 0f;

        return telegraph.ResolveFullGroundMarkerRadius();
    }



    void OnDisable()
    {
        ClearChargeOrb();
        EndTelegraph();
    }

    void BeginTelegraph(WizardAttackContext ctx)
    {
        BeginLaserSight(ctx);
        if (!useTelegraph)
            return;
        if (telegraph == null && ctx.Self != null)
            telegraph = ctx.Self.GetComponent<EnemyCastTelegraph>();
        telegraph?.BeginTelegraph();
    }

    void TickTelegraph(float progress01, Vector3 aimWorldPos)
    {
        TickLaserSight(progress01, aimWorldPos);
        if (!useTelegraph)
            return;
        telegraph?.TickTelegraph(progress01, aimWorldPos);
    }

    void EndTelegraph()
    {
        EndLaserSight();
        telegraph?.EndTelegraph();
    }

    void BeginLaserSight(WizardAttackContext ctx)
    {
        EndLaserSight();
        if (!useLaserSight || beamLook == null || ctx == null)
            return;
        LaserBeamVisual.Settings look = beamLook.VisualSettings;
        if (look == null)
            return;
        _sightCtx = ctx;
        _sight = LaserSightTelegraph.Create(sightLineMaterial != null ? sightLineMaterial : (look.rimMaterial != null ? look.rimMaterial : look.beamMaterial), look.flareMaterial);
    }

    void TickLaserSight(float progress01, Vector3 aimWorldPos)
    {
        if (_sight == null || _sightCtx == null)
            return;
        float lockAt = Mathf.Max(0.01f, aimLockNormalizedTime);
        float lockProgress = Mathf.Clamp01(progress01 / lockAt);
        float sinceLock = Mathf.Clamp01(Mathf.InverseLerp(lockAt, 1f, progress01));
        _sight.Tick(ResolveMuzzle(_sightCtx), aimWorldPos + Vector3.up * aimVerticalOffset, progress01, lockProgress, _aimLocked, sinceLock);
    }

    void EndLaserSight()
    {
        if (_sight != null)
            Destroy(_sight.gameObject);
        _sight = null;
        _sightCtx = null;
    }

    /// <summary>
    /// 弾の結末が決まった瞬間に、撃った所から結末の点まで太いビームを走らせる。
    /// 弾は超高速で見えないので、このビームが「撃たれた」の見た目になる。
    /// 撃った瞬間に決め打ちで出すと、渦に飲まれた弾にも「プレイヤーに当たった絵」が出てしまう（2026-10-05 自分の指摘）。
    /// 飲まれたときは渦の口までで止め、着弾の爆発は出さない。
    /// </summary>
    void SpawnResolvedBeam(Vector3 origin, Vector3 end, bool absorbed, Vector3 incomingDirection)
    {
        if (!useLaserSight || beamLook == null)
            return;
        LaserBeamVisual.Settings look = beamLook.VisualSettings;
        if (look == null)
            return;

        Vector3 dir = incomingDirection.sqrMagnitude > 1e-6f ? incomingDirection.normalized : (end - origin).normalized;
        if (absorbed)
        {
            // 渦に飲まれた: 渦の口までで止め、着弾の絵は出さない。
            LaserBeamVisual.Spawn(look, origin, end, true, -dir, null, true);
            return;
        }

        Transform selfRoot = ResolveSelfBody(_sightCtx != null ? _sightCtx.Self : null);

        // 1) 弾が Player の体に当たって終わったか。弾が消えた所のすぐ前後と周りに Player の判定があるかで見る。
        bool onBody = false;
        RaycastHit[] near = Physics.RaycastAll(end - dir * 1.5f, dir, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        for (int i = 0; i < near.Length && !onBody; i++)
            onBody = near[i].collider != null && IsPlayerCollider(near[i].collider);
        if (!onBody)
        {
            Collider[] overlaps = Physics.OverlapSphere(end, 0.6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            for (int i = 0; i < overlaps.Length && !onBody; i++)
                onBody = IsPlayerCollider(overlaps[i]);
        }

        // 2) 光線の終わりは、弾が消えた点ではなく、撃った所から光線の向きへなぞった<b>本物の床・壁</b>。
        //    弾の判定は太い球なので、消えた点は壁の手前になる。そこで止めると「壁の前で止まる」（2026-10-08 自分）。
        //    体に当たった弾でも光線は体を貫いて、奥の床・壁まで伸ばす。
        float range = Mathf.Max(5f, beamMaxRange);
        // 壁の裏側から撃っても止まるように（10/16）。
        //   ・ダンジョンの壁は片面のメッシュコライダーで、裏側からのレイは素通りしていた → 裏面にも当てる
        //   ・壁際に浮いたウォッチャーは銃口が壁の中に入る → 少し体の側から測り始める
        const float BackStep = 0.9f;
        Vector3 traceFrom = origin - dir * BackStep;
        bool prevBackfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        RaycastHit[] hits;
        try
        {
            hits = Physics.RaycastAll(traceFrom, dir, range + BackStep, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        }
        finally
        {
            Physics.queriesHitBackfaces = prevBackfaces;
        }
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        Vector3 beamEnd = origin + dir * range;
        Vector3 endNormal = -dir;
        bool endHit = false;
        Vector3 bodyPoint = end;
        bool bodyOnRay = false;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || (selfRoot != null && c.transform.IsChildOf(selfRoot)))
                continue;
            if (IsPlayerCollider(c))
            {
                if (onBody && !bodyOnRay)
                {
                    // 判定の箱は体より大きいので、箱の表面ではなく体の中ほどに出す。
                    bodyOnRay = true;
                    float toCenter = Vector3.Dot(c.bounds.center - hits[i].point, dir);
                    bodyPoint = hits[i].point + dir * Mathf.Clamp(toCenter * 0.6f, 0f, 0.8f);
                }
                continue;
            }
            if (c.isTrigger)
                continue;
            beamEnd = hits[i].point;
            endNormal = hits[i].normal.sqrMagnitude > 1e-6f ? hits[i].normal : -dir;
            endHit = true;
            break;
        }

        LaserBeamVisual.Spawn(look, origin, beamEnd, endHit, endNormal, onBody ? bodyPoint : (Vector3?)null, true, laserBeamHoldSeconds);

        if (onBody && laserImpactBodyPrefab != null)
        {
            GameObject bx = Instantiate(laserImpactBodyPrefab, bodyPoint - dir * 0.06f, Quaternion.LookRotation(-dir));
            bx.transform.localScale *= laserImpactScale * laserImpactBodyScale;
            Destroy(bx, 4f);
        }
        if (endHit && laserImpactSurfacePrefab != null)
        {
            // ファイアボールの着弾と同じ出し方（床は上向き、壁は壁の向き）。
            PrefabImpactVfx.SpawnOnSurface(laserImpactSurfacePrefab, beamEnd, endNormal, laserImpactScale, 3f);
        }
    }

    bool UsesSustainedBeam => sustainBeamSeconds > 0f && useLaserSight && beamLook != null && beamLook.VisualSettings != null;

    /// <summary>
    /// 数秒出続ける光線（2026-10-15 自分「敵が打ったビームは数秒出るように。その間攻撃判定は続く。魔法壁をバンバン割れるように」）。
    /// 毎フレーム、目から照準の向きへなぞって最初の壁・魔法壁で止める。プレイヤーの体は貫く（奥の壁まで届く）。
    /// 魔法壁は sustainWallChipSeconds ごとに 1 削る。割れたら次のフレームから光線はその先へ伸び、次の壁を削り始める。
    /// ドレインホールの口が光線に掛かれば吸える（弾を吸ったときと同じ技が手に入り、光線はそこで止まる）。
    /// </summary>
    IEnumerator RunSustainedBeam(WizardAttackContext ctx, Transform target)
    {
        LaserBeamVisual.Settings look = beamLook.VisualSettings;
        EndTelegraph();
        PulseMagicCircle(ctx);
        StopChargeAudio();

        Vector3 origin = ResolveMuzzle(ctx);
        if (castClip != null)
            CombatOneShotAudio.PlayAtPoint(castClip, origin, castVolume, 0.96f, 1.04f);

        Vector3 dir = (_aimPoint + Vector3.up * aimVerticalOffset) - origin;
        if (dir.sqrMagnitude < 1e-6f)
            dir = ctx.Self != null ? ctx.Self.forward : transform.forward;
        dir.Normalize();
        float range = Mathf.Max(5f, beamMaxRange);
        float duration = sustainBeamSeconds;
        Transform selfRoot = ResolveSelfBody(ctx.Self);

        SyncSustainedBeamPose(ctx, ctx.ResolveCastPosition(), dir);
        origin = ResolveMuzzle(ctx);
        LaserBeamVisual beam = LaserBeamVisual.Spawn(look, origin, origin + dir * range, true, -dir, null, true, duration);
        AudioSource loop = null;
        if (flightLoopClip != null)
        {
            loop = GameSfx.CreateEphemeral("WatcherBeamLoop", origin, GameSfxBus.Sfx, 1f, duration + 1f);
            loop.clip = flightLoopClip;
            loop.loop = true;
            loop.spatialBlend = 1f;
            loop.minDistance = 2f;
            loop.maxDistance = 30f;
            loop.rolloffMode = AudioRolloffMode.Linear;
            loop.volume = flightLoopVolume;
            loop.Play();
        }

        float tickDamage = Mathf.Max(1f, ResolveShotDamage(ctx) * sustainDamagePerTickRatio);
        float t = 0f, nextPlayerTick = 0f, nextWallChip = 0f, nextImpactVfx = 0f;
        bool drainedOnce = false;
        bool playerTicked = false;
        float drainMana = 0f, drainChunkTimer = 0f;
        Fired?.Invoke(dir);
        IsSustainingBeam = true;
        // スペルイーター（2026-11-05）: 単押しで噛みついたら、触手がビームを這い上がって照射元の魔法陣を掴み、陣ごと食べる。
        // 這い上がっている間、光線は噛んだ所で止まり、向きも止まる（照射の残り時間も進めない）。
        bool seLatched = false, seGrabbed = false, seEaten = false;
        Vector3 seBite = default;

        try
        {
            while (t < duration)
            {
                if (ctx.IsInterrupted || ctx.Self == null)
                    yield break;

                // 照射中も魔法陣は吸える（2026-10-29 本人「ウォッチャーのビームが出してる間に魔方陣を吸おうとしても吸えない」）。
                // 吸えたら照射は止まり（finally で光線を消す）、技を覚える。AI は AbsorbKind.Circle なので攻撃を畳む。
                // 光線を口で受けているより先に見る（口を魔法陣へ向ければ、光線を受けていても魔法陣を吸える）。
                if (seGrabbed)
                {
                    EatCircleBySpellEater(ctx, origin, seBite);
                    seEaten = true;
                    yield break;
                }
                if (!seLatched && TryAbsorbCastCircle(ctx))
                    yield break;

                float dt = Time.deltaTime;
                if (!seLatched)
                    t += dt;
                Vector3 castPos = ctx.ResolveCastPosition();

                // 照準はゆっくりプレイヤーを追う（なぎ払い）。走れば逃げられる速さに抑える。
                if (!seLatched && target != null && sustainTurnDegreesPerSecond > 0f)
                {
                    Vector3 want = (target.position + Vector3.up * aimVerticalOffset) - castPos;
                    if (want.sqrMagnitude > 1e-4f)
                        dir = Vector3.RotateTowards(dir, want.normalized, sustainTurnDegreesPerSecond * Mathf.Deg2Rad * dt, 0f).normalized;
                }

                // 光線・魔法陣・溜め球の向きを、いまの光線の向きに揃える（2026-10-15 自分「出るとこのエフェクトがずれてる。
                // 向きに応じて魔法陣も回転するべき」）。狙点を光線の先へ置き直せば、銃口も魔法陣も同じ向きを使う。
                SyncSustainedBeamPose(ctx, castPos, dir);
                origin = ResolveMuzzle(ctx);
                ctx.FaceTarget(origin + dir * 10f);

                TraceSustainedBeam(origin, dir, range, selfRoot,
                    out Vector3 end, out Vector3 normal, out bool hitSurface,
                    out Health playerHealth, out Vector3 playerPoint, out MagicWall wall);
                MagicImpactSignal.ReportSegment(origin, end, 0.3f, selfRoot);   // 3 層: スイッチの陣が光線で起きる（2026-10-18）

                if (seLatched)
                {
                    // 噛んだ所で光線を止めたまま（その先には届かない）。触手が登りきって魔法陣を掴むまで待つ
                    if (beam != null)
                        beam.SetEndpoints(origin, seBite, -dir);
                    if (loop != null)
                        loop.transform.position = origin;
                    yield return null;
                    continue;
                }

                // ドレインホールの口に掛かったら、光線は口で止まり、照射はそのまま続く（2026-10-28 本人
                // 「魔方陣以外のとこを吸って止まるのはおかしい。ビームはずっと出るようにして、それを吸う感じに」）。
                // 最初の 1 回だけ普通の吸収（手応え・手に含む・魔力）。そのあとは受けている間ずっと魔力が少しずつ入る。
                // 口より先（プレイヤーの体・壁）には届かないので、ダメージも壁削りも無い。
                // 単押しで口が閉じれば、光線はまた体まで届く ―― 受け続けたいなら押しっぱなし。
                if (TryFindDrainMouthOnBeam(ctx, origin, dir, Vector3.Distance(origin, end),
                        out PlayerDrainHoleSkill hole, out Vector3 mouth))
                {
                    _lastBeamOrigin = origin;
                    _lastBeamMouth = mouth;
                    if (SpellEaterVisual.AnyActive)
                    {
                        if (!drainedOnce)
                        {
                            drainedOnce = true;
                            NotifySustainedBeamAbsorbed(ctx, hole);
                            seLatched = true;
                            seBite = mouth;
                            Color climbColor = beamLook != null && beamLook.VisualSettings != null ? beamLook.VisualSettings.glowColor : new Color(1f, 0.4f, 0.2f);
                            WizardAttackContext cctx = ctx;
                            SpellEaterBeamClimb.Begin(mouth, () => cctx.Self != null ? ResolveMuzzle(cctx) : seBite, _circle, climbColor, () => seGrabbed = true);
                            Debug.Log($"[WizardBeam] スペルイーターがビームに噛みついた → 這い上がる: {ctx.Self.name}", this);
                        }
                        if (beam != null)
                            beam.SetEndpoints(origin, mouth, -dir);
                        yield return null;
                        continue;
                    }
                    if (!drainedOnce)
                    {
                        drainedOnce = true;
                        NotifySustainedBeamAbsorbed(ctx, hole);
                    }
                    else if (sustainDrainManaPerSecond > 0f)
                    {
                        drainMana += sustainDrainManaPerSecond * dt;
                        drainChunkTimer += dt;
                        if (drainChunkTimer >= sustainDrainManaChunkSeconds)
                        {
                            drainChunkTimer = 0f;
                            PlayerMana.Add(drainMana, PlayerMana.Reason.Absorb, mouth);
                            drainMana = 0f;
                        }
                    }
                    hole.FeedStream(mouth);

                    if (loop != null)
                        loop.transform.position = origin;
                    if (beam != null)
                        beam.SetEndpoints(origin, mouth, -dir);
                    yield return null;
                    continue;
                }

                if (beam != null)
                    beam.SetEndpoints(origin, end, normal);
                if (loop != null)
                    loop.transform.position = origin;

                if (playerHealth != null && !playerHealth.IsDead && t >= nextPlayerTick)
                {
                    nextPlayerTick = t + sustainTickSeconds;
                    // 最初の 1 回だけ普通の一撃（のけぞる）。2 回目からは継続ダメージ扱いでのけぞらせない（2026-10-29）。
                    // 毎回のけぞらせると、照射の間ずっと操作できず（PlayerHitReaction が 0.25 秒ごとによろけ直す）、
                    // 走って逃げることも、ドレインホールを開いて魔法陣を吸うこともできなかった
                    // （本人「ウォッチャーのビームが出してる間に魔方陣を吸おうとしても吸えない」）。
                    DamageHitContext hit = playerTicked
                        ? new DamageHitContext(playerPoint, false, -1, selfRoot, false, 0f, true)
                        : DamageHitContext.AtPoint(playerPoint, -1, selfRoot);
                    playerTicked = true;
                    playerHealth.TakeDamage(tickDamage, in hit);
                    if (laserImpactBodyPrefab != null)
                    {
                        GameObject bx = Instantiate(laserImpactBodyPrefab, playerPoint - dir * 0.06f, Quaternion.LookRotation(-dir));
                        bx.transform.localScale *= laserImpactScale * laserImpactBodyScale * 0.6f;
                        Destroy(bx, 2f);
                    }
                }

                if (wall != null && t >= nextWallChip)
                {
                    nextWallChip = t + sustainWallChipSeconds;
                    wall.ApplyOreHit(MagicWall.EnemyAttackChip, end, selfRoot);
                }

                if (hitSurface && laserImpactSurfacePrefab != null && t >= nextImpactVfx)
                {
                    nextImpactVfx = t + sustainImpactVfxSeconds;
                    PrefabImpactVfx.SpawnOnSurface(laserImpactSurfacePrefab, end, normal, laserImpactScale * sustainImpactVfxScale, 2f);
                }

                yield return null;
            }
        }
        finally
        {
            IsSustainingBeam = false;
            if (drainMana > 0.01f)
                PlayerMana.Add(drainMana, PlayerMana.Reason.Absorb, null);
            if (beam != null)
            {
                // 陣ごと食べたときは光線もその場で消す（粒になって口へ流れ込む絵に任せる）。ふつうはゆっくり消える
                if (seEaten) Destroy(beam.gameObject);
                else beam.EndHold();
            }
            if (loop != null)
                AudioFadeOutAndDestroy.Begin(loop, 0.2f);
        }
    }

    /// <summary>
    /// 照射中の向きを、銃口・魔法陣・溜め球にそろえる。狙点を光線の先へ置き直すので、
    /// 銃口（詠唱位置から狙点へ muzzleForwardOffset）と魔法陣の向きが、いまの光線の向きになる。
    /// 溜め球は銃口に置いたまま光らせ続ける（光線の根元の光）。
    /// </summary>
    void SyncSustainedBeamPose(WizardAttackContext ctx, Vector3 castPos, Vector3 dir)
    {
        _aimPoint = castPos + dir * 20f - Vector3.up * aimVerticalOffset;
        TickMagicCircle(ctx, 1f);
        if (_circle != null)
            _circle.Sustain(0.25f);
        if (_chargeOrb != null)
        {
            _chargeOrb.transform.position = ResolveMuzzle(ctx);
            if (dir.sqrMagnitude > 1e-6f)
                _chargeOrb.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        }
    }

    /// <summary>目から光線の向きへなぞる。最初の壁・魔法壁で止まる。プレイヤーの体は貫く（手前にいれば当たる）。</summary>
    /// <summary>
    /// 自分の体（敵 1 体の本体）。前は transform.root を使っていたが、ダンジョンで生成された敵は
    /// 部屋や層の入れ物の子なので、root が「ダンジョン全体」になり、同じ入れ物の魔法壁や床まで
    /// 自分の体として素通りしていた（2026-10-18 本人「生成される魔法壁をウォッチャーのビームが貫通する」）。
    /// </summary>
    Transform ResolveSelfBody(Transform self)
    {
        Transform from = self != null ? self : transform;
        Transform body = CombatRoot.EnemyBodyOrNull(from);
        return body != null ? body : from.root;
    }

    void TraceSustainedBeam(Vector3 origin, Vector3 dir, float range, Transform selfRoot,
        out Vector3 end, out Vector3 normal, out bool hitSurface,
        out Health playerHealth, out Vector3 playerPoint, out MagicWall wall)
    {
        end = origin + dir * range;
        normal = -dir;
        hitSurface = false;
        playerHealth = null;
        playerPoint = end;
        wall = null;

        // 壁の裏側から撃っても止まるように（10/16）。
        //   ・ダンジョンの壁は片面のメッシュコライダーで、裏側からのレイは素通りしていた → 裏面にも当てる
        //   ・壁際に浮いたウォッチャーは銃口が壁の中に入る → 少し体の側から測り始める
        const float BackStep = 0.9f;
        Vector3 traceFrom = origin - dir * BackStep;
        bool prevBackfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        RaycastHit[] hits;
        try
        {
            hits = Physics.RaycastAll(traceFrom, dir, range + BackStep, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        }
        finally
        {
            Physics.queriesHitBackfaces = prevBackfaces;
        }
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || (selfRoot != null && c.transform.IsChildOf(selfRoot)))
                continue;

            if (IsPlayerCollider(c))
            {
                if (playerHealth == null)
                {
                    playerHealth = c.GetComponentInParent<Health>();
                    playerPoint = hits[i].point;
                }
                continue;
            }

            MagicWall mw = c.GetComponentInParent<MagicWall>();
            if (mw != null)
            {
                if (!mw.IsSolid)
                    continue;
                wall = mw;
            }
            else if (c.isTrigger || !CombatLineOfSightUtility.IsEnvironmentOccluder(c))
                continue;

            // 銃口より手前（体と銃口の間）で壁に当たったら、光線は出ない（壁の向こうへは届かない）
            end = hits[i].distance <= BackStep ? origin : hits[i].point;
            normal = hits[i].normal.sqrMagnitude > 1e-6f ? hits[i].normal : -dir;
            if (Vector3.Dot(normal, dir) > 0f)
                normal = -normal; // 裏面に当たったときは法線が向こうを向いている
            hitSurface = true;
            return;
        }
    }

    /// <summary>
    /// スペルイーターの触手が照射元の魔法陣を掴んだ: 魔法陣を砕いて口へ流し込み、噛んだ所から照射元までの光線も粒にして吸わせ、
    /// 魔法陣を吸ったのと同じ扱いで技を奪う（AI は攻撃を畳む）。照射はここで終わる。
    /// </summary>
    void EatCircleBySpellEater(WizardAttackContext ctx, Vector3 origin, Vector3 bite)
    {
        PlayerDrainHoleSkill hole = ResolveDrainHole();
        if (hole == null)
            return;
        Color bc = beamLook != null && beamLook.VisualSettings != null ? beamLook.VisualSettings.glowColor : new Color(1f, 0.4f, 0.2f);
        if (AbsorbDissolveFx.ShatterOnAbsorb)
        {
            hole.PlayAbsorbDissolveFromPoints(AbsorbShapeSampler.Segment(origin, bite, 0.16f, 260), bc,
                AbsorbDissolveFx.ShatterHoldSeconds * 0.5f, AbsorbDissolveFx.ShatterStaggerSeconds);
            // 触手が掴んだ魔法陣を、形のまま口の前まで引きずってきてから砕く（2026-11-05 本人案）。運べなければ前のままその場で砕く
            if (_circle != null && _circle.IsVisible && hole.CarryCircleToMouth(_circle))
            {
            }
            else if (_circle != null && _circle.IsVisible)
            {
                Vector3[] pts = AbsorbShapeSampler.Circle(_circle.CenterWorld, _circle.NormalWorld, _circle.RadiusWorld, AbsorbDissolveFx.ShatterPointCount + 80);
                Color cc = _circle.StyleColor;
                _circle.ShatterHide();
                hole.PlayAbsorbDissolveFromPoints(pts, cc, AbsorbDissolveFx.ShatterHoldSeconds * 0.5f, AbsorbDissolveFx.ShatterStaggerSeconds);
            }
        }
        bool stole = castCircleAbsorbable && AbsorbCastCircleNow(ctx, hole);
        Debug.Log($"[WizardBeam] スペルイーターが魔法陣ごと食べた: {(ctx.Self != null ? ctx.Self.name : "?")} 技={(stole ? "奪った" : "なし")}", this);
    }

    /// <summary>ドレインホールの口（向きのある箱）が光線に掛かっているか。掛かっていれば口の位置（光線上の最初の点）を返す。</summary>
    bool TryFindDrainMouthOnBeam(WizardAttackContext ctx, Vector3 origin, Vector3 dir, float length,
        out PlayerDrainHoleSkill hole, out Vector3 mouth)
    {
        mouth = default;
        hole = ResolveDrainHole();
        if (hole == null || !hole.IsNetActive || hole.IsCollapsing || ctx == null || ctx.Self == null)
            return false;

        Quaternion inv = Quaternion.Inverse(hole.CastRotation);
        Vector3 half = hole.CurrentBoxSize * 0.5f + Vector3.one * 0.3f;
        bool inside = false;
        for (float d = 0f; d <= length; d += 0.3f)
        {
            Vector3 local = inv * (origin + dir * d - hole.CurrentBoxCenter);
            if (Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z)
            {
                inside = true;
                mouth = origin + dir * d;
                break;
            }
        }
        return inside;
    }

    /// <summary>照射を最初に口で受けた瞬間の吸収（普通の吸収と同じ入口を通す）。攻撃は畳まない（BeholderWatcherAI 側で見る）。</summary>
    void NotifySustainedBeamAbsorbed(WizardAttackContext ctx, PlayerDrainHoleSkill hole)
    {
        if (!PlayerAbsorbState.IsAbsorbWindowActive())
        {
            PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
                AbsorbCastSource.DrainHole, hole.CurrentBoxCenter, hole.CastRotation, hole.CurrentBoxSize);
        }

        Debug.Log($"[WizardBeam] 照射ビームを口で受け始めた: {ctx.Self.name}", this);
        PlayerAbsorbState.NotifyAbsorbSuccess(ctx.Self, AttackId, this, AbsorbKind.Beam);
        // 口に掛かった瞬間、口の手前の光線が細かい粒になって口へ吸い込まれる（2026-10-28 本人「全ての魔法に」）。光線そのものは出続ける
        if (AbsorbDissolveFx.ShatterOnAbsorb && hole != null && _lastBeamOrigin != _lastBeamMouth)
        {
            Vector3 from = Vector3.Distance(_lastBeamOrigin, _lastBeamMouth) > 5f
                ? _lastBeamMouth + (_lastBeamOrigin - _lastBeamMouth).normalized * 5f
                : _lastBeamOrigin;
            Color bc = beamLook != null && beamLook.VisualSettings != null ? beamLook.VisualSettings.glowColor : new Color(1f, 0.4f, 0.2f);
            hole.PlayAbsorbDissolveFromPoints(AbsorbShapeSampler.Segment(from, _lastBeamMouth, 0.14f, 220), bc,
                AbsorbDissolveFx.ShatterHoldSeconds, AbsorbDissolveFx.ShatterStaggerSeconds);
        }
    }

    static bool IsPlayerCollider(Collider c)
    {
        if (c == null)
            return false;
        Transform r = c.attachedRigidbody != null ? c.attachedRigidbody.transform.root : c.transform.root;
        return r.CompareTag("Player") || c.CompareTag("Player");
    }

    void TriggerCastAnimation(WizardAttackContext ctx)
    {
        Animator animator = ctx.Animator;
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        // 存在しないパラメータには書かない（他AIと同じ作法）
        int id = Animator.StringToHash(attackTriggerName);
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.nameHash == id)
            {
                animator.SetTrigger(id);
                return;
            }
        }
    }

    /// <summary>溜め始め。魔法を出す位置に魔法陣を出す（敵の魔法陣は照準の近くでも薄くしない）。</summary>
    void ShowMagicCircle(WizardAttackContext ctx)
    {
        if (magicCircle == null || ctx == null || ctx.Self == null)
            return;

        _circle = MagicCircleController.For(ctx.Self);
        _circle.FadeNearCrosshair = false;
        _circle.Show(magicCircle, null, null, charging: true, minVisibleSeconds: 0.3f);
        _circleWarned = false;
        TickMagicCircle(ctx, 0f);
    }

    /// <summary>魔法陣を、魔法を出す位置に置き、狙う先（プレイヤー）へ向ける。溜めの量で回転と明るさが上がる。</summary>
    void TickMagicCircle(WizardAttackContext ctx, float charge01)
    {
        if (_circle == null || ctx == null || ctx.Self == null)
            return;

        Vector3 from = ctx.ResolveCastPosition();
        Vector3 dir = (_aimPoint + Vector3.up * aimVerticalOffset) - from;
        if (dir.sqrMagnitude < 0.01f)
            dir = ctx.Self.forward;

        _circle.SetFixedPose(from, dir);
        _circle.SetCharge(charge01);

        // 撃つ直前の合図。溜めの残り＋放つまでの間が、合図の秒数を切ったら一度だけ。
        if (!_circleWarned && magicCircleWarnLeadSeconds > 0f && charge01 > 0f)
        {
            float remaining = (1f - charge01) * Mathf.Max(0.01f, chargeSeconds / Mathf.Max(0.1f, DungeonGen.FloorTraits.CastSpeedMul)) + Mathf.Max(0f, releaseDelaySeconds);
            if (remaining <= magicCircleWarnLeadSeconds)
            {
                _circleWarned = true;
                _circle.Warn(1f);
            }
        }
    }

    /// <summary>撃った瞬間に強く光らせる。一斉射は次の 1 発まで残し、1 発ごとに点滅させる。</summary>
    void PulseMagicCircle(WizardAttackContext ctx)
    {
        if (_circle == null)
            return;

        TickMagicCircle(ctx, 1f);
        _circle.Pulse(1f);
        _circle.Sustain(0.25f);
    }

    /// <summary>溜め球・弾・照準線の出る位置。muzzleForwardOffset が 0 なら詠唱位置のまま。</summary>
    Vector3 ResolveMuzzle(WizardAttackContext ctx)
    {
        Vector3 from = ctx.ResolveCastPosition();
        if (muzzleForwardOffset <= 0.001f)
            return from;
        Vector3 dir = (_aimPoint + Vector3.up * aimVerticalOffset) - from;
        if (dir.sqrMagnitude < 0.01f)
            dir = ctx.Self != null ? ctx.Self.forward : Vector3.forward;
        return from + dir.normalized * muzzleForwardOffset;
    }

    void SpawnChargeOrb(WizardAttackContext ctx)
    {
        // 先に前の溜め球を片付ける。ClearChargeOrb は魔法陣の溜めも終えるので、魔法陣を出すのは<b>その後</b>。
        // 逆にすると、出した直後に「溜め終わり」になり、最低表示の 0.3 秒で消えて、撃った瞬間にだけ出直す（2026-10-08 自分の指摘）。

        ClearChargeOrb();
        ShowMagicCircle(ctx);
        GameObject prefab = chargeVisualPrefab != null ? chargeVisualPrefab : boltVisualPrefab;
        if (prefab == null)
            return;

        _chargeOrb = Instantiate(prefab, ResolveMuzzle(ctx), Quaternion.identity, ctx.Self);
        _chargeOrb.name = "WizardFireBolt_Charge";
        _chargeProgressVfx = _chargeOrb.GetComponentInChildren<IChargeProgressVfx>(true);
        _chargeStageVfx = _chargeOrb.GetComponentInChildren<IChargeStageVfx>(true);
        // 段階は溜めの途中で変わらないので、生まれた時点で一度渡しておく。
        // 毎フレーム渡すと、融合の補間を VFX 側が組み直し続けることになる。
        _formationVfx = _chargeOrb.GetComponentInChildren<IceSpearFormationVfx>(true);
        if (IsVolley && _formationVfx != null)
        {
            // 一斉射は融合しない。段階の代わりに本数を見せる（詠唱の進みに合わせて増える）。
            _chargeStageVfx = null;
            _formationVfx.SetFormationSpearCount(1f);
        }
        else
            _chargeStageVfx?.OnChargeStages(chargeStages);

        // 進行度を自分で絵にするプレハブは原寸で置く。chargeStartScale は
        // 「球を膨らませる」ための値なので、掛けるとプレハブ本来の寸法が丸ごと縮む。
        if (_chargeProgressVfx == null)
        {
            _chargeOrb.transform.localScale = Vector3.one * chargeStartScale;
            _chargeOrbRenderer = _chargeOrb.GetComponentInChildren<Renderer>();
        }

        foreach (var col in _chargeOrb.GetComponentsInChildren<Collider>())
            col.enabled = false;
    }

    void UpdateChargeOrb(WizardAttackContext ctx, float scale, float t)
    {
        TickMagicCircle(ctx, t);

        if (_chargeOrb == null)
            return;

        _chargeOrb.transform.position = ResolveMuzzle(ctx);

        // 絵を自前で持つプレハブには向きと進行度だけ渡して手を引く。
        // 槍のように長い物は、向きがそのまま「どこへ飛ぶか」の予告になる。
        if (_chargeProgressVfx != null)
        {
            Vector3 forward = ctx.Self != null ? ctx.Self.forward : Vector3.forward;
            // 輪へ撃ち込む一斉射は、浮かんでいる槍の穂先も<b>輪の方へ</b>向ける。
            // 体の正面（水平）を向けたままだと、槍は斜め下の輪へ飛ぶのに予告は真っすぐ前を指し、
            // 「予兆どおりに飛ばない」に見える（2026-10-03 自分）。
            if (IsVolley && volleyIntoMarker && aimIn3D)
            {
                Vector3 toMarker = (_aimPoint + Vector3.up * volleyAimHeight) - _chargeOrb.transform.position;
                if (toMarker.sqrMagnitude > 1e-4f)
                    forward = toMarker;
            }
            if (forward.sqrMagnitude > 1e-6f)
                _chargeOrb.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);

            if (IsVolley && _formationVfx != null)
                _formationVfx.SetFormationSpearCount(1f + (volleyCount - 1) * Mathf.Clamp01(t * 1.15f));
            _chargeProgressVfx.OnChargeProgress(t);
            return;
        }

        _chargeOrb.transform.localScale = Vector3.one * scale;

        if (_chargeOrbRenderer == null)
            return;

        _mpb ??= new MaterialPropertyBlock();
        _chargeOrbRenderer.GetPropertyBlock(_mpb);
        Color c = chargeColor;
        Color emissive = c * Mathf.Lerp(1.2f, 4.5f, t);
        _mpb.SetColor(BaseColorId, c);
        _mpb.SetColor(ColorId, c);
        _mpb.SetColor(EmissionColorId, emissive);
        _chargeOrbRenderer.SetPropertyBlock(_mpb);
    }

    /// <summary>撃ち残りの浮かぶ槍を、いまの狙い（輪）へ向け直す。一斉射の狙い直し用。</summary>
    void OrientFormationTowardAim(WizardAttackContext ctx)
    {
        if (_chargeOrb == null || !(IsVolley && volleyIntoMarker && aimIn3D))
            return;
        _chargeOrb.transform.position = ResolveMuzzle(ctx);
        Vector3 toMarker = (_aimPoint + Vector3.up * volleyAimHeight) - _chargeOrb.transform.position;
        if (toMarker.sqrMagnitude > 1e-4f)
            _chargeOrb.transform.rotation = Quaternion.LookRotation(toMarker.normalized, Vector3.up);
    }

    void ClearChargeOrb()
    {
        // 撃った後は、魔法陣は閃光の余韻だけで消える（Pulse が短く打ち切る）。
        _circle?.EndCharge();

        StopChargeAudio();

        if (_chargeOrb != null)
            Destroy(_chargeOrb);
        _chargeOrb = null;
        _chargeOrbRenderer = null;
        _chargeProgressVfx = null;
        _chargeStageVfx = null;
        _formationVfx = null;
    }

    // ------------------------------------------------------------------
    // 音
    // ------------------------------------------------------------------

    /// <summary>
    /// 詠唱音を専用の子オブジェクトで鳴らす。
    ///
    /// 溜め球（_chargeOrb）に AudioSource を足すのではなく別に持つ理由:
    /// chargeVisualPrefab が未設定だと溜め球が生まれず、音まで一緒に消えてしまうため。
    /// 音は見た目の有無に関わらず鳴ってほしい。
    /// </summary>
    void BeginChargeAudio(WizardAttackContext ctx)
    {
        StopChargeAudio();

        if (chargeClip == null || ctx == null || ctx.Self == null)
            return;

        var go = new GameObject("WizardFireBolt_ChargeAudio");
        go.transform.SetParent(ctx.Self, false);
        go.transform.position = ctx.ResolveCastPosition();

        _chargeAudio = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(_chargeAudio);
        _chargeAudio.clip = chargeClip;
        _chargeAudio.volume = chargeVolume;
        _chargeAudio.loop = false;
        _chargeAudio.playOnAwake = false;
        _chargeAudio.spatialBlend = 1f; // 完全な 3D。どの敵が詠唱しているか方向で分かるように
        _chargeAudio.rolloffMode = AudioRolloffMode.Linear;
        _chargeAudio.minDistance = 1.5f;
        _chargeAudio.maxDistance = chargeMaxDistance;
        _chargeAudio.Play();
    }

    void StopChargeAudio()
    {
        if (_chargeAudio == null)
            return;

        Destroy(_chargeAudio.gameObject);
        _chargeAudio = null;
    }

    void PlayFizzle(WizardAttackContext ctx)
    {
        if (fizzleClip == null || ctx == null || ctx.Self == null)
            return;

        // 詠唱音が鳴っていた時だけ。そもそも詠唱に入る前に弾かれた場合は無音のまま。
        if (chargeClip != null && _chargeAudio == null)
            return;

        CombatOneShotAudio.PlayAtPoint(fizzleClip, ctx.ResolveCastPosition(), fizzleVolume, 0.95f, 1.05f);
    }

    /// <summary>1 発のダメージ。spellBaseDamage があれば杖のレア度だけで少し伸ばす（敵は強くなりすぎない）。</summary>
    float ResolveShotDamage(WizardAttackContext ctx)
    {
        if (spellBaseDamage > 0f)
        {
            ItemRarity rarity = ItemRarity.Common;
            EnemyEquipmentSync equipment = ctx != null && ctx.Self != null
                ? ctx.Self.GetComponentInParent<EnemyEquipmentSync>()
                : null;
            if (equipment != null && equipment.EquippedWeapon != null)
                rarity = equipment.EquippedWeaponRarity;
            return spellBaseDamage * WeaponRarityRules.GetAttackMultiplierV2(rarity) * shotDamageMultiplier;
        }

        return ctx.ResolveSpellDamage(fallbackDamage) * StageDamageGain * shotDamageMultiplier;
    }

    /// <summary>一斉射の n 発目の左右のずれ（度）。中央を挟んで左右対称に開く。</summary>
    float ResolveVolleyYaw(int shot, int shots)
    {
        if (shots <= 1 || volleySpreadDegrees <= 0f)
            return 0f;
        return (shot - (shots - 1) * 0.5f) * volleySpreadDegrees;
    }

    /// <summary>
    /// 輪に撃ち込む一斉射の n 発目の左右のずれ（m）。
    /// 外側の槍が輪の半径の 7 割を超えないように間隔を詰める ―― 輪の外で刺さると予兆が嘘になる。
    /// </summary>
    float ResolveVolleyLateral(int shot, int shots)
    {
        if (shots <= 1)
            return 0f;
        float half = (shots - 1) * 0.5f;
        float spacing = volleyLateralSpacing;
        float ring = (useTelegraph && telegraph != null) ? telegraph.ResolveFullGroundMarkerRadius() : 0f;
        if (ring > 0.01f)
            spacing = Mathf.Min(spacing, ring * 0.7f / half);
        return (shot - half) * spacing;
    }

    /// <summary>
    /// 槍1本ぶんのランダムな弧を決めて弾へ渡す。弧の決め方はプレイヤーの氷槍と共通（<see cref="BezierFlightPath"/>）。
    ///
    /// <b>狙点＝予兆の輪の中の着弾点で、弧は必ず照準線へ戻る。</b>
    /// 判定は穂先（根元から boltHitForwardOffset 先）にあるので、根元ではなく<b>穂先</b>が狙点に着くよう
    /// 終点を手前へ寄せる ―― 寄せないと、弧の終点で着弾判定が出るのが穂先の分だけ遅れる。
    /// </summary>
    void ApplyArcFlight(EnemyRangedProjectile projectile, Vector3 aimTarget)
    {
        if (!arcFlight || projectile == null)
            return;

        Vector3 start = projectile.transform.position;
        Vector3 target = aimTarget;

        // 水平に撃つ詠唱（aimIn3D が OFF）は、弾が水平にしか飛ばない。狙点の高さも発射点に揃え、縦の振れも付けない。
        if (!aimIn3D)
            target.y = start.y;

        float tipOffset = boltHitForwardOffset * StageScaleGain;

        if (!BezierFlightPath.TryBuildRandomArc(
                start, target, tipOffset,
                arcBulgeRatioRange, arcMaxBulgeMeters, aimIn3D ? arcVerticalRatio : 0f, arcMinDistanceMeters,
                out Vector3 control1, out Vector3 control2, out Vector3 end))
            return;

        projectile.SetBezierPath(control1, control2, end);
    }


    void FireBolt(WizardAttackContext ctx, float yawOffsetDegrees = 0f, float lateralOffset = 0f, bool intoMarker = false)
    {
        PulseMagicCircle(ctx);

        Vector3 origin = ResolveMuzzle(ctx);
        // 狙いは<b>凍結された点</b>。ここを target.position に戻すと、向きを止めているのに
        // 弾だけがプレイヤーを追って飛び、予兆を信じて避けた側が損をする。
        Vector3 aimTarget = _aimPoint + Vector3.up * aimVerticalOffset;
        // 予兆の床へ着弾する呪文（landOnMarker）は、1 発撃ちでも輪の床を狙う。
        // 胸の高さを狙ったまま着弾させると、床ではなく空中（胸の高さ）で弾ける。
        if (intoMarker || landOnMarker)
        {
            // 予兆の輪の中の決まった点を狙う。横は狙い線に直角、高さは輪の地面から volleyAimHeight。
            // 胸の高さを狙うと、外れた槍が輪のずっと奥に刺さって「予兆と違う」になる。
            Vector3 flat = _aimPoint - origin;
            flat.y = 0f;
            Vector3 right = flat.sqrMagnitude > 1e-6f
                ? Vector3.Cross(Vector3.up, flat.normalized)
                : ctx.Self.right;
            aimTarget = _aimPoint + right * lateralOffset + Vector3.up * volleyAimHeight;
        }
        Vector3 aim = aimTarget - origin;
        if (!aimIn3D)
            aim.y = 0f;
        if (aim.sqrMagnitude < 1e-6f)
            aim = ctx.Self.forward;
        aim.Normalize();
        if (Mathf.Abs(yawOffsetDegrees) > 0.001f)
            aim = Quaternion.AngleAxis(yawOffsetDegrees, Vector3.up) * aim;

        // 杖の weaponPower が Attack 経由で乗る。良い杖を持った個体ほど呪文が痛くなる。
        // その上に溜め段階ぶんの倍率が乗る ―― 一段階溜まった火球は、そのまま溜めたぶん痛い。
        float damage = ResolveShotDamage(ctx);

        var boltObject = new GameObject("WizardFireBolt");
        boltObject.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(aim, Vector3.up));

        // ランのロート直下に置く。敵本体が消えても弾が道連れにならないようにするため。
        Transform lootParent = DungeonRunLootRoot.Resolve(ctx.Self);
        if (lootParent != null)
            boltObject.transform.SetParent(lootParent, true);

        // 詠唱音を発射で断ち切る。溜めが解放された感じは、この切り替えの速さで決まる。
        StopChargeAudio();
        if (castClip != null)
            CombatOneShotAudio.PlayAtPoint(castClip, origin, castVolume, 0.96f, 1.04f);

        var projectile = boltObject.AddComponent<EnemyRangedProjectile>();
        projectile.ConfigureVisualEmissionBoost(boostBoltEmission);
        if (boltVisualPrefab != null)
            projectile.ConfigureVisualPrefab(boltVisualPrefab, boltVisualScale * StageScaleGain);
        projectile.ConfigureColliderRadius(boltHitRadius * StageScaleGain);
        projectile.ConfigureBodyContactRadius(boltBodyHitRadius * StageScaleGain);
        projectile.ConfigureColliderForwardOffset(boltHitForwardOffset * StageScaleGain);
        // 詠唱中に見せていた輪を、そのまま当たり判定にする。
        float areaRadius = ResolveImpactAreaRadius();
        float ringRadius = (useTelegraph && telegraph != null) ? telegraph.ResolveFullGroundMarkerRadius() : 0f;
        if (landOnMarker && ringRadius > 0.01f)
        {
            // 輪 = 判定。直撃の判定は使わず、着弾点で輪の中だけに当てる。
            projectile.ConfigureAreaOfEffect(ringRadius, 1f);
            Vector3 ringCenter = _aimPoint;
            GameObject marker = telegraph.LeaveGroundMarker(ringCenter, projectileLifetimeSeconds + 0.5f);
            Material iceMat = landingIceMaterial;
            float iceRadius = ringRadius * landingIceRadiusScale;
            int spikes = landingIceSpikeCount;
            float hold = landingIceHoldSeconds;
            AudioClip[] rise = landingIceRiseClips;
            float riseVol = landingIceRiseVolume;
            AudioClip[] shatter = landingIceShatterClips;
            float shatterVol = landingIceShatterVolume;
            projectile.ConfigureLandAtPoint(aimTarget, ringCenter, marker, (point, center) =>
            {
                if (iceMat == null)
                    return;
                IceSpikeBurst.Spawn(center, iceRadius, iceMat, spikes, hold, rise, riseVol, shatter, shatterVol);
            });
        }
        else if (areaRadius > 0.01f)
            projectile.ConfigureAreaOfEffect(areaRadius, impactAreaDamageMultiplier);
        if (logProjectileDespawn)
            projectile.ConfigureDespawnLog(true);
        // 弾はコードから AddComponent で作るので、SerializeField の初期値は使えない。
        // 呪文側が持っている音を明示的に渡す。
        projectile.ConfigureAudio(
            flightLoopClip,
            wallImpactClips,
            hitImpactClips,
            flightLoopVolume,
            impactVolume);
        // 弾が到達する頃には詠唱も硬直も終わっている。ID を弾に持たせないとスキルを奪えない。
        projectile.ConfigureStealAttackId(AttackId);
        if (useLaserSight && beamLook != null)
        {
            Vector3 beamOrigin = origin;
            Vector3 beamDir = aim;
            projectile.ConfigureResolvedCallback((point, absorbed) => SpawnResolvedBeam(beamOrigin, point, absorbed, beamDir));
            projectile.ConfigureStopOnFloor(laserStopsOnFloor);
        }
        if (impactDomeMaterial != null && !(useLaserSight && beamLook != null))
        {
            float domeRadius = impactDomeRadius * StageScaleGain;
            projectile.ConfigureResolvedCallback((point, absorbed) =>
            {
                if (absorbed)
                    return;
                ChargeImpactPayoff.PlayImpact(point, 1, domeRadius, impactDomeColor, null);
                LingeringExplosion.SpawnVisualOnly(point, domeRadius, impactDomeSeconds, impactDomeBurstPrefab, 0.6f,
                    impactDomeColor, impactDomeMaterial, impactDomeLoopClip, impactDomeIgniteClip, 0.8f);
            });
        }
        if (explodeOnFloorAndRangeEnd)
        {
            // 外れた火の弾は床に当たって爆ぜる・射程の端でも爆ぜる（プレイヤーの火球と同じ）
            projectile.ConfigureStopOnFloor(true);
            projectile.ConfigureExplodeOnExpire(true);
        }
        if (frostChillOnHit > 0)
            projectile.ConfigureFrostChill(frostChillOnHit);
        // 火球に当たると火傷（2026-11-16 本人「炎に当たったら火傷状態に」）
        if (FireBallBurns && name.IndexOf("Fire", System.StringComparison.OrdinalIgnoreCase) >= 0)
            projectile.ConfigureAilment(PlayerStatusAilmentKind.Burn, 1);
        if (aimIn3D)
            projectile.LaunchDirect(ctx.Self, aim, damage, projectileSpeed, projectileLifetimeSeconds);
        else
            projectile.Launch(ctx.Self, aim, damage, projectileSpeed, projectileLifetimeSeconds);

        // 弧は Launch の後に渡す（速さと始点は Launch の値を使う）。
        ApplyArcFlight(projectile, aimTarget);

        Fired?.Invoke(aim);
    }
}
