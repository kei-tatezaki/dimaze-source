using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// ドレインホール スキル（既定 Gamepad=R2 / Keyboard=R）。
///
/// <b>囮ではなく「振りに割り込ませる穴」。</b>手元からカーソルの方向へ、
/// 開きながら黒渦の判定 Box を押し出す。敵はこれを狙わない ―― 敵は自分の意思で振り、
/// その振りが渦に落ちる。落ちた時点で <see cref="PlayerSkillAbsorbSteal"/> がスキルを回収する。
/// （設計: <c>Docs/DimDecoy_Redesign.md</c> §3「囮ではなく割り込ませる物」）
///
/// <b>なぜ網ではなく渦なのか。</b>
/// 網は大きさを持つので、自分より大きい攻撃を飲み込んだ瞬間に嘘になる。
/// 渦は<b>口の大きさと、飲み込める量が別</b>なのでこの矛盾が起きない。
/// 口をどこに置くかは判断であり続けるが、入ったものは大きさに関係なく落ちる。
///
/// <b>照準はカーソル。ただし押した瞬間に固定する。</b>
/// 攻撃は頭上からも来るので、水平固定だと受けられない相手が出る。
/// 画面中央のカーソルが指す方向へ、上下を含めて向ける（<see cref="aimWithCrosshair"/>）。
///
/// 溜めのあいだ照準を追従させない理由は、追従させると溜めが
/// 「狙い続ける時間」になり、カメラを振れば必ず当たる技になるため。
/// 押した時点で方向を決めさせることで、溜めが読みの賭けになる。
/// 視点そのものは溜め中も自由に動かせる ―― 次に何が来るかを見るために要る。
///
/// 機構は既存の判定式をそのまま使う。<see cref="PlayerAbsorbResolver"/> の
///
///   A: 敵の攻撃コライダーが判定 Box に届いた
///   B: そのとき本体（現在の危険 Box）は重なっていない
///   T: キャストから <see cref="NetLifetimeSeconds"/> 以内
///
/// のうち、<b>B は評価しない</b>ので、実質 A と T だけになる。
/// これが「R →回避→敵の攻撃」の3手を1手に畳む部分。
///
/// B を外すのは手加減ではなく、条件が成り立たないから。
/// B は「回避で<b>本体</b>が攻撃から抜けたか」を測るもので、判定体が体と同じ場所にある
/// 回避を前提にしている。渦は体の前方へ切り離して置くので前提が崩れる ――
/// 近接敵はこちらを狙って振るため、振りが 3m 先の渦に入るフレームでは同じコライダーの
/// AABB が自分の体にも掛かっていることが多く、B が偽になって毎フレーム静かに落ちる。
/// 「渦に入ったか」と「体に当たっているか」は別の問いで、後者は成立後の
/// <see cref="iFrameAfterSuccessSeconds"/> が引き受ける。
/// 実装は <see cref="PlayerAbsorbResolver"/> の Skip Evasion Check For External Cast Box。
///
/// <see cref="PlayerDimDecoySkill"/>（その場に凍結する従来の囮）はそのまま残してある。
/// 入力が競合するので、既定ではこのコンポーネントが Awake で相手を無効化する
/// （<see cref="disableDecoySkillOnAwake"/>）。敵が増えて囮を別枠のスキルとして
/// 復活させるときは、そのチェックを外して別のキーへ割り当てればよい。
/// </summary>
[DisallowMultipleComponent]
// PlayerDodgeController(65) より先に Update を回す。
// 溜め中は移動ロックが立っていて回避側は自分から出られないので、
// こちらが先にロックを外してやらないと、回避キャンセルの入力が1フレーム捨てられる。
[DefaultExecutionOrder(60)]
public sealed partial class PlayerDrainHoleSkill : MonoBehaviour, ISkillCooldownSource
{
    [Header("入力")]
    [Tooltip("割り当てると最優先で使う。未設定なら InputSystem_Actions の Player/Decoy"
        + "（Gamepad=R2 / Keyboard=R）を自動で拾い、それも無ければ Fallback Key を直接読む。")]
    [SerializeField] InputActionReference netAction;

    [Tooltip("アクションが1つも見つからないときに読むキー。")]
    [SerializeField] Key fallbackKey = Key.R;

    [Header("解放")]
    [Tooltip("ON: スタート部屋の黒渦（DrainHoleOrbPickup）に触れるまで出せない。"
        + " OFF: 最初から出せる（デバッグ・単体シーン検証用）。"
        + " コンポーネントごと無効化していないのは、DrainHoleBoxProbe / DrainHoleUpperBodyAim が"
        + " Awake でここへの参照を掴むため。実体は生かしたまま口だけ閉じる。")]
    [SerializeField] bool requireGrant = true;

    [Tooltip("ON: 拾ったあと、操作ガイドを閉じるまで出せない。\n\n"
        + "拾った直後の 1〜2 秒は、枠へ飛ぶアイコンとガイドの表示が続いている。"
        + "その間に R が通ると、説明を読む前に何も分からないまま 1 回消費してしまう"
        + "（クールダウンは溜めに入った時点で確定するので取り返しがつかない）。"
        + "「受け取る → 読む → 使う」の順番を強制する。")]
    [SerializeField] bool lockUntilGuideClosed = true;

    [Tooltip("ガイドが一度も出ないまま解放されなくなるのを防ぐ保険（実時間秒）。"
        + "ガイドが再生されている間は数えないので、待たされた分だけ延びる。")]
    [SerializeField, Min(1f)] float guideLockFailSafeSeconds = 12f;

    [Header("網の出どころ")]
    [Tooltip("網を出す手。未設定なら Animator の右手ボーンを自動で探し、それも無ければ"
        + " 足元＋Hand Height Fallback を使う。")]
    [SerializeField] Transform handTransform;

    [Tooltip("Hand Transform も右手ボーンも取れないときの高さ（m）。胸〜肩のあたり。")]
    [SerializeField, Min(0f)] float handHeightFallback = 1.25f;

    [Tooltip("手の位置から前方へ、最初にどれだけ離して出すか（m）。0 だと自分の体に食い込む。")]
    [SerializeField, Min(0f)] float handForwardOffset = 0.35f;

    [Header("照準")]
    [Tooltip("ON: 画面中央のカーソルが指している方向へ出す。上下も向くので、"
        + " 頭上から降ってくる攻撃も受けられる。"
        + " OFF にするとプレイヤーの正面（水平）へ固定される。")]
    [SerializeField] bool aimWithCrosshair = true;

    [Tooltip("未設定なら Camera.main を使う。")]
    [SerializeField] Camera aimCamera;

    [Tooltip("カーソルのレイを飛ばす最大距離（m）。何にも当たらなければこの距離の先を狙う。")]
    [SerializeField, Min(1f)] float crosshairAimMaxDistance = 60f;

    [Tooltip("ON: 出すたびに、狙点とピッチをコンソールに出す。カーソルが効いているかの確認用。")]
    [SerializeField] bool logAim;

    [Header("発動の合図（輪と音）")]
    [Tooltip("ON: 溜め開始で足元に白い輪を広げる。他のスキルと同じ記号。")]
    [SerializeField] bool playGroundRing = true;

    [Tooltip("輪の見た目。空欄のままなら DIM DECOY と同じ既定値を使う。")]
    [SerializeField] SkillGroundRing.Settings groundRing = new()
    {
        Color = new Color(0.72f, 0.92f, 1f, 1f),
        Count = 2,
        MaxRadiusMeters = 2.4f,
        SecondsUnscaled = 0.7f,
        DelaySecondsUnscaled = 0.12f,
        HeightOffset = 0.08f,
        SnapToGround = true,
        GroundMask = ~0,
        Thickness = 0.10f,
        Softness = 0.12f,
        CoreGain = 3.5f,
        HoldRatio = 0.35f,
    };

    [Tooltip("ON: 溜めと発動の音を鳴らす。")]
    [SerializeField] bool playCastSfx = true;

    [Tooltip("空なら手続き生成の音を使う。本番の音ができたらここへ差す。")]
    [SerializeField] AudioClip chargeClipOverride;

    [SerializeField] AudioClip releaseClipOverride;

    [SerializeField] AudioClip absorbClipOverride;

    [Tooltip("ドレインホールの音<b>全体</b>の倍率。溜め・発動・吸収の3つすべてに掛かる。\n\n"
        + "個別のバランス（どれをどれだけ前に出すか）は下の3つで取り、"
        + "全体の大小はここ1つで動かす。両方で調整すると、次に触るとき"
        + "どちらが効いているのか分からなくなる。\n\n"
        + "GameSfx は AudioSource.volume ではなく PlayOneShot で鳴らすので、"
        + "1 を超える値もそのまま効く（volume は 0〜1 に丸められない）。"
        + "ただしクリップ側は既に PeakCeiling 0.9 まで正規化してあるので、"
        + "3 を超えたあたりから頭が潰れて歪み始める。")]
    [SerializeField, Range(0f, 4f)] float skillVolumeMultiplier = 2f;

    [SerializeField, Range(0f, 3f)] float chargeVolume = 0.6f;
    [SerializeField, Range(0f, 3f)] float releaseVolume = 0.9f;
    [SerializeField, Range(0f, 3f)] float absorbVolume = 1f;

    [Tooltip("ON: 飲み込んだ瞬間、吸収クリップの<b>下に</b>重低音を敷く。\n\n"
        + "クリップを差し替えても重さは残るよう、混ぜずに別レイヤーで置いている。"
        + "上の音は「何が起きたか」、下の低域は「どれだけの物を飲んだか」を担当する。")]
    [SerializeField] bool absorbSubBass = true;

    [Tooltip("重低音の音量。上げすぎると吸収音そのものが低域に埋もれて、"
        + "何を飲んだのか分からない『ドン』だけになる。")]
    [SerializeField, Range(0f, 2f)] float absorbSubVolume = 0.85f;

    [Tooltip("空なら手続き生成の重低音を使う。本番の低音素材ができたらここへ差す。")]
    [SerializeField] AudioClip absorbSubClipOverride;

    [Tooltip("ON: 飲み込んだ瞬間の<b>頭</b>に、短く鋭い一撃を重ねる。\n\n"
        + "重低音の量だけで『圧倒的』を作ろうとすると必ず失敗する。"
        + "低域は立ち上がりが遅いので、耳が<b>いつ起きたか</b>を読み取れない ――"
        + "大きくするほど「重いが鈍い」になっていく。"
        + "0ms に鋭い立ち上がりが1つあって、初めて後ろの低域が質量として効く。\n\n"
        + "加えて、ノート PC やスマホのスピーカーは 60Hz 以下を再生できない。"
        + "重低音一本に賭けると、そういう環境では飲み込んだ瞬間が<b>ほぼ無音</b>になる。"
        + "この層は中域なので必ず鳴る。")]
    [SerializeField] bool absorbSnap = true;

    [Tooltip("ON: 吸収の成立音（Justavoid）を頭の一撃として使う。"
        + "OFF なら手続き生成の一撃を使う。\n\n"
        + "<b>既定は OFF。理由は波形を測った結果。</b>\n"
        + "Justavoid はピークが頭から <b>165ms</b> の位置にある（全長 0.836s）。"
        + "つまりあの音は打撃ではなく、鳴り上がってから山が来る音で、"
        + "重ねても『0ms に瞬間を刺す』役を果たせない。"
        + "ピッチを 0.82 に下げるとさらに 200ms まで遅れて、"
        + "吸収音の<b>後ろから叩く</b>ことになり、1つの衝撃には聞こえない。\n\n"
        + "手続き生成側はピークが 6.7ms にあり、こちらが本来の役に合う。\n\n"
        + "それでも Justavoid の音色が欲しいときのために残してある ――"
        + "頭を切り詰めた専用素材を作れるなら、Absorb Snap Clip Override へ差すのが正解。")]
    [UnityEngine.Serialization.FormerlySerializedAs("absorbSnapUsesJustDodgeClip")]
    [SerializeField] bool absorbSnapUsesAbsorbSuccessClip;

    [Tooltip("頭の一撃の音量。<b>吸収音より下に置くこと。</b>"
        + " ここが吸収音を超えると、飲み込みではなくパリィに聞こえる。")]
    [SerializeField, Range(0f, 2f)] float absorbSnapVolume = 0.55f;

    [Tooltip("頭の一撃のピッチ。<b>1 より下げる。</b>"
        + " 吸収の成立音は金属質なので、等倍で重ねると「キン」が残って弾いた音になる。"
        + " 0.8 前後まで下げると「ドッ」に寄り、打撃として吸収音の下に収まる。")]
    [SerializeField, Range(0.5f, 1.2f)] float absorbSnapPitch = 0.82f;

    [Tooltip("空なら上の設定に従う（吸収の成立音クリップ、または手続き生成）。"
        + " 専用の一撃素材ができたらここへ差す。")]
    [SerializeField] AudioClip absorbSnapClipOverride;

    [Header("出している間の音（ループ）")]
    [Tooltip("ON: 渦が開いているあいだ、回り続ける音をループで鳴らす。\n\n"
        + "発動音（ワンショット）は『出た』しか言えない。"
        + "押しっぱなしで維持できる技なのに、出した直後の一発きりだと"
        + "<b>構えている時間が無音</b>になり、口が開いているのか閉じたのかが耳で分からない。"
        + "ループがあると、鳴っている間ずっと『まだ食える』が伝わる。")]
    [SerializeField] bool playSustainLoop = true;

    [Tooltip("ループさせるクリップ。継ぎ目が繋がるように作られたものを入れること。"
        + " 素材の頭と尻をそのまま繋ぐと、1周ごとに『プツ』と鳴る。")]
    [SerializeField] AudioClip sustainLoopClip;

    [Tooltip("ループの音量。発動音より下に置く ―― こちらは背景で、"
        + "前に出るのは発動と吸収の瞬間。")]
    [SerializeField, Range(0f, 1f)] float sustainLoopVolume = 0.55f;

    [Tooltip("鳴り始めるまでの秒数（実時間）。0 だと発動音と頭がぶつかって団子になる。")]
    [SerializeField, Min(0f)] float sustainLoopFadeInSeconds = 0.07f;

    [Tooltip("消えるまでの秒数（実時間）。渦が還る尺と揃えると、"
        + "音と絵が同じタイミングで引いていく。")]
    [SerializeField, Min(0.01f)] float sustainLoopFadeOutSeconds = 0.22f;

    [Tooltip("ON: 飲み込んだ瞬間、回転が跳ね上がるのに合わせてループのピッチも上がる。\n\n"
        + "渦の回転（Vortex Impact Spin Boost）と同じ値から引いているので、"
        + "絵で回転が速くなる瞬間と音が上がる瞬間が必ず一致する。"
        + "別々の時計で動かすと、耳と目が違うことを言い出す。")]
    [SerializeField] bool sustainLoopPitchFollowsSpin = true;

    [Tooltip("回転の跳ね上がりが、ピッチをどれだけ上げるか。"
        + " 上げすぎると吸うたびに音程が跳んで、渦ではなくエンジンに聞こえる。")]
    [SerializeField, Range(0f, 0.12f)] float sustainLoopPitchPerSpin = 0.045f;

    [Tooltip("飲み込んだ瞬間にループを落とす倍率（1 で引かない）。\n\n"
        + "このループは NoDuck バスなので、吸収スロー中に世界の音が一斉に引いても"
        + "<b>これだけ元の音量のまま、吸収音と同じ位置で鳴り続ける</b>。"
        + "その結果、一番聞かせたい瞬間を自分のループが覆う。"
        + "吸収音を大きくするのではなく、ここを一瞬へこませて穴を開ける方が確実。")]
    [SerializeField, Range(0f, 1f)] float sustainLoopAbsorbDuck = 0.12f;

    [Tooltip("引ききるまでの秒数（実時間）。速いほど『音が引いた』瞬間が立つ。"
        + " ただし 0 にすると波形が飛んで『プツ』と鳴る。")]
    [SerializeField, Range(0.001f, 0.2f)] float sustainLoopDuckAttackSeconds = 0.02f;

    [Tooltip("元へ戻るまでの秒数（実時間）。引きより必ず遅く。"
        + " 速く戻すと『音が途切れた』になり、口は開いたままなのに渦が消えたように聞こえる。")]
    [SerializeField, Range(0.05f, 1f)] float sustainLoopDuckReleaseSeconds = 0.32f;

    /// <summary>全体倍率を掛けた実際の音量。鳴らすときは必ずこちらを通す。</summary>
    float ChargeVolumeScaled => chargeVolume * Mathf.Max(0f, skillVolumeMultiplier);

    float ReleaseVolumeScaled => releaseVolume * Mathf.Max(0f, skillVolumeMultiplier);

    float AbsorbVolumeScaled => absorbVolume * Mathf.Max(0f, skillVolumeMultiplier);

    float AbsorbSubVolumeScaled => absorbSubVolume * Mathf.Max(0f, skillVolumeMultiplier);

    float AbsorbSnapVolumeScaled => absorbSnapVolume * Mathf.Max(0f, skillVolumeMultiplier);

    float AbsorbArrivalVolumeScaled => absorbArrivalVolume * Mathf.Max(0f, skillVolumeMultiplier);

    [Tooltip("カーソルのレイが拾うレイヤー。")]
    [SerializeField] LayerMask crosshairAimMask = ~0;

    [Header("白熱した芯とうねり")]
    [Tooltip("一番明るい所だけを抜く色。ほぼ白にする。\n\n"
        + "<b>1色だけで塗ると素材感が出ない。</b>どれだけ明るくしても"
        + "『同じプラスチックが明るいだけ』に見える。"
        + "白 → 中間色 → 暗い裾、という明度の幅があって初めて発光体として読まれる。")]
    [SerializeField] Color vortexHotColor = new(1f, 0.93f, 1f, 1f);

    [Tooltip("白熱の強さ。0 で白を混ぜない（従来どおり1色）。")]
    [SerializeField, Range(0f, 4f)] float vortexHotGain = 1.1f;

    [Tooltip("白熱の絞り。上げるほど、本当に一番明るい所だけが白くなる。"
        + " 下げると白が広がって全体が白飛びし、色が死ぬ。")]
    [SerializeField, Range(1f, 8f)] float vortexHotSharpness = 3f;

    [Tooltip("腕を波打たせる量。0 で剛体（回るだけ）。\n\n"
        + "<b>回転は形を変えないので、どれだけ速く回しても『動いている置物』になる。</b>"
        + " 波でシルエットそのものが毎フレーム変わって初めて、生きて動いているように見える。")]
    [SerializeField, Range(0f, 0.3f)] float vortexWaveAmount = 0.06f;

    [Tooltip("波の細かさ。腕に沿って何個の山を作るか。")]
    [SerializeField, Range(0f, 12f)] float vortexWaveFrequency = 3.5f;

    [Tooltip("波が流れる速さ。波は<b>根元へ向かって</b>進む ―― 外向きだと吐いて見える。")]
    [SerializeField, Range(0f, 12f)] float vortexWaveSpeed = 3f;

    [Tooltip("床・壁・敵と重なる所を、どれだけ手前から薄め始めるか（m）。\n\n"
        + "<b>硬い切り口は、貼り付けた絵に見える一番の原因のひとつ。</b>"
        + "発光している物がカミソリのような直線で床に刺さっていると、"
        + "どれだけ形を作り込んでも安く見える。\n\n"
        + "上げすぎると、床の近くにいるだけで渦全体が薄くなる。")]
    [SerializeField, Range(0.005f, 2f)] float vortexSoftIntersection = 0.4f;

    [Tooltip("腕に巻きついた触手の、交差の柔らかさ（m）。\n\n"
        + "<b>渦よりずっと小さくする。</b>腕の触手は体に密着しているので、"
        + "渦と同じ 0.4 を入れると<b>常に体に近い＝常に薄い</b>になって消えてしまう。")]
    [SerializeField, Range(0.005f, 0.5f)] float coilSoftIntersection = 0.04f;

    [Header("光（世界を照らす）")]
    [Tooltip("ON: 渦の位置に点光源を置いて、床・壁・自分の体を照らす。\n\n"
        + "<b>光っている物が周りを照らさないのが、貼り付けた絵の一番の証拠。</b>"
        + " 3m を超える発光体が世界に何の影響も与えていないと、"
        + "どれだけメッシュを作り込んでも『画面に重ねた絵』として読まれる。"
        + " メッシュを弄るより安く、そして確実に効く。")]
    [SerializeField] bool spawnCastLight = true;

    [Tooltip("光の強さ（開ききったとき）。暗いダンジョンなので、強くしすぎると床が飛ぶ。")]
    [SerializeField, Range(0f, 30f)] float castLightIntensity = 7f;

    [Tooltip("光の届く距離（m）。口の直径の2〜3倍が目安。")]
    [SerializeField, Range(1f, 30f)] float castLightRange = 9f;

    [Tooltip("飲み込んだ瞬間に光が跳ね上がる倍率。"
        + " 吸えたことが<b>部屋の明るさ</b>で分かるようになる。")]
    [SerializeField, Range(1f, 6f)] float castLightAbsorbFlash = 2.6f;

    [Header("発動の迫力")]
    [Tooltip("開くときに口が規定の大きさを<b>行き過ぎてから</b>戻る量。0 で行き過ぎなし。\n\n"
        + "溜めが 0.1 秒を切っている以上、『溜めて放つ』落差では迫力を作れない。"
        + "代わりに使えるのが行き過ぎ ―― 目標より大きく開いて縮む動きは、"
        + "止まる寸前まで加速していた証拠になるので、勢いとして読まれる。"
        + "きっかり目標で止まると、どんなに速くても『置かれた』ように見える。")]
    [SerializeField, Range(0f, 0.6f)] float openOvershoot = 0.22f;

    [Tooltip("行き過ぎが最大になる時点（押し出しの何割か）。"
        + " 早いほど『弾けて開いた』、遅いほど『膨らんで開いた』になる。")]
    [SerializeField, Range(0.1f, 0.9f)] float openOvershootAt01 = 0.42f;

    [Tooltip("発動の瞬間にカメラを揺らす強さ。0 で揺らさない。\n\n"
        + "画面が動くと、渦ではなく<b>世界の側</b>が反応したことになる。"
        + "エフェクトを大きくするより安く、そして確実に効く。")]
    [SerializeField, Range(0f, 1f)] float castShakeAmplitude = 0.06f;

    [Tooltip("揺れの長さ（秒）。長いと酔うので短く。")]
    [SerializeField, Range(0.02f, 0.5f)] float castShakeSeconds = 0.16f;

    [Tooltip("発動の瞬間、カメラを渦の向きへ突き出す距離（m）。0 で突き出さない。"
        + " 揺れが『衝撃』なら、こちらは『押し出した』の手応えになる。")]
    [SerializeField, Range(0f, 0.6f)] float castKickDistance = 0.06f;

    [Tooltip("発動の瞬間に世界を止める長さ（実時間）。0 で止めない。\n\n"
        + "<b>迫力を作る道具として一番安い。</b>"
        + "エフェクトを大きくしても明るくしても重さは出ないが、"
        + "2〜4フレーム止めるだけで質量が生まれる。\n\n"
        + "既に誰かが世界を遅くしているとき（吸収のスロー等）は自動で譲る。")]
    [SerializeField, Range(0f, 0.2f)] float castHitStopSeconds = 0.05f;

    [Tooltip("止めている間の時間の速さ。0.05 でほぼ静止。")]
    [SerializeField, Range(0.01f, 1f)] float castHitStopTimeScale = 0.06f;

    [Tooltip("<b>飲み込んだ瞬間</b>に世界を止める長さ（実時間）。0 で止めない。\n\n"
        + "止めたあとは、既存の吸収スロー（0.18倍）へそのまま繋がる ――"
        + "『捕らえた』→『味わう』の2拍になる。\n\n"
        + "技の中で一番大事な瞬間なので、発動より少し長く止めてよい。")]
    [SerializeField, Range(0f, 0.25f)] float absorbHitStopSeconds = 0.075f;

    [Tooltip("飲み込んだ瞬間に止めている間の時間の速さ。")]
    [SerializeField, Range(0.01f, 1f)] float absorbHitStopTimeScale = 0.04f;

    [Header("飲み込みの順番（2026-10-19 夜）。OFF で前のまま（掴んだ瞬間に音・光・衝撃が全部出る）")]
    [Tooltip("ON: 掴んだ瞬間は止めて吸い込みの音だけ。弾が口へ巻き込まれて消えきった瞬間（gulpDelaySeconds 後）に、"
             + "まとめて『ゴクン』の音・衝撃波・揺れ・光を出す。\n"
             + "前は掴んだ瞬間に光と白飛びが出て、口に入る一瞬（0.16 秒）が隠れていた。")]
    [SerializeField] bool swallowThenGulp = true;
    [Tooltip("掴んでから『ゴクン』まで（実時間）。弾が口へ巻き込まれる長さ（EnemyRangedProjectile の vortexAbsorbSeconds 0.16）に合わせる。")]
    [SerializeField, Range(0.05f, 0.4f)] float gulpDelaySeconds = 0.15f;
    [Tooltip("掴んだ瞬間〜ゴクンまでの吸い込みの音（ゴクンの瞬間に一番大きくなって切れる）。")]
    [SerializeField] AudioClip gulpInhaleClip;
    [SerializeField, Min(0f)] float gulpInhaleVolume = 0.85f;
    [Tooltip("ゴクンの音（はじける音＋体を打つ音＋重低音を 1 本にまとめたもの）。空なら前の 3 層を鳴らす。")]
    [SerializeField] AudioClip[] gulpClips;
    [SerializeField, Min(0f)] float gulpVolume = 1.1f;
    [Tooltip("ゴクンの閃光の大きさの倍率（absorbFlashScale に掛ける）。白飛びで口が見えなくならないよう小さめ。")]
    [SerializeField, Range(0f, 1f)] float gulpFlashScale = 0.35f;
    [Tooltip("ON: ゴクンまでの待ちを、弾が粘って巻き込まれる長さ（EnemyRangedProjectile の抵抗＋吸い込み）に自動で合わせる。")]
    [SerializeField] bool gulpDelayFollowsProjectile = true;
    [Tooltip("ゴクンの瞬間にもう一度止める秒数（実時間）。0 で止めない。")]
    [SerializeField, Range(0f, 0.3f)] float gulpHitStopSeconds = 0.09f;
    [Tooltip("ゴクンの揺れ・カメラの突き飛ばし・振動・衝撃波の強さの倍率。")]
    [SerializeField, Range(0.5f, 3f)] float gulpImpactWeight = 1.6f;
    float _impactWeightMul = 1f;

    [Header("吸った魔法が手元で燃える（2026-10-19 夜）")]
    [Tooltip("ON: 飲み込んだあと、奪った魔法の色の光と火の粉を手に数秒灯す（「手に入れた・撃ち返せる」を見せる）。")]
    [SerializeField] bool heldMagicGlow = true;
    [Tooltip("手元の光に火の粉（ビルボードの粒）を付ける。2026-10-19: 安っぽい粒を外す試し。OFF で光と芯だけ。")]
    [SerializeField] bool heldMagicEmbers = true;
    [SerializeField, Min(0.3f)] float heldMagicGlowSeconds = 2.6f;
    [Tooltip("手元で燃えている間の音（火の魔法なら炎のループなど）。空なら無音。")]
    [SerializeField] AudioClip heldMagicLoopClip;
    [SerializeField, Min(0f)] float heldMagicLoopVolume = 0.35f;
    [Tooltip("奪った技の色が分からないときの色。")]
    [SerializeField] Color heldMagicFallbackColor = new(1.6f, 0.9f, 2.4f, 1f);

    float _flashScaleMul = 1f;

    [Header("飲み込んだ瞬間の手応え")]
    [Tooltip("飲み込んだ瞬間のカメラの揺れ（m）。発動の揺れ（castShakeAmplitude）より<b>必ず強く</b>する ――\n"
        + "技の中で一番大事なのは出した瞬間ではなく飲んだ瞬間。逆だと『出したときが山で、吸っても何も起きない』になる。")]
    [SerializeField, Range(0f, 0.6f)] float absorbShakeAmplitude = 0.16f;

    [Tooltip("揺れの長さ（実時間）。スロー中なので、ゲーム時間ではなく実時間で数える。")]
    [SerializeField, Range(0.02f, 0.8f)] float absorbShakeSeconds = 0.3f;

    [Tooltip("揺れの回転量（度）。位置だけだと『カメラが動いた』、回転が入ると『衝撃を受けた』になる。")]
    [SerializeField, Range(0f, 3f)] float absorbShakeRotationDegrees = 1.4f;

    [Tooltip("飲み込んだ瞬間、カメラを<b>前へ突っ込ませる</b>距離（m）。0 で寄らない。\n\n"
        + "立ち上がりは瞬間、戻りはなめらか ―― 『ゴクッ』と画面ごと吸われる。"
        + "発動の突き出し（castKickDistance）と同じ道具だが、向きが逆（こちらは口へ向かう）。")]
    [SerializeField, Range(0f, 0.8f)] float absorbPullKickDistance = 0.3f;

    [Tooltip("引き寄せから戻りきるまでの秒数（実時間）。")]
    [SerializeField, Range(0.05f, 0.8f)] float absorbPullKickSeconds = 0.34f;

    [Tooltip("掴んだ瞬間、口が<b>一度ふくらんでから</b>締まる量。0 でふくらまない。\n\n"
        + "いきなり締まると『閉じた』、ふくらんでから締まると『噛みついた』に見える。"
        + "ふくらむのはヒットストップの間なので、止まった世界の中で口だけが動いて目立つ。")]
    [SerializeField, Range(0f, 0.8f)] float absorbGrabFlare = 0.28f;

    [Tooltip("ふくらみに使う尺（回収の尺の何割か）。締めはこのあと始まる。")]
    [SerializeField, Range(0.05f, 0.6f)] float absorbGrabFlareFraction = 0.24f;

    [Tooltip("飲み込んだ瞬間のパッド振動（低音側 / 高音側 / 秒）。")]
    [SerializeField] Vector3 absorbRumble = new(0.85f, 0.55f, 0.2f);

    [Header("飲み込んだ瞬間の衝撃波")]
    [Tooltip("ON: 口の位置で輪が弾け、芯が一瞬白く光る。\n"
        + "輪は渦の軸に直交して広がるので、横から見ると楕円になり、"
        + "『口で弾けた』が立体の出来事として読める。")]
    [SerializeField] bool absorbShockwave = true;

    [Tooltip("輪のマテリアル（加算・輪のテクスチャ）。")]
    [SerializeField] Material absorbShockwaveRingMaterial;

    [Tooltip("閃光のマテリアル（加算・丸いぼかし）。")]
    [SerializeField] Material absorbShockwaveFlashMaterial;

    [Tooltip("輪の色（HDR 可）。未設定（黒）なら vortexImpactColor を使う。")]
    [SerializeField, ColorUsage(false, true)] Color absorbShockwaveColor = new(1.6f, 0.9f, 2.4f, 1f);

    [Tooltip("輪が広がりきったときの半径（口の半径に対する倍率）。")]
    [SerializeField, Range(0.5f, 6f)] float absorbShockwaveRadiusScale = 2.2f;

    [Tooltip("輪が広がりきるまでの秒数（実時間）。")]
    [SerializeField, Range(0.08f, 1f)] float absorbShockwaveSeconds = 0.38f;

    [Tooltip("閃光の直径（口の直径に対する倍率）。0 で閃光なし。")]
    [SerializeField, Range(0f, 4f)] float absorbFlashScale = 1.3f;

    [Header("手元に収まった瞬間（2拍目）")]
    [Tooltip("ON: 掴んだものが手元へ戻りきった瞬間に、小さな揺れ・振動・光・輪をもう一度出す。\n\n"
        + "『捕らえた（口）』→『収まった（手）』の2拍にすると、奪った物が<b>自分のものになった</b>ところまで見える。"
        + "1拍目より必ず弱く ―― 同じ強さだと山が2つになって、どちらが本番か分からなくなる。")]
    [SerializeField] bool absorbArrivalBeat = true;

    [SerializeField, Range(0f, 0.4f)] float absorbArrivalShake = 0.07f;

    [Tooltip("手元の輪の半径（m）。")]
    [SerializeField, Range(0f, 3f)] float absorbArrivalRingRadius = 0.7f;

    [Tooltip("手元に収まった瞬間のパッド振動（低音側 / 高音側 / 秒）。")]
    [SerializeField] Vector3 absorbArrivalRumble = new(0.35f, 0.7f, 0.09f);

    [Tooltip("手元に収まった瞬間に鳴らすクリップ。空なら合成音（短い粒＋190Hz の胴鳴り）。\n\n"
        + "<b>1拍目の音より必ず小さく、短く、帯域を上に置くこと。</b>"
        + "同じ強さ・同じ高さで鳴らすと山が2つになって、どちらが本番か分からなくなる。")]
    [SerializeField] AudioClip absorbArrivalClipOverride;

    [Tooltip("2拍目の音量。飲み込んだ瞬間（Absorb Volume）より必ず下に置く。")]
    [SerializeField, Range(0f, 2f)] float absorbArrivalVolume = 1f;

    [Tooltip("2拍目のピッチ。上げすぎると金属質になって『弾いた』に寄る。")]
    [SerializeField, Range(0.5f, 1.5f)] float absorbArrivalPitch = 1f;

    [Tooltip("飲んだあと手元へ戻る間、渦をどれだけ開いたまま残すか（1 で全開、0 で閉じきる）。\n\n"
        + "0 にすると飲んで 0.1 秒で渦が画面から消え、衝撃波だけが残って『爆発した』に見える。"
        + "半開きで残すと、渦が掴んだ物を持って帰ってくる絵になる。")]
    [SerializeField, Range(0f, 1f)] float absorbCollapseKeepOpen = 0.45f;

    [Header("飲んだ物を手元へ引き戻す")]
    [Tooltip("ON: 飲んだ瞬間、口の位置に光の塊を出して、自分の手元まで引き戻す（DrainHoleStolenOrb）。\n\n"
        + "<b>後方カメラでは、奥（3m 先）で飲んで奥で消えると決着が読めない。</b>"
        + "奪う・引く系のアクションは、決着をカメラの手前へ持ってくるのが定石 ―― 手前に来る物は画面の中で大きくなる。"
        + "尺は回収（Absorb Collapse Seconds Unscaled）と同じなので、手に届く瞬間と2拍目が重なる。")]
    [SerializeField] bool absorbStolenOrb = true;

    [Tooltip("塊の大きさ（m）。")]
    [SerializeField, Range(0.1f, 2f)] float absorbStolenOrbSize = 0.9f;

    [Tooltip("口で掴んで震えている秒数（実時間）。弾が口に飲まれきるまで（約 0.16s）待ってから引き始める。")]
    [SerializeField, Range(0f, 0.3f)] float absorbStolenOrbHoldSeconds = 0.14f;

    [Tooltip("口から手までの弧の高さ（m）。0 でまっすぐ。")]
    [SerializeField, Range(0f, 1.5f)] float absorbStolenOrbArc = 0.35f;

    [Tooltip("塊の芯の色（HDR）。紫の渦の上で見分けがつくよう、白に近く抜く。尾とにじみは衝撃波の色を使う。")]
    [SerializeField, ColorUsage(true, true)] Color absorbStolenOrbCoreColor = new(3.0f, 2.6f, 3.6f, 1f);

    [Header("飲んだ瞬間のカメラ（口へ寄って、手へ戻る）")]
    [Tooltip("ON: 飲んだ瞬間に画角を狭めて口の方へ視線を振り、引き戻される光の塊を追って体へ戻る（DrainHoleCameraFocus）。\n\n"
        + "後方カメラの『奪う・引く』は、視線を奥 → 手前へ運ぶのが肝。"
        + "描画の間だけ掛けるので、追従カメラの計算や照準には影響しない。")]
    [SerializeField] bool absorbCameraFocus = true;

    [Tooltip("掴む瞬間に画角を何度狭めるか（寄り）。")]
    [SerializeField, Range(0f, 20f)] float absorbCameraGrabZoomDegrees = 7f;

    [Tooltip("塊が手に届く瞬間に画角を何度広げるか（引き）。すぐ戻る。")]
    [SerializeField, Range(0f, 10f)] float absorbCameraArrivalWidenDegrees = 3f;

    [Tooltip("口・塊への角度のうち、どれだけ視線を振るか（0..1）。振り切ると体が画面から外れて酔う。")]
    [SerializeField, Range(0f, 1f)] float absorbCameraLookFraction = 0.35f;

    [Tooltip("視線を振る上限（度）。")]
    [SerializeField, Range(0f, 20f)] float absorbCameraLookMaxDegrees = 6f;

    [Header("飲み込んだ瞬間に世界を引く")]
    [Tooltip("飲み込んだ瞬間、画面の周りを一瞬暗く締める濃さ（0 で無し）。\n\n"
        + "<b>光らせるのではなく暗くする。</b>渦は『奪う』技なので、周りの光を吸う方が動詞に合う。"
        + "白・紫の全画面フラッシュは渦が濁って見えなくなったので不採用（9/15）。"
        + "暗くすると HDR で光っている渦だけが浮く。")]
    [SerializeField, Range(0f, 1f)] float absorbVignettePeak = 0.6f;

    [Tooltip("暗いまま保つ秒数（実時間）。")]
    [SerializeField, Range(0f, 0.3f)] float absorbVignetteHoldSeconds = 0.07f;

    [Tooltip("元の明るさへ戻る秒数（実時間）。")]
    [SerializeField, Range(0.05f, 1f)] float absorbVignetteReleaseSeconds = 0.34f;

    [Tooltip("飲み込んだ瞬間、世界の SFX をこの倍率まで一気に落とす（吸収音・渦ループ・2拍目は NoDuck なので残る）。\n\n"
        + "スロー中の既存ダック（SFX 0.55）だけでは『少し小さくなった』止まりで、『音が抜けた』にならなかった。")]
    [SerializeField, Range(0f, 1f)] float absorbWorldSfxPunch = 0.08f;

    [Tooltip("同じく BGM の倍率。")]
    [SerializeField, Range(0f, 1f)] float absorbWorldBgmPunch = 0.04f;

    [Tooltip("落としたまま保つ秒数（実時間）。ヒットストップ（0.1s）より少し長く。")]
    [SerializeField, Range(0f, 0.5f)] float absorbWorldPunchHoldSeconds = 0.14f;

    [Tooltip("戻る秒数（実時間）。戻りの途中で吸収スローの通常ダックに合流する。")]
    [SerializeField, Range(0.05f, 1.5f)] float absorbWorldPunchReleaseSeconds = 0.5f;

    [Header("発動中のカメラ回り込み")]
    [Tooltip("ON: 発動中だけカメラが横へ回り込む。\n\n"
        + "<b>三人称の追従カメラと前方へ伸びる技は、構図として最悪の組み合わせ。</b>"
        + " 技は短縮法で潰れ、一番大事な『手から生えている』根元は自分の胴体で隠れ、"
        + " 技が体の向こう側にあるので背景の飾りとして読まれる。"
        + " メッシュをどれだけ作り込んでも、<b>そもそも見えていない</b>ので届かない。\n\n"
        + " 短いあいだ斜め横へ回り込むと、作った形が初めて画面に出る。"
        + " アクションゲームが必殺技でカメラを振るのは、この構図問題を避けるため。")]
    [SerializeField] bool castCameraFraming = true;

    [Tooltip("肩越しに横へずらす量（m）。正で右、負で左。\n\n"
        + "<b>これが構図問題の本命。</b>ずらすと体が画面の端へ寄って中央が空くので、"
        + "技が体に隠れなくなる。しかも<b>向きを変えないので操作感を壊さない</b> ――"
        + "撃つ系のゲームが回り込みではなくこれを使うのはそのため。\n\n"
        + "正（右）にすると体が画面の左へ寄り、右側が空く ――"
        + "撃つ系のゲームで一般的な右肩構えの配置。\n\n"
        + "<b>効きが強いので小さく取る。</b>1m ずらすと、キャラは画面幅の"
        + "2割近く動く。狙いは『画面中央の線に右肩が当たる』くらいで、"
        + "そこから外れると端に押し出されて見切れる。")]
    [SerializeField, Range(-3f, 3f)] float castFramingShoulder = 0.25f;

    [Tooltip("前後に動かす量（m）。正で寄る、<b>負で引く</b>。\n\n"
        + "<b>既定は 0（寄らない）。</b>\n"
        + "寄ると迫力は出るが、発動と同時に画面が近づくので"
        + "『吸い込んだらズームした』と読まれる ―― 技の見せ場を作るはずの動きが、"
        + "毎回同じところで入る余計な演出になる。\n\n"
        + "構図の問題は肩ずらしだけで解けているので、ここは足さなくてよい。"
        + " どうしても動かすなら<b>負（引き）</b>にする ――"
        + "技だけ大写しにしても、誰が出しているのか分からない絵になる。")]
    [SerializeField, Range(-4f, 4f)] float castFramingPushIn;

    [Tooltip("回り込む角（度）。<b>既定は 0（使わない）。</b>\n\n"
        + "回り込むと画面の向きが変わるので、操作している方向と画面の方向がずれる。"
        + "肩ずらしで足りるなら 0 のままにすること。")]
    [SerializeField, Range(-80f, 80f)] float castFramingYaw;

    [Tooltip("画角の変化（度）。負で寄る。\n\n"
        + "<b>既定は 0。</b>肩ずらしと引きで構図は取れているので、"
        + "ここまで絞ると二重に寄って全身が入らなくなる。")]
    [SerializeField, Range(-30f, 30f)] float castFramingFovDelta;

    [Tooltip("カメラを持ち上げる量（m）。\n\n"
        + "<b>向きは変えずに位置だけ上げる</b>ので、上げるほど被写体が画面の下へ流れる。"
        + " 見下ろすために向きを作り直すと、追従カメラが元々どこを向いていたかを捨てることになり、"
        + "構えによっては真下を向く。既定は 0。")]
    [SerializeField, Range(-1f, 2f)] float castFramingLift;

    [Tooltip("回り込むまでの秒数（実時間）。短いほど『振り向かされた』感じになる。")]
    [SerializeField, Range(0.02f, 0.6f)] float castFramingInSeconds = 0.12f;

    // 留まる長さは<b>持たない</b>。技が終わるまで構えたままにする ――
    // 尺を決め打ちにすると、押しっぱなしで技が伸びたときにカメラだけ先に戻る。

    [Tooltip("元へ戻るまでの秒数（実時間）。戻りは長めにしないと酔う。")]
    [SerializeField, Range(0.05f, 1.5f)] float castFramingOutSeconds = 0.45f;

    [Header("ADS カメラ（発動中だけ少し寄って右肩越し）")]
    [Tooltip("ON: 溜め始めから技が消えきるまで、追従カメラの距離をこれだけ縮める。\n"
        + "向き・画角は触らない。距離と肩ずらしは追従カメラ自身が計算に入れるので、"
        + "壁判定もなめらかさもそのまま効いて、カメラが揺れない。\n"
        + "ON のときは上の castFraming*（発動時の肩ずらし）は使わない。")]
    [SerializeField] bool castCameraAds = true;

    [Tooltip("寄せる距離（m）。追従距離 4.2m からこれだけ近づく。")]
    [SerializeField, Range(0f, 3f)] float adsPushIn = 1.8f;

    [Tooltip("横へずらす量（m）。正で右肩越し（フォートナイト式）。キャラが画面の左へ寄って、中央の照準が空く。向きは変えない。")]
    [SerializeField, Range(-1.5f, 1.5f)] float adsShoulder = 1.15f;

    [Header("形の崩し")]
    [Tooltip("輪郭の崩し具合。0 で数式どおりの完全な回転体になる。\n\n"
        + "<b>整いすぎた円は、それだけで作り物に見える。</b>"
        + "自然物に完全な円は無いので、円であること自体が記号になってしまう。"
        + "どれだけ質感を作り込んでも『型で抜いた物』の印象が抜けないときは、"
        + "たいてい輪郭が綺麗すぎるのが原因。")]
    [SerializeField, Range(0f, 1f)] float vortexIrregularity = 0.22f;

    [Tooltip("円周方向の大きなうねりの数。3〜5 で手描きの丸のような崩れ方になる。"
        + " 増やすと細かい凸凹になり、崩しというよりギザギザに見える。")]
    [SerializeField, Range(1, 12)] int vortexLobes = 3;

    [Tooltip("口の縁の破れ具合。0 だと真円でぴったり終わる。\n\n"
        + "角度ごとに終わる位置をずらして、ちぎれた縁にする。"
        + " 切り口が綺麗すぎると、渦ではなく『穴の開いた板』に見える。")]
    [SerializeField, Range(0f, 0.6f)] float vortexTipTear = 0.22f;

    [Tooltip("破れ目のぼかし。小さいとパキッと欠け、大きいと溶けるように消える。")]
    [SerializeField, Range(0.005f, 0.3f)] float vortexTipTearSoftness = 0.05f;

    [Header("竜巻の実体感と透け方")]
    [Tooltip("面そのものの不透明度。\n\n"
        + "<b>0 だと筋しか存在しない。</b>筋と筋の間が素通しになるので、"
        + "『透明で何も見えない』状態になる ―― 渦が物としてそこに無い。"
        + "暗い本体を張ってその上に筋を光らせると、黒いシルエットの上を"
        + "光の筋が走る絵になって固さが出る。\n\n"
        + "下げると空気の渦、上げると実体のある物になる。")]
    [SerializeField, Range(0f, 1f)] float vortexBodyOpacity = 0.85f;

    [Tooltip("手前の壁をどれだけ透かすか。\n\n"
        + "<b>ここが漏斗を成立させている。</b>面で渦を作ると、不透明のままでは"
        + "手前の壁が向こう側を隠して『回っている円盤』にしかならない ――"
        + "以前この作りをやめた理由がそれだった。\n\n"
        + "視線に対して正面を向いている所（＝手前の壁）だけを薄くし、"
        + "寝ている所（＝縁のシルエットと、穴の向こうに見える奥の壁）を残すと、"
        + "手前の壁越しに喉の奥が見える。0 にすると不透明に戻り、当時の症状も戻る。")]
    [SerializeField, Range(0f, 1f)] float vortexFacingFade = 0.18f;

    [Tooltip("透け方の効き。上げるほど、正面を向いている面が急に消える。")]
    [SerializeField, Range(0.5f, 6f)] float vortexFacingPower = 2f;

    [Tooltip("上下に向けられる限界（度）。90 にすると真下・真上まで向く。"
        + " 大きくしすぎると自分の足元へ出せてしまう。")]
    [SerializeField, Range(0f, 89f)] float maxPitchDegrees = 70f;

    [Tooltip("カーソルのレイが物に当たっても、狙点は<b>カメラからこれだけ先</b>に置く（m）。\n\n"
        + "レイはカメラ（目の高さ 1.95m）から出るが、渦は手（1.25m あたり）から出る。"
        + " 目の前の敵にレイが当たると狙点が手のすぐ前に来て、"
        + " その 0.4m ほどの高さの差が短い水平距離で割られ、大きな仰角に化ける ――"
        + " 敵まで 1.5m で +14°、0.8m で +34°。押し出しは 3m しかないので、"
        + " +30° 出れば渦は敵の 1.5m 上を素通りする。\n\n"
        + " 狙点を同じレイの十分先へ置けば、向きはカーソルが指す方向そのものに収束する。"
        + " 短くすると近距離で上へ跳ね、長くするとカメラ方向そのままになって"
        + " 「何を狙ったか」より「どこを向いているか」で決まるようになる。")]
    [SerializeField, Min(1f)] float minAimRayDistanceMeters = 8f;

    [Header("押し出し")]
    [Tooltip("前方へ進む距離（m）。振り下ろしに間に合う距離で、かつ本体から離れる距離。")]
    [SerializeField, Min(0.1f)] float travelDistanceMeters = 3.0f;

    [Tooltip("その距離を進みきるまでの秒数（実時間）。短いほど『押し出した』になる。")]
    [SerializeField, Min(0.05f)] float travelSecondsUnscaled = 0.35f;

    [Tooltip("進みきったあと、その場に留まって判定を持ち続ける秒数（実時間）。"
        + " ここが実質の『見てから間に合う』猶予になる。長くすると押し得になる。")]
    [SerializeField, Min(0f)] float holdSecondsUnscaled = 0.15f;

    [Header("渦の口（判定 Box）")]
    [Tooltip("出た瞬間の大きさ（m）。手の中の点にすぎない状態。")]
    [SerializeField] Vector3 startSize = new(0.35f, 0.35f, 0.30f);

    [Tooltip("開ききったときの大きさ（m）。X / Y = 口の直径 / Z = 漏斗の深さ。"
        + " ここは『どこまで届くか』であって『何を飲み込めるか』ではない。"
        + " 口より大きい攻撃でも、口に入りさえすれば飲み込む。")]
    [SerializeField] Vector3 endSize = new(2.0f, 1.8f, 0.60f);

    [Tooltip("渦の見た目の太さの倍率（判定 Box はそのまま）。1 で前のまま。\n"
        + "2026-10-19: 口が身長の約 2 倍あり『目の前に置かれた紫の塊』に見えたので、ルイージマンション3 の吸引（相手側でも身長の 0.6〜0.8 倍）に合わせて縮める。")]
    [SerializeField, Range(0.2f, 1f)] float vortexVisualRadiusScale = 1f;

    [Header("引っ張り合い（渦が腕と一緒にうねる・2026-10-19）")]
    [Tooltip("ON: 渦の口が手の動きに遅れて付いてきて、ホースのように傾き・揺れる。弾が粘っている間は大きく暴れる。OFF で前のまま（判定と同じ向きで真っ直ぐ）。")]
    [SerializeField] bool vortexTugFollow = false;
    [Tooltip("いつもの口の揺れ（m）。")]
    [SerializeField, Range(0f, 1f)] float vortexMouthSway = 0.12f;
    [Tooltip("弾が粘っている間の口の揺れ（m）。")]
    [SerializeField, Range(0f, 1.5f)] float vortexMouthSwayStruggle = 0.45f;
    [Tooltip("揺れの速さ（Hz）。粘っている間はこの 2.5 倍。")]
    [SerializeField, Range(0.1f, 6f)] float vortexMouthSwayHz = 1.4f;
    [Tooltip("口が手に遅れて付いてくる時間（秒）。大きいほどホースが重い。")]
    [SerializeField, Range(0f, 0.5f)] float vortexMouthLagSeconds = 0.12f;
    [Tooltip("弾が粘っている間、漏斗が弾の方へ伸び縮みする量（割合）。")]
    [SerializeField, Range(0f, 0.6f)] float vortexStruggleStretchPulse = 0.18f;
    Vector3 tugMouthSmoothed; bool tugMouthInit; Vector3 tugMouthVel;

    [Header("生き物の体（曲がる・呼吸・ぜん動・2026-10-19）")]
    [Tooltip("ON: 渦の体が手→先端の曲線に沿って曲がる。手が動くと、根元から先端へ遅れて伝わり、先端が最後に追いつく（ムチ）。"
        + "獲物がいない間も先端がゆっくり首を振る。OFF で前のまま（一直線）。")]
    [SerializeField] bool vortexBodyBend = false;
    [Tooltip("1/3・2/3・先端の遅れ（秒）。先ほど大きくすると、先端が最後に追いつく。")]
    [SerializeField] Vector3 vortexBendLag = new(0.05f, 0.11f, 0.19f);
    [Tooltip("先端が首を振る大きさ（m）。弾が粘っている間は 2.5 倍。")]
    [SerializeField, Range(0f, 1f)] float vortexBendSway = 0.22f;
    [SerializeField, Range(0.05f, 4f)] float vortexBendSwayHz = 0.6f;
    [Tooltip("曲がりの上限（m）。")]
    [SerializeField, Range(0.1f, 3f)] float vortexBendMax = 1.2f;
    [Tooltip("呼吸: 太さの増減（割合）。0 で無し。")]
    [SerializeField, Range(0f, 0.4f)] float vortexBreath = 0f;
    [SerializeField, Range(0.1f, 4f)] float vortexBreathHz = 1.25f;
    [Tooltip("ON: 飲んだ瞬間、ふくらみが先端→手へ運ばれる（ぜん動）。中を吸った魔法の色の光が通る。")]
    [SerializeField] bool gulpPeristalsis = false;
    [SerializeField, Range(0.1f, 1f)] float peristalsisSeconds = 0.32f;
    [SerializeField, Range(0f, 1f)] float peristalsisBulge = 0.45f;
    [SerializeField, Range(0.02f, 0.6f)] float peristalsisWidth = 0.14f;
    [SerializeField, Range(0f, 3f)] float peristalsisGlow = 1.2f;
    [Tooltip("食いつき: 弾を掴んだ瞬間に先端（口）が大きく開いて太り、粘っている間は噛むように脈打ち、飲みきると閉じてふくらみが手へ運ばれる。0 で無し。")]
    [SerializeField, Range(0f, 2f)] float tipBiteSwell = 0f;
    [SerializeField, Range(0.02f, 0.3f)] float tipBiteOpenSeconds = 0.06f;
    [SerializeField, Range(0.02f, 0.4f)] float tipBiteCloseSeconds = 0.1f;
    [SerializeField, Range(0f, 0.6f)] float tipBiteChew = 0.18f;
    [Tooltip("魔法陣・突進（ゴロツキ）を吸ったときの先の膨らみの倍率（2026-10-20 本人「ごろつきの突進を吸ったときもドレインホールの先を大きくしよう」）。1 で弾と同じ。")]
    [SerializeField, Range(1f, 3f)] float tipBiteCircleScale = 1.8f;
    [Tooltip("魔法陣・突進を吸ったとき、膨らんだままにする最短の秒数（弾は飲み込む時間だけ。陣は一瞬で吸うので短すぎて見えなかった）。")]
    [SerializeField, Range(0f, 0.8f)] float tipBiteCircleHoldSeconds = 0.3f;

    [Header("魔法陣が剥がれて吸い込まれる（2026-10-20）")]
    [Tooltip("ON: 魔法陣を吸ったとき、消さずに外側の層から順に剥がれて口へ吸い込ませる（MagicCircleController.BeginDrain）。ゴクンは中心の層が着いた瞬間。OFF で前のまま（すぐ消える）。")]
    [SerializeField] bool circlePeel = true;
    [Tooltip("剥がれ始めから、中心の層が口に着くまで（実時間）。")]
    [SerializeField, Range(0.2f, 1.2f)] float circlePeelSeconds = 0.6f;
    [Tooltip("吸い込む先: 口から手の方へ、渦の奥へ何 m 入った所か。")]
    [SerializeField, Range(0f, 2f)] float circlePeelThroatDepth = 0.9f;
    [Tooltip("粒に砕ける魔法陣（ShatterOnAbsorb）が、陣の形のまま光って止まっている秒数。弾と同じ 0.12 秒だと一瞬で消えて「取れたか分からない」だった（2026-11-05）。")]
    [SerializeField, Range(0f, 0.6f)] float circleShatterHoldSeconds = 0.26f;
    [Tooltip("ON: 吸った魔法陣を敵から外し、形のまま口の前まで運んでから粒に砕く（2026-11-05 本人案）。OFF でその場で砕く。")]
    [SerializeField] bool circleCarryToMouth = true;
    [Tooltip("口の前まで運ぶ秒数（実時間）。遠いほど少し長く（距離 ÷ 14 秒を足す、上限 +0.35）。")]
    [SerializeField, Range(0.1f, 1f)] float circleCarrySeconds = 0.38f;
    [Tooltip("運び終わったときの魔法陣の半径（m）。口に収まる大きさ。")]
    [SerializeField, Range(0.15f, 1.2f)] float circleCarryEndRadius = 0.5f;
    [Tooltip("口のどれだけ前（m）で止めて砕くか。")]
    [SerializeField, Range(0f, 1.5f)] float circleCarryFrontOffset = 0.45f;
    [Tooltip("口の前に着いてから粒が流れ込み始めるまで、陣の形で光って止まる秒数。")]
    [SerializeField, Range(0f, 0.4f)] float circleCarryShatterHold = 0.08f;

    [Header("吸えた魔法が粒になって流れ込む（2026-10-21）")]
    [Tooltip("ON: 吸えた火球・魔法陣が、元の色の細かい光の粒にほどけて渦の奥へ流れ込む（AbsorbDissolveFx）。粒は渦の側ではなく吸えたものから出る。")]
    [SerializeField] bool absorbDissolve = true;
    [Tooltip("粒の材質（両端が細い筋。M_DrainMouth_Shard）。空なら出さない。")]
    [SerializeField] Material absorbDissolveMaterial;
    [SerializeField, Range(0.1f, 3f)] float absorbDissolveDensity = 1f;
    [Tooltip("粒の色の明るさ（HDR）。光って見えるように 1 より大きく。")]
    [SerializeField, Range(0.5f, 8f)] float absorbDissolveIntensity = 3f;
    [Tooltip("粒が渦の奥へ着くまで（実時間・秒）。")]
    [SerializeField, Range(0.1f, 1f)] float absorbDissolveFlySeconds = 0.32f;

    public bool AbsorbDissolveOn => absorbDissolve && absorbDissolveMaterial != null;

    [Header("スタミナで口が弱る（2026-10-21）")]
    [Tooltip("ON: 押しっぱなしで口を開けている間、スタミナが減るほど口（見た目だけ）が縮み、残り少ないと震え、渦の音が上ずる。スタミナが尽きて閉じたときは、煙を吐いて『ぷしゅ』としぼみ、手が煙を上げる。判定の大きさは変えない。")]
    [SerializeField] bool staminaMouthFeedback = true;
    [Tooltip("スタミナ 0 のときの口の見た目の大きさ（倍）。")]
    [SerializeField, Range(0.3f, 1f)] float lowStaminaMouthScale = 0.7f;
    [Tooltip("この割合を切ったら口が震え始める（もう閉じる）。")]
    [SerializeField, Range(0f, 0.6f)] float lowStaminaWarnRatio = 0.3f;
    [Tooltip("震えの大きさ（口の大きさに対する割合）。0 で震えない（10/21 本人「点滅の方が良くない？」→ 点滅に変えた）。")]
    [SerializeField, Range(0f, 0.3f)] float lowStaminaTremble = 0f;
    [Tooltip("残り少ないとき、渦と口の光が点滅する。暗いときの明るさ（1 で点滅しない）。")]
    [SerializeField, Range(0f, 1f)] float lowStaminaBlinkDim = 0.2f;
    [Tooltip("点滅の速さ（回/秒）。左が点滅し始め、右がスタミナ 0 の直前。")]
    [SerializeField] Vector2 lowStaminaBlinkHz = new Vector2(3f, 9f);
    [Tooltip("スタミナ 0 に近づくと、渦の音の高さをこれだけ上げる（1 = 1 オクターブ）。")]
    [SerializeField, Range(0f, 1f)] float lowStaminaPitchRise = 0.3f;
    [Tooltip("スタミナが尽きて閉じたときの音（ぷしゅ）。空なら鳴らさない。")]
    [SerializeField] AudioClip staminaFizzleClip;
    [SerializeField, Min(0f)] float staminaFizzleVolume = 1f;
    [Tooltip("しぼんだときの煙の材質。空なら煙を出さない。")]
    [SerializeField] Material staminaFizzleSmokeMaterial;
    [Tooltip("しぼんだ後、手から煙が上がる時間（秒）。")]
    [SerializeField, Range(0f, 3f)] float staminaFizzleHandSmokeSeconds = 1.4f;
    [Tooltip("スタミナが減るほど、渦の筋が手元から口へ向かってこの色に染まっていく（10/21 本人「手の方からオレンジ色になってく」）。")]
    [SerializeField] bool staminaTiredTint = true;
    [SerializeField, ColorUsage(false, true)] Color staminaTiredColor = new Color(1f, 0.40f, 0.06f, 1f);
    [Tooltip("この割合を切ったら手元から染まり始める。0 で口まで染まり切る。")]
    [SerializeField, Range(0.1f, 1f)] float staminaTiredStartRatio = 0.9f;
    [Tooltip("この割合まで減ったら口まで染まり切る。")]
    [SerializeField, Range(0f, 0.5f)] float staminaTiredFullRatio = 0.12f;

    float _staminaVisualMul = 1f;
    float _staminaPitchMul = 1f;
    float _staminaBlinkMul = 1f;
    float _staminaBlinkPhase;
    float _staminaTired; // 0=染まっていない / 1=口まで染まった
    static readonly int TiredId = Shader.PropertyToID("_Tired");
    static readonly int TiredColorId = Shader.PropertyToID("_TiredColor");

    /// <summary>手元からどこまでオレンジに染まったか（0..1）。DrainHoleMouthVisual も読む。</summary>
    public float StaminaTired01 => staminaTiredTint ? _staminaTired : 0f;
    public Color StaminaTiredColor => staminaTiredColor;

    /// <summary>渦・口の光の倍率（スタミナ残り少ないときの点滅）。DrainHoleMouthVisual も読む。</summary>
    public float StaminaGlowMul => _staminaBlinkMul;

    /// <summary>吸えたものを粒にほどいて渦の奥へ流す。<paramref name="delay"/> は形を残して抵抗させる時間。</summary>
    [Header("吸えたら体が光り、粒が体を伝って手元へ（2026-10-21）")]
    [Tooltip("吸えた瞬間、渦の体が光り、その明るい所が口から手元へ流れる。")]
    [SerializeField] bool absorbBodyFlash = true;
    [SerializeField, ColorUsage(false, true)] Color absorbBodyFlashColor = new Color(0.90f, 0.80f, 1f, 1f);
    [SerializeField, Range(0f, 4f)] float absorbBodyFlashGain = 1.6f;
    [SerializeField, Range(0.1f, 1.5f)] float absorbBodyFlashSeconds = 0.5f;
    [Tooltip("吸えた物の色の光の粒が、渦の体に沿って口から手元へ運ばれる。")]
    [SerializeField] bool absorbBodyFlow = true;
    [SerializeField, Range(4, 300)] int absorbBodyFlowCount = 140;
    [Tooltip("粒を口へ流し込み続ける時間（秒）。")]
    [SerializeField, Range(0.01f, 1f)] float absorbBodyFlowEmitSeconds = 0.22f;
    [Tooltip("粒が口から手元まで運ばれる時間（秒）。")]
    [SerializeField, Range(0.1f, 1.5f)] float absorbBodyFlowSeconds = 0.55f;
    [SerializeField, Range(0.5f, 10f)] float absorbBodyFlowIntensity = 3.5f;

    [Header("ゴクンの振り分け（2026-10-21）")]
    [Tooltip("段で演出を振り分ける。普通はほどける粒・体の光・体を伝う粒・揺れだけ。\n大きい魔法はぜん動・口の粒・衝撃波・カメラ寄りを足す。ジャストだけ全部（手元へ戻る光の塊も）。\nOFF で前のまま（毎回全部）。")]
    [SerializeField] bool gulpTierGating = true;

    /// <summary>粒が手元に届く（実時間）。奪ったアイコンはこれを待ってから出る。</summary>
    public static float AbsorbArriveUnscaled = -1f;

    static readonly int FlashId = Shader.PropertyToID("_Flash");
    static readonly int FlashPosId = Shader.PropertyToID("_FlashPos");
    static readonly int FlashColorId = Shader.PropertyToID("_FlashColor");

    float biteStartUnscaled = -99f, biteGulpUnscaled = -99f, biteScale = 1f;
    static readonly int TipSwellId = Shader.PropertyToID("_TipSwell");
    /// <summary>食いつきで先端が太っている量（0〜）。口の輪も同じだけ大きくする。</summary>
    public float TipSwell { get; private set; }
    readonly Vector3[] bendPos = new Vector3[3];
    readonly Vector3[] bendVel = new Vector3[3];
    bool bendInit;
    static readonly int BendAId = Shader.PropertyToID("_BendA");
    static readonly int BendBId = Shader.PropertyToID("_BendB");
    static readonly int GulpPosId = Shader.PropertyToID("_GulpPos");
    static readonly int GulpAmpId = Shader.PropertyToID("_GulpAmp");
    static readonly int GulpWidthId = Shader.PropertyToID("_GulpWidth");
    static readonly int GulpColorId = Shader.PropertyToID("_GulpColor");
    static readonly int BreathId = Shader.PropertyToID("_Breath");
    static readonly int BreathHzId = Shader.PropertyToID("_BreathSpeed");

    [Tooltip("開き方。左が出た瞬間、右が進みきったとき。\n\n"
        + "<b>0 の時点の値が『最初からどれだけ大きいか』。</b>"
        + " ここが 0.85 だと出た瞬間にほぼ開ききっていて、"
        + "『だんだん大きくなる』ではなく『ずっと大きい』に見える。\n\n"
        + " かといって低くしすぎると、前半は箱が小さすぎて何も拾えず"
        + "『終わり際にしか吸えない』技になる。押し出しは 0.2 秒台なので、"
        + " 0.25 前後から立ち上げると、育つ感じが出て判定の穴も実用上出ない。")]
    [SerializeField] AnimationCurve expandCurve = BuildOpenCurve();

    /// <summary>
    /// 手元から育っていく曲線。
    ///
    /// <b>以前は 0 の時点で 0.85 から始めていた。</b>
    /// 「開く過程は見せ場ではない、見せ場は前進」という判断だったが、
    /// 実際に動かすと出た瞬間から最大の大きさで居座るので、
    /// 開いた感じも育った感じも出ず、ただ<b>大きい物が現れる</b>だけになっていた。
    ///
    /// この曲線は travelSeconds に対する<b>相対</b>時間で引かれるので、
    /// 押し出しが速ければ開くのも速い。押し出しが 0.22 秒なら、
    /// この立ち上がりも 0.22 秒で終わる ―― 十分に速い。
    /// </summary>
    static AnimationCurve BuildOpenCurve() => new(
        new Keyframe(0f, 0.25f, 2.6f, 2.6f),
        new Keyframe(0.55f, 0.9f, 0.7f, 0.7f),
        new Keyframe(1f, 1f, 0f, 0f));

    [Header("長押しで維持")]
    [Tooltip("ON: R を押しっぱなしにしている間、スタミナを払って渦を開いたままにする。\n\n"
        + "<b>単押しは今までどおり</b>（無消費で規定時間だけ出る）。\n"
        + "長押しは知った人だけが得をする第2層で、初心者は一生知らなくてもよい。")]
    [SerializeField] bool allowHoldSustain = true;

    /// <summary>
    /// 長押しで維持できるか。スペルイーターのとき（<see cref="SpellEaterVisual.AnyActive"/>）は単押しだけ（2026-11-05 本人
    /// 「なぜか長押しでできちゃうよ？仕様が前のままだよ？」→ 設計 design/ドレインホール_単押し侵食_設計.md の「単押しのみ」）。
    /// </summary>
    bool AllowHold => allowHoldSustain && !SpellEaterMode;

    /// <summary>スペルイーターに差し替えているか。単押しだけ・押した瞬間の向きで固定・口は動かせない。</summary>
    /// <summary>
    /// スペルイーター（生き物の口）のときは、渦時代の「綱引き」の揺れ（口の横揺れ・伸び縮み・渦の首振り・腕の引っ張りとくねり）を全部止める（2026-11-05）。
    /// 首はばねで口を追いかけるので、揺れを拾って増幅し、吸うたびにのたうち回って見えていた。
    /// </summary>
    public static bool CalmMaw => SpellEaterMode && calmMawInSpellEater;
    public static bool calmMawInSpellEater = true;

    public static bool SpellEaterMode => SpellEaterVisual.AnyActive;

    [Tooltip("維持中の消費（毎秒）。ダッシュ（20/秒）より明確に重くする。\n"
        + "最大100・発動コスト15なら、何も吸えなければ約2.1秒で息切れする。")]
    [SerializeField, Min(0f)] float sustainStaminaPerSecond = 40f;

    [Tooltip("発動（構えを出した瞬間）の消費。単押し・長押しの両方に掛かる。\n\n"
        + "0 だと単押しが完全に無料になり、『とりあえず連打で置いておく』が"
        + "リスクなしの最適解になってしまう。ここに固定費を置くことで、"
        + "空撃ちが目に見えて損をする形にする。")]
    [SerializeField, Min(0f)] float activationStaminaCost = 15f;

    [Tooltip("維持できる上限（実時間）。0 で無制限（スタミナが尽きるまで）。")]
    [SerializeField, Min(0f)] float maxSustainSeconds;

    [Tooltip("ON: 押しっぱなしにしている間、渦がカメラの向きへ追従する。\n\n"
        + "押した瞬間に向きを固定する設計は『1回だけ出して受ける』技のものだった。"
        + "数秒構えていられるようになった以上、固定したままでは"
        + "「振り向いても口が付いてこない盾」になって成立しない。")]
    [SerializeField] bool followAimWhileHeld = true;

    [Tooltip("ON: 指を離した後も、渦がしまわれるまで手と狙いに付いてくる（押している間と同じ）。\n"
        + "OFF: 離した瞬間に手から切り離し、その場に置いていく（以前の「単押しは置く」）。2026-10-08 自分の指示で既定 ON。")]
    [SerializeField] bool followAfterRelease = true;

    [Tooltip("追従の旋回速度（度/秒）。<b>0（即座に一致）が既定。</b>\n\n"
        + "ここで遅らせてはいけない。視点は普通に動くのに渦だけ遅れて付いてくると、"
        + "『見ている方向と口の向きが常にズレている』状態になって操作感が壊れる。\n"
        + "重さを出したいときは下の Look Speed Multiplier で"
        + "<b>視点そのもの</b>を遅くする。そうすれば画面中央と口の向きは一致したまま。")]
    [SerializeField, Min(0f)] float sustainTurnDegreesPerSecond;

    [Tooltip("押しっぱなしの間の移動速度の倍率。構えたまま走り回れないようにする。")]
    [SerializeField, Range(0.1f, 1f)] float moveSpeedMultiplierWhileHeld = 0.55f;

    [Header("口を手で動かす（2026-10-27）")]
    [Tooltip("ON: 渦を出している間は視点を止め、マウス／右スティックで口を動かす。体は口のほうを向き、押している間は足が止まる。\n"
        + "OFF: 以前どおり、口は画面中央の照準に付いてくる（カメラごと回す）。")]
    [SerializeField] bool steerMouthWithLook = true;

    [Tooltip("視点を回す入力 1 度あたり、口が何度動くか。")]
    [SerializeField, Range(0.1f, 3f)] float steerLookScale = 1f;

    [Tooltip("口が画面の正面（カメラの向き）から左右へ動ける最大角度。")]
    [SerializeField, Range(10f, 90f)] float steerMaxYawFromCamera = 50f;

    [Tooltip("口がカメラの向きからこの角度を越えると、カメラがゆっくりそちらへ振れる（画面の外の敵を追うため）。")]
    [SerializeField, Range(5f, 80f)] float steerPanStartYaw = 30f;

    [Tooltip("カメラが振れる速さ（越えたぶんを 1 秒あたりどれだけ詰めるか）。")]
    [SerializeField, Min(0f)] float steerPanSharpness = 3f;

    [Tooltip("口の上下の範囲（度。正で上）。")]
    [SerializeField, Range(-60f, 0f)] float steerMinPitch = -25f;
    [SerializeField, Range(0f, 80f)] float steerMaxPitch = 55f;

    [Tooltip("口が狙いに追いつく速さ。小さいほど重く、ホースを振るように遅れて付いてくる。0 で即座。")]
    [SerializeField, Min(0f)] float steerFollowSharpness = 12f;

    [Tooltip("押して構えている間の移動速度の倍率（口を動かすモード）。0 で足を止める。\n"
        + "視点は止めたまま、歩いて位置は変えられる（2026-10-28 本人「視点は動かせないけど、移動はできる様に」）。")]
    [SerializeField, Range(0f, 1f)] float steerMoveSpeedMultiplier = 0.55f;

    [Tooltip("押しっぱなしの間、視点を回せる速さの<b>絶対上限</b>（度/秒）。0 で無制限。\n\n"
        + "倍率にしないのは、倍率だと感度を上げた人ほど速く回れてしまい、"
        + "マウスを速く振れば結局どこへでも向き直れるから。\n"
        + "度/秒で頭を打たせれば、感度も振り幅も関係なく全員が同じ速度になる。\n\n"
        + "<b>これが難易度ツマミ。</b>\n"
        + "大きい = どこから回り込まれても向き直れる（無双）\n"
        + "小さい = 最初にどこを向くか選ぶ必要がある（読み合い）\n"
        + "操作の難しさは変わらず、判断の難しさだけが変わる。\n\n"
        + "目安: 180 でゆるい、120 で重い、80 で振り向けない。")]
    [SerializeField, Min(0f)] float lookDegreesPerSecondWhileHeld = 120f;

    [Tooltip("維持中に立てる Animator の Bool。Cast レイヤーの構えポーズ"
        + "（hero_spellCastB のループ）へ入るための旗。\n\n"
        + "これが無いと、キャストのクリップが尺どおり終わった時点で棒立ちに戻り、"
        + "渦だけ出ているのに手を下ろしている絵になる。")]
    [SerializeField] string holdBoolParam = "DrainHoleHold";

    [Tooltip("飲み込んだ瞬間に引く Animator の Trigger。Cast レイヤーの押されポーズ"
        + "（hero_spellAbsorbPush ＝ hero_spellCastB を複製して上半身を後ろへ反らせたもの）へ入る。\n\n"
        + "<b>体が押し返されて初めて『重い物を受け止めた』になる。</b>"
        + "カメラと画面だけが揺れて本人が微動だにしないと、衝撃が画面の外で起きているように見える。"
        + "空にすると押されない。")]
    [SerializeField] string absorbPushTriggerParam = "DrainHoleAbsorbHit";

    int absorbPushTriggerId;
    bool hasAbsorbPushTrigger;

    [Header("後退（発動と同時に下がる）")]
    [Tooltip("ON: 渦を出すと同時に後ろへ跳ぶ。\n\n"
        + "何も吸えていない状態でも絵になるのが狙い。"
        + "その場で口が開くだけだと『置いただけ』にしか見えないが、"
        + "下がりながら口を残すと、それ自体がひとつの動作として成立する。\n\n"
        + "間合いの理屈とも合う。突進してくる敵に対して下がりながら口を置けば、"
        + "渦が敵を迎えに行くのではなく<b>敵が渦に飛び込んでくる</b>形になる。")]
    [SerializeField] bool backstepOnCast = true;

    [Tooltip("後退の距離（m）。回避は 4m なので、それより短くして"
        + "『逃げ』ではなく『間合いを作る』に留める。")]
    [SerializeField, Min(0f)] float backstepDistanceMeters = 2.6f;

    [Tooltip("後退にかける秒数（実時間）。短いほど鋭い。回避は 0.32 秒。")]
    [SerializeField, Min(0.05f)] float backstepSecondsUnscaled = 0.18f;

    [Header("クールダウンと成功後")]
    [Tooltip("再使用までの待ち（ゲーム内時間）。メニューやヒットストップで止まる。")]
    [SerializeField, Min(0f)] float cooldownSeconds = 3.0f;

    [Tooltip("回収成功後の追加無敵（実時間）。0 なら成立した1ヒットだけ無効。"
        + " 通過した攻撃は本体にはまだ届く（§4-7）ので、ここを伸ばしすぎるとシールドになる。")]
    [SerializeField, Min(0f)] float iFrameAfterSuccessSeconds = 0.5f;

    [Tooltip("回収が成立したあと、掴んで引き寄せて消えるまでの秒数（実時間）。"
        + " 判定は成立した瞬間に閉じるので、ここは見た目だけの尺。"
        + " 1キャストで受けられるのは1発だけ ―― 同時に複数来たら残りは本体に届く。")]
    [SerializeField, Min(0f)] float absorbCollapseSecondsUnscaled = 0.34f;

    [Tooltip("掴んだ瞬間に触手が巻き込む回転量（度）。"
        + " 開くときと同じ向きに巻くので、動きの規則が変わらず「締めた」に見える。")]
    [SerializeField, Range(0f, 1440f)] float absorbGrabSpinDegrees = 420f;

    [Tooltip("引き寄せの強さ。1 で手元まで完全に引き戻す、0 でその場に留まる。"
        + " 掴んだ物を手元へ持ってくる動きが「奪った」の実体になる。")]
    [SerializeField, Range(0f, 1f)] float absorbHaulToHand = 0.85f;

    [Tooltip("掴んだ瞬間に口が締まる量。1 で完全に閉じる。")]
    [SerializeField, Range(0f, 1f)] float absorbMouthClose = 0.8f;

    [Header("溜め")]
    [Tooltip("押してから渦が出るまでの秒数（実時間）。\n\n"
        + "<b>ほぼ 0 でよい。</b>パリィ・ガード系は押した瞬間に出るのが普通で、"
        + "溜めがあるのは別ジャンルの技。\n\n"
        + "元は 1.08（hero_spellCastA の尺）で、"
        + "『溜め中に狙い直せると必ず当たる技になる』ため照準を凍結する設計だった。"
        + "だが押しっぱなしで数秒構える技になり、追従を入れた時点でその理由は消えている。"
        + "残っていたのは発動の遅さだけだったので、ここは詰めてよい。\n\n"
        + "キャストのクリップは ResolveCastMotionSpeed が自動で早回しするので、"
        + "ここを縮めても手の突き出しは発動の瞬間に合う。")]
    [SerializeField, Min(0f)] float chargeSecondsUnscaled = 0.08f;

    [Tooltip("溜め中に体が向きを変える速さ（度/秒）。低いほど『ゆっくり向く』。"
        + " 溜め時間内に振り向ききれない速さにすると、真後ろへは出せない技になる。")]
    [SerializeField, Min(30f)] float bodyTurnDegreesPerSecond = 220f;

    [Tooltip("ON: 回避入力で溜めをキャンセルできる。クールダウンは戻らない。")]
    [SerializeField] bool cancelChargeOnDodge = true;

    [Tooltip("ON: 溜め中に攻撃を受けたら中断する。溜めている間は無防備、という約束。")]
    [SerializeField] bool cancelChargeOnDamage = true;

    [Tooltip("溜めのどこで渦が出るか（0〜1）。1 で溜めきってから、0.9 なら少し手前で出る。"
        + " 手が伸びきる寸前に出したほうが速く見えるので、既定は 1 より少し手前。")]
    [SerializeField, Range(0.3f, 1f)] float releaseAt01 = 0.92f;

    [Tooltip("キャストクリップのうち、実際に手を突き出している秒数。"
        + " hero_spellCastA は実測 0.25s で突き出し終わり、残り 0.8s はポーズ保持なので、"
        + " そのまま流すと『手が止まってから渦が出る』ことになる。"
        + " ここを基準にクリップを溜めの長さへ引き伸ばし、突き出しの終わりと発動を揃える。"
        + " 0 にすると引き伸ばさず等速で流す。")]
    [SerializeField, Min(0f)] float castMotionThrustSeconds = 0.25f;

    [Header("モーション")]
    [Tooltip("キャストモーションを流すレイヤー名。"
        + " 空か、見つからないときはレイヤーを使わず Base Layer の Trigger だけ撃つ。\n\n"
        + "<b>このレイヤーは上半身だけ（UpperBody_CastMask）。</b>\n"
        + "構えたまま歩ける技なので、脚は Base Layer のロコモーションに残さないと"
        + "『歩いているのに足が止まっている』になる。\n\n"
        + "マスクの境目は torsoControl の直下 ――\n"
        + "  hipsControl 側（腰・脚・IK）= ロコモーションが動かす\n"
        + "  spine 側（胸・首・腕・手）= キャストが動かす\n\n"
        + "hero_spellCastA / B は hips.002・torsoControl・両脚まで動かすクリップなので、"
        + "マスクが効いていないと脚がキャストのポーズで固まる。"
        + "torsoControl を上半身側に入れないのは、脚がその子だから ――"
        + "入れると胴を倒したぶん脚ごと持っていかれて歩きが壊れる。"
        + "胴の傾きは spine ぶんだけになるが、脚が動くことのほうが優先。\n\n"
        + "<b>このリグは Generic。</b>AvatarMask のヒューマノイド部位チェックは"
        + "Generic では<b>一切効かない</b>（Transform のパス一覧だけが読まれる）。"
        + "以前はその部位チェックだけが設定されていて、マスクが実質無効だった。")]
    [SerializeField] string castLayerName = "Cast";

    [Tooltip("レイヤーを混ぜ切るまでの秒数（実時間）。"
        + " 溜め開始で立ち姿からキャストへ移る時間なので、長いと出だしが鈍い。")]
    [SerializeField, Min(0f)] float castLayerFadeInSeconds = 0.08f;

    [Tooltip("レイヤーを抜くまでの秒数（実時間）。"
        + " 発動が終わって通常の移動へ戻る時間。短すぎるとカクッと戻る。")]
    [SerializeField, Min(0f)] float castLayerFadeOutSeconds = 0.22f;

    [Tooltip("溜め開始で撃つ Trigger。Animator に同名の Trigger がある場合だけ発火する。")]
    [SerializeField] string castTriggerParam = "DrainHoleCast";

    [SerializeField] Animator animator;

    [Header("ゲート")]
    [Tooltip("接地していないと出せない。")]
    [SerializeField] bool requireGrounded = true;

    [Tooltip("回避中は出せない。OFF にすると回避しながらでも出せる。")]
    [SerializeField] bool blockWhileDodging = true;

    /// <summary>渦の作り。触手（数本の管）か、竜巻（1枚の回転体）か。</summary>
    public enum VortexShape
    {
        /// <summary>数本の太い管が螺旋を描く。立体的なシルエットが強い。</summary>
        Tentacles = 0,

        /// <summary>手から伸びる1枚の回転体。連続していて、横から見ても形が残る。</summary>
        Tornado = 1,
    }

    [Header("見た目（手続き生成の黒渦）")]
    [Tooltip("渦の作り方。\n\n"
        + "<b>Tentacles</b> ―― 数本の太い管が螺旋を描く。立体感とシルエットが強い。"
        + " ただし独立した管なので、細くすると茶漉し、間隔を空けると"
        + "『切り離された腕』に見えやすい。\n\n"
        + "<b>Tornado</b> ―― 手から伸びる1枚の回転体。必ず1つの物に見え、"
        + "横から見ても形が残る。ただし面なので実体感が出にくく、"
        + "Body Opacity を上げないと薄く見える。\n\n"
        + "下のパラメータは<b>選んだほうだけ</b>効く。")]
    [SerializeField] VortexShape vortexShape = VortexShape.Tentacles;

    [Header("触手（Tentacles のとき）")]
    [Tooltip("触手の本数。\n\n"
        + "<b>巻き数とセットで決まる。</b>本数を減らして巻き数を増やすと"
        + "『チョココロネ』―― 1〜2本の太い帯が円錐に沿って巻きつく形になる。"
        + " 1本だと巻きの隙間が埋まって穴が読めなくなるので、2本を絡ませるのが下限。\n\n"
        + " 逆に本数を増やして巻き数を減らすと、花びらが並んだ形になる。")]
    [SerializeField, Range(1, 16)] int vortexTentacles = 2;

    [Tooltip("根元から先端までに巻く回数。1.0 で一周。\n\n"
        + "<b>1 未満だと巻いていない</b>ので、螺旋ではなく放射状の花びらに見える。"
        + " 2.5〜3.5 で円錐に巻きついた帯になり、奥行きが出て横から見ても形が残る。\n\n"
        + " ただし<b>太さとセット</b>で、太い管を強く巻くと螺旋同士が重なって"
        + "薔薇（キャベツ）になる。")]
    [SerializeField, Range(0.1f, 4f)] float vortexTurns = 2.8f;

    [Tooltip("触手の最大の太さ（単位の箱に対する比）。")]
    [SerializeField, Range(0.01f, 0.5f)] float vortexStrokeWidth = 0.22f;

    [Tooltip("管の断面の角数。4 で角ばり、8 以上で滑らか。"
        + " 太くすると少ない角数の面取りが目立つので、太さと一緒に上げる。")]
    [SerializeField, Range(3, 16)] int vortexTubeSides = 10;

    [Tooltip("口の手前で腕を<b>内側へ巻き戻す</b>量。\n\n"
        + "0 だと前方へ広がって終わるラッパになり、"
        + "『開いている』とは読めても『包んでいる』とは読めない。"
        + " 上げると腕が前方の空間を抱え込む檻になり、掴みに行っている形になる。\n\n"
        + " 上げすぎると口が閉じて中が見えなくなり、渦ではなく殻になる。")]
    [SerializeField, Range(0f, 0.9f)] float vortexCurl = 0.35f;

    [Tooltip("巻き戻しが始まる位置（0=根元 / 1=先端）。"
        + " 遅くするほど先端だけが内へ寄り、早くすると全体が丸く抱え込む。")]
    [SerializeField, Range(0.2f, 0.95f)] float vortexCurlStart = 0.62f;

    [Tooltip("<b>根元の太さ</b>（最大に対する比）。小さいほど手元が細く絞られる。\n\n"
        + "ここが大きいと、腕が最初から最後まで同じ太さに見えて"
        + "『育っている』ではなく『ずっと太い』になる。")]
    [SerializeField, Range(0.01f, 1f)] float vortexWidthRootScale = 0.06f;

    [Tooltip("いちばん太くなる位置（0=根元 / 1=先端）。\n\n"
        + "口の側へ寄せるほど『手元から絞り出されて育つ』形になる。"
        + " 0.5 より手前にすると中ほどが最大になり、寸胴に見える。")]
    [SerializeField, Range(0.15f, 0.95f)] float vortexWidthPeakAt = 0.78f;

    [Tooltip("竜巻（Tornado）のときの根元の半径。0.5 が箱の縁。"
        + " 細いほど手から絞り出されているように見える。")]
    [SerializeField, Range(0.005f, 0.45f)] float vortexTornadoRootRadius = 0.06f;

    [Tooltip("割り当てると、手続き生成の渦の代わりにこの Prefab を出す。"
        + " 判定 Box に合わせて位置・向き・スケールを毎フレーム合わせるので、"
        + " 原寸 1m の単位で作った Prefab を入れること。")]
    [SerializeField] GameObject netVisualPrefab;

    [Tooltip("未設定のとき、漏斗状の渦メッシュを手続きで作って出す。")]
    [SerializeField] bool spawnProceduralVortex = true;

    [Tooltip("未設定なら DIMAZE/Combat/DrainHole を自動で探す。"
        + " ビルドで剥がれるのを避けたいときは直接割り当てるか、"
        + " Graphics 設定の Always Included Shaders に入れておく。")]
    [SerializeField] Shader vortexShader;

    [Tooltip("芯の色。通常のアルファ合成なので、ここは黒に近いほど『穴』になる。"
        + " 明るくすると光る円盤になって、飲み込んでいるように見えなくなる。")]
    [SerializeField] Color vortexCoreColor = new(0.02f, 0.02f, 0.04f, 1f);

    [Tooltip("渦の腕と縁の色。穴の口がどこかを伝えるためだけの光。")]
    [SerializeField] Color vortexRimColor = new(0.55f, 0.80f, 1f, 1f);
    /// <summary>渦の縁の色（取得演出の球をいつもの渦と同じ色にするため）。</summary>
    public Color VortexRimColor => vortexRimColor;

    [Tooltip("飲み込んだ瞬間に乗る色。§5-3『色＝何を得たか』専用。"
        + " 攻撃の種類ごとに変えたくなったら、ここを外から差し替える。")]
    [SerializeField] Color vortexImpactColor = new(1f, 0.72f, 0.30f, 1f);



    [Tooltip("触手（Tentacles）の巻き始めの半径。0.5 が箱の縁。\n\n"
        + "<b>手元の絞り具合。</b>小さいほど根元が細く、手から絞り出されて"
        + "円錐に巻きついていく形になる（チョココロネの尖った側）。\n\n"
        + " 巻き数が 1 未満の『花びら』構成のときだけ意味が変わり、"
        + "小さくすると腕が中心へ集まって穴が塞がる。その場合は 0.25 前後まで上げること。")]
    [SerializeField, Range(0.005f, 0.45f)] float vortexInnerRadius = 0.05f;


    [Tooltip("帯の縁のにじみ。上げるほど墨が滲んだ柔らかい縁になる。")]
    [SerializeField, Range(0.01f, 1f)] float vortexStrokeSoftness = 0.35f;

    [Tooltip("かすれの強さ。0 でベタ塗り、上げるほど擦れた墨になる。")]
    [SerializeField, Range(0f, 1f)] float vortexBrushRoughness = 0.55f;

    [Tooltip("かすれの粒の細かさ。")]
    [SerializeField, Range(1f, 80f)] float vortexBrushGrainScale = 26f;

    [Tooltip("先端のほつれ。払いの終わりが割れる量。")]
    [SerializeField, Range(0f, 1f)] float vortexTipFray = 0.45f;


    [Header("触手の質感")]
    [Tooltip("断面の丸み。0 で平らな帯（紙テープに見える）、1 で円柱。"
        + " 幅方向を円柱として陰影をつけるので、縁ほど暗く落ちて太さが出る。")]
    [SerializeField, Range(0f, 1f)] float vortexRoundness = 0.35f;

    [Tooltip("濡れた艶の強さ。生き物に見えるかはほぼここで決まる。")]
    [SerializeField, Range(0f, 3f)] float vortexSheen = 0.15f;

    [Tooltip("艶の帯を芯からどれだけずらすか。0（中心）だと平面的な光沢になる。")]
    [SerializeField, Range(-1f, 1f)] float vortexSheenOffset = -0.35f;

    [Tooltip("節の細かさ。長さ方向の輪。これがあるだけで『一本の管』に見える。")]
    [SerializeField, Range(0f, 60f)] float vortexSegmentDensity = 22f;

    [Tooltip("節の深さ。上げすぎると芋虫になる。")]
    [SerializeField, Range(0f, 1f)] float vortexSegmentDepth = 0.10f;

    [Tooltip("蠕動の速さ。波は中心へ向かって進む（外向きだと吐いて見える）。")]
    [SerializeField, Range(0f, 8f)] float vortexPulseSpeed = 2.2f;

    [Tooltip("蠕動の深さ。0 で止まった管、上げるほど脈打つ。")]
    [SerializeField, Range(0f, 1f)] float vortexPulseDepth = 0.45f;

    [Tooltip("円周方向の分割数。少ないと多角形の穴に見える。"
        + " 筋を増やすと縁のカクつきが目立つので、本数に合わせて上げる。")]
    [SerializeField, Range(8, 160)] int vortexSegments = 96;

    [Tooltip("竜巻の開き方。1 で素直な円錐（ラッパ）、大きいほど根元が細長く伸びて"
        + " 口の手前で一気に開く ―― 漏斗雲の輪郭になる。")]
    [SerializeField, Range(0.5f, 6f)] float vortexFunnelPower = 2.2f;

    [Tooltip("見た目の穴の深さを、判定 Box の奥行きの何倍にするか。"
        + " 判定は 0.6m しかないので等倍だと幅 2m に対して皿になり、"
        + " 回っている円盤にしか見えない。穴の深さは判定と切り離してよい ――"
        + " 底が見えないことこそが『いくらでも飲み込める』の絵なので。"
        + " 口の位置は判定 Box の手前の面に合わせたまま、喉だけ奥へ伸ばす。")]
    [SerializeField, Range(1f, 8f)] float vortexVisualDepthScale = 4f;

    [Tooltip("筋の本数。少ないと『面が回っている』だけに見えるので、"
        + " 黒渦らしくするには 20 以上入れる。")]
    [SerializeField, Range(1f, 96f)] float vortexArms = 13f;

    [Tooltip("巻きの強さ。上げるほど芯へ向かって細かく巻き込む。")]
    [SerializeField, Range(0f, 8f)] float vortexTwist = 4.0f;

    [Tooltip("回転の速さ（回/秒の目安）。縁の速さで、芯は Core Spin Gain 倍だけ速く回る。")]
    [SerializeField, Range(0f, 8f)] float vortexSpinSpeed = 1.6f;

    [Tooltip("芯が縁の何倍速く回るか。\n\n"
        + "<b>ここが『渦に見えるか置物に見えるか』を決める。</b>"
        + "1 にすると全部が同じ角速度で回る剛体回転になり、"
        + "目には『回されているメッシュ』としか読まれない。"
        + "本物の渦は芯ほど速い（風呂の栓、台風の目、降着円盤）ので、"
        + "3 前後にすると同じ形のまま巻き込む流体に見え始める。")]
    [SerializeField, Range(1f, 8f)] float vortexSpinCoreGain = 2.0f;

    [Tooltip("触手の先端が回転に遅れる量。速く回っているときほど大きく遅れるので、"
        + "回転が上がった瞬間にしなり、落ちる瞬間に追いついてくる ―― 慣性に見える。"
        + " 0 で遅れなし（全体が硬い1枚の板のように回る）。")]
    [SerializeField, Range(0f, 1f)] float vortexTipLag = 0.35f;

    [Tooltip("角速度のゆらぎ。0 で完全な等速。\n\n"
        + "自然界に等速で回り続ける物は無いので、等速はそれだけで機械に見える。"
        + " ゆっくりしたノイズで±この割合だけ速さを揺らす。")]
    [SerializeField, Range(0f, 0.6f)] float vortexSpinWobble = 0.18f;

    [Tooltip("ゆらぎの速さ（周/秒）。上げると小刻みに震え、下げると大きくうねる。")]
    [SerializeField, Range(0.05f, 3f)] float vortexSpinWobbleHz = 0.37f;

    [Header("口の円盤（歪みと喉）")]
    [Tooltip("ON: 触手の内側に円盤を1枚置き、背景を吸い込む向きへ歪ませ、"
        + "奥へ続く喉を描く。\n\n"
        + "触手はメッシュなので<b>そこに何かがある</b>ことしか言えない。"
        + "物体は背景を隠すが、穴は背景を<b>曲げる</b> ―― この差が"
        + "『向こう側がある』を作る唯一の手段で、穴らしさへの寄与が一番大きい。\n\n"
        + "背景の読み取りに URP の Opaque Texture を使う。"
        + "PC_RPAsset は ON だが Mobile_RPAsset は OFF なので、"
        + "モバイル設定で出すときはそちらも ON にすること（でないと歪みだけ消える）。\n\n"
        + "<b>既定は OFF。</b>渦本体が漏斗になり、喉の奥行きは面そのものが持つようになったので、"
        + "円盤を重ねると暗がりが二重に掛かるだけになった。")]
    [SerializeField] bool spawnMouthDisc;

    [Tooltip("背景を引っ張る強さ。<b>既定は 0（歪みなし）。</b>\n\n"
        + "理屈の上では「物体は背景を隠すが穴は背景を曲げる」で正しいはずだったが、"
        + "実際の画面では周りの壁がぐにゃりと動くのが技の邪魔になった。"
        + "上げるなら 0.05 くらいから少しずつ。")]
    [SerializeField, Range(0f, 0.3f)] float mouthRefraction;

    [Tooltip("歪みの捻り。0 で真っ直ぐ中心へ吸い込み、上げるほど渦を巻いて吸い込む。")]
    [SerializeField, Range(0f, 4f)] float mouthSwirl = 1.6f;

    [Tooltip("喉に重ねる層の数。多いほど奥行きが出るが、その分だけ重い。")]
    [SerializeField, Range(1f, 6f)] float mouthThroatLayers = 4f;

    [Tooltip("喉の落ち方。大きいほど縁が平らで芯だけ急に落ちる（＝底が見えない穴）。")]
    [SerializeField, Range(0.5f, 6f)] float mouthThroatFalloff = 2.4f;

    [Tooltip("真っ黒な芯の広さ。広げすぎると歪みが見えなくなってただの黒い円盤に戻る。")]
    [SerializeField, Range(0f, 1f)] float mouthCoreRadius = 0.18f;

    [Tooltip("固定光と主光源をどれだけ混ぜるか。\n\n"
        + "0 だとどの部屋でも同じ陰影になって<b>貼り付けたステッカー</b>に見える。"
        + " 1 まで振ると部屋ごとに見え方が変わって『同じ技』に見えなくなる。"
        + " 技の同一性を保ったまま、世界に置かれている感じだけを借りる値。")]
    [SerializeField, Range(0f, 1f)] float vortexWorldLightMix = 0f;

    [Tooltip("筋の細さ。上げるほど細い線になる。本数を増やしたらここも上げないと潰れる。")]
    [SerializeField, Range(0.5f, 16f)] float vortexArmSharpness = 3.2f;

    [Tooltip("筋の明るさ。上げすぎると穴ではなく光の渦になる。")]
    [SerializeField, Range(0f, 4f)] float vortexArmBrightness = 1f;

    [Tooltip("筋 1 本ごとの太さ・明るさのばらつき。"
        + " 0 にすると全部同じ太さの等間隔になり、渦ではなく『絞り』に見える。")]
    [SerializeField, Range(0f, 1f)] float vortexStreakVariation = 0.6f;

    [Tooltip("本数の違う層をどれだけ重ねるか。0 で単一の本数だけ、"
        + " 上げるほど『太いうねり＋細かい筋』が混ざって密度が出る。")]
    [SerializeField, Range(0f, 1f)] float vortexDetailMix = 0.2f;

    [Tooltip("真っ黒な芯の広さ（半径に対する比）。"
        + " ここが『どれだけ大きいものでも入った先は見えない』を作っている。"
        + " ただし広げすぎると筋の隙間まで埋まって、手前の面が向こう側を隠し、"
        + " ただの黒い円盤に戻る。喉の奥だけを黒くするつもりで小さく取る。")]
    [SerializeField, Range(0f, 1f)] float vortexCoreRadius = 0.10f;

    [Tooltip("芯の縁のぼけ幅。小さいと黒い円盤、大きいと霧のような穴。")]
    [SerializeField, Range(0.01f, 1f)] float vortexCoreSoftness = 0.42f;

    [Tooltip("開いていく最前線の光の強さ。ここが『今まさに広がっている』を伝える。")]
    [SerializeField, Range(0f, 12f)] float vortexOpenEdgeGain = 4f;

    [Tooltip("開いていく最前線の幅（半径に対する比）。")]
    [SerializeField, Range(0.02f, 0.5f)] float vortexOpenEdgeWidth = 0.14f;

    [Tooltip("飲み込んだ瞬間に回転が跳ね上がる量。喉が開いて引き込む勢いを出す。")]
    [SerializeField, Range(0f, 20f)] float vortexImpactSpinBoost = 9f;

    [Tooltip("渦全体の不透明度。1 でべた塗り、下げるほど向こうが透ける。\n\n"
        + "畳むときのディゾルブ（_Alpha）とは別物で、こちらは<b>常時の濃さ</b>。"
        + " 下げると背景や敵が透けて見えるので、大きな技でも視界を潰さなくなる。\n\n"
        + " 深度は書いたままなので、手前の腕が奥の腕を隠す立体感は失われない。")]
    [SerializeField, Range(0f, 1f)] float vortexOpacity = 0.72f;
    [Tooltip("渦を描く順番（半透明 3000 からのずれ）。0 で前のまま。上げると炎などの半透明より後に描かれ、炎に塗りつぶされて透けて見えなくなる（2026-10-19 本人「エフェクト負けてない？ドレインホールが透けてる」）。")]
    [SerializeField, Range(0, 200)] int vortexRenderQueueOffset = 0;

    [Tooltip("発光の強さ。ダンジョンのブルームはしきい値 1.35 なので、"
        + " ここが 1 のままだと『光っているつもりで一度も滲まない』。")]
    [SerializeField, Range(1f, 12f)] float vortexGlowIntensity = 4f;

    [Header("待機中 ―― 腕に巻きついている")]
    [Tooltip("ON: 出していないあいだ、触手が心臓から腕を伝って手までへばりつく。\n\n"
        + "押した瞬間に手から湧いて終わったら消える、では道具であって生き物ではない。"
        + " 渦は拾ってプレイヤーに<b>棲みついた</b>ものなので、"
        + "使っていないときも身体のどこかに居なければ嘘になる。\n\n"
        + "モデルには焼き込まない ―― ボーン鎖に沿った螺旋を実行時に生成して"
        + "スケルトンへウェイト付けするので、腕が曲がれば触手も曲がる"
        + "（<see cref=\"DrainHoleArmCoil\"/>）。")]
    [SerializeField] bool spawnArmCoil = true;

    [Tooltip("腕に巻きつく触手の形と質。")]
    [SerializeField] DrainHoleArmCoil.Settings armCoil = DrainHoleArmCoil.Settings.Default;

    [Tooltip("技が終わったあと、渦が手元へ縮んで戻るまでの秒数（実時間）。\n\n"
        + "0 にすると即座に消える（従来の挙動）。"
        + " ここに尺があると、出したものが<b>還ってきて腕に巻き直される</b>ように見える。"
        + " 判定はとっくに閉じているので、伸ばしても技の強さには影響しない。")]
    [SerializeField, Min(0f)] float returnSecondsUnscaled = 0.30f;

    [Tooltip("腕の触手が巻き直るまでの秒数（実時間）。"
        + " 渦の戻りと同じくらいにすると、一本の墨が手から腕へ遡っていくように繋がる。")]
    [SerializeField, Min(0.05f)] float coilReturnSecondsUnscaled = 0.38f;

    [Header("粒子")]
    [Tooltip("ON: 外から芯へ落ちていく粒子を出す。"
        + " メッシュは形しか示せないので、空間が引っ張られていることは粒子でしか言えない。")]
    [SerializeField] bool spawnParticles = true;

    [Tooltip("1秒あたりの粒の数。")]
    [SerializeField, Range(0, 400)] int particleRate = 120;

    [Tooltip("粒の色。発光の強さが掛かるので、ここは素の色でよい。")]
    [SerializeField] Color particleColor = new(0.62f, 0.26f, 1f, 1f);

    [Tooltip("飲み込んだ瞬間にまとめて吸い込む粒の数。この半分の数だけ火花も弾ける。")]
    [SerializeField, Range(0, 300)] int particleAbsorbBurst = 90;

    [Tooltip("粒が湧く半径を、口の何倍にするか。\n\n"
        + "<b>1 だと吸い込みが伝わらない。</b>口の縁ちょうどで湧くと、"
        + "渦のシルエットの内側で生まれて内側で消えるので、"
        + "既に光っている物の中で光っているだけになる。"
        + "外に湧かせて初めて『部屋の側から引きずり込まれてくる』絵になる。\n\n"
        + "上げすぎると、渦と関係の無い場所にチリが漂っているだけに見える。")]
    [SerializeField, Range(1f, 6f)] float particleReachMultiplier = 2.5f;

    [Tooltip("吸引シャード（SuctionShards）1粒の大きさ倍率。1 で標準。\n\n"
        + "Stretch 描画なので、上げると<b>太さと長さが同時に伸びる</b> ―― "
        + "チリではなく引き剥がされた破片に見えてくる。\n\n"
        + "上げすぎると加算合成で画面が白く潰れる。"
        + "大きくするときは粒の数（粒/秒）を下げて釣り合いを取る。")]
    [SerializeField, Range(0.25f, 4f)] float particleShardSize = 1f;

    [Header("敵に触れたとき")]
    [Tooltip("ON: 渦の口が体に触れた敵をスタンさせる。剣で殴ったときと同じ経路"
        + "（EnemyPlayerSwordHitReaction）を通すので、ダウンゲージの扱いも共通。\n\n"
        + "<b>既定は OFF。</b>この技は盾であって攻撃手段ではない、という切り分け。\n"
        + "押しっぱなしで吸い続けられる以上、触れた敵まで止められると"
        + "「構えて歩くだけで周囲が永久に動けない」になってしまう。\n"
        + "戦うのは別の手段（奪ったスキル・剣）に任せる。\n\n"
        + "重さで弾かれる敵（weight > maxStunnableWeight）は自動的に対象外なので、"
        + "ONに戻してもボスや大型は影響を受けない。")]
    [SerializeField] bool stunEnemiesOnTouch;

    [Tooltip("スタンさせる敵を探すレイヤー。")]
    [SerializeField] LayerMask enemyTouchMask = ~0;

    [Tooltip("触れた敵に乗せるダウンポイント。0 ならスタンだけでゲージは動かさない。")]
    [SerializeField, Min(0f)] float touchDownPoints;

    [Header("既存の囮との共存")]
    [Tooltip("ON: Awake で同じ GameObject の PlayerDimDecoySkill を無効化する。"
        + " どちらも Player/Decoy（R）を読むので、放っておくと1入力で両方出る。"
        + " 囮を別スキルとして復活させるときは OFF にして、囮側を別のキーへ割り当てる。")]
    [SerializeField] bool disableDecoySkillOnAwake = true;

    [Header("デバッグ")]
    [Tooltip("入力検知・キャスト・弾かれた理由を Console に出す。")]
    [SerializeField] bool enableDebugLog = true;

    [Tooltip("判定 Box を Scene ビューに描く。")]
    [SerializeField] bool drawGizmos = true;

    // ── 内部状態 ──────────────────────────────────

    CharacterController characterController;
    InputAction resolvedAction;
    // クールダウンだけは Time.time（スケール時間）で数える。
    // この技の他の時間（溜め・飛翔・持続・崩壊）はヒットストップ中も進めたいので
    // すべて unscaledTime だが、クールダウンを unscaled にすると
    // メニューを開いている間（GameplayMenuPause が timeScale=0 にする）にも
    // 待ち時間が減ってしまい、メニューで待つだけでクールタイムが消える。
    float cooldownUntilScaled;
    int castTriggerId;
    bool hasCastTrigger;
    int castSpeedParamId;
    bool hasCastSpeedParam;

    // ── 溜め ───────────────────────────────────────
    bool charging;
    float chargeStartedUnscaled;
    Quaternion chargeAimRotation;      // 溜め中ずっと更新される「今の狙い」
    Health playerHealth;
    InputAction dodgeAction;
    int castLayerIndex = -1;
    float castLayerWeight;
    bool locomotionLocked;

    /// <summary>拾ってから、ガイドが再生されていない状態で経った実時間。保険の時計。</summary>
    float guideWaitSeconds;

    bool castActive;
    float castStartedUnscaled;
    Vector3 castOriginWorld;
    Quaternion castRotation;
    Vector3 currentBoxCenter;
    Vector3 currentBoxSize;
    float currentOpen;

    /// <summary>前進を止めた時刻（実時間）。0 なら飛行中。</summary>
    float collapseStartedUnscaled;

    /// <summary>畳まれ方。回収なら色がつく（色なしの畳み方は §5-7 失敗用。壁キャンセル廃止後は未使用）。</summary>
    bool collapsedByAbsorb;

    /// <summary>掴んだ瞬間の位置と大きさ。ここから手元へ引き寄せる。</summary>
    Vector3 collapseCatchPoint;
    Vector3 collapseStartSize;

    /// <summary>
    /// 掴んだ瞬間の開き具合。
    ///
    /// 締まり方をここから引くのは、<see cref="currentOpen"/> を毎フレーム
    /// 上書きしても閉じ方が二重に掛からないようにするため。
    /// currentOpen を正しく更新しておかないと、続く「還り」が
    /// 閉じきったはずの口を開き直してしまう。
    /// </summary>
    float collapseStartOpen;

    /// <summary>掴みで触手を巻き込む回転（度）。SyncVisual が向きに足す。</summary>
    float collapseRollDegrees;

    /// <summary>
    /// 出ているあいだ回り続けている角度（度）。
    ///
    /// 渦なのだから回っていなければ嘘になる。以前は掴んだ瞬間の巻き込み
    /// （<see cref="collapseRollDegrees"/>）だけが回転で、開いている間は
    /// 形が止まったままだった ―― シェーダーの蠕動で表面は動くが、
    /// 触手そのものは静止しているので「回っている絵」ではなく
    /// 「回っている模様が描かれた置物」になっていた。
    /// </summary>
    float visualSpinDegrees;

    /// <summary>今フレームの実際の回転速度（回/秒）。先端の遅れ量をこれで決める。</summary>
    float currentSpinRevolutionsPerSecond;

    // ── 口の円盤（歪みと喉） ──
    GameObject mouthInstance;
    Material mouthMaterial;
    Mesh mouthMesh;
    static Shader s_resolvedMouthShader;

    /// <summary>渦の根元がまだ手に付いているか。指を離すと false になり、その場へ置いていく。</summary>
    bool visualAnchoredToHand = true;

    /// <summary>手から切り離した瞬間の手の位置。以後はここが渦の根元になる。</summary>
    Vector3 visualFrozenRoot;

    /// <summary>
    /// 飲み込んだ直後だけ上乗せされる回転速度（回/秒）。時間で 0 へ戻る。
    ///
    /// 押しっぱなしで吸い続けるとき、1発ごとに喉が開いて引き込む勢いが要る。
    /// これが無いと、何本吸っても渦は同じ速さで回り続けて、
    /// <b>吸えたかどうかが絵で分からない</b>。
    /// </summary>
    float spinBoost;

    GameObject visualInstance;
    Material vortexMaterial;
    Mesh vortexMesh;
    DrainHoleParticles vortexParticles;

    // ── 待機中の腕の触手 ───────────────────────────
    DrainHoleArmCoil armCoilInstance;

    /// <summary>腕から手へ流れ落ちた量（0=巻きついたまま / 1=全て出ていった）。</summary>
    float coilDeploy01;

    /// <summary>取得演出のあいだだけ、まだ拾い終わる前でも触手を持つ。</summary>
    bool acquireCoilRequested;

    /// <summary>触手側の巻き付きを既に開始したか（生えるまで数フレームかかることがある）。</summary>
    bool acquireCoilStarted;

    float acquireCoilPeakGlow = 3.2f;
    float acquireCoilWrap01;

    // ── 戻り（手元へ還って腕に巻き直す） ───────────
    bool returningToHand;
    float returnStartedUnscaled;
    Vector3 returnFromCenter;
    Vector3 returnFromSize;
    float returnFromOpen;
    float returnFromRoll;
    Vector3 returnFromRoot;

    /// <summary>敵探索用。</summary>
    static readonly Collider[] EnemyOverlapBuffer = new Collider[32];

    PlayerLocomotionStamina locomotionStamina;

    /// <summary>頭の一撃に吸収の成立音を借りるための参照。無くても手続き生成で成立する。</summary>
    PlayerAbsorbSuccessFeedback absorbFeedback;

    /// <summary>
    /// 出している間のループ音。<b>使い捨てではなく自前で持つ。</b>
    ///
    /// <see cref="GameSfx.PlayAtPoint"/> はクリップ長で自壊するワンショット用なので、
    /// 「押している間ずっと」には使えない。バスへのルートだけ借りて、
    /// 生成と破棄はこちらで面倒を見る。
    /// </summary>
    AudioSource sustainLoopSource;

    /// <summary>ループのフェード値（0..1）。実時間で動かす ―― スロー中に固まらせないため。</summary>
    float sustainLoopGain;

    /// <summary>吸収の瞬間にループを引く量（0..1）。1 で <c>sustainLoopAbsorbDuck</c> まで落ちる。</summary>
    float sustainLoopDuck;

    /// <summary>引いている途中か。true のあいだは 1 へ、false になったら 0 へ戻る。</summary>
    bool sustainLoopDuckRising;

    int holdBoolId;
    bool hasHoldBoolParam;
    bool holdBoolValue;

    Coroutine backstepRoutine;

    /// <summary>維持に入った時刻（実時間）。0 なら通常の寿命で動いている。</summary>
    float sustainStartedUnscaled;

    /// <summary>
    /// このキャストで既にスタンを入れた敵。
    /// 判定は毎フレーム走るので、これが無いと同じ敵に毎フレーム入れ直して
    /// 「渦が触れている間ずっと硬直」になる（＝実質の永続拘束）。
    /// 1キャストにつき1回だけ、が約束。
    /// </summary>
    readonly HashSet<Health> stunnedThisCast = new();

    static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
    static readonly int RimColorId = Shader.PropertyToID("_RimColor");
    static readonly int ImpactColorId = Shader.PropertyToID("_ImpactColor");
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int OpenId = Shader.PropertyToID("_Open");
    static readonly int EdgeWidthId = Shader.PropertyToID("_EdgeWidth");
    static readonly int EdgeGainId = Shader.PropertyToID("_EdgeGain");
    static readonly int EdgeSoftnessId = Shader.PropertyToID("_EdgeSoftness");
    static readonly int RoughnessId = Shader.PropertyToID("_Roughness");
    static readonly int RoughScaleId = Shader.PropertyToID("_RoughScale");
    static readonly int TipFrayId = Shader.PropertyToID("_TipFray");
    static readonly int GlowIntensityId = Shader.PropertyToID("_GlowIntensity");
    static readonly int RoundnessId = Shader.PropertyToID("_Roundness");
    static readonly int SheenId = Shader.PropertyToID("_Sheen");
    static readonly int SheenOffsetId = Shader.PropertyToID("_SheenOffset");
    static readonly int SegmentDensityId = Shader.PropertyToID("_SegmentDensity");
    static readonly int SegmentDepthId = Shader.PropertyToID("_SegmentDepth");
    static readonly int PulseSpeedId = Shader.PropertyToID("_PulseSpeed");
    static readonly int PulseDepthId = Shader.PropertyToID("_PulseDepth");
    static readonly int ImpactId = Shader.PropertyToID("_Impact");
    static readonly int TrimId = Shader.PropertyToID("_Trim");
    static readonly int SpinId = Shader.PropertyToID("_Spin");
    static readonly int SpinVelocityId = Shader.PropertyToID("_SpinVelocity");
    static readonly int SpinCoreGainId = Shader.PropertyToID("_SpinCoreGain");
    static readonly int TipLagId = Shader.PropertyToID("_TipLag");
    static readonly int WorldLightMixId = Shader.PropertyToID("_WorldLightMix");
    static readonly int RefractionId = Shader.PropertyToID("_Refraction");
    static readonly int SwirlId = Shader.PropertyToID("_Swirl");
    static readonly int ThroatDepthId = Shader.PropertyToID("_ThroatDepth");
    static readonly int ThroatFallId = Shader.PropertyToID("_ThroatFall");
    static readonly int MouthCoreRadiusId = Shader.PropertyToID("_CoreRadius");
    static readonly int SoftFadeId = Shader.PropertyToID("_SoftFade");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int HotColorId = Shader.PropertyToID("_HotColor");
    static readonly int HotGainId = Shader.PropertyToID("_HotGain");
    static readonly int HotSharpnessId = Shader.PropertyToID("_HotSharpness");
    static readonly int WaveAmpId = Shader.PropertyToID("_WaveAmp");
    static readonly int WaveFreqId = Shader.PropertyToID("_WaveFreq");
    static readonly int WaveSpeedId = Shader.PropertyToID("_WaveSpeed");
    static readonly int BodyOpacityId = Shader.PropertyToID("_BodyOpacity");
    static readonly int TipTearId = Shader.PropertyToID("_TipTear");
    static readonly int TipTearSoftId = Shader.PropertyToID("_TipTearSoft");
    static readonly int FacingFadeId = Shader.PropertyToID("_FacingFade");
    static readonly int FacingPowerId = Shader.PropertyToID("_FacingPower");
    static readonly int ArmsId = Shader.PropertyToID("_Arms");
    static readonly int TwistId = Shader.PropertyToID("_Twist");
    static readonly int ArmSharpnessId = Shader.PropertyToID("_ArmSharpness");
    static readonly int ArmBrightnessId = Shader.PropertyToID("_ArmBrightness");
    static readonly int StreakVariationId = Shader.PropertyToID("_StreakVariation");
    static readonly int DetailMixId = Shader.PropertyToID("_DetailMix");
    static readonly int CoreRadiusId = Shader.PropertyToID("_CoreRadius");
    static readonly int CoreSoftnessId = Shader.PropertyToID("_CoreSoftness");

    /// <summary>腕の触手が使う管のシェーダー。渦本体（漏斗）とは別物。</summary>
    static Shader s_resolvedTentacleShader;

    static Shader s_resolvedVortexShader;

    /// <summary>押したが出せなかったとき。UI の「スカッ」演出用。</summary>
    public event System.Action OnCastRejected;

    /// <summary>敵の攻撃を飲み込んだ瞬間（口の位置）。見た目の層（DrainHoleMouthVisual）が手応えの演出を出すのに使う。2026-10-08</summary>
    public event System.Action<Vector3> Absorbed;

    /// <summary>どの実体でも、攻撃を飲み込んだ瞬間。通算の記録（SlotLifetimeStatsRecorder）が数える。2026-10-14</summary>
    public static event System.Action AnyAbsorbed;

    // ── スペルイーター（2026-11-05）: 見た目だけ差し替える SpellEaterVisual が読む ──
    /// <summary>飲めた瞬間（いつもの V と、演出用の渦の両方）。引数は飲んだ物の色。</summary>
    public event System.Action<Color> SpellEaten;
    /// <summary>いつもの V の渦の見た目（出ていなければ null）。</summary>
    public GameObject VisualInstance => visualInstance;
    /// <summary>演出用の渦（取得演出）の見た目（出ていなければ null）。</summary>
    public GameObject PuppetInstance => puppetInstance;

    /// <summary>クールダウンの残り秒（ゲーム内時間）。UI 表示用。ポーズ中は止まる。</summary>
    public float CooldownRemainingSeconds =>
        Mathf.Max(0f, cooldownUntilScaled - Time.time);

    /// <summary>クールダウンの全長。UI が残量の割合を出すのに使う。</summary>
    public float CooldownTotalSeconds => Mathf.Max(0.01f, _lastCooldownSeconds >= 0f ? _lastCooldownSeconds : cooldownSeconds);

    // 最小版のクールタイム（2026-11-12）: この 1 回で食べたか／最後に数え始めたクールタイムの長さ（HUD の割合用。-1 = まだ）
    bool _ateThisCast;
    bool _tornThisCast;
    float _lastCooldownSeconds = -1f;

    /// <summary>渦が判定を持っている秒数（＝判定猶予 T）。</summary>
    public float NetLifetimeSeconds =>
        Mathf.Max(0.05f, travelSecondsUnscaled + holdSecondsUnscaled);

    /// <summary>渦が今出ているか。</summary>
    public bool IsNetActive => castActive;

    /// <summary>ドレインホールのボタンを今押しているか（吸った魔法を撃ち返したときの照射が見る, 2026-10-28）。</summary>
    public bool IsCastButtonHeldNow => IsCastHeld();

    /// <summary>口が閉じ始めている（飲み込んで畳んでいる最中）。判定はもう無い。</summary>
    public bool IsCollapsing => castActive && collapseStartedUnscaled > 0f;

    /// <summary>照射を口で受けている間だけ未来の時刻になる（見た目が読む）。</summary>
    public float StreamFedUntilUnscaled { get; private set; }

    /// <summary>今、照射ビームを口で受けているか。</summary>
    public bool IsFeedingStream => castActive && Time.unscaledTime < StreamFedUntilUnscaled;

    /// <summary>飲み込んだ瞬間の衝撃波の材質（溜め撃ちの着弾の輪でも使い回す）。</summary>
    public Material AbsorbShockwaveRingMaterial => absorbShockwaveRingMaterial;
    public Material AbsorbShockwaveFlashMaterial => absorbShockwaveFlashMaterial;

    /// <summary>溜め・展開・手元へ還る途中のどれかなら true。この間は剣を出させない。</summary>
    public bool IsBusyForMelee => charging || castActive || returningToHand;

    // ── 検証・演出用の読み取り口 ───────────────────
    // 判定 Box が仕様どおり動いているかを外から測れるようにするための公開。
    // 書き換えはできない。

    /// <summary>キャストした瞬間の起点（手元）。ここから前へ押し出す。</summary>
    public Vector3 CastOriginWorld => castOriginWorld;

    /// <summary>押し出す向き。カーソルが指す方向。</summary>
    public Quaternion CastRotation => castRotation;

    /// <summary>今フレームの、向きを持った判定 Box の中心。</summary>
    public Vector3 CurrentBoxCenter => currentBoxCenter;

    /// <summary>見た目の口の位置と向き。引っ張り合い（vortexTugFollow）が ON のときは、うねった渦の先端に付いていく。
    /// OFF のときは判定と同じ（CurrentBoxCenter / CastRotation）。口の円盤・輪・吸われる弾はこちらを使う（絵が一体で動くように）。</summary>
    public Vector3 VisualMouthCenter => (vortexTugFollow || vortexBodyBend) && visualMouthValid ? visualMouthCenter : currentBoxCenter;
    public Quaternion VisualRotation => (vortexTugFollow || vortexBodyBend) && visualMouthValid ? visualRotation : castRotation;
    Vector3 visualMouthCenter; Quaternion visualRotation = Quaternion.identity; bool visualMouthValid;

    /// <summary>今フレームの、向きを持った判定 Box の大きさ。</summary>
    public Vector3 CurrentBoxSize => currentBoxSize;

    /// <summary>開き具合（0..1）。シェーダーの _Open と同じ値。</summary>
    public float CurrentOpen01 => currentOpen;

    /// <summary>実際に判定へ渡しているワールド軸沿いの箱。斜めを向くと膨らむ。</summary>
    public Bounds CurrentJudgeBounds => BuildWorldAlignedBounds();

    /// <summary>設定された最大到達距離（近い面が進む距離）。</summary>
    public float TravelDistanceMeters => EffectiveTravelDistance;
    /// <summary>口が届く距離。スペルイーターは枝の「長さ」で伸びる（最初は短い・本人 11-13「最初はスペルイーター短くしよう」）。</summary>
    float EffectiveTravelDistance => SpellEaterMode && SpellEaterMinimalRules.Enabled ? travelDistanceMeters * SpellEaterTree.ReachScale * WhipReachFactor * GiantReachFactor * ChewReachFactor : travelDistanceMeters;
    /// <summary>口の大きさ。スペルイーターは枝の「長さ」で大きくなる（最初は手のひらのつぼみくらい）。</summary>
    float _suctionBusyUntil;
    /// <summary>吸い込み（<see cref="DungeonGen.DrainFairy"/> など）で何かを引き寄せている最中だと知らせる。口が閉じるのを少し待つ。</summary>
    public void NotifySuctionPulling() => _suctionBusyUntil = Time.unscaledTime + 0.15f;
    float EffectiveSizeScale => SpellEaterMode && SpellEaterMinimalRules.Enabled ? SpellEaterTree.SizeScale * GiantSizeFactor * ChewSizeFactor : 1f;

    /// <summary>設定された開ききりサイズ。</summary>
    public Vector3 EndSize => endSize;
    /// <summary>渦の見た目の太さの倍率（判定はそのまま）。口の円盤・飲んだ瞬間の閃光もこれに合わせる。</summary>
    public float VisualRadiusScale => vortexVisualRadiusScale * _staminaVisualMul;

    /// <summary>設定された出た瞬間のサイズ。</summary>
    public Vector3 StartSize => startSize;

    /// <summary>溜めている最中か。</summary>
    public bool IsCharging => charging;

    /// <summary>溜めの進み具合（0..1）。UI で溜めゲージを出すならこれを読む。</summary>
    public float ChargeProgress01 => charging && chargeSecondsUnscaled > 0f
        ? Mathf.Clamp01((Time.unscaledTime - chargeStartedUnscaled) / chargeSecondsUnscaled)
        : 0f;

    /// <summary>溜め中の「今の狙い」。エイムオフセットが読む。</summary>
    public Quaternion ChargeAimRotation => chargeAimRotation;

    /// <summary>
    /// このランでドレインホールを持っているか。
    /// HUD とガイドもここを見る（<see cref="DrainHoleGrantState"/>）。
    /// </summary>
    public bool IsGranted => !requireGrant || DrainHoleGrantState.IsGranted;

    /// <summary>いま取得フロー（スタート部屋の球）を要求しているか。</summary>
    public bool RequiresGrant => requireGrant;

    /// <summary>
    /// <b>テスト専用。</b>取得フローの要求を切り替える。
    ///
    /// 落とすと <see cref="IsGranted"/> が常に true になり、獲得直後の
    /// ガイド待ち（<see cref="IsWaitingForGuide"/>）も通らなくなる ―― この2つが
    /// 同時に片付くのがこの口を用意した理由。<see cref="DrainHoleGrantState.Grant"/> を
    /// 直接叩く方法だと「拾った直後」扱いになり、ガイド待ちのロックが最大12秒残る。
    /// ガイドを既読にする手（GameplayGuideDirector.MarkBeatSeen）は
    /// <b>セーブスロットへ永続化される</b>ので、テストのために本編のガイドを潰すことになる。
    ///
    /// <b>本編からは呼ばない。</b>呼ぶのは <c>TestSceneDrainHoleGrant</c> だけ。
    /// デバッグのために本番の取得フローそのものを緩めると、
    /// 「テストでは動くが本編で詰む」が検出できなくなる。
    /// </summary>
    public void SetGrantRequirementForTesting(bool require) => requireGrant = require;


    /// <summary>
    /// 今このスキルを出せる状態か（持っている＋ガイドを読み終えている）。
    ///
    /// <see cref="IsGranted"/> と分けてある理由:
    /// HUD の枠は拾った瞬間に出したいし、ガイド側も「持っている」を見て発火する。
    /// 止めたいのは<b>入力だけ</b>なので、持っている事実とは別の口にする。
    /// </summary>
    public bool IsUsable => IsGranted && !IsWaitingForGuide;

    /// <summary>
    /// 拾ったが、まだ操作ガイドを読み終えていない。
    ///
    /// 待たない条件を先に潰しておく ―― ここで詰まると
    /// <b>ランを通してスキルが一切出せない</b>ので、疑わしいときは待たない側に倒す。
    /// </summary>
    public bool IsWaitingForGuide
    {
        get
        {
            // 2026-11-18: カードを閉じるまで撃てない縛りは廃止（カードは出すが操作は止めない）。
            // lockUntilGuideClosed はシリアライズ済みなので項目だけ残し、値は無視する。
            const bool lockRetired = true;
            if (lockRetired || !lockUntilGuideClosed || !requireGrant)
                return false;

            // 拾った記録が無い（デバッグで最初から持っている）ときは待たない。
            if (!DrainHoleGrantState.IsGranted || DrainHoleGrantState.GrantedAtUnscaledTime <= 0f)
                return false;

            // もう読んだ。2周目以降はここで即通る。
            if (GameplayGuideDirector.HasSeenBeat(GameplayGuideBeatIds.DrainHole))
                return false;

            // ガイドを切っている設定なら、そもそも出ないので待ってはいけない。
            if (!GameSettings.GameplayGuideEnabled)
                return false;

            return guideWaitSeconds < guideLockFailSafeSeconds;
        }
    }

    /// <summary>
    /// 渦を出す手の位置。獲得演出（<c>DrainHoleOrbPickup</c>）が吸い込み先に使う。
    /// 入り口と出口を同じ場所にしておくと、拾った物とあとで出る物が繋がる。
    /// </summary>
    public Vector3 HandWorldPosition => ResolveHandWorldPosition();

    public bool CanCastNow =>
        isActiveAndEnabled
        && IsUsable
        && !charging
        && !castActive
        && PlayerInputModeState.AllowsCharacterMove
        && Time.time >= cooldownUntilScaled
        && !(blockWhileDodging && PlayerDodgeController.IsDodging)
        && !PlayerKnockbackController.IsKnockbackLockActive
        && !PlayerGameplayGates.SkillLocomotionLockActive
        && !OptionalPlayerCombatBridge.IsAttackMotionActive
        && HasStaminaToActivate
        && (!requireGrounded || IsGrounded());

    /// <summary>発動コストぶんのスタミナがあるか。無ければそもそも構えを出せない。</summary>
    bool HasStaminaToActivate =>
        activationStaminaCost <= 0f
        || locomotionStamina == null
        || locomotionStamina.HasStaminaFor(activationStaminaCost);

    void Awake()
    {
        // プレイヤー実体が作り直された = 新しいランが始まった。
        // 拾い直しの起点はここ（Player は DontDestroyOnLoad なので層移動では通らない）。
        // 死亡時のもう一方の起点は PlayerSkillRegistry.ResetSkillsOnDeath。
        if (requireGrant)
            DrainHoleGrantState.RevokeForNewRun();

        if (characterController == null)
            characterController = GetComponent<CharacterController>();
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);

        if (playerHealth == null)
            playerHealth = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);

        if (locomotionStamina == null)
            locomotionStamina = this.GetComponentOrNull<PlayerLocomotionStamina>()
                ?? GetComponentInParent<PlayerLocomotionStamina>(true);

        if (absorbFeedback == null)
            absorbFeedback = this.GetComponentOrNull<PlayerAbsorbSuccessFeedback>()
                ?? GetComponentInParent<PlayerAbsorbSuccessFeedback>(true)
                ?? GetComponentInChildren<PlayerAbsorbSuccessFeedback>(true);

        CacheAnimatorParams();
        ResolveAction();
        ResolveHandTransform();
        ResolveCastLayer();
        DisableDecoySkillIfRequested();
    }

    /// <summary>口を動かしている間、体は口の水平の向きを向く。</summary>
    [Tooltip("スペルイーターを出している間、体の向きを出したときの向き（口の向き）に固定する。後ろへ下がっても振り向かず、後ろ歩きになる（2026-11-05）。")]
    [SerializeField] bool lockBodyFacingWhileSpellEater = true;
    [Tooltip("口が閉じてから、向きの固定をあと何秒続けるか（口が縮んで戻る間に振り向くと、体にめり込む）。")]
    [SerializeField, Range(0f, 1f)] float bodyFacingLockReleaseSeconds = 0.35f;
    float _bodyFacingLockUntil = -1f;
    Vector3 _bodyFacingLockDir;

    // ─────────────────────────────────────────────
    // 口を手で動かす（2026-10-27）
    // ─────────────────────────────────────────────

    /// <summary>口を動かすモードに入っているか（溜め〜渦が閉じるまで）。</summary>
    bool steerActive;
    /// <summary>口の狙い（世界の水平角・上下角、度）。castRotation はここへ遅れて追いつく。</summary>
    float steerYaw;
    float steerPitch;

    /// <summary>今、口を手で動かしているか（HUD などから見る用）。</summary>
    public bool IsSteeringMouth => steerActive;

    /// <summary>
    /// <b>構え</b>に入っているか ―― 単押しと長押しを分ける唯一の判定。
    ///
    /// 押した瞬間には単押しか長押しかは分からないので、
    /// まず全員バックステップを出し、<b>跳び終わった時点でまだ押していたら</b>構えに移る。
    ///
    ///   単押し … 下がって、置いた場所に渦を残して離脱（追従なし・コストなし）
    ///   長押し … その渦を持ったまま張り付く（追従あり・スタミナと機動力を払う）
    ///
    /// 「置いてくる」か「拾って持ち続ける」か、という繋がりになる。
    /// 追従・減速・視点上限は全てここが true の間だけ掛かる。
    /// </summary>
    bool IsStanceActive =>
        isActiveAndEnabled
        && castActive
        && AllowHold
        && IsCastHeld()
        && Time.unscaledTime >= stanceReadyAtUnscaled;

    /// <summary>バックステップが終わって構えに移れる時刻（実時間）。</summary>
    float stanceReadyAtUnscaled;

    void OnEnable()
    {
        resolvedAction?.Enable();
        PlayerAbsorbState.OnAbsorbSuccessWithDealer += HandleAbsorbSuccess;

        PlayerGameplayGates.SustainedSkillMoveSpeedMultiplier = SustainedMoveSpeedProvider;
        PlayerGameplayGates.SustainedSkillLookDegreesPerSecond = SustainedLookSpeedProvider;
        PlayerGameplayGates.IsSustainedSkillFacingCamera = SustainedFacingProvider;
        PlayerGameplayGates.SustainedSkillFacingDirectionOverride = SustainedFacingDirectionProvider;
        PlayerGameplayGates.BodyFacingLock = BodyFacingLockProvider;

        if (playerHealth != null)
            playerHealth.DamageApplied += HandleDamageApplied;
    }

    void OnDisable()
    {
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= HandleAbsorbSuccess;
        ResetGiantStatics();   // 胃袋の巨大化（2026-11-14）

        // 自分が登録したものだけ外す。無効化のあとも減速が残ると原因が追えなくなる。
        if (PlayerGameplayGates.SustainedSkillMoveSpeedMultiplier == SustainedMoveSpeedProvider)
            PlayerGameplayGates.SustainedSkillMoveSpeedMultiplier = null;
        if (PlayerGameplayGates.SustainedSkillLookDegreesPerSecond == SustainedLookSpeedProvider)
            PlayerGameplayGates.SustainedSkillLookDegreesPerSecond = null;
        if (PlayerGameplayGates.IsSustainedSkillFacingCamera == SustainedFacingProvider)
            PlayerGameplayGates.IsSustainedSkillFacingCamera = null;
        if (PlayerGameplayGates.SustainedSkillFacingDirectionOverride == SustainedFacingDirectionProvider)
            PlayerGameplayGates.SustainedSkillFacingDirectionOverride = null;
        if (PlayerGameplayGates.BodyFacingLock == BodyFacingLockProvider)
            PlayerGameplayGates.BodyFacingLock = null;
        steerActive = false;

        if (playerHealth != null)
            playerHealth.DamageApplied -= HandleDamageApplied;

        CancelCharge("コンポーネントが無効になった");
        EndCast();

        // 無効になると Update / LateUpdate が止まる。
        // 「還る」尺は誰も回さないので、ここでは残さず消す
        // （残すと、手のボーンに浮いた渦が二度と消えない）。
        returningToHand = false;
        DestroyVisual();
        DestroyArmCoil();

        // 取得演出の途中で無効になったら、演出は諦めて所持状態だけ残す。
        // 要求を残すと、次に有効化されたとき<b>途中まで巻いた触手</b>が
        // 進める者のいないまま貼り付く。
        acquireCoilRequested = false;
        acquireCoilWrap01 = 1f;

        // ループも同じ理由で即止める。フェードを進める LateUpdate が回らない。
        DestroySustainLoop();

        // カメラの構えも必ず解く。無効になると TickCastLayerWeight が回らないので、
        // ここで解かないとカメラが寄ったまま戻らなくなる。
        if (castFramingActive)
        {
            DrainHoleCastFraming.End();
            castFramingActive = false;
        }

        // プロジェクト共有アセット側のアクションは他システムが有効化しているので触らない。
        // 自前の InputActionReference を使っているときだけ落とす。
        if (netAction != null)
            resolvedAction?.Disable();
    }

    void Update()
    {
        TickCapstones();   // 大輪（噛み直しの時間切れ・渦）
        TickGuideWait();
        TickCastLayerWeight();
        TickArmCoil();
        TickAdsCamera();
        TickAutoAim();   // オートエイムの候補（表示用）を引き直す（2026-11-19）
        TickMouthSteer();

        if (charging)
        {
            TickCharge();
            return;
        }

        if (!WasCastPressedThisFrame())
            return;

        // 獲得直後のガイド待ちは<b>完全に無反応</b>にする。
        // 「今は無理」の揺れを返すと、受け取った直後に拒否されたように見えて
        // 不具合と区別がつかない。まだ何も起きていないことにするのが正しい。
        if (IsWaitingForGuide)
            return;

        // 照準の先に刺さった魔力の杭があれば、吸い込みの代わりに食いついて飛ぶ（2026-11-09）
        // スペルイーターを持っていない間は食いつけない（合図も出さない）
        if (IsUsable && MagicStakeGrapple.TryBeginFromDrainPress(transform))
            return;

        // 吸った魔法を手元に含んでいるなら、渦を開かずにそれを撃ち返す（2026-10-21 カービィ式: 吸う→撃つを同じボタンに）
        if (PlayerHeldSpell.TryFireFromDrainPress(transform))
            return;

        Log(resolvedAction != null
            ? $"入力検知（{resolvedAction.name}）。"
            : $"入力検知（{fallbackKey} 直読み）。");
        TryBeginCharge();
    }

    /// <summary>手の中で渦が芽を出す大きさ（開始サイズに対する比）。</summary>
    const float ChargeBirthScale = 0.22f;

    /// <summary>
    /// 判定 Box の更新はここ。
    ///
    /// Animator が手のボーンを動かしたあとで読みたいので LateUpdate。
    /// <see cref="PlayerAbsorbResolver"/> は同じ LateUpdate の実行順 100 で判定するので、
    /// 実行順 70 のこちらが必ず先に箱を動かしてから評価される。
    /// </summary>
    void LateUpdate()
    {
        // 出ていない間もフェードアウトを進める必要があるので、castActive の外で回す。
        TickSustainLoop();

        if (!castActive)
        {
            // 判定はもう無い。出したものが手元へ還っていく尺だけ残っている。
            if (returningToHand)
            {
                // 還っている最中に回避すると、位置が追いつかず空中に残って見えるので、その場で畳む。
                if (PlayerDodgeController.IsDodging)
                {
                    DestroyVisual();
                    return;
                }
                TickVisualReturn();
            }
            return;
        }

        // 出している最中に回避したら、渦は置き去りにせず一緒に消す。
        if (PlayerDodgeController.IsDodging)
        {
            InterruptCast("回避");
            return;
        }

        // 畳まれている最中。判定はもう閉じているので、見た目を消すだけ。
        if (collapseStartedUnscaled > 0f)
        {
            TickCollapse();
            return;
        }

        // 出している最中に吹き飛ばされたら、渦も一緒に消える。
        if (PlayerKnockbackController.IsKnockbackLockActive)
        {
            InterruptCast("ノックバック");
            return;
        }

        UpdateStaminaMouth();
        float elapsed = Time.unscaledTime - castStartedUnscaled;
        // 吸い込んでいる物がある間は、口を少し長く開けておく（最大 +1 秒）。手のひらのつぼみ（届く距離 0）は、引き寄せた物が届くまで待たないと食べられない
        // 胃袋 段 2（2026-11-14）: 食べるたびに口が開いている時間が延びる
        float lifetime = NetLifetimeSeconds + StomachExtraOpenSeconds;
        // 軽い物を続けて食べている間は、上限を伸ばす（2026-11-20）
        float holdCap = Time.unscaledTime < _lightChainUntilUnscaled ? LightChainMaxSeconds : 1f;
        bool suctionHolds = Time.unscaledTime < _suctionBusyUntil && elapsed < lifetime + holdCap;
        if (elapsed >= lifetime && !suctionHolds && !TickSustain())
        {
            // 押したままなのに閉じた＝スタミナが尽きた。煙を吐いてしぼむ（2026-10-21）
            if (staminaMouthFeedback && sustainStartedUnscaled > 0f && IsCastHeld()
                && locomotionStamina != null && locomotionStamina.Current <= 1f)
                PlayStaminaFizzle();
            Log(sustainStartedUnscaled > 0f
                ? "維持を終了（指を離したかスタミナ切れ）。"
                : "渦は空振り（攻撃が届かなかった）。");
            EndCast();
            return;
        }

        // 前進は travelSeconds で終わり、その後は holdSeconds のあいだ最大到達点に留まる。
        float travel = Mathf.Clamp01(elapsed / Mathf.Max(0.05f, travelSecondsUnscaled));

        // <b>行き過ぎてから戻る。</b>
        //
        // 目標の大きさできっかり止まると、どれだけ速く開いても「置かれた」に見える。
        // 一度大きく開いて縮む動きは、止まる寸前まで加速していた証拠になるので、
        // 目には勢いとして読まれる ―― 溜めの無い技で迫力を作れる数少ない手。
        // Clamp01 を外してあるのは、1 を超えさせるのがここの目的だから。
        float shape = expandCurve.Evaluate(travel);
        shape = Mathf.Max(0f, shape + OvershootAt(travel));

        // 進む距離は等速ではなく、出だしを速くして先端が「刺さる」ように見せる。
        float reach = EffectiveTravelDistance * (1f - (1f - travel) * (1f - travel));

        // 押しっぱなしの間は、口が手とカメラに付いてくる。
        //
        // 離したらそこで縁が切れる ―― 口の向きと位置は TickFollowAim を
        // 呼ばなくなった時点で止まるので、見た目の根元も一緒に手から外す。
        // 片方だけ残すと、止まった口と付いてくる根元のあいだで渦が伸びる。
        // **構えに入っている間だけ追従する。**
        // 単押し（下がって離した）は追従せず、置いた場所に残る。
        // ここが2つの入力を分けている本体 ―― 「引いて置く」と「持って構える」の差。
        bool holding = IsStanceActive;
        if (holding)
        {
            if (followAimWhileHeld)
                TickFollowAim();
        }
        else if (!AllowHold || !IsCastHeld())
        {
            // <b>切り離すのは「指を離した」ときだけ。</b>
            //
            // 以前はここが単に else だったので、<b>バックステップ中に切り離されていた</b> ――
            // 跳んでいる間はまだ IsStanceActive が false（構えに移れる時刻に達していない）なのに、
            // 押しっぱなしでも「離した」と同じ扱いになっていた。
            // しかも FreezeVisualFromHand は一度切ると早期 return するので、
            // 跳び終わって構えに入っても<b>二度と手に戻らない</b>。
            //
            // 見るべきは構えに入れたかどうかではなく、指がまだ乗っているか。
            //
            // followAfterRelease（既定 ON）なら、離した後も押している間と同じく付いてくる（2026-10-08）。
            if (SpellEaterMode)
            {
                // スペルイーター: 口はマウス／右スティックで動かせる（視点は止まる。2026-11-06）。根元は手に付いてくる
                if (steerActive)
                    castRotation = ResolveSteeredRotation();
                castOriginWorld = ResolveHandWorldPosition() + castRotation * Vector3.forward * handForwardOffset;
            }
            else if (followAfterRelease)
            {
                if (followAimWhileHeld)
                    TickFollowAim();
            }
            else
            {
                FreezeVisualFromHand();
            }
        }

        // オートエイムで狙っている物へ向きを追わせる（箱・見た目・UpdateExternalCastBox が同じ向きを使う。OFF・狙いなしなら何もしない・2026-11-19）
        TickAutoAimTrack();

        Vector3 forward = castRotation * Vector3.forward;
        Vector3 previousCenter = currentBoxCenter;

        currentBoxSize = Vector3.Lerp(startSize, endSize, shape) * EffectiveSizeScale;
        currentBoxSize = CapGiantBox(WidenForMouths(currentBoxSize, reach));   // 口が増えた分、食べる幅が横に広がる（2026-11-13 夜）。巨大化でも幅は 8m まで
        currentOpen = shape;
        currentBoxCenter = castOriginWorld + forward * (reach + currentBoxSize.z * 0.5f);

        TickContinuousAbsorbWindow();
        PlayerAbsorbState.UpdateExternalCastBox(currentBoxCenter, castRotation, currentBoxSize);
        StunTouchedEnemies();

        // 開いている間はここが基準速度。維持で押し続けているあいだも回り続ける。
        TickVisualSpin(1f);
        SyncVisual();
    }

    /// <summary>
    /// 飲み込んだ瞬間の手応え（揺れ・口への引き寄せ・振動・衝撃波）。
    /// 音とヒットストップは <see cref="HandleAbsorbSuccess"/> 側。ここは<b>見た目と手</b>だけ。
    /// </summary>
    bool _circlePeelStarted;

    /// <summary>吸った魔法陣を探して、剥がれる演出を始める（2026-10-20）。見つからなければ false（前のまま消える）。</summary>
    float _circlePeelWait = -1f;
    MagicCircleController _carryingCircle;

    /// <summary>カメラの構えを掛けているか。二重に End を呼ばないための旗。</summary>
    bool castFramingActive;

    // ─────────────────────────────────────────────
    // 光（世界を照らす）
    // ─────────────────────────────────────────────

    Light castLight;

    // ─────────────────────────────────────────────
    // 演出用の渦（2026-10-17 渦の取得演出）
    // ─────────────────────────────────────────────
    //
    // 本人「吸い込みの渦で使ってるやつ、プレイヤーが使ってるやつじゃなくない？」
    // 取得演出で妖精を吸い出す渦を、<b>いつもの渦と同じ作り</b>（同じメッシュ・同じ材質・口の円盤・光）で出す。
    // 判定・魔力・クールダウン・状態（castActive など）には一切触らない。見た目だけの別個体。

    GameObject puppetInstance;
    GameObject puppetMouth;
    Material puppetMaterial;
    Material puppetMouthMaterial;
    Mesh puppetMesh;
    Mesh puppetMouthMesh;
    Light puppetLight;
    float puppetSpinDegrees;
    float puppetSpinBoost;

    Vector3 puppetMouthWorld;

    /// <summary>演出用の渦の口（手から一番遠い端）。</summary>
    public Vector3 PuppetVortexMouth => puppetInstance != null ? puppetMouthWorld : ResolveHandWorldPosition();

    /// <summary>演出用の渦の真ん中（吸い込まれる物の行き先）。</summary>
    public Vector3 PuppetVortexCenter =>
        puppetInstance != null ? puppetInstance.transform.position : ResolveHandWorldPosition();

    [Header("取得演出の渦の音（2026-10-18）")]
    [Tooltip("ON: 取得演出の渦でも、いつもの V と同じ渦のループ（開いている間）と飲み込みの音（妖精を吸うたび）・閉じたときの音を鳴らす。引き込む間はループが強く高くなる。\nOFF: 前のまま（溜めと発動の音だけ）。")]
    [SerializeField] bool puppetPlaysVortexSfx = true;
    [Tooltip("ON: 渦が閉じたときに 2 拍目の音を鳴らす。\n既定 OFF: 演出ではカメラが手のすぐそばにあり、0dB まで振り切れて『段ボールを叩いたような甲高い一音』で耳が痛かった（本人 10/18）。")]
    [SerializeField] bool puppetPlaysArrival = false;
    [Tooltip("ループの音量の倍率（いつもの V のループ音量に掛ける）。")]
    [SerializeField, Range(0f, 2f)] float puppetLoopVolumeScale = 1.2f;
    [Tooltip("引き込む間にループのピッチをどれだけ上げるか。")]
    [SerializeField, Range(0f, 0.5f)] float puppetInhalePitch = 0.18f;
    [Tooltip("ループの立体感（0 = 画面全体から・1 = 渦の位置から）。カットでカメラの距離が大きく変わるので半分ほど。")]
    [SerializeField, Range(0f, 1f)] float puppetLoopSpatialBlend = 0.4f;

    AudioSource puppetLoopSource;
    float puppetLoopDuck, puppetInhale, puppetInhaleSeconds = 0.35f;
    bool puppetLoopDuckRising;

    // ─────────────────────────────────────────────
    // 待機中 ―― 腕に巻きついている
    // ─────────────────────────────────────────────

    /// <summary>一度失敗したら黙る。毎フレーム警告を吐き続けないための掛け金。</summary>
    bool armCoilFailed;

    float acquireCoilGlowScale = 1f;

    // ─────────────────────────────────────────────
    // 入力・参照解決
    // ─────────────────────────────────────────────

    /// <summary>
    /// キャストモーションを撃つ。
    ///
    /// <b>クリップを溜めの長さへ引き伸ばす。</b>
    /// hero_spellCastA は「0.25 秒で突き出して、残り 0.8 秒はポーズ保持」という形なので、
    /// 等速で流すと手が止まったあと 0.8 秒経ってから渦が出る。
    /// 突き出しが発動の瞬間にちょうど伸びきるよう、再生速度を落として合わせる。
    /// </summary>
    void PlayCastMotion()
    {
        if (animator == null || !animator.isActiveAndEnabled)
            return;

        if (hasCastSpeedParam)
            animator.SetFloat(castSpeedParamId, ResolveCastMotionSpeed());

        if (hasCastTrigger)
            animator.SetTrigger(castTriggerId);
    }

    /// <summary>突き出しが「発動の瞬間」に伸びきる再生速度。</summary>
    float ResolveCastMotionSpeed()
    {
        if (castMotionThrustSeconds <= 0.001f)
            return 1f;

        float untilRelease = Mathf.Max(0.05f, chargeSecondsUnscaled * Mathf.Clamp01(releaseAt01));

        // 突き出しに使える時間が伸びたぶんだけ、ゆっくり流す。
        return Mathf.Clamp(castMotionThrustSeconds / untilRelease, 0.05f, 4f);
    }

    bool WasCastPressedThisFrame()
    {
        // fallbackKey はアクションが見つからないときだけの保険。併用するとキー設定で変えても R で撃ててしまう。
        if (resolvedAction != null)
            return resolvedAction.WasPressedThisFrame();

        Keyboard keyboard = Keyboard.current;
        return keyboard != null && keyboard[fallbackKey].wasPressedThisFrame;
    }

    void ResolveAction()
    {
        resolvedAction = netAction != null ? netAction.action : null;
        if (resolvedAction != null)
            return;

        // Player/Decoy（Gamepad=R2 / Keyboard=R）をそのまま引き継ぐ。
        // 入力アセットにアクションを増やさずに差し替えられるようにするため。
        resolvedAction = ProjectInputActions.Decoy;
    }

    void CacheAnimatorParams()
    {
        hasCastTrigger = false;
        hasCastSpeedParam = false;
        hasHoldBoolParam = false;
        if (animator == null || animator.runtimeAnimatorController == null)
            return;

        // 維持中の構えポーズへ入るための旗。無ければ従来どおり尺で戻るだけ。
        if (!string.IsNullOrEmpty(holdBoolParam))
        {
            holdBoolId = Animator.StringToHash(holdBoolParam);
            foreach (AnimatorControllerParameter hp in animator.parameters)
            {
                if (hp.type == AnimatorControllerParameterType.Bool && hp.nameHash == holdBoolId)
                {
                    hasHoldBoolParam = true;
                    break;
                }
            }
        }

        // 飲んだ瞬間の押され。無ければ押されないだけ。
        hasAbsorbPushTrigger = false;
        if (!string.IsNullOrEmpty(absorbPushTriggerParam))
        {
            absorbPushTriggerId = Animator.StringToHash(absorbPushTriggerParam);
            foreach (AnimatorControllerParameter ap in animator.parameters)
            {
                if (ap.type == AnimatorControllerParameterType.Trigger && ap.nameHash == absorbPushTriggerId)
                {
                    hasAbsorbPushTrigger = true;
                    break;
                }
            }
        }

        // 再生速度のつまみ。無ければ等速で流すだけ（引き伸ばしが効かない）。
        castSpeedParamId = Animator.StringToHash("DrainHoleCastSpeed");
        foreach (AnimatorControllerParameter sp in animator.parameters)
        {
            if (sp.type == AnimatorControllerParameterType.Float && sp.nameHash == castSpeedParamId)
            {
                hasCastSpeedParam = true;
                break;
            }
        }

        if (string.IsNullOrEmpty(castTriggerParam))
            return;

        castTriggerId = Animator.StringToHash(castTriggerParam);
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.nameHash == castTriggerId)
            {
                hasCastTrigger = true;
                return;
            }
        }

        Debug.LogWarning(
            $"[{nameof(PlayerDrainHoleSkill)}] {name}: Animator に Trigger '{castTriggerParam}' がありません。"
            + " キャストモーションは再生されません。", this);
    }

    /// <summary>
    /// 囮側は「コードを残したまま眠らせる」。消さないのは、敵が増えたときに
    /// 別枠のスキルとして復活させるため（<c>Docs/DimDecoy_Redesign.md</c> §7）。
    /// </summary>
    void DisableDecoySkillIfRequested()
    {
        if (!disableDecoySkillOnAwake)
            return;

        var decoy = GetComponent<PlayerDimDecoySkill>();
        if (decoy == null || !decoy.enabled)
            return;

        decoy.enabled = false;
        Log("PlayerDimDecoySkill を無効化した（同じ R を読むため）。"
            + " 囮を別スキルとして復活させるときは Disable Decoy Skill On Awake を OFF にする。");
    }

    bool IsGrounded()
    {
        if (characterController == null)
            return true;
        if (characterController.isGrounded)
            return true;

        Bounds b = characterController.bounds;
        Vector3 origin = new(b.center.x, b.min.y + 0.02f, b.center.z);
        float rayLen = characterController.skinWidth + 0.2f;
        return Physics.Raycast(origin, Vector3.down, rayLen, ~0, QueryTriggerInteraction.Ignore);
    }

    void Log(string message)
    {
        if (!enableDebugLog)
            return;

        Debug.Log($"[PlayerDrainHoleSkill] {message}", this);
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || !Application.isPlaying || !castActive)
            return;

        // 網そのもの（向きを持った箱）。畳まれ始めたら色が変わる。
        Gizmos.color = collapseStartedUnscaled > 0f
            ? (collapsedByAbsorb
                ? new Color(1f, 0.72f, 0.30f, 0.95f)     // 受けた
                : new Color(0.85f, 0.30f, 0.30f, 0.95f)) // 色なしで畳まれた（現在は未使用）
            : new Color(0.35f, 0.95f, 1f, 0.9f);
        Gizmos.matrix = Matrix4x4.TRS(currentBoxCenter, castRotation, Vector3.one);
        Gizmos.DrawWireCube(Vector3.zero, currentBoxSize);
        Gizmos.matrix = Matrix4x4.identity;

        // 実際に判定へ渡している AABB（斜めを向くと網より膨らむ）
        Bounds aabb = BuildWorldAlignedBounds();
        Gizmos.color = new Color(1f, 1f, 1f, 0.25f);
        Gizmos.DrawWireCube(aabb.center, aabb.size);
    }
}
