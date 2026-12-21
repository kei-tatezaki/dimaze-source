using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// スライムキノコ用: 徘徊→プレイヤー接敵→近接攻撃。被弾では逃げず、接敵中に同種が近くで倒されたときだけ逃走する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-44)]
[RequireComponent(typeof(NavMeshAgent))]
public partial class GorotsukiCombatAI : MonoBehaviour, IEnemyAbsorbCancelReceiver, IEnemySwordPoiseSource
{
    enum State
    {
        Roam,
        Chase,
        Flee,
    }

    [Header("参照（空なら自動取得）")]
    [SerializeField] NavMeshAgent agent;
    [SerializeField] Health health;
    [SerializeField] Animator animator;
    [SerializeField] EnemyVisionSensor vision;
    [SerializeField] MeleeDamageHitbox meleeHitbox;
    [SerializeField] EnemyTelegraphedSpinCharge spinCharge;
    [Tooltip("中立/敵対ステータス。未設定なら常に敵対（従来挙動）。")]
    [SerializeField] EnemyStance stance;

    [Header("種別（同種死亡で逃走）")]
    [SerializeField] string speciesId = "slime_mushroom";
    [SerializeField, Min(0f)] float allyDeathFleeRadius = 10f;

    [Header("接敵・攻撃")]
    [SerializeField, Min(0.5f)] float chaseSpeed = 2.4f;
    [Tooltip("この距離以内でのみ攻撃開始。ヒットボックス到達距離と揃える。")]
    [SerializeField, Min(0.5f)] float attackRange = 1.35f;
    [Tooltip("ON: 近接振りの代わりに予兆つき回転突進（EnemyTelegraphedSpinCharge）を使う。")]
    [SerializeField] bool useSpinChargeAttack = true;
    [SerializeField, Min(0.05f)] float attackCooldownSeconds = 2.8f;
    [SerializeField, Min(0.05f)] float attackHitDelaySeconds = 0.28f;
    [SerializeField, Min(0.05f)] float attackHitDurationSeconds = 0.35f;
    [SerializeField, Min(0.1f)] float attackLockSeconds = 0.7f;
    [Tooltip("攻撃アニメ再生速度。1未満でモーションが遅くなる（ヒット判定タイミングも追従）。")]
    [SerializeField, Range(0.25f, 1.5f)] float attackAnimationSpeed = 0.55f;
    [Tooltip("溜め中の向き直りの速さ（度/秒）。小さいほど横に回り込んで避けやすい。")]
    [SerializeField, Min(0f)] float attackWindupTurnDegreesPerSecond = 720f;
    [Tooltip("判定が出てからの向き直りの速さ（度/秒）。0 で「振り始めたら向きは固定」。")]
    [SerializeField, Min(0f)] float attackActiveTurnDegreesPerSecond = 720f;
    [SerializeField, Min(0.5f)] float disengageAfterUnseenSeconds = 3.5f;

    [Header("奪取（ドレインホールに飲ませる）")]
    [Tooltip("突進を出しているあいだ EnemySkillRewardOnDeath へ登録する攻撃 ID。\n\n"
        + "<b>空にすると渦がこの攻撃を飲まなくなる。</b>\n"
        + "PlayerAbsorbResolver は『奪えるスキルが無い攻撃は飲まない』"
        + "（剣の素振り除け）の判定を attackId が空かどうかだけで行っている。")]
    [SerializeField] string spinChargeAttackId = "SpinCharge";

    [Tooltip("近接の噛みつきを出しているあいだの攻撃 ID。\n\n"
        + "<b>既定は空＝奪えない。</b>密着の噛みつきはただの振りなので、"
        + "答えは回避であって渦ではない、という切り分け。\n"
        + "噛みつきも吸わせたいなら、ここに ID を入れて"
        + "Steal Skills（または Skill Reward）に対応を用意する。")]
    [SerializeField] string meleeAttackId = "";

    EnemySkillRewardOnDeath _skillReward;

    [Header("ヘドロ発射（渦に飲ませる唯一の攻撃）")]
    [Tooltip("ON: 顔の前で毒の塊を練り、山なりに放る攻撃を使う。\n\n"
        + "<b>この敵が持つ攻撃のうち、渦で飲めるのはこれだけ。</b>\n"
        + "噛みつきは ID が空、突進は魔力を持たないので、どちらも素通りする"
        + "（PlayerSkillDefinition.carriesMagic）。つまりこの技を切ると、"
        + "ゴロツキ戦でドレインホールは一切機能しなくなる。\n\n"
        + "<b>既定は OFF。</b>この AI は幽霊ゴロツキと共用なので、"
        + "既定を ON にすると触っていない敵まで新しい攻撃を撃ち始める。"
        + "使う個体のプレハブで明示的に入れること。")]
    [SerializeField] bool useSludgeShotAttack;

    [Tooltip("ON: <b>ヘドロ発射しか使わない。</b>突進・噛みつきを一切出さず、\n"
        + "射程（sludgeShotMinDistance〜sludgeShotMaxDistance）に留まって撃ち続ける。\n"
        + "近寄られたら下がって射程を作り直す（下がる先は sludgeShotMinDistance + backOffExtraMargin）。\n\n"
        + "<b>この敵が出す攻撃が全部『渦で飲める』になる。</b>最初の敵で奪うを覚えさせるための設定。\n"
        + "useSludgeShotAttack も ON にしておくこと（OFF だと何も撃たない）。\n\n"
        + "既定 OFF。ゴロツキ主は突進をつららで止める設計なので、Variant 側で OFF のまま上書きしておく。")]
    [SerializeField] bool sludgeOnly;

    [Tooltip("ヘドロ専用のとき、壁際で下がりきれなかったらこの距離（m）以上あれば射程の内側でも撃つ。\n"
        + "これより近いと撃たずに下がり続ける（自分の足元に落とさないため）。")]
    [SerializeField, Min(0f)] float sludgeOnlyCorneredMinDistance = 2f;

    [Tooltip("ヘドロを投げる最短距離（m）。突進の最小距離（既定 4.2）より少し外に置く。\n\n"
        + "内側に入れると、密着から下がっている最中にも投げ始めてしまい、"
        + "『間合いを取り直している』という後退の意味が消える。")]
    [SerializeField, Min(0f)] float sludgeShotMinDistance = 4.5f;

    [Tooltip("ヘドロを投げる最長距離（m）。突進の Commit Max（既定 9.5）に合わせておく。")]
    [SerializeField, Min(0.5f)] float sludgeShotMaxDistance = 9.5f;

    [Tooltip("ヘドロ発射のクールダウン（秒）。<b>共通の攻撃クールダウンとは別に持つ。</b>\n\n"
        + "共通のほう（Attack Cooldown Seconds）だけで回すと、"
        + "投げるほうが条件を満たしやすいので突進がほぼ出なくなる ――"
        + "この敵の主役の技が消える。長めの専用クールダウンで間引いて、"
        + "空いた時間を突進に返す。")]
    [SerializeField, Min(0.1f)] float sludgeShotCooldownSeconds = 6.5f;

    [Tooltip("練り上げにかける秒数。ここが『来る』と分かってから飛ぶまでの猶予。")]
    [SerializeField, Min(0.1f)] float sludgeChargeSeconds = 0.85f;

    [Tooltip("練り上がってから放るまでの間（秒）。0 だと溜まりきった瞬間に飛ぶので、"
        + "目が捉えたときにはもう遅い。")]
    [SerializeField, Min(0f)] float sludgeReleaseDelaySeconds = 0.12f;

    [Tooltip("落ちるまでの秒数。距離が変わっても一定（初速のほうが解かれる）。\n\n"
        + "<b>山の高さもここで決まる（頂点 ≒ 重力 × 秒数² ÷ 8）。</b>"
        + "1.0 秒で発射点から約 2.5m 上がるので、天井の低い部屋では"
        + "梁に当たって手前で消える。伸ばす前に部屋の高さを確かめること。")]
    [SerializeField, Range(0.3f, 3f)] float sludgeFlightSeconds = 1f;

    [Tooltip("弾にかかる重力（m/s²）。実際の重力（9.81）だと弧が緩すぎて、"
        + "遠くから投げると直線にしか見えない。誇張したほうが放物線として読める。")]
    [SerializeField, Range(4f, 60f)] float sludgeArcGravity = 20f;

    [Tooltip("狙点の高さ補正（m）。0 で足元。")]
    [SerializeField, Range(0f, 2f)] float sludgeAimVerticalOffset = 0.55f;

    [Header("着弾範囲と予兆")]
    [Tooltip("着弾点を中心にダメージが入る半径（m）。0 で単体命中。\n\n"
        + "山なりの弾は落下点が先に読めるので、単体命中だと"
        + "『落ちる直前に半歩ずれれば必ず避かる』になって読み合いにならない。"
        + "範囲があって初めて『どこへ退くか』の判断が生まれる。")]
    [SerializeField, Range(0f, 6f)] float sludgeAreaRadius = 2.2f;

    [Tooltip("範囲ヒットのダメージ倍率。")]
    [SerializeField, Range(0.1f, 2f)] float sludgeAreaDamageMultiplier = 1f;

    [Tooltip("ON: 落下地点に輪を出す。<b>輪の大きさは上の半径と必ず一致する。</b>\n\n"
        + "輪より当たる範囲が広ければ理不尽、狭ければ輪の中にいても当たらない ――"
        + "どちらも予兆が嘘になる。だから別々の値にはできないようにしてある。")]
    [SerializeField] bool sludgeShowLandingTelegraph = true;

    [Tooltip("狙いを固定する時点（溜めの何割か）。\n\n"
        + "<b>ここが技の読み合いそのもの。</b>"
        + "最後まで追従させると輪が足元から離れず、避ける手が存在しない攻撃になる。"
        + "早く固定するほど逃げる時間が長くなり、遅いほど厳しくなる。\n\n"
        + "固定した瞬間に輪の色が変わるので、『もう狙いは決まった＝動け』が読める。")]
    [SerializeField, Range(0.1f, 1f)] float sludgeAimLockAt01 = 0.5f;

    [Tooltip("狙いを追っている間の輪の色（まだ動く）。\n\n"
        + "<b>赤で揃えること。</b>ウィザードの詠唱（EnemyCastTelegraph）と見張りが赤なので、"
        + "ここだけ黄緑にすると『赤＝当たる場所』というルールが1体だけ破れる ――"
        + "プレイヤーは敵ごとに色を覚え直すことになる。\n"
        + "追従中と固定後の差は<b>色の濃さ</b>で付ける（色そのものは変えない）。")]
    [SerializeField] Color sludgeTelegraphTrackingColor = new(1f, 0.25f, 0.12f, 0.6f);

    [Tooltip("狙いが固定されたあとの輪の色（もう動かない）。濃い赤。")]
    [SerializeField] Color sludgeTelegraphLockedColor = new(1f, 0.12f, 0.08f, 0.95f);

    [Tooltip("範囲の下地（面）の濃さ。輪の色の透明度に掛かる。\n\n"
        + "0 にすると輪郭線だけになり、<b>当たる場所が面で見えなくなる</b>。"
        + "濃くしすぎると床の模様が読めなくなり、落下地点の塗り（貯まり具合）と"
        + "見分けが付かなくなる ―― 0.3〜0.5 の間。")]
    [SerializeField, Range(0f, 1f)] float sludgeTelegraphRangeTint = 0.4f;

    [Tooltip("ON: 自分から着弾点までの床に赤い帯（通り道）を敷く。\n\n"
        + "<b>弾は落ちる前にも当たる。</b>手前に立っていると飛んでいる塊に直接ぶつかるので、"
        + "落下点の輪だけだと『輪の外なのに当たった』が起きる ―― 予兆が嘘になる。\n"
        + "輪は<b>どこに落ちるか</b>、帯は<b>どこを通るか</b>を言う。")]
    [SerializeField] bool sludgeShowFlightLane = true;

    [Tooltip("帯の幅（m）。体格ぶん広がる。\n\n"
        + "弾の判定半径（既定 0.3）＋プレイヤーの身幅ぶんで足りる。"
        + "広げすぎると『通り道に立っていないのに避けさせられる』になり、"
        + "狭いと帯の外で当たる。")]
    [SerializeField, Min(0.1f)] float sludgeLaneWidth = 1f;

    [Tooltip("塊を出す位置を決める空オブジェクト。差してあれば下の高さ/前方は使わない。\n\n"
        + "<b>体の子に置くこと。</b>体格違い（ゴロツキ主など）はルートの Scale が違うだけなので、"
        + "子に置いた口は同じ比率のまま勝手に付いてくる ―― 個体ごとに数値を調整し直さなくて済む。")]
    [SerializeField] Transform sludgeMuzzleAnchor;

    [Tooltip("塊を出す高さ（m、足元から）。顔の位置に合わせる。<b>口オブジェクト未設定のときだけ</b>使う。")]
    [SerializeField, Min(0f)] float sludgeMuzzleHeight = 1.35f;

    [Tooltip("塊を体の前方へどれだけ離すか（m）。0 だと顔にめり込む。<b>口オブジェクト未設定のときだけ</b>使う。")]
    [SerializeField, Min(0f)] float sludgeMuzzleForward = 0.6f;

    [Tooltip("ヘドロ弾の寸法を体格に比例させるときの<b>基準ルートScale</b>。0 で比例なし（従来どおり）。\n\n"
        + "ここには『この下の数値を目で調整したときのルートScale』を入れる。以降、体格の違う個体では\n"
        + "　　倍率 ＝ ルートScale ÷ この値\n"
        + "が、玉の大きさ・当たり判定・着弾範囲・着弾演出に<b>まとめて</b>掛かる。\n\n"
        + "ルートScale をそのまま倍率にしないのは、基準が無いと『1.65 の体で決めた 0.5m』が\n"
        + "別の体格で何メートルになるべきか決められないため。\n\n"
        + "例: 通常ゴロツキ(1.65)で調整 → 1.65 を入れる → ゴロツキ主(3.8)では自動で約2.3倍。")]
    [SerializeField, Min(0f)] float sludgeBodyScaleReference;

    [Tooltip("練り始めと練り上がりの大きさ（m）。放たれる弾も後者の大きさになる。")]
    [SerializeField, Min(0.01f)] float sludgeStartScale = 0.12f;

    [SerializeField, Min(0.05f)] float sludgeEndScale = 0.5f;

    [Tooltip("弾の判定半径（m）。見た目より小さくしておくと理不尽が減る。")]
    [SerializeField, Range(0.05f, 1f)] float sludgeHitRadius = 0.3f;

    [Tooltip("攻撃力に対する倍率。遠距離から一方的に投げる技なので近接より軽くする。")]
    [SerializeField, Range(0.1f, 3f)] float sludgeDamageMultiplier = 0.75f;

    [Tooltip("攻撃力を引けなかったときのダメージ。")]
    [SerializeField, Min(1f)] float sludgeFallbackDamage = 10f;

    [Tooltip("ON: 命中したプレイヤーに毒を乗せる。刻みは"
        + "PlayerStatusAilmentController の既定を使うので、カタログ資産は要らない。")]
    [SerializeField] bool sludgeAppliesPoison = true;

    [SerializeField, Range(1, 3)] int sludgePoisonLevel = 1;

    [Tooltip("塊の見た目。未設定なら手続き生成の発光する球を使うので、空でも動く。")]
    [SerializeField] GameObject sludgeGlobVisualPrefab;

    [Tooltip("手続き生成のときの色。ヘドロなので彩度を落とした黄緑。")]
    [SerializeField] Color sludgeGlobColor = new(0.42f, 0.62f, 0.16f, 1f);

    [Tooltip("この攻撃の攻撃 ID。<b>空にすると渦が飲まなくなる。</b>\n"
        + "Steal Skills に同じ ID の行を用意すること。")]
    [SerializeField] string sludgeShotAttackId = "SludgeShot";

    [Tooltip("渦に飲まれた／吸収されたあと、次の攻撃までの立て直し（秒）。\n\n"
        + "0 だと飲んだ直後に撃ち直されるので、飲んでも何も得をしない。"
        + "『読み勝った』の報酬はダメージを消したことではなく、この空いた時間のほう。")]
    [UnityEngine.Serialization.FormerlySerializedAs("justDodgedGapSeconds")]
    [SerializeField, Min(0f)] float absorbedGapSeconds = 1.2f;

    [Tooltip("ON: 発射位置・狙点・弾が消えた理由を Console に出す。\n"
        + "「撃ったのに飛んでこない」ときは、まずこれを入れて"
        + "『発射されていない』のか『出た瞬間に地形で消えた』のかを切り分ける。")]
    [SerializeField] bool logSludgeShot;

    [Tooltip("<b>濡れた層。</b>溜め・発射・着弾の3箇所すべてに、下から敷く同じ音。\n\n"
        + "重い音（大槌・弓）は質量しか言わないので、単体だと石を投げているように聞こえる。"
        + "『べちゃっとしている』を言うのは、余韻が残る湿った音のほう。\n\n"
        + "<b>尾が長い素材を選ぶこと。</b>短い素材は何を重ねても『ぷつっ』と切れる ――"
        + "実測すると泥・水系の多くは余韻が 0.1 秒しかなく、"
        + "うがい系だけが 0.7 秒残る。ここが『べちゃー』かどうかを決めている。\n\n"
        + "3箇所で同じ音を使うのは、ひとつの物質として聞こえさせるため。"
        + "場面ごとに別の湿った音にすると、材質が毎回変わって嘘になる。")]
    [SerializeField] AudioClip sludgeWetLayerClip;

    [Tooltip("濡れた層のピッチ。<b>低くするほど生々しくなる。</b>"
        + " 元素材が人間の声由来でも、0.6 前後まで落とすと人には聞こえなくなる。")]
    [SerializeField, Range(0.3f, 1.2f)] float sludgeWetLayerPitch = 0.6f;

    [Tooltip("濡れた層の音量（溜め中）。")]
    [SerializeField, Range(0f, 1f)] float sludgeWetChargeVolume = 0.5f;

    [Tooltip("濡れた層の音量（発射時）。")]
    [SerializeField, Range(0f, 1f)] float sludgeWetFireVolume = 0.6f;

    [SerializeField] AudioClip sludgeChargeClip;
    [SerializeField, Range(0f, 1f)] float sludgeChargeVolume = 0.55f;

    [Tooltip("溜め音のピッチ。<b>1 より下げると重くなる。</b>\n\n"
        + "同じ素材でも 0.7 まで落とすと、低域が下へ伸びて尺も伸びる ――"
        + "『重い』と『べちゃっと粘る』を素材を替えずに同時に足せる、一番効く調整。")]
    [SerializeField, Range(0.4f, 1.5f)] float sludgeChargePitch = 0.72f;

    [Tooltip("ON: 素材の<b>終わり側</b>を溜めの尺に合わせて鳴らす。\n\n"
        + "頭から鳴らすと、山が溜めより後ろにある素材は"
        + "盛り上がる手前で毎回打ち切られる ―― 軽いまま、ぷつっと切れる原因。")]
    [SerializeField] bool sludgeChargeStartAtPeak = true;

    [Tooltip("溜め音を消すのにかける秒数。0 だと即座に切れて『ぷつっ』とクリックが出る。\n"
        + "溜め音は終わり際が一番大きいので、ここが一番目立つ。")]
    [SerializeField, Range(0f, 0.5f)] float sludgeChargeFadeOutSeconds = 0.12f;
    [SerializeField] AudioClip sludgeFireClip;

    [Tooltip("着弾音。<b>弾は実行時に組み立てるので、インスペクタの初期値を持てない。</b>"
        + "ここから渡さないと無音になる。複数入れるとランダムで選ばれ、"
        + "連続で落ちたときの機械的な聞こえが消える。")]
    [SerializeField] AudioClip[] sludgeImpactClips = System.Array.Empty<AudioClip>();

    [SerializeField, Range(0f, 1f)] float sludgeImpactVolume = 0.85f;

    [Tooltip("着弾音の下に敷く2枚目（濡れた層）。\n\n"
        + "重い衝撃音だけだと石が落ちたように聞こえ、濡れた音だけだと軽くなる。"
        + "上に質量、下に材質、と分けて重ねる。")]
    [SerializeField] AudioClip[] sludgeImpactLayerClips = System.Array.Empty<AudioClip>();

    [SerializeField, Range(0f, 1f)] float sludgeImpactLayerVolume = 0.45f;

    [Tooltip("着弾音のピッチ幅。<b>1 より下げるほど重く、長く、粘る。</b>"
        + " 泥の着弾は 0.6〜0.8 くらいまで落としてよい。")]
    [SerializeField] Vector2 sludgeImpactPitchRange = new(0.62f, 0.74f);

    [Tooltip("発射音のピッチ。下げると押し出しが重くなる。")]
    [SerializeField, Range(0.4f, 1.5f)] float sludgeFirePitch = 0.72f;
    [SerializeField, Range(0f, 1f)] float sludgeFireVolume = 0.8f;

    /// <summary>ヘドロ発射の専用クールダウン。共通の _nextAttackTime とは別に持つ。</summary>
    float _nextSludgeShotTime;

    /// <summary>練っている最中の塊。中断されたときに消し忘れると顔の前に残る。</summary>
    GameObject _sludgeGlob;

    /// <summary>塊のうねり担当。手続き生成のときだけ入る。</summary>
    SludgeGlobVfx _sludgeGlobVfx;

    /// <summary>練っている塊に掛けてある、体スケールの打ち消し係数。</summary>
    float _sludgeGlobInverseBodyScale = 1f;

    /// <summary>落下地点の輪。発射時に弾へ引き渡すので、そこで参照を手放す。</summary>
    EnemyExpandingRangeTelegraph _sludgeTelegraph;

    /// <summary>
    /// 予兆の貯まり具合（0〜1）。溜めの最初から着弾まで一度も巻き戻さずに進む。
    /// 発射時に弾（<see cref="ProjectileLandingMarker"/>）へ続きを渡すので、
    /// 輪の持ち主が変わっても数値は繋がる。
    /// </summary>
    float _sludgeTelegraphFill01;

    /// <summary>自分 → 着弾点の通り道。輪と同じく発射時に弾へ引き渡す。</summary>
    EnemyExpandingRangeTelegraph _sludgeLaneTelegraph;

    /// <summary>固定された狙点。溜めの途中で決まり、以降は動かない。</summary>
    Vector3 _sludgeAimPoint;

    /// <summary>溜め音。塊と一緒に消す。</summary>
    AudioSource _sludgeChargeAudio;

    /// <summary>溜め中の濡れた層。低い唸りの上に重ねる。</summary>
    AudioSource _sludgeWetAudio;

    [Header("間合い取り直し（突進が撃てない至近距離）")]
    [Tooltip("**この距離より近いと、下がらずに近接振りで応じる。**\n"
           + "0 にすると近接フォールバックが無くなり、密着では必ず下がるだけになる。\n"
           + "突進の最小距離（Commit Min Distance）より小さい値にすること。\n\n"
           + "狙い: 密着＝回避で捌く間合い、遠距離＝突進をドレインホールで受ける間合い、"
           + "と道具の役割を距離で分ける。近接フォールバックが無いと、"
           + "密着したプレイヤーに対して敵が後ずさりするだけの時間が生まれる。")]
    [SerializeField, Min(0f)] float closeRangeMeleeMaxDistance = 2.2f;
    [Tooltip("突進の最小距離より内側に入られたとき、この余裕ぶん多めに下がってから撃つ。\n\n"
             + "**実質これが「どれだけ下がるか」そのもの。** 後退は "
             + "commitMinDistance + この値 に届いた瞬間に終わるので、小さいと"
             + "「転がったのにまだ密着」になり、下がった意味が出ない。\n"
             + "commitMaxDistance を越えるほど大きくすると、下がりきってから"
             + "突進の射程外＝また詰め直しになるので、その内側に収めること。")]
    [SerializeField, Min(0f)] float backOffExtraMargin = 3f;
    [Tooltip("後退の移動速度。")]
    [SerializeField, Min(0.1f)] float backOffSpeed = 2.6f;
    [Tooltip("後退中の向き直りの速さ（度/秒）。プレイヤーを見たまま下がる。")]
    [SerializeField, Min(0f)] float backOffTurnDegreesPerSecond = 360f;
    [Tooltip("これだけ下がっても間合いが取れなければ、助走なしで突進する。壁際で永久に固まらないための保険。")]
    [SerializeField, Min(0.2f)] float maxBackOffSeconds = 2.2f;
    [SerializeField, Min(0.05f)] float backOffReplanInterval = 0.25f;
    [Tooltip("ON: 後退を**後ろ回転（SpinRoll）**で行う。\n\n"
             + "歩いて下がるだけだと、詰められた瞬間から間合いを取り戻すまでが遅く、"
             + "その間ずっと殴られ放題になる ―― 「弱い」の正体はここ。\n"
             + "転がって一気に離れることで、突進の助走とヘドロの射程を自分で作り直せる。\n\n"
             + "回転中は Animator の IsSpinCharging を立てるだけなので、"
             + "突進用のステート（Gorotsuki_SpinRoll）をそのまま借りる。新しいアニメは要らない。")]
    [SerializeField] bool useSpinBackOff = true;
    [Tooltip("後ろ回転で下がるときの速度。backOffSpeed より明確に速くすること。"
             + "同じだと「回っているのに遅い」＝ただの見た目替えになる。")]
    [SerializeField, Min(0.1f)] float backOffSpinSpeed = 6.5f;
    [Tooltip("後ろ回転中の加速度。低いと転がり始めがもたついて、結局殴られる。")]
    [SerializeField, Min(1f)] float backOffSpinAcceleration = 40f;

    [Header("一瞬だけ下がる（突進を持たない個体）")]
    // <b>下がり続ける後退は、追いかける側から見ると『追いつけない敵』になる。</b>
    // 突進を持つ個体の後退は助走を作るためのものなので、間合いが取れるまで下がってよい。
    // だが突進を持たない個体（通常ゴロツキ）の後退は間合いの作り直しでしかないので、
    // 同じ作りにすると、プレイヤーが詰めているあいだずっと下がり続けて一生届かない。
    // <b>一瞬で長めに引いて、そこで終わる</b>のが正しい ―― 引いたあとは立って迎える。
    [Tooltip("後ろ転がりの長さ（秒）。<b>これが『一瞬』の実体。</b>\n\n"
        + "伸ばすと下がり続ける敵に戻る。0.4〜0.7 くらい。")]
    [SerializeField, Min(0.1f)] float hopBackSeconds = 0.55f;

    [Tooltip("1回で引く距離（m）。<b>ヘドロの射程に一息で入る長さにする。</b>\n\n"
        + "短いとまだ密着のままで、下がった意味が出ない（また下がりたくなる）。")]
    [SerializeField, Min(0.5f)] float hopBackDistance = 5f;

    [Tooltip("後ろ転がりの速度（m/s）。距離 ÷ 秒数より速くすること ――"
        + "足りないと時間切れで途中で止まる。")]
    [SerializeField, Min(0.5f)] float hopBackSpeed = 9f;

    [Tooltip("次に下がれるまでの秒数。<b>0 にすると下がり続ける敵に戻る。</b>\n\n"
        + "この間は密着されても立って迎える（噛みつき／ヘドロで応じる）。")]
    [SerializeField, Min(0f)] float hopBackCooldownSeconds = 2.5f;

    [Tooltip("ON: <b>突進を持っていても、後退は『一瞬だけ引く』にする。</b>\n\n"
        + "突進を遠距離の通常攻撃として持たせる個体（通常ゴロツキ）向け。"
        + "OFF だとゴロツキ主と同じく『助走が取れるまで下がり続ける』になり、"
        + "詰めている側が一生追いつけない敵に戻る。\n\n"
        + "あわせて、噛みつきには遠く突進には近い距離（Close Range Melee Max〜Commit Min）では"
        + "棒立ちせず噛みつきの間合いまで詰めてくる。\n\n"
        + "既定 OFF（幽霊ゴロツキ・ゴロツキ主の挙動は変えない）。")]
    [SerializeField] bool spinChargeHopBackOff;

    /// <summary>後退を『一瞬だけ引く』で行うか。突進なし、または突進を通常攻撃として持つ個体。</summary>
    bool UseHopBackOff => !UsingSpinChargeAttack || spinChargeHopBackOff;

    [Tooltip("後ろ回転中に立てる Animator の Bool。空なら未使用（移動だけ速くなる）。")]
    [SerializeField] string animatorSpinBoolParam = "IsSpinCharging";
    [SerializeField] string attackTriggerName = "Attack";
    [Tooltip("ON: 攻撃アニメが実際に終わるまで移動を止め続ける。"
           + "秒数指定（attackLockSeconds）だけだとクリップ長や遷移設定とズレて、"
           + "歩きモーション無しで滑る。")]
    [SerializeField] bool waitForAttackAnimationEnd;
    [Tooltip("待つ対象の Animator ステート名。")]
    [SerializeField] string attackStateName = "Attack";
    [Tooltip("保険。これを超えたら諦めて動き出す（遷移が壊れていても固まらないように）。")]
    [SerializeField, Min(0.2f)] float maxAttackAnimationWaitSeconds = 3f;

    [Header("近接攻撃の予兆（ボディプレスと同じ）")]
    [Tooltip("ON: 溜めの間に足元へ予兆を出す。満タンと同時に判定が始まる。")]
    [SerializeField] bool showMeleeTelegraph;
    [Tooltip("ON: 予兆の形を meleeHitbox のコライダーから作る。**予兆と判定が絶対にズレない。**\n"
           + "OFF: 下の扇形の数値を使う（コライダーが箱でない敵向け）。")]
    [SerializeField] bool telegraphFromHitbox = true;
    [Tooltip("扇の半径。噛みつきが実際に届く距離に合わせること。")]
    [SerializeField, Min(0.3f)] float telegraphRadius = 2.85f;
    [SerializeField, Range(10f, 180f)] float telegraphHalfAngleDegrees = 55f;
    [SerializeField] Color telegraphOutlineColor = new(1f, 0.25f, 0.12f, 0.75f);
    [SerializeField] Color telegraphFillColor = new(0.92f, 0.1f, 0.06f, 0.58f);

    [Header("近接ヒットボックス（プレハブに無いとき自動生成する形）")]
    [Tooltip("噛みつきカプセルの半径。**ローカル単位**なのでルートスケール（スライムキノコは 1.9 倍）が掛かる。")]
    [SerializeField, Min(0.05f)] float meleeHitboxRadius = 0.34f;
    [Tooltip("噛みつきカプセルの奥行き（Z 方向の長さ）。ローカル単位。")]
    [SerializeField, Min(0.1f)] float meleeHitboxLength = 0.9f;
    [Tooltip("噛みつきカプセルの位置。ローカル単位。Z を伸ばすほど前で当たる。")]
    [SerializeField] Vector3 meleeHitboxLocalPosition = new Vector3(0f, 0.5f, 0.4f);

    [Header("命中演出")]
    [Tooltip("判定が出る瞬間に前方へ出すエフェクト。空なら何も出さない。")]
    [SerializeField] BiteFangsVfx attackVfxPrefab;
    [Tooltip("自分の前方どれだけの所に出すか。噛みつきが届く距離の中ほどが読みやすい。")]
    [SerializeField, Min(0f)] float attackVfxForward = 1.55f;
    [SerializeField, Min(0f)] float attackVfxHeight = 1.05f;
    [SerializeField, Min(0.05f)] float attackVfxScale = 1f;

    [Tooltip("噛みついた瞬間にカメラを揺らす。**実際にダメージが入ったときだけ**鳴らすので、空振りでは揺れない。")]
    [SerializeField] bool shakeCameraOnMeleeHit = true;
    [SerializeField, Range(0f, 0.6f)] float meleeHitShakeAmplitude = 0.16f;
    [SerializeField, Range(0f, 3f)] float meleeHitShakeRotationDegrees = 1.1f;
    [SerializeField, Range(0.05f, 1f)] float meleeHitShakeSeconds = 0.22f;
    [Tooltip("噛みついた方向へカメラを引く距離（m）。0 で無効。")]
    [SerializeField, Range(0f, 0.6f)] float meleeHitCameraKick = 0.14f;

    [Header("逃走")]
    [SerializeField, Min(0.1f)] float fleeSpeed = 2.2f;
    [SerializeField, Min(1f)] float fleeTargetDistance = 8f;
    [SerializeField, Min(0.05f)] float fleeReplanInterval = 0.4f;
    [SerializeField, Min(0.5f)] float safeDistanceToStopFlee = 12f;
    [SerializeField, Min(0f)] float calmAfterSafeSeconds = 2.5f;
    [SerializeField, Min(1f)] float maxFleeSeconds = 12f;
    [Tooltip("殻が剥がれたあとの逃げ足（2026-10-28 本人「鎧がなくなったらひたすらクネクネして逃げる」）。")]
    [SerializeField, Min(0.1f)] float shellGoneFleeSpeed = 3.1f;
    [Tooltip("殻が剥がれたあと、プレイヤーがこの距離（m）より遠ければ逃げるのをやめてその場でクネクネする。")]
    [SerializeField, Min(1f)] float shellGoneFleeStopDistance = 18f;

    [Header("徘徊")]
    [SerializeField] Transform roamCenter;
    [SerializeField, Min(1f)] float roamRadius = 4f;
    [SerializeField, Min(0.1f)] float roamWalkSpeed = 0.95f;
    [SerializeField, Min(0.15f)] float roamArriveDistance = 0.6f;
    [SerializeField] Vector2 roamIdleWaitSeconds = new Vector2(3.5f, 7f);
    [SerializeField, Min(0.1f)] float roamRepickIntervalSeconds = 0.75f;

    [Header("Animator")]
    [SerializeField] string animatorSpeedParam = "Speed";
    [SerializeField] string animatorMoveBoolParam = "Move";
    [SerializeField] string animatorRunBoolParam = "IsRunning";
    [SerializeField, Min(0f)] float animatorSpeedScale = 1f;
    [SerializeField, Min(0f)] float animatorSpeedSmoothing = 12f;

    [Header("対象")]
    [SerializeField] string playerTag = "Player";

    static readonly List<GorotsukiCombatAI> Active = new();

    State _state = State.Roam;
    GorotsukiShellPlates _plates;
    GorotsukiSlimeHop _hop;
    /// <summary>殻が剥がれた（もう戦わず、スライムのように跳ねて逃げる）。</summary>
    bool ShellGone => _plates != null && _plates.IsPeeled;
    Transform _threat;
    Transform _player;
    bool _engaged;
    float _lastSeenPlayerTime = float.NegativeInfinity;
    float _nextAttackTime;
    float _attackLockUntil;

    // ── 殻（GorotsukiShellGuard）から動かす口（2026-10-21） ──────────────
    float _shellHoldUntil;

    // 回転叩きつけ（GorotsukiSpinSlam、2026-10-21）
    GorotsukiSpinSlam _spinSlam;

    /// <summary>攻撃（噛みつき・突進・ヘドロ）の最中か。殻はこの間は閉じない。</summary>
    public bool IsAttackInProgress => _attackRoutine != null || (spinCharge != null && spinCharge.IsBusy) || (_spinSlam != null && _spinSlam.IsRunning);

    /// <summary>
    /// 剣で止まらない時間（2026-10-21）：突進の予告〜突進中、回転叩きつけの全体、ヘドロの溜め。
    /// 噛みつきは軽い技なので剣で止まる（殴るのが正解の場面を残す）。
    /// </summary>
    public bool IsSwordPoiseWindow
    {
        get
        {
            if (health != null && health.IsDead)
                return false;
            if (_spinSlam != null && _spinSlam.IsRunning)
                return true;
            if (spinCharge != null)
            {
                var ph = spinCharge.Phase;
                if (ph == EnemyTelegraphedSpinCharge.ChargePhase.Telegraph || ph == EnemyTelegraphedSpinCharge.ChargePhase.Dash)
                    return true;
            }
            return _sludgeCharging;
        }
    }

    bool _sludgeCharging;

    /// <summary>殻を閉じている間、その場で止まる（追わない・攻撃しない）。</summary>
    public void HoldForShell(float seconds)
    {
        _shellHoldUntil = Time.time + Mathf.Max(0f, seconds);
        StopAgent();
    }

    /// <summary>殻の止まりを解き、すぐ次の攻撃（突風突進なら魔法陣が出る）に移らせる。</summary>
    public void ReleaseShellHoldAndAttackSoon(float delaySeconds)
    {
        _shellHoldUntil = 0f;
        _nextAttackTime = Time.time + Mathf.Max(0f, delaySeconds);
    }
    float _fleeStartTime;
    float _safeSinceTime = float.NaN;
    float _nextFleeReplanTime;
    Coroutine _attackRoutine;
    bool _backingOff;
    float _backOffStartTime;
    float _nextBackOffReplan;

    /// <summary>次に一瞬後退を始められる時刻。連続で下がらせないための鍵。</summary>
    float _nextHopBackAllowed;

    /// <summary>一瞬後退の目的地を決め終わったか。</summary>
    bool _hopBackStarted;
    float _agentBaseAcceleration = 8f;
    int _animSpinId;
    bool _hasAnimSpin;

    Vector3 _fixedRoamCenterXZ;
    bool _roamWaitingIdle;
    float _roamIdleUntil;
    float _nextRoamRepick;
    float _roamStuckSince = float.NaN;

    int _animSpeedId;
    int _animMoveId;
    int _animRunId;
    int _attackTriggerId;
    bool _hasAnimSpeed;
    bool _hasAnimMove;
    bool _hasAnimRun;
    bool _hasAttackTrigger;
    float _animSpeedSmoothed;
    float _attackAnimatorRestoreSpeed = 1f;
    bool _attackAnimatorSlowed;
    EnemyExpandingRangeTelegraph _activeTelegraph;

    public bool IsEngagedWithPlayer => _engaged;

    /// <summary>群れの仲間（<see cref="GorotsukiPackMember"/>）が戦い始めたので、自分も向かう。</summary>
    public void EngageFromPack()
    {
        if (health != null && health.IsDead)
            return;
        _engaged = true;
        _lastSeenPlayerTime = Time.time;
        if (_state == State.Roam)
            _state = State.Chase;
    }

    void Awake()
    {
        if (agent == null)
            agent = GetComponent<NavMeshAgent>();
        if (health == null)
            health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (vision == null)
            vision = this.GetComponentOrNull<EnemyVisionSensor>() ?? GetComponentInChildren<EnemyVisionSensor>(true);
        if (meleeHitbox == null)
            meleeHitbox = GetComponentInChildren<MeleeDamageHitbox>(true);
        _spinSlam = GetComponent<GorotsukiSpinSlam>();
        ElementSoulDrop.Attach(this);   // 属性のゴロツキは倒れると魂を落とす（2026-11-15）
        GorotsukiGrassLook.Attach(this);   // 草ゴロツキは若葉色＋背中に草（2026-11-16）
        _plates = GetComponent<GorotsukiShellPlates>();
        _hop = GetComponent<GorotsukiSlimeHop>();
        if (_hop == null && _plates != null)
            _hop = gameObject.AddComponent<GorotsukiSlimeHop>();
        if (spinCharge == null)
            spinCharge = this.GetComponentOrNull<EnemyTelegraphedSpinCharge>()
                ?? GetComponentInChildren<EnemyTelegraphedSpinCharge>(true);
        if (stance == null)
            stance = EnemyStance.ResolveIn(this);
        // 突進の魔力を吸い尽くされたら仰向けにダウン（2026-11-10）。突進を持つ個体に自動で付ける
        if (spinCharge != null && GetComponent<GorotsukiManaDrainDown>() == null)
            gameObject.AddComponent<GorotsukiManaDrainDown>();

        // 後ろ回転で加速度を上書きするので、元の値を覚えておく。
        // 戻し忘れると、回転後退を一度でも挟んだ個体だけ巡回中もキビキビ動く別人になる。
        if (agent != null)
            _agentBaseAcceleration = agent.acceleration;

        Vector3 c = roamCenter != null ? roamCenter.position : transform.position;
        _fixedRoamCenterXZ = new Vector3(c.x, 0f, c.z);
        CacheAnimatorParameters();
        EnsureMeleeHitbox();
    }

    void OnEnable()
    {
        Active.Add(this);
        _backingOff = false;
        if (health != null)
        {
            health.DamageApplied += OnDamaged;
            if (health.OnDeath != null)
                health.OnDeath.AddListener(OnSelfDied);
        }
    }

    void OnDisable()
    {
        Active.Remove(this);
        EndWalkBack(true);
        EnemyAttackTokens.Release(this);
        EndBackOff();
        if (health != null)
        {
            health.DamageApplied -= OnDamaged;
            if (health.OnDeath != null)
                health.OnDeath.RemoveListener(OnSelfDied);
        }
        AbortAttackRoutine();
        _attackLockUntil = 0f;
        RestoreAttackAnimatorSpeed();
        meleeHitbox?.EndMeleeHitWindow();
        AbortSludgeShot();
        DisposeTelegraph();
    }

    void CacheAnimatorParameters()
    {
        _hasAnimSpeed = _hasAnimMove = _hasAnimRun = _hasAttackTrigger = false;
        _hasAnimSpin = false;
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        _attackTriggerId = Animator.StringToHash(attackTriggerName);
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float && p.name == animatorSpeedParam)
            {
                _animSpeedId = p.nameHash;
                _hasAnimSpeed = true;
            }
            else if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorMoveBoolParam)
            {
                _animMoveId = p.nameHash;
                _hasAnimMove = true;
            }
            else if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorRunBoolParam)
            {
                _animRunId = p.nameHash;
                _hasAnimRun = true;
            }
            else if (p.type == AnimatorControllerParameterType.Bool
                     && !string.IsNullOrEmpty(animatorSpinBoolParam)
                     && p.name == animatorSpinBoolParam)
            {
                _animSpinId = p.nameHash;
                _hasAnimSpin = true;
            }
            else if (p.type == AnimatorControllerParameterType.Trigger && p.nameHash == _attackTriggerId)
            {
                _hasAttackTrigger = true;
            }
        }
    }

    void OnDamaged(float damage, DamageHitContext context)
    {
        if (damage <= 0f)
            return;

        _engaged = true;
        _lastSeenPlayerTime = Time.time;
        if (_state == State.Roam)
            _state = State.Chase;
        AlertKinOnDamaged();
    }

    // ── 殴られたら近くの仲間も向かってくる（2026-11-10 本人「子ごろつきを攻撃したらごろつきも敵対するようにしてほしい」）──
    // 姿勢（EnemyStance）は前から同種へ伝わっていたが、もともと全員「敵対」なので何も変わらず、
    // AI は自分の目で見るまで向かってこなかった（背を向けた親分は子が殴られても突っ立っていた）。
    // ここで同じ種（speciesId）の AI に直接「戦闘に入れ」と伝える。親分⇔子、子⇔子の両方向。
    [Tooltip("殴られたとき、この半径（m）の同じ種のゴロツキも戦闘に入る。0 で無効。")]
    [SerializeField, Min(0f)] float alertKinRadiusOnDamaged = 14f;
    float _nextKinAlertTime;

    void AlertKinOnDamaged()
    {
        if (alertKinRadiusOnDamaged <= 0f || Time.time < _nextKinAlertTime)
            return;
        _nextKinAlertTime = Time.time + 1f;
        float sq = alertKinRadiusOnDamaged * alertKinRadiusOnDamaged;
        Vector3 me = transform.position;
        GorotsukiPackMember pm = GetComponent<GorotsukiPackMember>();
        GorotsukiCombatAI leader = pm != null ? pm.Leader : null;
        for (int i = 0; i < Active.Count; i++)
        {
            GorotsukiCombatAI other = Active[i];
            if (other == null || other == this || !other.isActiveAndEnabled || other._engaged)
                continue;
            if (!string.Equals(other.speciesId, speciesId, System.StringComparison.Ordinal))
                continue;
            // 自分の親分は少し遠くても呼ぶ（群れの頭なので）
            float lim = other == leader ? sq * 2.25f : sq;
            if ((other.transform.position - me).sqrMagnitude > lim)
                continue;
            other.EngageFromPack();
        }
    }

    void OnSelfDied()
    {
        EndSleepOnDeath();   // 眠ったまま一撃で倒されたら、寝ている見た目を消す（2026-11-13 見回り）
        Vector3 pos = transform.position;
        float radiusSqr = allyDeathFleeRadius * allyDeathFleeRadius;
        Transform player = FindPlayer();

        for (int i = 0; i < Active.Count; i++)
        {
            GorotsukiCombatAI other = Active[i];
            if (other == null || other == this || !other.isActiveAndEnabled)
                continue;
            if (!string.Equals(other.speciesId, speciesId, System.StringComparison.Ordinal))
                continue;
            if (!other.IsEngagedWithPlayer)
                continue;

            Vector3 d = other.transform.position - pos;
            d.y = 0f;
            if (d.sqrMagnitude > radiusSqr)
                continue;

            other.StartFlee(player);
        }
    }

    void Update()
    {
        TickAttackTokenRelease();
        if (SceneTravelCombatSuspend.IsActive)
            return;

        if (agent == null || !agent.isActiveAndEnabled)
            return;

        if (health != null && health.IsDead)
        {
            EndSleepOnDeath();
            StopAgent();
            DriveLocomotionAnimator(0f, false, false);
            return;
        }

        if (EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
        {
            EndWalkBack(true);
            AbortAttackRoutine();
            RestoreAttackAnimatorSpeed();
            meleeHitbox?.EndMeleeHitWindow();
            AbortSludgeShot();
            DisposeTelegraph();
            _attackLockUntil = 0f;
            StopAgent();
            DriveLocomotionAnimator(0f, false, false);
            return;
        }

        if (TickSleep()) return;   // 檻の間で眠っている間は何もしない（GorotsukiCombatAI.Sleep.cs）。殻の止まりより先に見る（寝たままプレイヤーの方へ向き直っていた）

        if (Time.time < _shellHoldUntil)
        {
            StopAgent();
            Transform target = FindPlayer();
            if (target != null)
                FaceTarget(target.position, 240f);
            DriveLocomotionAnimator(0f, false, false);
            return;
        }

        if (!agent.isOnNavMesh)
        {
            if (!NavMeshAgentSnapUtility.TrySnapOntoNavMesh(agent, Mathf.Max(roamRadius, 12f), 48f))
            {
                DriveLocomotionAnimator(0f, false, false);
                return;
            }
        }

        UpdateEngagement();

        // 殻が剥がれたら、もう戦わない。スライムのように跳ねて逃げる（突進の最中ならその突進が終わってから）
        if (ShellGone)
        {
            bool busy = spinCharge != null && spinCharge.IsBusy;
            if (_hop != null) _hop.Amount = busy || EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform) ? 0f : 1f;
            if (_state != State.Flee && !busy)
                StartFlee(FindPlayer());
        }
        else if (_hop != null)
            _hop.Amount = 0f;

        switch (_state)
        {
            case State.Flee:
                TickFlee();
                break;
            case State.Chase:
                TickChase();
                break;
            default:
                TickRoam();
                break;
        }

        float planarSpeed = new Vector3(agent.velocity.x, 0f, agent.velocity.z).magnitude;
        bool running = _state == State.Flee || _state == State.Chase;
        DriveLocomotionAnimator(planarSpeed, planarSpeed > 0.05f, running);
    }

    bool UsingSpinChargeAttack =>
        useSpinChargeAttack && spinCharge != null && spinCharge.isActiveAndEnabled && !spinCharge.IsMagicLocked;   // 魔力が空の間は突進しない（噛みつき・叩きつけで来る）

    [Tooltip("ON（既定）: 風の突進（突風突進）を持つ個体は、近くても噛みつかず突進する。\n"
        + "魔法陣を吸わせる機会を増やすため（最初の敵なので）。OFF で従来どおり（密着は噛みつき）。")]
    [SerializeField] bool windRushAtCloseRange = true;

    bool WindRushAtAnyRange =>
        windRushAtCloseRange && UsingSpinChargeAttack && spinCharge.IsWindRush;

    /// <summary>
    /// 体格の倍率。<see cref="sludgeBodyScaleReference"/> が 0 なら 1（比例なし）。
    /// ヘドロ弾まわりの寸法は<b>すべてここを通す</b>。個別に体格を見に行くと、
    /// 玉だけ大きくて判定が元のまま、のような食い違いが必ずどこかに残る。
    /// </summary>
    float SludgeBodyScale
    {
        get
        {
            if (sludgeBodyScaleReference <= 0.0001f)
                return 1f;

            float body = Mathf.Abs(transform.lossyScale.y);
            return Mathf.Max(0.01f, body) / sludgeBodyScaleReference;
        }
    }

    /// <summary>当たる半径＝予兆の輪の半径。体格ぶん広がる。</summary>
    float SludgeAreaRadius => sludgeAreaRadius * SludgeBodyScale;

    /// <summary>
    /// 予兆が満ちきるまでの総時間。<b>溜め＋放つ間＋滞空</b>。
    ///
    /// 満ちる瞬間を着弾に合わせるのがこの技の約束 ――
    /// 発射で満ちきる形にすると、満ちたのに1秒何も起きない間ができて
    /// 『満ちた＝当たる』が嘘になる。
    /// </summary>
    float SludgeTelegraphTotalSeconds =>
        Mathf.Max(0.1f, sludgeChargeSeconds) + sludgeReleaseDelaySeconds + sludgeFlightSeconds;

    /// <summary>
    /// 追跡の停止距離。**突進の最小距離より内側で止めない。**
    /// windupIdealDistance だけで決めると停止距離が最小距離を下回り、
    /// 「近づいて止まる → 近すぎて突進できない」という詰みの位置へ自分から入ってしまう。
    /// </summary>
    EnemySolidBody _standoffSolid;
    bool _standoffSolidResolved;

    /// <summary>
    /// 噛みつきを出す距離。
    ///
    /// 突進を持つ個体では「突進が撃てない至近距離」の穴埋めなので closeRangeMeleeMaxDistance、
    /// 持たない個体（通常ゴロツキ）では<b>噛みつきが主役</b>なので attackRange。
    /// 同じ値にすると、主役の攻撃が間合いの穴埋め用の数値に引っ張られる。
    /// </summary>
    float MeleeEngageDistance =>
        UsingSpinChargeAttack ? closeRangeMeleeMaxDistance : attackRange;

    [Tooltip("近くで攻撃を選ぶとき、噛みつきを引く確率。残りは遠距離（離れてから突進・叩きつけ）（2026-10-21）。")]
    [SerializeField, Range(0f, 1f)] float closeBiteChance = 0.45f;
    [Tooltip("近くで遠距離を引いてから離れ始めるまでの秒数（数フレーム）（2026-10-21）。")]
    [SerializeField, Min(0f)] float closeRetreatDelaySeconds = 0.1f;
    enum CloseDecision { None, Bite, Ranged }
    CloseDecision _closeDecision;
    float _closeSince;

    [Tooltip("戦っている最中は、この距離（m）以内で間に壁が無ければ、背中を向けていても見失わない（2026-10-21）。0 で前のまま。")]
    [SerializeField, Min(0f)] float combatAwarenessRadius = 12f;

    [Tooltip("突進の後、そのまま回転叩きつけへつなぐ確率（2026-10-21）。")]
    [SerializeField, Range(0f, 1f)] float comboSlamChance = 0.4f;
    [Tooltip("ON: 突進が当たった時だけ叩きつけへつなぐ。外した時は硬直＝斬りどきを必ず残す（2026-11-11 テスター「隙がない」）。")]
    [SerializeField] bool comboSlamOnlyAfterHit = true;

    [Tooltip("同時に攻撃できる数の札（EnemyAttackTokens）のどの束を使うか。Main=普通の敵（同時 2 体）／Minor=群れの雑魚（同時 3 体）／None=札を使わない（2026-11-11）。")]
    [SerializeField] EnemyAttackTokens.Pool attackTokenPool = EnemyAttackTokens.Pool.Main;
    float _attackTokenTakenAt = -999f;

    float PlanarDistance(Vector3 world)
    {
        Vector3 d = world - transform.position;
        d.y = 0f;
        return d.magnitude;
    }

    void StopAgent()
    {
        if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh)
        {
            if (agent.hasPath)
                agent.ResetPath();
            agent.isStopped = true;
        }
    }

    Transform ResolveThreat()
    {
        if (_threat != null)
            return _threat;
        _threat = FindPlayer();
        return _threat;
    }

    Transform FindPlayer()
    {
        if (_player != null)
            return _player;
        GameObject p = GameObject.FindGameObjectWithTag(playerTag);
        _player = p != null ? p.transform : null;
        return _player;
    }

    void DriveLocomotionAnimator(float planarSpeed, bool moving, bool running)
    {
        if (animator == null || !animator.isActiveAndEnabled)
            return;

        float target = planarSpeed * animatorSpeedScale;
        if (animatorSpeedSmoothing > 0f)
            _animSpeedSmoothed = Mathf.Lerp(_animSpeedSmoothed, target, 1f - Mathf.Exp(-animatorSpeedSmoothing * Time.deltaTime));
        else
            _animSpeedSmoothed = target;

        if (_hasAnimSpeed)
            animator.SetFloat(_animSpeedId, _animSpeedSmoothed);
        if (_hasAnimMove)
            animator.SetBool(_animMoveId, moving);
        if (_hasAnimRun)
            animator.SetBool(_animRunId, running);
    }

#if UNITY_EDITOR
    /// <summary>
    /// 感知半径・攻撃半径の可視化（敵戦闘AI設計図「デバッグ方針」）。
    /// 攻撃レンジと実際のヒットボックスは別物なので**両方**出す。
    /// ズレていると「当たらないのに攻撃モーションだけ出る」敵になる。
    /// </summary>
    void OnDrawGizmosSelected()
    {
        Vector3 center = transform.position + Vector3.up * 0.05f;

        // 攻撃を開始する距離
        Gizmos.color = new Color(1f, 0.25f, 0.1f, 0.9f);
        Gizmos.DrawWireSphere(center, attackRange);

        // 実際に当たる範囲
        Collider hit = null;
        if (meleeHitbox != null)
            hit = meleeHitbox.GetComponent<Collider>();
        if (hit != null)
        {
            Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.9f);
            Gizmos.matrix = hit.transform.localToWorldMatrix;
            if (hit is BoxCollider box)
                Gizmos.DrawWireCube(box.center, box.size);
            else if (hit is SphereCollider sph)
                Gizmos.DrawWireSphere(sph.center, sph.radius);
            else if (hit is CapsuleCollider cap)
                Gizmos.DrawWireSphere(cap.center, cap.radius);
            Gizmos.matrix = Matrix4x4.identity;
        }

        // 徘徊範囲
        Vector3 rc = roamCenter != null ? roamCenter.position : transform.position;
        Gizmos.color = new Color(0.3f, 0.75f, 1f, 0.35f);
        Gizmos.DrawWireSphere(new Vector3(rc.x, center.y, rc.z), roamRadius);

        // 視界（EnemyVisionSensor が付いていれば距離と角度も出す）
        EnemyVisionSensor v = vision != null ? vision : GetComponent<EnemyVisionSensor>();
        if (v != null)
        {
            var t = typeof(EnemyVisionSensor);
            var fb = System.Reflection.BindingFlags.Instance
                     | System.Reflection.BindingFlags.NonPublic
                     | System.Reflection.BindingFlags.Public;
            var fd = t.GetField("viewDistanceMeters", fb);
            var fa = t.GetField("horizontalHalfAngleDegrees", fb);
            var fo = t.GetField("eyeWorldOffset", fb);
            if (fd != null && fa != null)
            {
                float dist = (float)fd.GetValue(v);
                float half = (float)fa.GetValue(v);
                Vector3 eye = transform.position + (fo != null ? (Vector3)fo.GetValue(v) : Vector3.up);
                Gizmos.color = new Color(0.4f, 1f, 0.5f, 0.5f);
                Vector3 l = Quaternion.Euler(0f, -half, 0f) * transform.forward;
                Vector3 r = Quaternion.Euler(0f, half, 0f) * transform.forward;
                Gizmos.DrawLine(eye, eye + l * dist);
                Gizmos.DrawLine(eye, eye + r * dist);
            }
        }
    }
#endif
}
