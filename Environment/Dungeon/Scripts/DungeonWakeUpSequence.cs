using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-420)]
public sealed class DungeonWakeUpSequence : MonoBehaviour
{
	public enum CaptionMode
	{
		[Tooltip("depth 0 に降りるたびに出す。")]
		EveryTime,
		[Tooltip("出さない（暗幕は明転まで残す）。")]
		Never
	}

	[Header("有効化")]
	[Tooltip("OFF で演出を丸ごと無効化する（デバッグ用）。")]
	[SerializeField]
	private bool enableSequence = true;

	[Tooltip("この深度に降り立ったときだけ再生する。0 が1層。")]
	[SerializeField]
	private int playAtDepth;

	[Header("カメラ（シーンに手置き）")]
	[Tooltip("Wide=倒れている主人公の右後方 / Close=顔。未設定ならカメラ演出なしでアニメだけ流れる。")]
	[SerializeField]
	private CinematicShotRig shotRig;

	[Tooltip("カメラの注視先にするボーン／ソケット名。プレイヤー配下から名前で探す。")]
	[SerializeField]
	private string lookAtBoneName = "Socket_Head";

	[Header("アニメーション")]
	[Tooltip("wakeUp の再生速度。小さいほどゆっくり。Play 中に変えても即反映される。")]
	[SerializeField]
	[Range(0.2f, 2f)]
	private float wakeUpSpeed = 1f;

	[Tooltip("wakeUp.anim の素の長さ（秒）。実効時間 = この値 ÷ 再生速度。")]
	[SerializeField]
	[Min(0.1f)]
	private float wakeUpClipSeconds = 6.79f;

	[Tooltip("起き上がり始める前に、倒れた姿勢（クリップの 0 フレーム目）のまま止めておく秒数。\nゲート到着ありなら解放の瞬間から、なしなら明けてから数える。\nカメラの Wide もこの間は保持され、起き上がり始めた瞬間から従来の尺で進む。0 で従来どおり。")]
	[SerializeField]
	[Min(0f)]
	private float lyingHoldSeconds = 1f;

	[SerializeField]
	private string wakeUpTriggerName = "WakeUp";

	[SerializeField]
	private string wakeUpSpeedParamName = "WakeUpSpeed";

	[Tooltip("wakeUp を再生するステート名。終了時に最終フレームを取り直すのに使う。")]
	[SerializeField]
	private string wakeUpStateName = "WakeUp";

	[Tooltip("演出後に戻すステート名。")]
	[SerializeField]
	private string locomotionStateName = "Idle Walk Run Blend";

	[Header("起き上がりぶんの位置合わせ")]
	[Tooltip("wakeUp は「寝ている場所」から「立つ場所」まで体が動くが、ルートモーションが OFF なので Transform は動かない。\nそのままロコモーションへ戻すと体だけがルートの位置へ弾かれ、『起き上がったあと Z 方向に 1m ほど動かされる』ように見える。\n\nON にすると、演出の最後に体が居る場所へルートを移動させて辻褄を合わせる。暗転中に行うので瞬間移動して問題ない。")]
	[SerializeField]
	private bool compensateWakeUpPoseOffset = true;

	[Tooltip("ズレを測る基準ボーン。腰のように体の中心に近いものを指定する。見つからなければ補正を諦めて従来どおり開始座標へ戻す。")]
	[SerializeField]
	private string poseAnchorBoneName = "hips";

	[Tooltip("補正した先が壁の中／床が無い場合は補正を取り消して開始座標へ戻す。OFF にすると測った値をそのまま適用する。")]
	[SerializeField]
	private bool validateCompensatedPosition = true;

	[Header("武器の表示")]
	[Tooltip("ON: 演出の間だけ手の武器を隠す。\n\n起床アニメは丸腰で倒れている前提で作ってあり、手に剣があると地面や体にめり込んだまま 7 秒映る。また演出の直後に通路で最初の武器を拾う設計（DungeonStartWeaponPlacer）なので、ここで武装していると矛盾する。")]
	[SerializeField]
	private bool hideWeaponDuringSequence = true;

	[Tooltip("隠す対象のソケット名。この GameObject ごと休ませるので、演出中に装備が差し替わっても（セーブ復元は演出の直前に走る）新しく生えた武器も隠れたままになる。")]
	[SerializeField]
	private string weaponAttachPointName = "WeaponPosition";

	[Header("ゲート到着（Docs/Design/1層ゲート到着演出_設計.md）")]
	[Tooltip("ON: 起床演出の前に「黒画面のセリフ → 円紋章から紫のゲートがせり上がり、ゲートが床を離れた跡に主人公が倒れている」を足す。\nOFF: 従来の起床演出だけになる。")]
	[SerializeField]
	private bool enableGateArrival = true;

	[Tooltip("ゲートの Prefab。空なら DungeonPortalArrivalSequence と同じ探し方（BossRoomDirector の上りゲート → Resources/Dungeon/FloorAscendGate）。")]
	[SerializeField]
	private GameObject gatePrefab;

	[Tooltip("ゲートの向き。\nFlat（既定）: 床と平行に寝かせ、倒れた主人公を囲むように床の上で開いてから真上へ持ち上がる。\nUpright: 立てて床下からせり上がる（旧。体を縦に切るように見える）。")]
	[SerializeField]
	private WakeUpGateArrival.Orientation gateOrientation;

	[Tooltip("Flat: 床の上で開ききるまでの秒数。主人公はこのあいだ円の中で伏せられている。")]
	[SerializeField]
	[Min(0.05f)]
	private float flatGateOpenSeconds = 0.6f;

	[Tooltip("Flat: 床の上で開くときの大きさ（0 → 1）。末尾で 1 を少し超えると「ぐっと開いて落ち着く」。")]
	[SerializeField]
	private AnimationCurve flatGateOpenCurve = new AnimationCurve(new Keyframe(0f, 0f, 0f, 1.6f), new Keyframe(0.68f, 1.08f, 0.4f, 0.4f), new Keyframe(1f, 1f, 0f, 0f));

	[Tooltip("Flat: 開くときに床から浮かせておく高さ（m）。床と面が重なってちらつかないように。")]
	[SerializeField]
	[Min(0f)]
	private float flatGateStartHeight = 0.03f;

	[Tooltip("Flat: riseSeconds で持ち上がる高さ（m）。そのあとは速度を引き継いで減速しながら閉じる。")]
	[SerializeField]
	[Min(0.1f)]
	private float flatGateRiseHeight = 2.6f;

	[Tooltip("Flat: ゲートの面が倒れた体を下から上へ通り抜けるのにかける秒数。\n面より下だけが描かれるので、体が床の側から順に現れていく（ゲートの中から出てくる）。\n面が体の一番上を越えた瞬間が解放。0 にすると従来どおり、面が床から離れた瞬間に一度に現れる。\n体を切れるのは DIMAZE/Character シェーダの Renderer だけ。それ以外は解放で一度に出る。")]
	[SerializeField]
	[Min(0f)]
	private float flatGateEmergeSeconds = 1f;

	[Tooltip("Flat: 倒れた姿勢で一番高いボーンにこれを足した高さを「体の一番上」とみなす（m）。\nボーンは体の芯なので肉の厚みぶん足す。解放の瞬間に体の一部がポッと出るなら上げる。")]
	[SerializeField]
	[Min(0f)]
	private float bodyTopMargin = 0.12f;

	[Tooltip("原寸に掛ける倍率。上げると天井に刺さるので、生成時に天井までの距離を測って警告を出す（自動では縮めない）。")]
	[SerializeField]
	[Min(0.2f)]
	private float gateScaleMultiplier = 1f;

	[Tooltip("明転の開始から上昇開始まで。空の円紋章を一瞬見せる。")]
	[SerializeField]
	[Min(0f)]
	private float riseDelaySeconds = 0.35f;

	[Tooltip("完全に沈んだ状態 → 解放（最下点が床を離れる）まで。")]
	[SerializeField]
	[Min(0.1f)]
	private float riseSeconds = 2.2f;

	[Tooltip("上昇の進み方（時間 0..1 → 位置 0..1）。ゆっくり顔を出し、だんだん速くなる。\n終端の傾きを 0 にしないこと。解放の瞬間に止まると「置いていった」ではなく「止まった」に見える。\n解放のあとは、この終端の速度をそのまま引き継いで減速する。")]
	[SerializeField]
	private AnimationCurve riseCurve = new AnimationCurve(new Keyframe(0f, 0f, 0f, 0f), new Keyframe(1f, 1f, 1.6f, 0f));

	[Tooltip("最下点がこの高さ（m）を越えたら解放＝主人公が現れる。「床を離れた瞬間」。\n体が透けて見えて気になるなら上げる（0.3 で体の厚みを抜ける）。")]
	[SerializeField]
	[Min(0f)]
	private float releaseClearance = 0.02f;

	[Tooltip("解放後に上がる距離の上限（m）。解放後は解放の瞬間の速度から一定の減速で止まり、距離はその結果で決まる（既定値で約 1.3m）。これを超えそうなときだけ早めに止める。")]
	[SerializeField]
	[Min(0f)]
	private float maxPostRiseDistance = 1.5f;

	[Tooltip("解放から閉じきるまで。")]
	[SerializeField]
	[Min(0.1f)]
	private float closeSeconds = 0.7f;

	[Tooltip("閉じるときの大きさ（1 → 0）。円の中心を基準に縮む。DungeonPortalArrivalSequence と同じ形。")]
	[SerializeField]
	private AnimationCurve closeCurve = new AnimationCurve(new Keyframe(0f, 1f, 0f, -0.4f), new Keyframe(0.35f, 0.92f, -0.4f, -1.2f), new Keyframe(1f, 0f, -2.2f, 0f));

	[Tooltip("ゲートの表裏を反転する。煙が Wide から見えない（裏を向いている）ときに ON。")]
	[SerializeField]
	private bool flipGateFacing;

	[Tooltip("解放の瞬間に床に出す土煙。空なら出さない。色は床の石の色にすること（紫は使わない）。")]
	[SerializeField]
	private GameObject releaseDustPrefab;

	[SerializeField]
	[Min(0.1f)]
	private float releaseDustLifetime = 4f;

	[Tooltip("ゲートが開く音。空なら DungeonAscentAudioBank.portalOpen。")]
	[SerializeField]
	private AudioClip gateOpenClip;

	[Tooltip("ゲートが閉じる音（解放と同時）。空なら DungeonAscentAudioBank.portalClose。")]
	[SerializeField]
	private AudioClip gateCloseClip;

	[Tooltip("ゲートが開いているあいだのループ。空なら DungeonAscentAudioBank.portalLoop。")]
	[SerializeField]
	private AudioClip gateLoopClip;

	[SerializeField]
	[Range(0f, 1f)]
	private float gateVolume = 0.85f;

	[Tooltip("天井判定に使う層。")]
	[SerializeField]
	private LayerMask gateCeilingMask = -1;

	[Tooltip("ゲートの上端が天井からこの距離（m）より近づくなら警告する。")]
	[SerializeField]
	[Min(0f)]
	private float ceilingWarnMargin = 0.1f;

	[Tooltip("半径・天井までの距離・解放の速度と予定時刻をログに出す（天井に届く警告はこれが OFF でも出る）。")]
	[SerializeField]
	private bool logGateGeometry = true;

	[Tooltip("セリフのあと、暗幕が明けきるまでの秒数。")]
	[SerializeField]
	[Min(0.01f)]
	private float arrivalRevealSeconds = 0.5f;

	[Header("セリフ（ゲート到着の前、黒画面に1行）")]
	[SerializeField]
	private CaptionMode captionMode;

	[Tooltip("1行だけ。毎回読んでも邪魔にならない長さ（15字以内が目安）。")]
	[SerializeField]
	private string captionText = "生きるためには進め。";

	[SerializeField]
	[Min(8f)]
	private float captionFontSize = 40f;

	[Tooltip("文字・主の色（Hub_ShopScene_Design.md §7-1f）。紫は使わない（異空間の専用色）。")]
	[SerializeField]
	private Color captionColor = new Color32(242, 237, 227, 255);

	[SerializeField]
	[Min(0.01f)]
	private float captionFadeInSeconds = 0.6f;

	[SerializeField]
	[Min(0f)]
	private float captionHoldSeconds = 1.8f;

	[SerializeField]
	[Min(0.01f)]
	private float captionFadeOutSeconds = 0.5f;

	[Tooltip("セリフが消えてから明転を始めるまで、黒のまま待つ秒数。")]
	[SerializeField]
	[Min(0f)]
	private float captionTailBlackSeconds = 0.3f;

	[Header("音")]
	[Tooltip("演出の音を担うコンポーネント。未設定なら同じ GameObject から自動で探す。見つからなければ無音のまま演出だけ流れる。")]
	[SerializeField]
	private DungeonWakeUpAudio audioTrack;

	[Header("スキップ（長押し）")]
	[SerializeField]
	private bool allowSkip = true;

	[Tooltip("この秒数が経つまでスキップを受け付けない（誤爆防止）。")]
	[SerializeField]
	[Min(0f)]
	private float skipEnableDelay = 1f;

	[Tooltip("押し続けてスキップが成立するまでの秒数。")]
	[SerializeField]
	[Min(0.05f)]
	private float skipHoldSeconds = 0.6f;

	[Tooltip("離したときゲージが戻る速さの倍率。2 なら溜めの2倍速で巻き戻る。")]
	[SerializeField]
	[Min(0.1f)]
	private float skipReleaseDecayScale = 2f;

	[SerializeField]
	private string skipHintText = "長押しでスキップ";

	[Header("立ち位置の固定")]
	[Tooltip("演出中はプレイヤーの座標と向きを開始時の値に釘付けにし、終了時にも必ず戻す。\n\nwakeUp はルートモーション OFF の設計（開始位置と終了位置が一致する）だが、重力・CharacterController のスイープ・PlayerStuckResolver の押し出しなどは入力が塞がっていても動き続けるため、7秒の間に少しずつ流れて『起き上がったあとヌルっと前に滑る』ように見えることがある。\nOFF にすると流れるに任せる（原因の切り分け用）。")]
	[SerializeField]
	private bool holdPlayerStillDuringSequence = true;

	[Tooltip("演出の前後でプレイヤーがどれだけ動いたかを Console に出す。\n固定を ON にしていても『何がどれだけ押していたか』は記録される。")]
	[SerializeField]
	private bool logPlayerDrift = true;

	[Tooltip("このメートル数を超えて流れていたら警告に格上げする。")]
	[SerializeField]
	[Min(0.001f)]
	private float driftWarnThreshold = 0.05f;

	[Tooltip("操作を返したあと、この秒数だけプレイヤーの座標を見張ってログに出す。\n0 で無効。演出中ではなく『解除した直後』に滑っている場合はここに出る。")]
	[SerializeField]
	[Min(0f)]
	private float postReleaseWatchSeconds = 1.5f;

	[Header("演出後のカメラ")]
	[Tooltip("演出が終わって操作を返すとき、ゲームプレイカメラを必ずプレイヤーの背面へ置き直す。\nOFF にすると、最後まで見たときとスキップしたときで開始時のカメラの向きが変わる。")]
	[SerializeField]
	private bool snapCameraBehindPlayerOnFinish = true;

	[Tooltip("ON: 最後まで見たときは暗転せず、顔の寄りの絵から操作カメラまでカメラを動かして繋ぐ。\n秒数と緩急は CinematicCameraDirector の returnBlendSeconds / returnBlendCurve。\nOFF: 従来どおり暗転して切り替える。スキップしたときは ON でも暗転で畳む（途中の姿勢から立ち位置へ瞬間移動するので、見せられない）。")]
	[SerializeField]
	private bool blendCameraOnFinish = true;

	[Header("立ち上がりの繋ぎ")]
	[Tooltip("ON: ゲームプレイカメラからブレンドせず、1フレーム目から Wide の絵にする。\n\nOFF（従来）だと明転した瞬間はまだゲームプレイカメラ寄りの絵で、そこから 0.55 秒かけて Wide へ寄っていく。『準備できていないカメラが映る』のはこれが原因。\n\nON にすると開幕ブレンドの 0.55 秒ぶんカメラ演出が短くなるので、CinematicShotRig の wideHoldSeconds を同じだけ足して尺を揃えること（尺ログが差を教えてくれる）。")]
	[SerializeField]
	private bool cutToWideShotImmediately = true;

	[Tooltip("ON: Wide の絵が実際に出来上がるまでロード画面を出したままにし、出来た同フレームに閉じて明転する。\nOFF にすると SceneFlowCoordinator 側の既定どおり、演出の前にロード画面が閉じる。")]
	[SerializeField]
	private bool holdLoadOverlayUntilShotReady = true;

	[Tooltip("ロード画面を閉じる前に待つフレーム数。Cinemachine の Brain が新しいカメラの姿勢を反映するのに最低 1 フレーム要る。")]
	[SerializeField]
	[Min(1f)]
	private int shotReadyWarmupFrames = 2;

	[Header("後始末のフェード（演出専用の暗幕。シーン遷移のフェードとは別物）")]
	[Tooltip("演出を畳むときの暗転。シーン遷移用の 0.45 秒は繋ぎには遅いので専用に持つ。")]
	[SerializeField]
	[Min(0.01f)]
	private float fadeOutSeconds = 0.15f;

	[SerializeField]
	[Min(0.01f)]
	private float fadeInSeconds = 0.25f;

	[Header("デバッグ")]
	[Tooltip("Play 時にアニメとカメラの尺をログ出力し、ズレていたら警告する。")]
	[SerializeField]
	private bool logTimings = true;

	[Tooltip("この秒数以上ズレていたら警告を出す。")]
	[SerializeField]
	[Min(0.01f)]
	private float timingMismatchTolerance = 0.2f;

	private CinematicCameraDirector _heldCameraDirector;

	private Transform _pinnedPlayer;

	private Vector3 _pinnedPosition;

	private Quaternion _pinnedRotation;

	private Vector3 _lastPoseOffset;

	private GameObject _hiddenWeaponRoot;

	private bool _weaponWasActive;

	[Header("開始の抜刀（2026-10-12）")]
	[Tooltip("起床演出が終わってから、操作を返さずに待つ秒数。この間に背中の剣が画面に入る。")]
	[SerializeField]
	[Min(0f)]
	private float startLockSeconds = 1f;

	[Tooltip("ON: 待ったあと、手が空で背中（控え）に武器があれば自動で抜き、抜き終わってから操作を返す。")]
	[SerializeField]
	private bool drawReserveWeaponOnStart = true;

	private bool _startDrawRunning;

	private Coroutine _startDrawRoutine;

	private float _peakDrift;

	private CutsceneSkipUiView _skipView;

	private Canvas _skipCanvas;

	private CanvasGroup _skipGroup;

	private TextMeshProUGUI _skipLabel;

	private Image _skipGaugeFill;

	private Image _blackout;

	private TextMeshProUGUI _caption;

	private WakeUpGateArrival _gate;

	private CinematicCharacterVeil _veil;

	private GateRevealMask _revealMask;

	private float _revealPlaneY = -1f / 0f;

	[Header("起き上がり → Idle のつなぎ（2026-10-12）")]
	[Tooltip("最後まで見たとき、起き上がりの最後の姿勢から Idle へ混ぜる秒数。0 で従来どおり一瞬で切り替える。")]
	[SerializeField]
	[Min(0f)]
	private float idleHandoffSeconds = 0.35f;

	[Header("ワンカットのカメラ（2026-10-17）")]
	[Tooltip("ON: 引き → 手（指が動く）→ 疑似主観（ぼやけ・まばたき）→ 横から起き上がり → 肩越し → 前へ回り込んで抜刀、を 1 台のカメラで撮る（切り替えない）。\nOFF: 従来の Wide → Close。")]
	[SerializeField]
	private bool useOneTakeCamera = true;

	[Tooltip("ワンカットのとき、倒れた姿勢のまま待つ秒数に足す（動かない間・指が動く・目が開く）。")]
	[SerializeField]
	[Min(0f)]
	private float oneTakeExtraLyingSeconds = 2.2f;

	[Tooltip("倒れたまま動かない時間の上限（秒）。lyingHoldSeconds ＋ oneTakeExtraLyingSeconds がこれより長くても、ここで起き上がり始める。\n"
		+ "2026-10-26: 合計 3.2 秒、体がまったく動かない絵が続いて止まって見えていた（本人「起き上がり演出を直して」）。"
		+ "起床クリップの最初の 1 秒もまだ倒れている（頭が少しずつ上がるだけ）ので、ここは短くてよい。0 で上限なし（前の動き）。")]
	[SerializeField]
	[Min(0f)]
	private float maxLyingSeconds = 1.2f;

	[Tooltip("起床クリップをこの秒数から始める。クリップの頭は倒れたまま頭が数 cm 上がるだけで、横からの画ではほぼ止まって見える（2026-10-26）。0 で頭から。")]
	[SerializeField]
	[Min(0f)]
	private float wakeClipStartOffsetSeconds = 0.6f;

	[Tooltip("死んで 1 層から起き上がるときだけ、起床クリップをこの秒数から始める（2026-10-27）。"
		+ "毎回フルで流すと Rise から操作まで約 16 秒かかっていた。倒れて頭が上がるだけの頭の部分を飛ばす。0 でいつもと同じ。")]
	[SerializeField]
	[Min(0f)]
	private float deathRespawnClipStartOffsetSeconds = 2f;

	[Tooltip("死んで起き上がるときの、倒れたまま待つ秒数の上限（2026-10-27）。")]
	[SerializeField]
	[Min(0f)]
	private float deathRespawnMaxLyingSeconds = 0.3f;

	/// <summary>今の起床が、死んで 1 層から出直した直後のものか。</summary>
	private bool _deathRespawnWake;

	[Tooltip("ON（既定）: 起き上がりのアニメーションを最初から最後まで同じ速さでそのまま流す。下の『一度崩れる』は使わない（2026-10-21 本人「暴れてるようにしか見えないから、アニメーションをそのまま使ってほしい」）。\nOFF: 下の stumbleOnce に従う。")]
	[SerializeField]
	private bool playWakeClipAsIs = true;

	[Tooltip("起き上がろうとして一度崩れ、もう一度起きる（ボロボロだが立つ）。")]
	[SerializeField]
	private bool stumbleOnce = true;

	[SerializeField]
	[Min(0f)]
	private float stumbleAtClipSeconds = 0.8f;

	[SerializeField]
	private float stumbleBackSpeed = -2.4f;

	[SerializeField]
	[Min(0f)]
	private float stumbleBackSeconds = 0.3f;

	[SerializeField]
	[Min(0f)]
	private float stumbleHoldSeconds = 0.45f;

	[SerializeField]
	[Min(0.05f)]
	private float stumbleRetrySpeed = 0.75f;

	[Tooltip("ON: 崩れ方をなめらかにする（2026-10-21）。腕の力が抜けてゆっくり沈み、止まって、もう一度押し上げる。\nOFF: 従来（クリップを 2.4 倍で逆再生して戻す）。速さが瞬間で切り替わるので、体が一瞬ブルッと戻ってバグに見えていた。")]
	[SerializeField]
	private bool stumbleSoftSag = true;

	[Tooltip("沈むときの再生速度（負で戻る）。小さいほどゆっくり沈む。")]
	[SerializeField]
	private float stumbleSagSpeed = -0.45f;

	[Tooltip("沈んでいる秒数。")]
	[SerializeField]
	[Min(0f)]
	private float stumbleSagSeconds = 0.6f;

	[Tooltip("速さの変わり方のなめらかさ（大きいほど速く追いつく）。速さを瞬間で変えないので、止まる・沈む・押し上げるの間に段差が出ない。")]
	[SerializeField]
	[Min(0.5f)]
	private float stumbleSpeedSmoothing = 6f;

	private float _wkSpeedNow = -999f;

	[Tooltip("崩れたときの音。空なら Resources/WakeUp/SFX_WakeUp_Stumble。")]
	[SerializeField]
	private AudioClip stumbleSfx;

	[Tooltip("ワンカットのとき、抜刀を演出の中で見せてから操作を返す（決意）。")]
	[SerializeField]
	private bool drawWeaponInSequence = true;

	private WakeUpOneTake _oneTake;

	private WakeUpFloorContact _floorContact;

	private float _wkClip;

	private int _stumbleState;

	private float _stumbleT;

	private bool BeginOneTake(CinematicCameraDirector director, Transform player)
	{
		Vector3 hips = player.position + Vector3.up * 0.3f;
		Vector3 right = Vector3.Cross(Vector3.up, player.forward);
		Vector3 camPos = player.position - player.forward * 3.5f + right * 3f + Vector3.up * 3.2f;
		float fov = 40f;
		if (shotRig != null && shotRig.WideVcam != null)
		{
			camPos = shotRig.WideVcam.transform.position;
			fov = shotRig.WideVcam.m_Lens.FieldOfView;
		}
		_oneTake = WakeUpOneTake.Create(this, player, camPos, hips, fov);
		if (_oneTake != null)
		{
			// 倒れている時間を縮めたぶん、目が覚める（耳鳴り）の拍も前へ寄せる
			float lying = ResolveLyingSeconds();
			_oneTake.eyesAt = Mathf.Min(_oneTake.eyesAt, lying * 0.5f);
			_oneTake.twitchAt = Mathf.Min(_oneTake.twitchAt, lying * 0.3f);
		}
		if (_oneTake == null || !director.BeginProceduralShot(_oneTake.Vcam, 0f))
		{
			if (_oneTake != null)
			{
				UnityEngine.Object.Destroy(_oneTake.gameObject);
			}
			_oneTake = null;
			return false;
		}
		_wkClip = 0f;
		_stumbleState = 0;
		_wkSpeedNow = -999f;
		return true;
	}

	/// <summary>倒れたまま待つ秒数（上限 maxLyingSeconds）。</summary>
	private float ResolveLyingSeconds()
	{
		float total = lyingHoldSeconds + ((_oneTake != null) ? oneTakeExtraLyingSeconds : 0f);
		if (_deathRespawnWake)
			return Mathf.Min(total, deathRespawnMaxLyingSeconds);
		return maxLyingSeconds > 0f ? Mathf.Min(total, maxLyingSeconds) : total;
	}

	private float CurrentWakeSpeed()
	{
		if (!playWakeClipAsIs && stumbleSoftSag && _oneTake != null && stumbleOnce && _wkSpeedNow > -900f)
		{
			return _wkSpeedNow;
		}
		return TargetWakeSpeed();
	}

	private float TargetWakeSpeed()
	{
		float s = Mathf.Max(0.01f, wakeUpSpeed);
		if (_oneTake == null || !stumbleOnce || playWakeClipAsIs)
		{
			return s;
		}
		switch (_stumbleState)
		{
		case 1:
			return stumbleSoftSag ? stumbleSagSpeed : stumbleBackSpeed;
		case 2:
			return 0f;
		case 3:
			return s * stumbleRetrySpeed;
		default:
			return s;
		}
	}

	private void TickStumble(float dt, Transform player)
	{
		if (_oneTake == null || !stumbleOnce || playWakeClipAsIs)
		{
			return;
		}
		if (stumbleSoftSag)
		{
			// 速さは目標へなめらかに寄せる（瞬間で切り替えると体がブルッと戻る）
			float target = TargetWakeSpeed();
			_wkSpeedNow = _wkSpeedNow < -900f ? target : Mathf.Lerp(_wkSpeedNow, target, 1f - Mathf.Exp(-dt * stumbleSpeedSmoothing));
		}
		switch (_stumbleState)
		{
		case 0:
			if (_wkClip >= stumbleAtClipSeconds)
			{
				_stumbleState = 1;
				_stumbleT = 0f;
				AudioClip clip = (stumbleSfx != null) ? stumbleSfx : Resources.Load<AudioClip>("WakeUp/SFX_WakeUp_Stumble");
				if (clip != null && player != null)
				{
					GameSfx.PlayAtPoint(clip, player.position, 0.85f);
				}
			}
			break;
		case 1:
			_stumbleT += dt;
			if (_stumbleT >= (stumbleSoftSag ? stumbleSagSeconds : stumbleBackSeconds) || _wkClip <= 0.03f)
			{
				_stumbleState = 2;
				_stumbleT = 0f;
			}
			break;
		case 2:
			_stumbleT += dt;
			if (_stumbleT >= stumbleHoldSeconds)
			{
				_stumbleState = 3;
				_stumbleT = 0f;
			}
			break;
		case 3:
			if (_wkClip >= stumbleAtClipSeconds + 0.25f)
			{
				_stumbleState = 4;
			}
			break;
		}
	}

	private IEnumerator CoDrawInSequence()
	{
		float t0 = Time.unscaledTime;
		ItemBox box = ((ItemBox.instance != null) ? ItemBox.instance : ItemBox.ResolveInstance());
		bool canDraw = box != null && string.IsNullOrEmpty(box.GetEquippedWeaponItemId()) && !string.IsNullOrEmpty(box.GetEquippedReserveWeaponItemId());
		// 一拍おいてから抜く（回り込むカメラが着くのを待つ）
		while (Time.unscaledTime - t0 < 0.45f)
		{
			yield return null;
		}
		if (canDraw)
		{
			PlayerWeaponSwapInput swap = UnityEngine.Object.FindFirstObjectByType<PlayerWeaponSwapInput>();
			if (swap != null && swap.TryForceDraw())
			{
				float w = 0f;
				yield return null;
				while (PlayerWeaponSwapInput.IsSwapMotionActive && w < 2f)
				{
					w += Time.unscaledDeltaTime;
					yield return null;
				}
			}
		}
		// 構えたところで止める
		float hold = 0f;
		while (hold < 0.55f)
		{
			hold += Time.unscaledDeltaTime;
			yield return null;
		}
	}

	public static bool IsPlaying { get; private set; }

	private bool ShouldLeaveVeil(Renderer r)
	{
		if (r != null)
		{
			if (_revealMask == null || !_revealMask.Contains(r))
			{
				return r.bounds.center.y < _revealPlaneY;
			}
			return true;
		}
		return false;
	}

	public static IEnumerator CoPlayIfPending()
	{
		DungeonWakeUpSequence sequence = TryResolve();
		if (!(sequence == null) && sequence.ShouldPlayNow())
		{
			yield return sequence.CoRun();
		}
	}

	private static DungeonWakeUpSequence TryResolve()
	{
		return UnityEngine.Object.FindFirstObjectByType<DungeonWakeUpSequence>(FindObjectsInactive.Include);
	}

	private bool ShouldPlayNow()
	{
		if (!enableSequence || !isActiveAndEnabled)
		{
			return false;
		}
		DungeonRunController run = UnityEngine.Object.FindFirstObjectByType<DungeonRunController>(FindObjectsInactive.Include);
		if (run == null)
		{
			return false;
		}
		return run.CurrentDepth == playAtDepth;
	}

	[ContextMenu("演出テスト再生")]
	private void DebugPlay()
	{
		if (!Application.isPlaying)
		{
			Debug.LogWarning("[DungeonWakeUpSequence] Play 中のみテストできます。", this);
		}
		else
		{
			StartCoroutine(CoRun());
		}
	}

	private IEnumerator CoRun()
	{
		if (IsPlaying)
		{
			yield break;
		}
		Transform player = ResolvePlayer();
		Animator animator = ((player != null) ? player.GetComponentInChildren<Animator>(includeInactive: true) : null);
		if (animator == null)
		{
			Debug.LogWarning("[DungeonWakeUpSequence] プレイヤーの Animator が見つかりません。演出を飛ばします。", this);
			yield break;
		}
		CinematicCameraDirector director = CinematicCameraDirector.TryResolve();
		DungeonWakeUpAudio track = ResolveAudioTrack();
		IsPlaying = true;
		try
		{
			float animationSeconds = ResolveAnimationSeconds();
			LogTimingsIfNeeded(director, animationSeconds);
			bool arrival = ShouldPlayGateArrival();
			bool showCaption = arrival && captionMode == CaptionMode.EveryTime && !string.IsNullOrWhiteSpace(captionText);
			PlayerInputModeState.SetCinematicBlock(block: true);
			StartWeaponReserveGrant.EnsureInReserve();
			BeginWakeUpPose(animator);
			// 起床クリップは床が約 5cm 低い前提なので、めり込む分だけ体を持ち上げる（2026-10-21）
			_floorContact = WakeUpFloorContact.Attach(player);
			HideWeaponForSequence(player);
			float animationStartTime = Time.unscaledTime;
			_pinnedPosition = player.position;
			_pinnedRotation = player.rotation;
			_pinnedPlayer = player;
			_peakDrift = 0f;
			_lastPoseOffset = Vector3.zero;
			if (arrival)
			{
				FreezeWakeUpState(animator);
				_veil = new CinematicCharacterVeil(player);
				_veil.Hide();
				if (track != null)
				{
					track.HoldBgmSilence();
				}
				yield return CoSpawnGate(player);
			}
			else
			{
				if (track != null)
				{
					track.BeginSequence(player);
				}
				if (lyingHoldSeconds > 0f)
				{
					FreezeWakeUpState(animator);
				}
			}
			bool released = !arrival;
			bool clipStarted = !arrival && lyingHoldSeconds <= 0f;
			float releasedAt = -1f;
			bool cameraFinished = false;
			bool cameraPlaying = director != null && shotRig != null && shotRig.IsConfigured;
			bool holdingCameraShot = cameraPlaying && blendCameraOnFinish;
			// ワンカット（2026-10-17）: Wide → Close の切り替えの代わりに、1 台のカメラを動かし続ける
			bool oneTakeStarted = false;
			if (useOneTakeCamera && director != null && player != null)
			{
				oneTakeStarted = BeginOneTake(director, player);
				if (oneTakeStarted)
				{
					cameraPlaying = false;
					holdingCameraShot = true;
					_heldCameraDirector = director;
				}
			}
			if (cameraPlaying)
			{
				Transform lookTarget = ResolveLookTarget(player);
				Func<bool> holdWide = null;
				if (!clipStarted)
				{
					holdWide = () => clipStarted || !IsPlaying;
				}
				director.PlayBossIntro(shotRig, lookTarget, () =>
				{
					cameraFinished = true;
				}, cutToWideShotImmediately, overrideRigLookAt: false, null, holdWide, 30f, holdingCameraShot);
				if (holdingCameraShot)
				{
					_heldCameraDirector = director;
				}
			}
			else
			{
				cameraFinished = true;
			}
			BuildSkipUi();
			if (arrival)
			{
				SetBlackoutAlpha(1f);
				_blackout.transform.SetAsFirstSibling();
				if (showCaption)
				{
					BuildCaption();
				}
			}
			if (cameraPlaying || oneTakeStarted)
			{
				for (int i = 0; i < shotReadyWarmupFrames; i++)
				{
					HoldPlayerStill();
					yield return null;
				}
			}
			if (holdLoadOverlayUntilShotReady)
			{
				SceneLoadOverlay.Instance?.Hide();
			}
			SceneTransitionScreenFade fade = SceneTransitionScreenFade.Resolve(this);
			if (fade != null)
			{
				if (arrival)
				{
					fade.ClearImmediate();
				}
				else
				{
					yield return fade.CoFadeInIfOpaque();
				}
			}
			float captionSeconds = (showCaption ? (captionFadeInSeconds + captionHoldSeconds + captionFadeOutSeconds + captionTailBlackSeconds) : 0f);
			float revealStart = captionSeconds;
			float riseStart = revealStart + riseDelaySeconds;
			float arrivalStartTime = Time.unscaledTime;
			bool gateOpened = false;
			bool gateCloseSounded = false;
			bool skipped = false;
			float visibleElapsed = 0f;
			float held = 0f;
			while (true)
			{
				float dt = Time.unscaledDeltaTime;
				float arrivalElapsed = Time.unscaledTime - arrivalStartTime;
				HoldPlayerStill();
				_veil?.Tick();
				if (arrival)
				{
					if (showCaption)
					{
						SetCaptionAlpha(EvaluateCaptionAlpha(arrivalElapsed));
					}
					SetBlackoutAlpha(1f - Mathf.Clamp01((arrivalElapsed - revealStart) / Mathf.Max(0.01f, arrivalRevealSeconds)));
					if (_gate != null)
					{
						float gateTime = arrivalElapsed - riseStart;
						if (!gateOpened && gateTime >= 0f)
						{
							gateOpened = true;
							OnGateRiseStart();
						}
						_gate.Evaluate(gateTime);
						if (_revealMask != null && _gate.IsRevealing)
						{
							_revealMask.ShowBelowHeight(_gate.RevealPlaneWorldY);
							_revealPlaneY = _gate.RevealPlaneWorldY;
							_veil?.Exclude(ShouldLeaveVeil);
						}
						if (!gateCloseSounded && _gate.IsFlat && _gate.IsClosing)
						{
							gateCloseSounded = true;
							PlayGateCloseSound();
						}
						if (_gate.IsFinished)
						{
							DestroyGate();
						}
					}
					if (!released && ((_gate != null) ? _gate.IsReleased : (arrivalElapsed >= revealStart)))
					{
						released = true;
						ReleaseFromGate(player, animator, track);
					}
				}
				if (released && !clipStarted)
				{
					if (releasedAt < 0f)
					{
						releasedAt = Time.unscaledTime;
					}
					if (Time.unscaledTime - releasedAt >= ResolveLyingSeconds())
					{
						clipStarted = true;
						ApplySpeedParameter(animator);
						animationStartTime = Time.unscaledTime;
						_wkClip = 0f;
						// 動かない頭の部分を飛ばす（ワンカットのときだけ。時計は _wkClip で数えているので、そのまま進めれば尺も合う）
						float startOffset = _deathRespawnWake ? Mathf.Max(wakeClipStartOffsetSeconds, deathRespawnClipStartOffsetSeconds) : wakeClipStartOffsetSeconds;
						if (_oneTake != null && startOffset > 0f && animator != null && !string.IsNullOrEmpty(wakeUpStateName))
						{
							float offset = Mathf.Min(startOffset, wakeUpClipSeconds * 0.5f);
							animator.Play(wakeUpStateName, 0, offset / Mathf.Max(0.01f, wakeUpClipSeconds));
							_wkClip = offset;
						}
					}
				}
				if (clipStarted && _oneTake != null)
				{
					TickStumble(dt, player);
					_wkClip = Mathf.Max(0f, _wkClip + dt * CurrentWakeSpeed());
				}
				float elapsed = (clipStarted ? ((_oneTake != null) ? (_wkClip / Mathf.Max(0.01f, wakeUpSpeed)) : (Time.unscaledTime - animationStartTime)) : 0f);
				if (_oneTake != null)
				{
					_oneTake.Released = released;
					_oneTake.LyingSeconds = ((releasedAt >= 0f) ? (Time.unscaledTime - releasedAt) : 0f);
					_oneTake.ClipStarted = clipStarted;
					_oneTake.ClipSeconds = _wkClip;
				}
				if (clipStarted)
				{
					if (elapsed >= animationSeconds)
					{
						break;
					}
					ApplySpeedParameter(animator);
					if (track != null)
					{
						track.Tick(elapsed * Mathf.Max(0.01f, wakeUpSpeed));
					}
				}
				visibleElapsed += dt;
				if (allowSkip && visibleElapsed >= skipEnableDelay)
				{
					ShowSkipUi(Mathf.Clamp01((visibleElapsed - skipEnableDelay) / 0.35f) * 0.85f);
					held = ((!IsSkipHeld()) ? Mathf.Max(0f, held - dt * skipReleaseDecayScale) : (held + dt));
					SetSkipGauge(Mathf.Clamp01(held / skipHoldSeconds));
					if (held >= skipHoldSeconds)
					{
						skipped = true;
						break;
					}
				}
				yield return null;
			}
			FreezeWakeUpState(animator);
			bool blendOut = (!skipped & holdingCameraShot) && director != null;
			if (track != null)
			{
				track.EndSequence(blendOut ? Mathf.Max(fadeOutSeconds, director.ReturnBlendSeconds) : fadeOutSeconds);
				track.ReleaseBgmSilence();
			}
			if (blendOut)
			{
				ShowSkipUi(0f);
				SetCaptionAlpha(0f);
				DestroyGate();
				RevealVeil();
				Vector3 blendLanding = ResolveLandingPosition(animator, player);
				yield return CoHandoffToIdle(animator, player, blendLanding);
				RestorePinnedPlayerPose(blendLanding);
				RestoreWeaponAfterSequence();
				bool drewInSequence = false;
				if (_oneTake != null && drawWeaponInSequence)
				{
					// 前へ回り込み、抜刀を見せてから操作を返す（決意）
					_oneTake.Drawing = true;
					drewInSequence = true;
					yield return CoDrawInSequence();
				}
				if (_oneTake != null)
				{
					_oneTake.ReleaseBody();
				}
				Coroutine cameraReturn = director.BlendToGameplay(snapCameraBehindPlayerOnFinish);
				if (cameraReturn != null)
				{
					yield return cameraReturn;
				}
				else if (snapCameraBehindPlayerOnFinish)
				{
					director.SnapGameplayCameraBehindPlayer();
				}
				_heldCameraDirector = null;
				if (!drewInSequence)
				{
					BeginStartDraw();
				}
				if (logPlayerDrift && postReleaseWatchSeconds > 0f)
				{
					StartCoroutine(CoWatchPlayerAfterRelease(player, blendLanding));
				}
				yield break;
			}
			if (_blackout != null)
			{
				_blackout.transform.SetAsLastSibling();
			}
			yield return CoBlackout(1f, fadeOutSeconds);
			DestroyGate();
			RevealVeil();
			SetCaptionAlpha(0f);
			if (director != null && ((skipped || !cameraFinished) | holdingCameraShot))
			{
				director.CancelCurrentShot();
			}
			_heldCameraDirector = null;
			Vector3 landing = ResolveLandingPosition(animator, player);
			RestorePinnedPlayerPose(landing);
			if (snapCameraBehindPlayerOnFinish && director != null)
			{
				director.SnapGameplayCameraBehindPlayer();
			}
			RestoreWeaponAfterSequence();
			BeginStartDraw();
			if (logPlayerDrift && postReleaseWatchSeconds > 0f)
			{
				StartCoroutine(CoWatchPlayerAfterRelease(player, landing));
			}
			yield return CoBlackout(0f, fadeInSeconds);
		}
		finally
		{
			DungeonWakeUpSequence dungeonWakeUpSequence = this;
			if (track != null && (track.IsRunning || track.IsHoldingBgmSilence))
			{
				track.ForceStop();
			}
			dungeonWakeUpSequence.DestroyGate();
			dungeonWakeUpSequence.RevealVeil();
			if (dungeonWakeUpSequence._heldCameraDirector != null)
			{
				dungeonWakeUpSequence._heldCameraDirector.CancelCurrentShot();
				dungeonWakeUpSequence._heldCameraDirector = null;
			}
			dungeonWakeUpSequence.RestoreWeaponAfterSequence();
			dungeonWakeUpSequence.DestroySkipUi();
			if (dungeonWakeUpSequence._oneTake != null)
			{
				dungeonWakeUpSequence._oneTake.ReleaseBody();
				UnityEngine.Object.Destroy(dungeonWakeUpSequence._oneTake.gameObject);
				dungeonWakeUpSequence._oneTake = null;
			}
			if (!dungeonWakeUpSequence._startDrawRunning)
			{
				PlayerInputModeState.SetCinematicBlock(block: false);
			}
			if (dungeonWakeUpSequence._floorContact != null)
			{
				UnityEngine.Object.Destroy(dungeonWakeUpSequence._floorContact);
				dungeonWakeUpSequence._floorContact = null;
			}
			dungeonWakeUpSequence._pinnedPlayer = null;
			IsPlaying = false;
		}
	}

	private IEnumerator CoHandoffToIdle(Animator animator, Transform player, Vector3 landing)
	{
		if (animator == null || player == null || idleHandoffSeconds <= 0f || string.IsNullOrEmpty(wakeUpStateName) || string.IsNullOrEmpty(locomotionStateName))
		{
			yield break;
		}
		Vector3 start = _pinnedPosition;
		CharacterController cc = player.GetComponent<CharacterController>();
		animator.Play(wakeUpStateName, 0, 1f);
		animator.Update(0f);
		animator.CrossFadeInFixedTime(locomotionStateName, idleHandoffSeconds, 0, 0f);
		float t = 0f;
		while (t < idleHandoffSeconds && player != null)
		{
			t += Time.deltaTime;
			float w = Mathf.Clamp01(t / idleHandoffSeconds);
			Vector3 p = Vector3.Lerp(start, landing, w);
			bool num = cc != null && cc.enabled;
			if (num)
			{
				cc.enabled = false;
			}
			player.position = new Vector3(p.x, player.position.y, p.z);
			if (num)
			{
				cc.enabled = true;
			}
			_pinnedPosition = player.position;
			yield return null;
		}
	}

	private void BeginStartDraw()
	{
		if (!_startDrawRunning)
		{
			StartWeaponReserveGrant.EnsureInReserve();
			_startDrawRunning = true;
			_startDrawRoutine = StartCoroutine(CoStartDraw());
		}
	}

	private IEnumerator CoStartDraw()
	{
		try
		{
			float t = 0f;
			while (t < startLockSeconds)
			{
				t += Time.unscaledDeltaTime;
				yield return null;
			}
			ItemBox box = ((ItemBox.instance != null) ? ItemBox.instance : ItemBox.ResolveInstance());
			if (!drawReserveWeaponOnStart || !(box != null) || !string.IsNullOrEmpty(box.GetEquippedWeaponItemId()) || string.IsNullOrEmpty(box.GetEquippedReserveWeaponItemId()))
			{
				yield break;
			}
			PlayerWeaponSwapInput swap = UnityEngine.Object.FindFirstObjectByType<PlayerWeaponSwapInput>();
			if (swap != null && swap.TryForceDraw())
			{
				float w = 0f;
				yield return null;
				while (PlayerWeaponSwapInput.IsSwapMotionActive && w < 2f)
				{
					w += Time.unscaledDeltaTime;
					yield return null;
				}
			}
		}
		finally
		{
			DungeonWakeUpSequence dungeonWakeUpSequence = this;
			dungeonWakeUpSequence._startDrawRunning = false;
			dungeonWakeUpSequence._startDrawRoutine = null;
			PlayerInputModeState.SetCinematicBlock(block: false);
		}
	}

	private bool ShouldPlayGateArrival()
	{
		_deathRespawnWake = false;
		if (ConsumeDeathRespawnWake())
		{
			_deathRespawnWake = true;
			// 鍵持ちは死ぬ前に一度見せている。出直すたびにカメラで見せ直すと、起き上がった直後に 5〜6 秒また止まる（2026-10-27）
			KeyRevealShot.SkipNextBecauseRespawn = true;
			ApplyDeathRespawnPinch();
			Debug.Log("[DungeonWakeUpSequence] 死んで装備だけ持って出直したので、ゲート到着を省いて倒れた所から起き上がらせます。", this);
			return false;
		}
		if (!enableGateArrival)
		{
			return false;
		}
		if (PlayerDeathDungeonReturn.IsRestartingAfterDeath)
		{
			Debug.Log("[DungeonWakeUpSequence] 死亡からの復活なので、ゲート到着を省いて起床演出だけ流します。", this);
			return false;
		}
		return true;
	}

	/// <summary>
	/// 死亡から「装備だけ持って 1 層から」出直した直後の 1 回目か（2026-10-14）。読んだら旗を降ろす。
	/// 保存は次のオートセーブに任せる（落ちても、次の起床がもう一度ゲート無しになるだけ）。
	/// </summary>
	/// <summary>
	/// 死んで 1 層から起き上がったときも HP 25% から（2026-10-21 本人「死んだ後も体力は25%にしよう」）。
	/// スタート部屋の妖精を吸って立て直す ―― 最初の起き上がりと同じ流れ。心音もピンチとして鳴らし続ける。
	/// </summary>
	private void ApplyDeathRespawnPinch()
	{
		GameObject playerGo = GameObject.FindGameObjectWithTag("Player");
		Health health = playerGo != null ? (playerGo.GetComponentOrNull<Health>() ?? playerGo.GetComponentInChildren<Health>(true)) : null;
		if (health == null || health.IsDead)
		{
			return;
		}
		health.SyncMaxHealthFromCombatStatsPublic();
		float max = Mathf.Max(1f, health.maxHealth);
		float target = Mathf.Max(1f, max * DeathRespawnHealthRatio);
		if (health.CurrentHealth > target)
		{
			health.SetVitality(target, max);
		}
		PlayerLowHpHeartbeat.BeginRespawnPinch();
		Debug.Log("[DungeonWakeUpSequence] 死亡後の起き上がり: HP を " + target.ToString("F0") + " / " + max.ToString("F0") + " にしました。", this);
	}

	private const float DeathRespawnHealthRatio = 0.25f;

	private static bool ConsumeDeathRespawnWake()
	{
		RunSaveData run = GameSessionState.Instance?.ActiveSave?.run;
		if (run == null || !run.pendingDeathRespawnWake)
		{
			return false;
		}
		run.pendingDeathRespawnWake = false;
		return true;
	}

	private IEnumerator CoSpawnGate(Transform player)
	{
		GameObject prefab = CinematicGateUtility.ResolveGatePrefab(gatePrefab);
		if (prefab == null)
		{
			Debug.LogWarning("[DungeonWakeUpSequence] ゲート Prefab が見つかりません。ゲート無しで到着フェーズを進めます。 Inspector の gatePrefab か Resources/Dungeon/FloorAscendGate を確認してください。", this);
			yield break;
		}
		float floorY = player.position.y;
		Transform hips = FindChildByName(player, poseAnchorBoneName);
		Transform head = FindChildByName(player, lookAtBoneName);
		if (hips != null && hips.position.y - floorY > 0.5f)
		{
			HoldPlayerStill();
			yield return null;
			if (hips != null && hips.position.y - floorY > 0.5f)
			{
				Debug.LogWarning($"[DungeonWakeUpSequence] 腰 '{poseAnchorBoneName}' が床から {hips.position.y - floorY:F2}m にあり、" + "倒れた姿勢が反映されていないようです。このまま測ってゲートを立てます。", this);
			}
		}
		if (hips == null)
		{
			Debug.LogWarning("[DungeonWakeUpSequence] 腰 '" + poseAnchorBoneName + "' が見つかりません。ゲートは主人公の足元を中心に立てます。", this);
		}
		Vector3 bodyCenter = ((hips != null) ? hips.position : player.position);
		Vector3 bodyAxis = ((hips != null && head != null) ? (head.position - hips.position) : Vector3.zero);
		Vector3? viewPoint = null;
		if (shotRig != null && shotRig.WideVcam != null)
		{
			viewPoint = shotRig.WideVcam.transform.position;
		}
		float bodyTop = MeasureLyingBodyTop(player, floorY) + bodyTopMargin;
		WakeUpGateArrival.Settings settings = new WakeUpGateArrival.Settings
		{
			flatEmergeSeconds = flatGateEmergeSeconds,
			flatBodyTopHeight = bodyTop,
			orientation = gateOrientation,
			flatOpenSeconds = flatGateOpenSeconds,
			flatOpenCurve = flatGateOpenCurve,
			flatStartHeight = flatGateStartHeight,
			flatRiseHeight = flatGateRiseHeight,
			scaleMultiplier = gateScaleMultiplier,
			riseSeconds = riseSeconds,
			riseCurve = riseCurve,
			releaseClearance = releaseClearance,
			maxPostRiseDistance = maxPostRiseDistance,
			closeSeconds = closeSeconds,
			closeCurve = closeCurve,
			flipFacing = flipGateFacing,
			ceilingMask = gateCeilingMask
		};
		_gate = WakeUpGateArrival.TryCreate(prefab, bodyCenter, bodyAxis, player.forward, floorY, viewPoint, settings, out var failReason);
		if (_gate == null)
		{
			Debug.LogWarning("[DungeonWakeUpSequence] ゲートを立てられませんでした（" + failReason + "）。ゲート無しで進めます。", this);
			yield break;
		}
		if (_gate.IsFlat && flatGateEmergeSeconds > 0.01f)
		{
			_revealMask = new GateRevealMask(player);
			if (!_revealMask.HasTargets)
			{
				Debug.LogWarning("[DungeonWakeUpSequence] 主人公に DIMAZE/Character シェーダの Renderer が無いため、体を下から現していく見せ方ができません。解放の瞬間に一度に出します。", this);
				_revealMask = null;
			}
		}
		if (logGateGeometry)
		{
			Debug.Log($"[DungeonWakeUpSequence] 倒れた体の一番上 {bodyTop:F2}m（ボーン + {bodyTopMargin:F2}m）" + $" / 面で切る Renderer {((_revealMask != null) ? _revealMask.Count : 0)} 個", this);
		}
		ReportGateGeometry();
	}

	private static float MeasureLyingBodyTop(Transform player, float floorY)
	{
		float top = -1f / 0f;
		SkinnedMeshRenderer[] componentsInChildren = player.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: true);
		foreach (SkinnedMeshRenderer smr in componentsInChildren)
		{
			if (smr == null || smr.GetComponentInParent<Canvas>() != null)
			{
				continue;
			}
			Transform[] bones = smr.bones;
			if (bones == null)
			{
				continue;
			}
			for (int j = 0; j < bones.Length; j++)
			{
				if (bones[j] != null)
				{
					top = Mathf.Max(top, bones[j].position.y - floorY);
				}
			}
		}
		if (!float.IsNegativeInfinity(top))
		{
			return Mathf.Max(0f, top);
		}
		return 0.25f;
	}

	private void ReportGateGeometry()
	{
		if (_gate != null)
		{
			float peak = _gate.EstimatePeakTopAboveFloor();
			float? ceiling = _gate.MeasureCeilingAboveFloor();
			float releaseEta = ((captionMode == CaptionMode.EveryTime && !string.IsNullOrWhiteSpace(captionText)) ? (captionFadeInSeconds + captionHoldSeconds + captionFadeOutSeconds + captionTailBlackSeconds) : 0f) + riseDelaySeconds + _gate.ReleaseEtaSeconds;
			string line = "[DungeonWakeUpSequence] ゲート到着: " + _gate.DescribeGeometry() + $" / 上端の最高 {peak:F2}m" + " / 天井 " + (ceiling.HasValue ? $"{ceiling.Value:F2}m（余り {ceiling.Value - peak:F2}m）" : "なし") + $" / 解放はセリフ開始から {releaseEta:F2}秒後の予定";
			if (ceiling.HasValue && peak > ceiling.Value - ceilingWarnMargin)
			{
				Debug.LogWarning(line + "\nゲートが天井に届きます。自動では縮めません（絵が変わるため）。gateScaleMultiplier を下げるか、maxPostRiseDistance を詰めてください。", this);
			}
			else if (logGateGeometry)
			{
				Debug.Log(line, this);
			}
		}
	}

	private void OnGateRiseStart()
	{
		if (_gate != null)
		{
			DungeonAscentAudioBank bank = DungeonAscentAudioBank.Load();
			AudioClip open;
			if (gateOpenClip != null)
			{
				open = gateOpenClip;
			}
			else
			{
				open = ((bank != null) ? bank.portalOpen : null);
			}
			PlayGateOneShot(open, _gate.CenterAtRelease);
			AudioClip loop;
			if (gateLoopClip != null)
			{
				loop = gateLoopClip;
			}
			else
			{
				loop = ((bank != null) ? bank.portalLoop : null);
			}
			_gate.AttachLoop(loop, (bank != null) ? bank.portalLoopVolume : 0.5f);
		}
	}

	private void ReleaseFromGate(Transform player, Animator animator, DungeonWakeUpAudio track)
	{
		RevealVeil();
		if (track != null)
		{
			track.BeginSequence(player);
		}
		if (_gate != null && !_gate.IsFlat)
		{
			PlayGateCloseSound();
		}
		if (releaseDustPrefab != null)
		{
			Vector3 at = ((_gate != null) ? _gate.FloorPointBelowCenter : player.position);
			UnityEngine.Object.Destroy(UnityEngine.Object.Instantiate(releaseDustPrefab, at, Quaternion.identity), Mathf.Max(0.1f, releaseDustLifetime));
		}
		if (logGateGeometry)
		{
			Debug.Log("[DungeonWakeUpSequence] 解放（" + ((_gate != null) ? "ゲートが床を離れた" : "ゲート無し：明転の開始") + "）。ここから起床クリップを回します。", this);
		}
	}

	private void PlayGateCloseSound()
	{
		if (_gate != null)
		{
			DungeonAscentAudioBank bank = DungeonAscentAudioBank.Load();
			AudioClip close;
			if (gateCloseClip != null)
			{
				close = gateCloseClip;
			}
			else
			{
				close = ((bank != null) ? bank.portalClose : null);
			}
			PlayGateOneShot(close, (_gate.Instance != null) ? _gate.Instance.transform.position : _gate.CenterAtRelease);
		}
	}

	private void PlayGateOneShot(AudioClip clip, Vector3 position)
	{
		if (!(clip == null))
		{
			AudioSource source = GameSfx.PlayAtPoint(clip, position, gateVolume);
			if (source != null)
			{
				source.bypassListenerEffects = true;
			}
		}
	}

	private void DestroyGate()
	{
		if (_gate != null)
		{
			_gate.Destroy();
			_gate = null;
		}
	}

	private void RevealVeil()
	{
		if (_revealMask != null)
		{
			_revealMask.Clear();
			_revealMask = null;
		}
		if (_veil != null)
		{
			_veil.Reveal();
			_veil = null;
		}
	}

	private float EvaluateCaptionAlpha(float t)
	{
		float fi = Mathf.Max(0.01f, captionFadeInSeconds);
		float hold = Mathf.Max(0f, captionHoldSeconds);
		float fo = Mathf.Max(0.01f, captionFadeOutSeconds);
		if (t < fi)
		{
			return Mathf.Clamp01(t / fi);
		}
		if (t < fi + hold)
		{
			return 1f;
		}
		return 1f - Mathf.Clamp01((t - fi - hold) / fo);
	}

	private float ResolveAnimationSeconds()
	{
		return wakeUpClipSeconds / Mathf.Max(0.01f, wakeUpSpeed);
	}

	private void LogTimingsIfNeeded(CinematicCameraDirector director, float animationSeconds)
	{
		if (!logTimings)
		{
			return;
		}
		if (director == null || shotRig == null || !shotRig.IsConfigured)
		{
			Debug.Log($"[DungeonWakeUpSequence] アニメ {animationSeconds:F2}秒 / カメラ演出なし（ShotRig 未設定）", this);
			return;
		}
		float cameraSeconds = director.GetShotRigTotalSeconds(shotRig);
		if (cutToWideShotImmediately)
		{
			cameraSeconds -= director.CinematicBlendSeconds;
		}
		float diff = Mathf.Abs(cameraSeconds - animationSeconds);
		string line = $"[DungeonWakeUpSequence] アニメ {animationSeconds:F2}秒 / カメラ {cameraSeconds:F2}秒（差 {diff:F2}秒）" + (cutToWideShotImmediately ? $"／開幕は即カット（ブレンド {director.CinematicBlendSeconds:F2}秒ぶんを尺から除外）" : "／開幕はブレンド");
		if (diff > timingMismatchTolerance)
		{
			Debug.LogWarning(line + "\n尺が合っていません。カメラが短いとアニメ途中でゲームプレイカメラに戻り、長いと起き上がったあと固まった絵が続きます。\nCinematicShotRig の wideHold + blendToClose + closeHold と、wakeUpSpeed のどちらかを調整して揃えてください。", this);
		}
		else
		{
			Debug.Log(line, this);
		}
	}

	private void BeginWakeUpPose(Animator animator)
	{
		ApplySpeedParameter(animator);
		if (!string.IsNullOrEmpty(wakeUpTriggerName))
		{
			animator.SetTrigger(wakeUpTriggerName);
		}
		animator.Update(0f);
	}

	private void EndWakeUpPose(Animator animator)
	{
		if (!(animator == null))
		{
			if (!string.IsNullOrEmpty(wakeUpTriggerName))
			{
				animator.ResetTrigger(wakeUpTriggerName);
			}
			if (!string.IsNullOrEmpty(locomotionStateName))
			{
				animator.Play(locomotionStateName, 0, 0f);
				animator.Update(0f);
			}
		}
	}

	private void FreezeWakeUpState(Animator animator)
	{
		if (!(animator == null) && !string.IsNullOrEmpty(wakeUpSpeedParamName))
		{
			animator.SetFloat(wakeUpSpeedParamName, 0f);
		}
	}

	private void ApplySpeedParameter(Animator animator)
	{
		if (!(animator == null) && !string.IsNullOrEmpty(wakeUpSpeedParamName))
		{
			animator.SetFloat(wakeUpSpeedParamName, (_oneTake != null) ? CurrentWakeSpeed() : Mathf.Max(0.01f, wakeUpSpeed));
		}
	}

	private void LateUpdate()
	{
		if (IsPlaying)
		{
			HoldPlayerStill();
			KeepWeaponHidden();
			_veil?.Tick();
			_revealMask?.Reapply();
		}
	}

	private void HoldPlayerStill()
	{
		if (_pinnedPlayer == null)
		{
			return;
		}
		float drift = (_pinnedPlayer.position - _pinnedPosition).magnitude;
		if (drift > _peakDrift)
		{
			_peakDrift = drift;
		}
		if (!holdPlayerStillDuringSequence || drift < 0.0005f)
		{
			return;
		}
		CharacterController cc = _pinnedPlayer.GetComponent<CharacterController>();
		int num;
		if (cc != null)
		{
			num = (cc.enabled ? 1 : 0);
			if (num != 0)
			{
				cc.enabled = false;
			}
		}
		else
		{
			num = 0;
		}
		_pinnedPlayer.SetPositionAndRotation(_pinnedPosition, _pinnedRotation);
		if (num != 0)
		{
			cc.enabled = true;
		}
	}

	private void HideWeaponForSequence(Transform player)
	{
		if (hideWeaponDuringSequence && !(player == null))
		{
			Transform point = FindChildByName(player, weaponAttachPointName);
			if (point == null)
			{
				Debug.LogWarning("[DungeonWakeUpSequence] 武器ソケット '" + weaponAttachPointName + "' が見つかりません。武器を隠せないまま演出を続けます。", this);
				return;
			}
			_hiddenWeaponRoot = point.gameObject;
			_weaponWasActive = _hiddenWeaponRoot.activeSelf;
			_hiddenWeaponRoot.SetActive(value: false);
		}
	}

	private void KeepWeaponHidden()
	{
		if (_hiddenWeaponRoot != null && _hiddenWeaponRoot.activeSelf)
		{
			_hiddenWeaponRoot.SetActive(value: false);
		}
	}

	private void RestoreWeaponAfterSequence()
	{
		if (!(_hiddenWeaponRoot == null))
		{
			_hiddenWeaponRoot.SetActive(_weaponWasActive);
			_hiddenWeaponRoot = null;
		}
	}

	private Vector3 ResolveLandingPosition(Animator animator, Transform player)
	{
		if (!compensateWakeUpPoseOffset || animator == null || player == null)
		{
			EndWakeUpPose(animator);
			return _pinnedPosition;
		}
		Transform anchor = FindChildByName(player, poseAnchorBoneName);
		if (anchor == null)
		{
			Debug.LogWarning("[DungeonWakeUpSequence] 基準ボーン '" + poseAnchorBoneName + "' が見つかりません。起き上がりぶんの位置合わせを見送り、開始座標へ戻します。", this);
			EndWakeUpPose(animator);
			return _pinnedPosition;
		}
		Vector3 bodyAtWakeEnd = anchor.position;
		if (!string.IsNullOrEmpty(wakeUpStateName))
		{
			animator.Play(wakeUpStateName, 0, 1f);
			animator.Update(0f);
			bodyAtWakeEnd = anchor.position;
		}
		EndWakeUpPose(animator);
		Vector3 bodyAtIdle = anchor.position;
		Vector3 offset = bodyAtWakeEnd - bodyAtIdle;
		offset.y = 0f;
		Vector3 landing = _pinnedPosition + offset;
		if (validateCompensatedPosition && !IsStandable(player, landing))
		{
			Debug.LogWarning("[DungeonWakeUpSequence] 起き上がりぶんの補正先 " + landing.ToString("F2") + " が壁の中か床の無い場所でした。補正を取り消して開始座標へ戻します。スポーン点を部屋の内側へ寄せてください。", this);
			return _pinnedPosition;
		}
		_lastPoseOffset = offset;
		return landing;
	}

	private static bool IsStandable(Transform player, Vector3 position)
	{
		CharacterController cc = player.GetComponent<CharacterController>();
		if (cc == null)
		{
			return true;
		}
		float radius = Mathf.Max(0.01f, cc.radius);
		float half = Mathf.Max(0f, cc.height * 0.5f - radius);
		Vector3 center = position + cc.center;
		bool wasEnabled = cc.enabled;
		cc.enabled = false;
		bool flag = Physics.Raycast(center, Vector3.down, cc.height, -1, QueryTriggerInteraction.Ignore);
		bool blocked = Physics.CheckCapsule(center - Vector3.up * half, center + Vector3.up * half, radius * 0.9f, -1, QueryTriggerInteraction.Ignore);
		cc.enabled = wasEnabled;
		if (flag)
		{
			return !blocked;
		}
		return false;
	}

	private static Transform FindChildByName(Transform root, string name)
	{
		if (root == null || string.IsNullOrEmpty(name))
		{
			return null;
		}
		Transform[] componentsInChildren = root.GetComponentsInChildren<Transform>(includeInactive: true);
		foreach (Transform t in componentsInChildren)
		{
			if (string.Equals(t.name, name, StringComparison.Ordinal))
			{
				return t;
			}
		}
		return null;
	}

	private void RestorePinnedPlayerPose(Vector3 landing)
	{
		if (_pinnedPlayer == null)
		{
			return;
		}
		float finalDrift = (_pinnedPlayer.position - _pinnedPosition).magnitude;
		CharacterController cc = _pinnedPlayer.GetComponent<CharacterController>();
		int num;
		if (cc != null)
		{
			num = (cc.enabled ? 1 : 0);
			if (num != 0)
			{
				cc.enabled = false;
			}
		}
		else
		{
			num = 0;
		}
		_pinnedPlayer.SetPositionAndRotation(landing, _pinnedRotation);
		if (num != 0)
		{
			cc.enabled = true;
		}
		PlayerSpawnUtility.SnapCharacterControllerToGround(_pinnedPlayer);
		Physics.SyncTransforms();
		Vector3 startForLog = _pinnedPosition;
		_pinnedPosition = _pinnedPlayer.position;
		_pinnedRotation = _pinnedPlayer.rotation;
		if (logPlayerDrift)
		{
			string line = $"[DungeonWakeUpSequence] 演出中のプレイヤーのズレ: 最大 {_peakDrift:F3}m / " + string.Format("終了時 {0:F3}m（固定 {1}）", finalDrift, holdPlayerStillDuringSequence ? "ON" : "OFF") + " 開始座標=" + startForLog.ToString("F3") + " 着地=" + _pinnedPlayer.position.ToString("F3") + " 起き上がり補正=" + _lastPoseOffset.ToString("F3");
			if (_peakDrift > driftWarnThreshold)
			{
				Debug.LogWarning(line + "\n入力を塞いでいるのに動いています。重力・CharacterController のスイープ・PlayerStuckResolver の押し出しが疑わしいので、スポーン点が床から浮いていないか／壁や柱に食い込んでいないかを確認してください。", this);
			}
			else
			{
				Debug.Log(line, this);
			}
		}
	}

	private IEnumerator CoWatchPlayerAfterRelease(Transform player, Vector3 origin)
	{
		if (!(player == null))
		{
			float elapsed = 0f;
			float peak = 0f;
			while (elapsed < postReleaseWatchSeconds && player != null)
			{
				elapsed += Time.unscaledDeltaTime;
				peak = Mathf.Max(peak, (player.position - origin).magnitude);
				yield return null;
			}
			if (!(player == null))
			{
				Debug.Log($"[DungeonWakeUpSequence] 操作を返してから {postReleaseWatchSeconds:F1} 秒のズレ: " + $"最大 {peak:F3}m / 現在 {(player.position - origin).magnitude:F3}m。" + "ここが大きいなら原因は演出ではなく、解除後に走る側（着地・押し出し・入力）です。", this);
			}
		}
	}

	private void OnDisable()
	{
		if (_startDrawRunning)
		{
			_startDrawRunning = false;
			_startDrawRoutine = null;
			PlayerInputModeState.SetCinematicBlock(block: false);
		}
		if (IsPlaying)
		{
			if (audioTrack != null)
			{
				audioTrack.ForceStop();
			}
			if (_pinnedPlayer != null)
			{
				EndWakeUpPose(_pinnedPlayer.GetComponentInChildren<Animator>(includeInactive: true));
			}
			DestroyGate();
			RevealVeil();
			DestroySkipUi();
			PlayerInputModeState.SetCinematicBlock(block: false);
			_pinnedPlayer = null;
			IsPlaying = false;
		}
	}

	private DungeonWakeUpAudio ResolveAudioTrack()
	{
		if (audioTrack != null)
		{
			return audioTrack;
		}
		audioTrack = GetComponent<DungeonWakeUpAudio>();
		return audioTrack;
	}

	private static Transform ResolvePlayer()
	{
		GameObject go = GameObject.FindGameObjectWithTag("Player");
		if (!(go != null))
		{
			return null;
		}
		return go.transform;
	}

	private Transform ResolveLookTarget(Transform player)
	{
		if (player == null)
		{
			return null;
		}
		if (string.IsNullOrEmpty(lookAtBoneName))
		{
			return player;
		}
		Transform[] componentsInChildren = player.GetComponentsInChildren<Transform>(includeInactive: true);
		foreach (Transform t in componentsInChildren)
		{
			if (string.Equals(t.name, lookAtBoneName, StringComparison.Ordinal))
			{
				return t;
			}
		}
		Debug.LogWarning("[DungeonWakeUpSequence] 注視先 '" + lookAtBoneName + "' が見つかりません。ルートを見ます。", this);
		return player;
	}

	private static bool IsSkipHeld()
	{
		Keyboard keyboard = Keyboard.current;
		if (keyboard != null && keyboard.anyKey.isPressed)
		{
			return true;
		}
		Mouse mouse = Mouse.current;
		if (mouse != null && mouse.leftButton.isPressed)
		{
			return true;
		}
		Gamepad pad = Gamepad.current;
		if (pad != null && (pad.buttonSouth.isPressed || pad.buttonEast.isPressed || pad.startButton.isPressed))
		{
			return true;
		}
		return false;
	}

	private void BuildSkipUi()
	{
		if (!(_skipCanvas != null))
		{
			_skipView = CutsceneSkipUiView.Create(transform, "WakeUpSkipUi");
			_skipCanvas = _skipView.canvas;
			_skipGroup = _skipView.skipGroup;
			_skipLabel = _skipView.hintLabel;
			_skipLabel.text = GameStrings.ResolveLabel(skipHintText);
			_skipGaugeFill = _skipView.gaugeFill;
			_blackout = _skipView.blackout;
		}
	}

	private void BuildCaption()
	{
		if (!(_skipCanvas == null) && !(_caption != null) && !(_skipView == null))
		{
			_caption = _skipView.caption;
			_caption.gameObject.SetActive(value: true);
			_caption.transform.SetAsLastSibling();
			_caption.text = GameStrings.ResolveLabel(captionText);
			_caption.fontSize = captionFontSize;
			Color c = captionColor;
			c.a = 0f;
			_caption.color = c;
		}
	}

	private void SetCaptionAlpha(float alpha)
	{
		if (!(_caption == null))
		{
			Color c = captionColor;
			c.a = captionColor.a * Mathf.Clamp01(alpha);
			_caption.color = c;
		}
	}

	private void SetBlackoutAlpha(float alpha)
	{
		if (!(_blackout == null))
		{
			Color c = _blackout.color;
			c.a = Mathf.Clamp01(alpha);
			_blackout.color = c;
		}
	}

	private static void StretchFull(RectTransform rect)
	{
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.offsetMin = Vector2.zero;
		rect.offsetMax = Vector2.zero;
	}

	private IEnumerator CoBlackout(float targetAlpha, float seconds)
	{
		if (!(_blackout == null))
		{
			Color color = _blackout.color;
			float start = color.a;
			float elapsed = 0f;
			while (elapsed < seconds)
			{
				elapsed += Time.unscaledDeltaTime;
				color.a = Mathf.Lerp(start, targetAlpha, Mathf.Clamp01(elapsed / seconds));
				_blackout.color = color;
				yield return null;
			}
			color.a = targetAlpha;
			_blackout.color = color;
		}
	}

	private void ShowSkipUi(float alpha)
	{
		if (_skipGroup != null)
		{
			_skipGroup.alpha = Mathf.Clamp01(alpha);
		}
	}

	private void SetSkipGauge(float value01)
	{
		if (_skipGaugeFill != null)
		{
			_skipGaugeFill.fillAmount = Mathf.Clamp01(value01);
		}
	}

	private void DestroySkipUi()
	{
		if (!(_skipCanvas == null))
		{
			UnityEngine.Object.Destroy(_skipCanvas.gameObject);
			_skipCanvas = null;
			_skipGroup = null;
			_skipLabel = null;
			_skipGaugeFill = null;
			_blackout = null;
			_caption = null;
		}
	}
}
