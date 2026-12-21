using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 攻撃命令を「回り込み → 予兆溜め（途中で狙い固定） → 固定方向の回転突進」に差し替える。
/// 予兆後半はホーミング無し。壁激突で長めの気絶、空振りで短硬直。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-40)]
[RequireComponent(typeof(NavMeshAgent))]
public partial class EnemyTelegraphedSpinCharge : MonoBehaviour
{
    public enum ChargePhase
    {
        Idle,
        Flank,
        Telegraph,
        Dash,
        MissRecover,
    }

    [Header("参照")]
    [SerializeField] NavMeshAgent agent;
    [SerializeField] EnemyController enemyController;
    [SerializeField] EnemyCombatVitality vitality;
    [SerializeField] EnemyEngagementBrain engagementBrain;
    [SerializeField] MeleeDamageHitbox meleeHitbox;
    [SerializeField] MeleeDamageHitboxAnimatorSync hitboxAnimatorSync;
    [SerializeField] Animator chargeAnimator;
    [Tooltip("突進の走行 VFX（土煙・速度線・発進ブースト）。空なら同じ GameObject から自動取得。")]
    [SerializeField] EnemyDashSpeedFx dashSpeedFx;
    [Tooltip("両手で武器を正面に構える姿勢（槍突進）。空なら同じ GameObject から自動取得。\n\n"
        + "溜めの進行に合わせて構えが組み上がり、完成した瞬間に発進する。"
        + " 付いていなければ何もしない ―― 回転突進の敵はこれまでどおり。")]
    [SerializeField] EnemyLanceChargePose lancePose;

    [Header("発動距離")]
    [Tooltip("この距離以内なら突進一連を開始できる（Twin の寄りから切替）。")]
    [SerializeField, Min(0.5f)] float commitMaxDistance = 9.5f;
    [Tooltip("これより近いと突進しない。0 なら距離の下限なし（至近距離でも突進する）。"
        + " 近距離用の別攻撃を持つ敵だけ設定すること。持っていない敵に設定すると何もしなくなる。")]
    [SerializeField, Min(0f)] float commitMinDistance = 0f;
    [Tooltip("溜め開始時に保ちたい距離。近いほど反応が厳しい。")]
    [SerializeField, Min(0.5f)] float windupIdealDistance = 4.0f;

    [Header("回り込み")]
    [SerializeField] bool enableFlankBeforeTelegraph = true;
    [SerializeField, Min(0f)] float flankSeconds = 0.4f;
    [SerializeField, Min(0.1f)] float flankStrafeSpeed = 2.2f;
    [SerializeField, Min(0f)] float flankRadialCloseSpeed = 0.7f;

    [Header("予兆（溜め）")]
    [SerializeField, Min(0.05f)] float telegraphSeconds = 0.75f;
    [Tooltip("予兆終了時に突進方向を確定。0=開始直後、1=溜め終了直前。")]
    [SerializeField, Range(0f, 1f)] float aimLockAtTelegraphNormalized = 0.28f;
    [SerializeField] Color telegraphColor = new Color(1f, 0.12f, 0.08f, 1f);
    [SerializeField, Min(0.1f)] float telegraphPulseHz = 7f;
    [SerializeField] bool showGroundAimMarker = true;
    [SerializeField, Min(0.1f)] float groundMarkerRadius = 0.55f;
    [Tooltip("溜め中に自分→狙い位置の危険レーンを床に出す。")]
    [SerializeField] bool showDashPathMarker = true;
    // レーンの幅は DashHitWidth()（実際の当たり判定）から引く。
    // 見た目の幅を別途持たせると、レーンが当たり判定について嘘をつくため設けない。
    [Tooltip("予兆レーン先端に足す余白。プレイヤーの体半径＋接触余白ぶん先端の先でも当たるため、その分を見た目のレーンに反映して先端の先を安全にする。")]
    [SerializeField, Min(0f)] float laneEndPlayerMargin = 0.35f;

    [Tooltip("突進中も予兆レーンを残してフェードさせる。突進が速すぎて瞬間移動に見える問題への対処。")]
    [SerializeField] bool keepPathMarkerDuringDash = true;
    [Tooltip("突進開始からレーンが消えるまでの時間（秒）。")]
    [SerializeField, Min(0.05f)] float pathMarkerDashFadeSeconds = 0.35f;

    [Header("予兆レーンの表示形式")]
    [Tooltip("ON: レーンを近接攻撃と同じ EnemyExpandingRangeTelegraph にする。\n\n"
        + "溜めの進行に合わせて塗りが手前から先端へ 0→1 で満ち、"
        + "**満タンになった瞬間に発進する**。近接（ボディプレス／噛みつき）と同じ契約なので、"
        + "プレイヤーは同じ読み方で突進のタイミングを取れる。\n"
        + "OFF: 従来の、点滅するだけの赤い板（いつ来るか読めない）。")]
    [SerializeField] bool useExpandingLaneTelegraph = true;
    [SerializeField] Color laneTelegraphOutlineColor = new Color(1f, 0.25f, 0.12f, 0.85f);
    [SerializeField] Color laneTelegraphFillColor = new Color(0.92f, 0.1f, 0.06f, 0.55f);

    [Header("予兆クリップ（既存アニメの溜め部分を流用）")]
    [Tooltip("ON のとき、溜め中は windupStateName のクリップを溜め時間に合わせてスクラブ再生する。"
        + " 手続き的な予兆ポーズより、実際に描かれたのけぞりの方が読める。")]
    [SerializeField] bool useWindupClip = true;
    [Tooltip("Animator に用意した溜め用ステート名。")]
    [SerializeField] string windupStateName = "SpinWindup";
    [Tooltip("クリップの何%から使うか（0〜1）。")]
    [SerializeField, Range(0f, 1f)] float windupClipStartNormalized = 0f;
    [Tooltip("クリップの何%まで使うか（0〜1）。のけぞり切るところで止める。ここを詰めて調整する。")]
    [SerializeField, Range(0f, 1f)] float windupClipEndNormalized = 0.32f;
    [Tooltip("溜め終了後に戻すステート名。")]
    [SerializeField] string windupExitStateName = "WalkRun";

    [Header("予兆ポーズ（円対称の敵でも読める形の変化）")]
    [Tooltip("溜め中に縮んで後ろへ傾き、突進で前へ弾ける。回転が読めない体型の敵に効く。")]
    [SerializeField] bool enableAnticipationPose = true;
    [Tooltip("ポーズを適用する見た目のルート。未設定なら SkinnedMeshRenderer の Transform を自動採用。ルート自体は指定しないこと（当たり判定が歪む）。")]
    [SerializeField] Transform anticipationVisualRoot;
    [Tooltip("溜め切ったときに後ろへ傾く角度。")]
    [SerializeField, Range(0f, 60f)] float anticipationLeanDegrees = 32f;
    [Tooltip("溜め切ったときの縦の潰れ量（0.35 = 35% 縮む）。")]
    [SerializeField, Range(0f, 0.7f)] float anticipationSquash = 0.35f;
    [Tooltip("突進開始時に前へ傾く角度。")]
    [SerializeField, Range(0f, 60f)] float dashLeanDegrees = 30f;
    [Tooltip("突進開始時の縦の伸び量。")]
    [SerializeField, Range(0f, 0.7f)] float dashStretch = 0.22f;
    [Tooltip("突進ポーズが元に戻るまでの時間（秒）。")]
    [SerializeField, Min(0.05f)] float dashPoseReleaseSeconds = 0.25f;
    [Tooltip("溜めカーブの鋭さ。大きいほど終盤に一気に溜まり、発射タイミングが読みやすくなる。")]
    [SerializeField, Range(1f, 6f)] float anticipationEase = 2.5f;


    [Header("連続突進（ボス用。1 なら従来どおり単発）")]
    [Tooltip("1回の攻撃コマンドで何回突進するか。既定 1＝既存の雑魚と同じ単発挙動。")]
    [SerializeField, Min(1)] int chargeRepeatCount = 1;
    [Tooltip("突進1回ぶんが終わってから次の再照準に入るまでに晒す隙（強制スタン）の秒数。chargeRepeatCount が 2 以上のときだけ使う。")]
    [SerializeField, Min(0f)] float betweenChargeStunSeconds = 1f;
    [Tooltip("2回目以降の突進前の再照準。開始直後に狙いを固定し、赤レーンを出して即発進する。")]
    [SerializeField, Min(0f)] float betweenChargeReAimSeconds = 0.25f;
    [Tooltip("連続突進を最後まで打ち切ったあとに必ず入る大きな隙。0 なら従来どおり壁激突／空振りの判定に任せる。")]
    [SerializeField, Min(0f)] float comboEndStunSeconds;

    [Header("突進")]
    [SerializeField, Min(1f)] float dashSpeed = 16f;
    [Tooltip("ロックした方向へ必ず這い出す距離。よけられても途中で止まらない。\n\n"
        + "Adapt Dash Distance To Target が ON のときは、ここは<b>上限</b>として働く。")]
    [SerializeField, Min(1f)] float dashCommitDistance = 8f;

    [Tooltip("ON: 狙いを固定した瞬間に、走る距離も固定する（レーンの長さがそこから変わらない）。\n\n"
        + "OFF だと固定後もプレイヤーとの距離でレーンが伸び縮みし、発進の瞬間の距離で走る ――"
        + " 読んだレーンと走った距離が食い違って見える。")]
    [SerializeField] bool lockDashLengthAtAimLock;

    [Tooltip("ON: 突進の当たりを、体の前の専用カプセル（レーンと同じ幅）で取る。武器の判定は使わない。\n\n"
        + "剣を手に持つ人型（バンジャ）向け。剣の判定は手と一緒に振れるので、"
        + "走っている間は床のレーンとまったく別の場所を叩く ―― 予兆と当たりがずれる。")]
    [SerializeField] bool useDedicatedDashHitbox;

    [Tooltip("ON: 実際に走る距離を、狙いを定めた時点の相手までの距離＋Dash Overrun から決める。\n\n"
        + "<b>OFF だと近距離から撃っても常に Dash Commit Distance ぶん走る。</b>"
        + " 例えば 3m から 6m 走れば 3m 通り越すので、相手の前で止まるどころか"
        + " すれ違って背中を見せることになり、当たっても当たらなくても間抜けに見える。")]
    [SerializeField] bool adaptDashDistanceToTarget = true;

    [Tooltip("相手の位置から、さらに何メートル踏み抜くか。\n\n"
        + "0 だと相手のちょうど手前で止まって当たらない。"
        + " 大きすぎると通り越して背中を見せる。体一つぶんが目安。")]
    [SerializeField, Min(0f)] float dashOverrunMeters = 1.6f;

    [Tooltip("ON: 当てても止まらず、決めた距離まで突き抜ける（2026-11-11）。OFF: 当てた所で止まる（前の動き）。")]
    [SerializeField] bool dashThroughOnHit = true;

    [Tooltip("突進中、1回の当たり判定チェックで進んでよい最大距離（m）。\n\n"
        + "<b>すり抜け防止。</b>当たり判定は離散的な重なりチェックなので、"
        + " 1フレームの移動量が判定の厚みを超えると相手を跨いで通過してしまう。"
        + " 速度13m/s・60fps なら1フレーム0.22m 進むので、判定が薄い敵では必ず抜ける。"
        + " ここを小さくすると移動を分割して、その都度チェックする。")]
    [SerializeField, Min(0.02f)] float maxHitCheckStepMeters = 0.10f;

    [SerializeField, Min(0.05f)] float dashMaxSeconds = 0.85f;
    [Tooltip("突進開始から、この距離ぶん進むまで当たり判定を開かない。"
        + " 0 だと敵がその場にいるまま判定が出現し、離れていても当たる／即吸収が起きる。")]
    [SerializeField, Min(0f)] float hitWindowOpenAfterTraveled = 0.45f;
    [SerializeField, Min(0.05f)] float wallProbeRadius = 0.28f;
    [Tooltip("突進中に地面の起伏に沿って高さを合わせる（2026-10-26）。OFF だと水平に進むので、坂や段差で宙に浮く・地面に潜る。")]
    [SerializeField] bool followGroundDuringDash = true;
    [Tooltip("1 歩でこれより高い段（m）は登らず、壁にぶつかったのと同じに止まる。")]
    [SerializeField, Min(0.05f)] float dashMaxStepUp = 0.5f;
    [Tooltip("これより急な上り坂（度）は登らず、壁にぶつかったのと同じに止まる。")]
    [SerializeField, Range(10f, 80f)] float dashMaxClimbSlope = 45f;
    [Tooltip("下りはこの高さ（m）まで地面に沿って下りる。これより深い所（崖の下）へは落ちない（縁の手前で止まるのは別の仕組み）。")]
    [SerializeField, Min(0.1f)] float dashMaxStepDown = 2.5f;
    [Tooltip("突進で NavMesh の外へ出てしまったとき、この半径内の NavMesh へ引き戻す。"
        + " 外れたままだと isOnNavMesh チェックに引っかかって二度と突進できなくなる。")]
    [SerializeField, Min(0.5f)] float navMeshRecoverRadius = 4f;
    [SerializeField] LayerMask wallCollisionMask = ~0;
    [SerializeField, Min(0.2f)] float missRecoverSeconds = 1f;
    [Tooltip("突進が命中したあとの硬直（秒）。0 だと命中しても隙が無く、"
        + " 至近距離で突進→即命中→即再突進 を繰り返してハメになる。")]
    [SerializeField, Min(0.05f)] float hitRecoverSeconds = 0.9f;
    [SerializeField, Min(0.5f)] float wallStunSeconds = 3f;
    [Tooltip("突進が魔法壁にぶつかったときに削る量（2026-10-18）。割り切ったら止まらずに突き抜ける。"
        + " 割れなかったら今までどおり壁激突（スタン）。0 で削らない。")]
    [SerializeField, Min(0)] int magicWallRushChip = 2;
    [Tooltip("吸収で突進を空振りさせられたときの追加スタン秒数（反撃猶予）。")]
    [UnityEngine.Serialization.FormerlySerializedAs("justDodgeWhiffStunSeconds")]
    [SerializeField, Min(0f)] float absorbWhiffStunSeconds = 2.2f;
    [Tooltip("吸収されたら突進を即座に打ち切る。"
        + " OFF だと当たらないまま 8m 滑りきってから硬直するため、中断した手応えが出ない。")]
    [UnityEngine.Serialization.FormerlySerializedAs("cancelDashOnJustDodge")]
    [SerializeField] bool cancelDashOnAbsorb = true;
    [Tooltip("吸収で中断したとき、頭上に「？」を出す。")]
    [UnityEngine.Serialization.FormerlySerializedAs("showConfusedMarkOnJustDodge")]
    [SerializeField] bool showConfusedMarkOnAbsorb = true;

    [Header("風の突進（2026-10-15・ゴロツキ）")]
    [Tooltip("ON: 転がる回転突進をやめ、風をまとって前へ突っ込む。\n" +
        "溜めの間は体のまわりに風が集まり、背中に風の魔法陣が出る。発進で背中側へ風が弾け、突進中は風の鞘に包まれる。\n" +
        "突進中の体は噛みつきの構え（windDashStateName の windDashPoseNormalized の姿勢）で止めて滑らせる。")]
    [SerializeField] bool windRush;
    [Tooltip("風の突進の属性（2026-10-22）。炎 = 炎の突進（体が炎に包まれ、通った床がしばらく燃えてプレイヤーを焼く）、" +
        "氷 = 氷の突進（2026-10-28 水から変更。当たると冷える）。見た目の形は風と同じで、色だけ属性で変わる。" +
        "奪える技は EnemySkillRewardOnDeath の stealSkills（攻撃 ID は windStealAttackId）で決まる。")]
    [SerializeField] RushElement rushElement = RushElement.Wind;
    [Tooltip("ON: 溜めの力は魔法陣へ集まる（陣が先に出て、そこへ吸い込まれて満ちる）。OFF で前のまま体のまわり。2026-10-28")]
    [SerializeField] bool gatherIntoCircle = true;
    [Tooltip("ON: 氷の突進がプレイヤーに当たると冷える（プレイヤーは冷え 1 で凍る）。2026-10-28 既定 OFF。")]
    [SerializeField] bool chillPlayerOnIceRushHit = false;
    [Tooltip("炎の突進の燃える床が 0.5 秒ごとにプレイヤーへ与えるダメージ。")]
    [SerializeField, Min(0f)] float fireTrailDamage = 12f;
    [Tooltip("溜めの間、体の前（プレイヤーとの間）に立てる魔法陣。空なら出さない。\n" +
        "吸えるものの印は魔法陣のルールどおり、出ている間にドレインホールで吸うと突進は潰れ、技（突風突進）が手に入る（2026-10-15）。")]
    [SerializeField] MagicCircleStyle windMagicCircle;
    [Tooltip("魔法陣を体の前へ出す距離（m）。ウィザードの火球の魔法陣と同じく、体のすぐ前に立てる（08:18 自分「前に出すぎ」）。")]
    [SerializeField, Min(0f)] float windCircleFrontOffset = 1.5f;
    [Tooltip("OFF（既定）: 魔法陣は体の前（windCircleFrontOffset）。ON: 通り道の上、プレイヤーから windCircleDistanceFromPlayer の所（10/15 07:19 の版。前に出すぎたので既定は OFF）。")]
    [SerializeField] bool windCircleOnLane;
    [Tooltip("魔法陣は突進の通り道の上、プレイヤーからこの距離（m）の所に立てる（ドレインホールが届く距離）。\n" +
        "ゴロツキは溜める前に跳び退いて間合いを開けるので、体の前に置くとドレインホールが届かない（2026-10-15 実測 7.6m）。" +
        "最初の敵なので、プレイヤーのすぐ前に出して吸いやすくする。突進は自分の魔法陣をくぐって飛び出す。")]
    [SerializeField, Min(0.5f)] float windCircleDistanceFromPlayer = 3.0f;
    [Tooltip("通り道のどこまでプレイヤー側へ寄せてよいか（敵からの距離の割合の上限）。")]
    [SerializeField, Range(0.2f, 0.9f)] float windCircleMaxLaneFraction = 0.7f;
    [SerializeField] bool windCircleAbsorbable = true;
    [Tooltip("ON: 発進しても魔法陣を消さず、体の前に立てたまま一緒に突っ込んでくる。突進の途中でも魔法陣を吸えば、突進は止まり技（突風突進）が手に入る（2026-10-19 本人「発動した後の突進が吸えない。魔法陣出しながら突進するようにしよう」）。\n"
        + "OFF で前のまま（発進で魔法陣が消え、突進中は吸えない）。")]
    [SerializeField] bool windCircleDuringDash = true;
    [Tooltip("ON: 突進している間は、殴られてものけぞらず・スタンせず・押し戻されない（スーパーアーマー）。ダメージは入り、死ねば止まる（2026-10-19 本人「突進中はスタン消そう。死んだ時は例外」）。OFF で前のまま。")]
    [SerializeField] bool dashSuperArmor = true;
    [Tooltip("魔法陣を吸える距離の余裕（m）。ドレインホールの口の箱から、この距離まで魔法陣の中心が近づけば吸える。")]
    [SerializeField, Min(0f)] float windCatchRadius = 0.8f;
    [Tooltip("吸ったときの攻撃 ID。EnemySkillRewardOnDeath の stealSkills でこの ID の技が手に入る。")]
    [SerializeField] string windStealAttackId = "SpinCharge";
    [SerializeField] float windCircleHeight = 0.75f;
    [Tooltip("突進中に止めておく姿勢のステート。")]
    [SerializeField] string windDashStateName = "Attack";
    [SerializeField, Range(0f, 1f)] float windDashPoseNormalized = 0.42f;
    [Tooltip("風の見た目の大きさ（体の半径 m）。")]
    [SerializeField, Min(0.1f)] float windBodyRadius = 0.85f;
    [SerializeField] float windCenterHeight = 0.7f;

    [Header("診断")]
    [Tooltip("突進1回ごとに、開始・溜め・ダッシュ終了理由・入った硬直をログに出す。原因切り分け用。")]
    [SerializeField] bool logChargeDiagnostics;
    [SerializeField, Min(0.5f)] float attackCooldownSeconds = 2.4f;
    [Tooltip("突進中も赤い予兆色を維持（攻撃シルエットを読みやすくする）。")]
    [SerializeField] bool keepTelegraphTintDuringDash = true;
    [Tooltip("突進中の残像。キノコの回転移動がカメラで追いやすい。")]
    [SerializeField] bool spawnDashAfterimages = true;
    [SerializeField, Min(0.02f)] float dashAfterimageIntervalSeconds = 0.06f;
    [SerializeField, Min(0.05f)] float dashAfterimageLifetimeSeconds = 0.22f;
    [SerializeField] Color dashAfterimageColor = new Color(1f, 0.25f, 0.55f, 0.55f);

    [Header("カメラ演出（自分に向かって発射された突進だけ）")]
    [Tooltip("突進の発射でカメラを動かす。")]
    [SerializeField] bool cameraFeedback = true;
    [Tooltip("発射の瞬間の揺れの強さ（m）。")]
    [SerializeField, Range(0f, 0.7f)] float launchShakeAmplitude = 0.18f;
    [Tooltip("発射の瞬間の揺れの回転量（度）。")]
    [SerializeField, Range(0f, 3f)] float launchShakeRotationDegrees = 1.0f;
    [Tooltip("発射の揺れが収まるまでの秒数。")]
    [SerializeField, Range(0.05f, 1f)] float launchShakeSeconds = 0.26f;
    [Tooltip("発射時にカメラを突進方向へ引く距離（m）。「こっちへ来る」を方向で見せる。")]
    [SerializeField, Range(0f, 0.9f)] float launchCameraKickDistance = 0.22f;
    [Tooltip("この距離より近ければカメラ演出は全開（m）。")]
    [SerializeField, Min(0.5f)] float cameraFeedbackNearDistance = 5f;
    [Tooltip("この距離より遠ければカメラ演出はゼロ（m）。遠くの敵に画面を揺らさせないための減衰。")]
    [SerializeField, Min(1f)] float cameraFeedbackFarDistance = 16f;
    [Tooltip("突進の向きがプレイヤーへどれだけ向いていればカメラを動かすか。1 = 真正面のみ。" +
             "明後日の方向へ突進した敵に画面を揺らさせないための条件。")]
    [SerializeField, Range(0f, 1f)] float cameraFeedbackAimDotMin = 0.55f;
    [Tooltip("誰かの突進でカメラが動いてから、次に動かせるまでの最短間隔（秒）。" +
             "敵が多いときに画面が鳴りっぱなしになるのを防ぐ。敵全体で共有。")]
    [SerializeField, Min(0f)] float cameraFeedbackCooldownSeconds = 0.5f;

    /// <summary>
    /// 直近でカメラ演出を出した時刻。**全ての敵で共有**する。
    ///
    /// カメラは1つしかないので、揺らす権利も1つとして扱う。
    /// これが無いと、敵が3体いれば3倍鳴るのではなく「常時鳴っている」状態になり、
    /// 一撃ぶんの意味が消える。
    /// </summary>
    static float _lastCameraFeedbackTimeUnscaled = -999f;

    // static は再生をまたいで持ち越される（ドメインリロードを切っている場合）。
    // 前回セッション終盤の大きな時刻が残ると Time.unscaledTime が追いつくまで
    // カメラ演出が永久に鳴らなくなるので、必ず戻す。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCameraFeedbackClock() => _lastCameraFeedbackTimeUnscaled = -999f;

    [Header("突進ダメージ")]
    [Tooltip("0 より大きいと、突進のダメージをこの固定値にする（専用ヒットボックス使用時のみ）。通常攻撃（噛みつきなど）は変えない。0 なら敵の Attack × 倍率のまま。")]
    [SerializeField, Min(0f)] float dashFixedDamage;

    [Header("突進ヒット判定")]
    [Tooltip("突進中だけ Melee ヒットボックス形状を SolidBody 外周基準に合わせる。")]
    [SerializeField] bool shrinkHitboxDuringDash = true;
    [SerializeField, Min(0.05f)] float dashHitboxRadius = 0.32f;
    [SerializeField, Min(0.1f)] float dashHitboxHeight = 0.85f;
    [SerializeField] float dashHitboxForwardLocalZ = 0.28f;
    [SerializeField] float dashHitboxLocalY = 0.5f;

    [Header("壁激突 VFX")]
    [SerializeField] GameObject wallHitVfxPrefab;
    [SerializeField, Min(0.1f)] float wallHitVfxLifetimeSeconds = 2f;
    [SerializeField, Min(0.1f)] float wallHitVfxScale = 1.35f;

    [Header("壁激突の手応え")]
    [Tooltip("ON: 壁にぶつかった勢いで少し跳ね返る。\n\n"
        + "14m/s から 1 フレームで速度 0 になると『ぶつかった』ではなく『消えた』に見える。")]
    [SerializeField] bool wallImpactRecoil = true;
    [Tooltip("跳ね返る距離（m）。大きくしすぎると壁から離れて、こちらの反撃が届かなくなる。")]
    [SerializeField, Range(0f, 3f)] float wallRecoilDistance = 0.85f;
    [Tooltip("跳ね返りにかける秒数。")]
    [SerializeField, Range(0.05f, 0.6f)] float wallRecoilSeconds = 0.2f;
    [Tooltip("減速の効き。大きいほど『ドンと弾かれて、すぐ止まる』。")]
    [SerializeField, Range(1f, 5f)] float wallRecoilDecelPower = 2.6f;

    [Tooltip("足元に立てる土煙。<b>壁のヒット VFX とは別枠。</b>\n\n"
        + "壁 VFX は接触点（高さ 0.6m 付近）に出るので、地面から立つ埃はここで別に出す。")]
    [SerializeField] GameObject wallImpactDustPrefab;
    [SerializeField, Min(0.01f)] float wallImpactDustScale = 1f;
    [SerializeField, Min(0.1f)] float wallImpactDustLifetimeSeconds = 2.5f;
    [Tooltip("土煙を壁側へどれだけ寄せるか（m）。0 で足元ちょうど。")]
    [SerializeField, Range(0f, 1.5f)] float wallImpactDustForwardOffset = 0.45f;

    [Tooltip("ON: 壁激突でカメラを揺らす。発射時と同じ距離減衰を通すので、遠くの激突では揺れない。")]
    [SerializeField] bool wallImpactCameraFeedback = true;
    [SerializeField, Range(0f, 0.7f)] float wallImpactShakeAmplitude = 0.3f;
    [SerializeField, Range(0f, 3f)] float wallImpactShakeRotationDegrees = 1.6f;
    [SerializeField, Range(0.05f, 1f)] float wallImpactShakeSeconds = 0.34f;
    [Tooltip("壁の向きへカメラを引く距離（m）。0 で無効。")]
    [SerializeField, Range(0f, 0.9f)] float wallImpactCameraKick = 0.22f;

    [Tooltip("激突の瞬間に体を潰す量。0 で無効。<b>壁にめり込んだ形をここで作る。</b>\n\n"
        + "予兆の溜め（anticipationSquash）と同じ仕組みなので、anticipationVisualRoot の解決に乗る。")]
    [SerializeField, Range(0f, 0.7f)] float wallImpactSquash = 0.3f;
    [Tooltip("潰れが戻るまでの秒数。")]
    [SerializeField, Range(0.05f, 1f)] float wallImpactSquashSeconds = 0.35f;
    [Tooltip("激突で後ろへのけぞる角度。")]
    [SerializeField, Range(0f, 60f)] float wallImpactLeanDegrees = 26f;

    [Tooltip("壁スタン中ずっと立てる Animator の Bool。空なら未使用。\n\n"
        + "<b>これが無いと、のけぞりクリップが 1 回終わったあとの残り約 2 秒を棒立ちで過ごす。</b>\n"
        + "Animator 側に同名の Bool と、それで入る専用ステートが要る。")]
    [SerializeField] string animatorWallStunBoolParam = "IsWallStunned";

    [Header("着地（突進の終わり）")]
    [Tooltip("突進を撃ち終えた瞬間に再生するステート名（例: Banja の LanceImpact = 剣を地面に突き立てる）。\n\n"
        + "空なら何もしない。突進が『止まった』ことを姿勢で見せるための枠で、"
        + " ここが無いと走り抜けたあと急に棒立ちに戻って、硬直が始まったことが読めない。")]
    [SerializeField] string impactStateName = "";
    [SerializeField, Min(0.01f)] float impactCrossFadeSeconds = 0.06f;

    [Tooltip("着地の瞬間に足元へ出す VFX（白い衝撃波など）。\n\n"
        + "<b>当たり判定は付かない。</b>避けたのに衝撃波で削られるのは理不尽で、"
        + " しかも予兆をもう一枚用意しないと成立しない。ここは『止まった』ことを伝える演出に徹する。")]
    [SerializeField] GameObject landingVfxPrefab;
    [SerializeField, Min(0.1f)] float landingVfxLifetimeSeconds = 2f;
    [SerializeField, Min(0.01f)] float landingVfxScale = 0.45f;
    [Tooltip("足元からの高さ。0 だと床にめり込んで半分消える。")]
    [SerializeField] float landingVfxYOffset = 0.06f;

    [Header("Animator（任意）")]
    [SerializeField] string animatorSpeedParam = "Speed";
    [SerializeField] string animatorMoveParam = "Move";
    [SerializeField] string animatorRunParam = "IsRunning";
    [Tooltip("回転突進中に立てる Bool（SlimeMushroom の IsSpinCharging）。空なら未使用。")]
    [SerializeField] string animatorSpinChargingBoolParam = "IsSpinCharging";
    [Tooltip("ON: コード側の transform.Rotate を止めて、回転は AnimationClip に任せる。")]
    [SerializeField] bool useAnimatorSpinOnly = true;
    [SerializeField, Min(0f)] float dashAnimatorSpeedValue = 8f;
    [SerializeField, Min(0f)] float codeSpinDegreesPerSecond = 720f;

    [Header("溜め SE（エンジンの空吹かし）")]
    [Tooltip("溜め中ずっと鳴らす駆動音。**ピッチが溜めの進行に合わせて上がる**ので、"
        + "エンジンをかけて吹け上がっていく音として聞こえる。\n\n"
        + "回転の角速度と同じカーブでピッチを上げているため、見えている回転と音が一致する。")]
    [SerializeField] AudioClip revSfxClip;
    [SerializeField, Range(0f, 1f)] float revSfxVolume = 0.7f;
    [Tooltip("溜め開始時のピッチ。低いほど「まだ掛かっていない」感じになる。")]
    [SerializeField, Range(0.2f, 3f)] float revSfxPitchStart = 0.72f;
    [Tooltip("溜め切ったときのピッチ。ここから突進へ発射される。")]
    [SerializeField, Range(0.2f, 3f)] float revSfxPitchEnd = 1.55f;
    [Tooltip("鳴り始めの音量倍率。0.3 くらいから始めて溜め切りで最大にすると近づいてくる感じになる。")]
    [SerializeField, Range(0f, 1f)] float revSfxVolumeAtStart = 0.35f;
    [Tooltip("ピッチ／音量の上がり方。0.5 = 回転の角速度と同じ（序盤に一気に上がって終盤は詰まる）。"
        + " 1 で直線、大きくすると終盤に一気に上がる。")]
    [SerializeField, Range(0.2f, 3f)] float revSfxCurvePower = 0.55f;
    [Tooltip("クリップの何秒目から鳴らすか。\n\n"
        + "エンジン系の素材は頭にセルの空回り（ほぼ無音）が入っていることが多く、"
        + "0 から鳴らすと 0.75 秒の溜めではその無音部分しか聞こえない。"
        + "**実際に掛かって回っている所**まで飛ばすこと。")]
    [SerializeField, Min(0f)] float revSfxStartTime = 1f;
    [SerializeField] Vector3 revSfxWorldOffset = new Vector3(0f, 0.9f, 0f);

    [Header("SE の切れ際")]
    [Tooltip("鳴っている SE を止めるときのフェード時間（秒）。\n\n"
        + "**0 にすると Stop() の即切りになり、波形の途中で段差ができて「ブツッ」と鳴る。**\n"
        + "音そのものが良くても、攻撃の終わりごとにこれが鳴ると安っぽく聞こえる。"
        + "0.08〜0.15 秒あれば段差は消えるし、切れが悪くなるほど長くもない。")]
    [SerializeField, Range(0f, 0.5f)] float sfxFadeOutSeconds = 0.12f;
    [Tooltip("鳴り始めの立ち上げ時間（秒）。頭の段差（プチッ）を消す。長くすると出だしがぼやける。")]
    [SerializeField, Range(0f, 0.3f)] float sfxFadeInSeconds = 0.04f;

    [Header("SE")]
    [SerializeField] AudioClip dashSpinSfxClip;
    [SerializeField] AudioClip[] dashSpinSfxVariants;
    [SerializeField, Range(0f, 1f)] float dashSpinSfxVolume = 0.85f;
    [SerializeField, Range(0.85f, 1.15f)] float dashSpinSfxPitchMin = 0.96f;
    [SerializeField, Range(0.85f, 1.15f)] float dashSpinSfxPitchMax = 1.04f;
    [SerializeField] Vector3 dashSpinSfxWorldOffset = new Vector3(0f, 1.2f, 0f);

    [Header("衝突 SE")]
    [SerializeField] AudioClip dashImpactSfxClip;
    [SerializeField] AudioClip[] dashImpactSfxVariants;
    [SerializeField, Range(0f, 1f)] float dashImpactSfxVolume = 0.92f;
    [SerializeField, Range(0.85f, 1.15f)] float dashImpactSfxPitchMin = 0.94f;
    [SerializeField, Range(0.85f, 1.15f)] float dashImpactSfxPitchMax = 1.06f;
    [SerializeField] Vector3 dashImpactSfxWorldOffset = new Vector3(0f, 1f, 0f);

    [Header("NavMesh の外へ出さない")]
    [Tooltip("突進の距離を NavMesh の縁で打ち切る。切ると、床が続いていても NavMesh が焼かれていない所へ滑り出て、復帰に失敗した個体が二度と歩かなくなる。")]
    [SerializeField] bool clampDashToNavMesh = true;

    [Tooltip("縁の手前に残す余白(m)。0 だと縁ちょうどで止まり、復帰時の SamplePosition が外判定になりやすい。")]
    [SerializeField, Min(0f)] float navMeshEdgeMargin = 0.35f;

    [Tooltip("縁チェックがこの距離より短い助走しか許さないと答えたら、切らずに従来どおり撃たせる。" +
             "縁が目の前にあるという答えは、起点が縁ぎりぎりに載っているだけのことも、" +
             "クエリが起点を拾えていないだけのこともあり、この場では区別できないため。")]
    [SerializeField, Min(0f)] float minClampedDashDistance = 2f;

    ChargePhase _phase = ChargePhase.Idle;
    Coroutine _routine;
    bool _hitPlayerDuringDash;
    bool _hitWallDuringDash;
    bool _playerAbsorbedDuringDash;
    Transform _chargeTarget;
    Vector3 _lockedAimPoint;
    Vector3 _dashDir;
    ObstacleAvoidanceType _savedAvoidance;
    bool _savedAutoBraking;
    bool _savedUpdatePosition;
    // Prepare を通ったときだけ Restore する。通っていないのに Restore すると、
    // 保存値の既定（updatePosition=false / 回避なし）で上書きして、体がその場に固まる。
    bool _agentPreparedForScriptedMove;
    bool _savedUpdateRotation;
    bool _locomotionLockHeld;
    // 連鎖の合間に自分で掛けた隙。これを「外部要因の中断」と誤認して連鎖を止めないための猶予時刻。
    float _selfInflictedStunUntil = float.NegativeInfinity;

    readonly List<Renderer> _tintRenderers = new List<Renderer>(16);
    readonly List<Color> _tintBaseColors = new List<Color>(16);
    readonly List<Color> _tintBaseEmissions = new List<Color>(16);
    readonly List<bool> _tintHadEmissionKeyword = new List<bool>(16);
    GameObject _groundMarker;
    Material _groundMarkerMat;
    GameObject _pathMarker;
    Material _pathMarkerMat;
    EnemyExpandingRangeTelegraph _laneTelegraph;
    SkinnedMeshRenderer _afterimageSource;
    float _nextAfterimageTime;
    Vector3 _lastWallHitPoint;
    Vector3 _lastWallHitNormal;
    Collider _lastProbeCollider;
    readonly HashSet<int> _wallsChippedThisDash = new HashSet<int>();
    EnemyBerserkCaster _berserkCaster;
    bool _berserkCasterResolved;
    bool _dashHitboxOverrideActive;
    Vector3 _savedHitboxLocalPos;
    float _savedCapsuleRadius;
    float _savedCapsuleHeight;
    Vector3 _savedCapsuleCenter;
    int _savedCapsuleDirection;
    // 剣に付いた判定が BoxCollider の敵（Banja）用。カプセルと同じ役目の退避先。
    Vector3 _savedBoxSize;
    Vector3 _savedBoxCenter;
    AudioSource _dashSpinSfxSource;
    AudioSource _revSfxSource;
    float _revSfxElapsed;
    WindRushFx _windFx;
    EnemyElementArmor _armor;
    MagicCircleController _windCircle;
    bool _windPoseActive;
    bool _windCircleAbsorbed;
    Transform _windTarget;
    static PlayerDrainHoleSkill s_drainHole;
    static float s_nextDrainHoleLookup;
    float _windPoseSavedSpeed = 1f;
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    int _idSpeed;
    int _idMove;
    int _idRun;
    int _idSpinCharging;
    bool _hasSpeed;
    bool _hasMove;
    bool _hasRun;
    bool _hasSpinCharging;

    public bool IsBusy => _phase != ChargePhase.Idle;
    /// <summary>最後の突進がプレイヤーに当たったか（突進の後に叩きつけへつなぐかの判断用。2026-11-11）。</summary>
    public bool LastDashHitPlayer => _hitPlayerDuringDash;

    // ── 魔力を吸い尽くされた（2026-11-10 本人「魔法陣を吸ったら、その敵の魔力を吸い尽くす」「吸い尽くしたら一定時間ダウン」）──
    /// <summary>この突進の魔力（魔法陣・突進の体）を吸われた瞬間に呼ばれる。ダウンや魔法の封印は聞く側（GorotsukiManaDrainDown）が受け持つ。</summary>
    public event System.Action<EnemyTelegraphedSpinCharge> ManaDrained;
    /// <summary>突進で壁に激突してよろけた瞬間（よろける秒数つき）。目を回す見た目は聞く側（GorotsukiManaDrainDown）が受け持つ（2026-11-12）。</summary>
    public event System.Action<EnemyTelegraphedSpinCharge, float> WallCrashed;
    [Tooltip("壁に激突したとき、頭の上に「？」を出す（2026-11-12 本人「壁に激突した時も？でくるくる」）")]
    [SerializeField] bool showConfusedMarkOnWallCrash = true;
    /// <summary>この時刻までは魔力が空で、突進（魔法）を始めない。</summary>
    public float MagicLockedUntil { get; set; } = -1f;
    public bool IsMagicLocked => Time.time < MagicLockedUntil;
    float _lastManaDrainedTime = -99f;

    /// <summary>
    /// 溜め・突進で丸まって回らない（2026-11-10 本人「なんで突進の時回転してるの？勝手に回転させないで」「今までそのままの体制で突進じゃなかった？」）。
    /// 溜めは丸まるクリップ（SpinWindup）を使わず手続きの「のけぞり」だけ、突進は IsSpinCharging（転がるクリップ）を立てず走りのまま、
    /// コードの回転（codeSpinDegreesPerSecond）も 0。ゴロツキ系は GorotsukiManaDrainDown が起動時に呼ぶ。
    /// </summary>
    public void UseUprightPose()
    {
        useWindupClip = false;
        animatorSpinChargingBoolParam = "";
        _hasSpinCharging = false;
        codeSpinDegreesPerSecond = 0f;
    }

    /// <summary>スペルイーターが魔法陣に食いついてから、魔法陣の粒が口へ流れ始めるまで（実時間）。止めの長さに合わせる。</summary>
    public const float BiteHoldSecondsUnscaled = 0.3f;
    /// <summary>吸われた魔法陣を粒にするとき、風の点の形を 魔法陣の半径 × これ の大きさに収める（2026-11-10）。</summary>
    public static float WindCircleShatterKeepMul = 1.25f;

    void RaiseManaDrained()
    {
        if (Time.time - _lastManaDrainedTime < 0.5f)
            return; // 魔法陣と体の両方で同じ突進を吸われたとき、2 回呼ばない
        _lastManaDrainedTime = Time.time;
        ManaDrained?.Invoke(this);
    }

    /// <summary>
    /// ほかの技（ゴロツキの回転叩きつけ）が体を直接動かしている間 true。
    /// この間は下の LateUpdate の「位置制御を Agent へ返す保険」を止める（止めないと跳んだ体が毎フレーム床へ引き戻される）。2026-10-21
    /// </summary>
    public bool ExternalScriptedMove { get; set; }
    public ChargePhase Phase => _phase;
    public float CommitMaxDistance => commitMaxDistance;

    /// <summary>この距離より近いと突進しない。助走が取れず溜めが読めないため。</summary>
    public float CommitMinDistance => commitMinDistance;
    public float WindupIdealDistance => windupIdealDistance;
    public float AttackCooldownSeconds => attackCooldownSeconds;

    void Awake()
    {
        if (agent == null)
            agent = GetComponent<NavMeshAgent>();
        if (enemyController == null)
            enemyController = GetComponent<EnemyController>();
        if (vitality == null)
            vitality = GetComponent<EnemyCombatVitality>();
        if (engagementBrain == null)
            engagementBrain = GetComponent<EnemyEngagementBrain>();
        if (meleeHitbox == null)
            meleeHitbox = GetComponentInChildren<MeleeDamageHitbox>(true);
        if (lancePose == null)
            lancePose = GetComponent<EnemyLanceChargePose>();
        float weaponPowerMultiplier = -1f;
        if (useDedicatedDashHitbox)
        {
            // 武器の判定（通常の斬り用）は AI に任せ、突進は自分専用のカプセルで当てる
            if (meleeHitbox != null && meleeHitbox.transform != transform)
                weaponPowerMultiplier = meleeHitbox.AttackPowerMultiplier;
            meleeHitbox = null;
        }
        EnsureDashMeleeHitbox();
        if (weaponPowerMultiplier >= 0f && meleeHitbox != null)
            meleeHitbox.SetAttackPowerMultiplier(weaponPowerMultiplier);
        if (hitboxAnimatorSync == null)
            hitboxAnimatorSync = GetComponentInChildren<MeleeDamageHitboxAnimatorSync>(true);
        if (chargeAnimator == null)
            chargeAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (dashSpeedFx == null)
            dashSpeedFx = this.GetComponentOrNull<EnemyDashSpeedFx>() ?? GetComponentInChildren<EnemyDashSpeedFx>(true);
        if (windRush)
        {
            // 風の突進では、タイヤの空転煙・ニトロの炎（EnemyDashSpeedFx）は出さない。風の見た目に置き換える。
            dashSpeedFx = null;
            _windFx = WindRushFx.For(transform, windBodyRadius, windCenterHeight);
            if (_windFx != null && rushElement != RushElement.Wind)
            {
                _windFx.SetElement(rushElement, ownerIsPlayer: false);
                var efx = GetComponent<ElementRushFx>();
                if (efx != null) efx.trailDamage = fireTrailDamage;
            }
        }
        CacheAnimatorParams();
        CacheTintRenderers();

        // 何も適用していないうちの素のスケールを控える。
        // 一度でもポーズを乗せた後に控えると、その値が新しい「元の大きさ」になってしまう。
        CacheVisualRestScale();
    }

    void OnDisable()
    {
        AbortChargeImmediate(restoreLocomotion: true);

        // 中断・死亡・スタンでポーズを残さない。
        // 回転は Animator が戻すが、スケールは自分で戻す必要がある。
        // Animator.speed を 0 にしたまま抜けると敵が固まるので必ず戻す。
        EndWindupClip(returnToExitState: false);
        _anticipation01 = 0f;
        _dashPoseTimer = 0f;
        ClearWallImpactState();
        RestoreVisualScale();
    }

    /// <summary>
    /// 死亡時に突進一連を打ち切る。
    /// これを呼ばずに放置すると、死んでもコルーチンが走り続けて突進モーションを最後まで再生する。
    /// Animator の復帰ステートへは戻さない（死亡モーションを潰すため）。
    /// </summary>
    public void CancelForDeath()
    {
        _suppressWindupExitState = true;

        if (isActiveAndEnabled)
        {
            // OnDisable 側で AbortChargeImmediate / スケール復帰まで面倒を見る
            enabled = false;
            return;
        }

        AbortChargeImmediate(restoreLocomotion: true);
        RestoreVisualScale();
    }

    /// <summary>風の突進（突風突進）の個体か。</summary>
    public bool IsWindRush => windRush;
    public RushElement RushElementKind => rushElement;


    /// <summary>溜め中の風の魔法陣が出ているか（吸える状態）。</summary>
    public bool IsWindCircleShowing => windRush && _windCircle != null;

    bool _dashLengthLocked;
    float _lockedDashDistance;

    static readonly RaycastHit[] s_groundHits = new RaycastHit[12];

    // このキノコの突進を、プレイヤーが吸収で往なした直後か？（反撃猶予を伸ばす判定）
    void LogCharge(string message)
    {
        if (!logChargeDiagnostics)
            return;

        Debug.Log("[SpinCharge] " + name + " t=" + Time.time.ToString("F2") + " | " + message, this);
    }

    // ------------------------------------------------------ 壁激突の手応え

    float _wallSquashTimer;
    Coroutine _wallStunPoseRoutine;
    int _idWallStun;
    bool _hasWallStun;

    // ------------------------------------------------------ 予兆ポーズ

    float _anticipation01;
    float _dashPoseTimer;
    Transform _resolvedVisualRoot;
    bool _visualRootWarned;
    Vector3 _visualRestLocalScale = Vector3.one;
    bool _visualRestScaleCached;
    bool _visualScaleApplied;

    /// <summary>
    /// 適用は LateUpdate（Animator がボーンを書いた後）。
    ///
    /// 回転とスケールで扱いが違う点に注意:
    ///   回転 … Animator が毎フレーム上書きするので、その出力に相対で掛ける。0 で自動復帰。
    ///   スケール … Animator は基本キーを持たず書き戻さない。相対で掛けると前フレームの結果に
    ///              さらに掛かって毎フレーム膨らむため、控えた素の値からの絶対値で置く。
    ///
    /// 対象はスキンのルートボーン。ルート Transform には触らない
    /// （突進中 720°/秒で回っており、当たり判定と NavMeshAgent が乗っているため）。
    /// </summary>
    void LateUpdate()
    {
        // 保険: 突進が終わっているのに Agent へ位置制御を返せていないと、
        // NavMeshAgent は内部位置だけを進め、transform には一切書かない。
        // AI 側は生きているので、その場に根が生えたまま遠距離攻撃だけ撃ち続ける置物になる。
        // agent.isOnNavMesh は<b>内部位置</b>を見るので true のままで、
        // AI 側の「NavMesh から落ちたら復帰」処理も素通りする ―― ここが唯一気づける場所。
        if (_phase == ChargePhase.Idle
            && !ExternalScriptedMove
            && agent != null
            && agent.isActiveAndEnabled
            && !agent.updatePosition)
        {
            NavMeshAgentSnapUtility.TryHandBackControlAfterScriptedMove(
                agent,
                restoreUpdateRotation: true,
                maxSampleRadius: Mathf.Max(navMeshRecoverRadius, 12f),
                context: this);
        }

        // 保険: 溜めフェーズを抜けたのにスクラブが解除されていないと、
        // Animator.speed = 0 のまま残って敵が固まる（スタンモーションも進まなくなる）。
        // どの経路で抜けても必ずここで拾う。
        //
        // returnToExitState は必ず true。false にすると speed だけ戻って
        // SpinWindup ステートに留まり、溜めクリップを延々ループする。
        if (_windupClipActive && _phase != ChargePhase.Telegraph && _phase != ChargePhase.Dash)
            EndWindupClip(returnToExitState: true);

        // 同じく、突進の構えで止めた Animator を突進の外へ持ち越さない。
        if (_windPoseActive && _phase != ChargePhase.Dash)
            EndWindDashPose(returnToLocomotion: true);

        // 溜め中でも、外部要因でスタン・ダウンしたらスクラブを即やめる。
        if (_windupClipActive && EnemyCombatStateGuards.IsHierarchyDownedOrStunned(transform))
            EndWindupClip(returnToExitState: true);

        // 壁激突の潰れは enableAnticipationPose とは独立に効かせる。
        // 予兆ポーズを切っている敵でも、ぶつかった手応えは要る。
        if (_wallSquashTimer > 0f)
            _wallSquashTimer = Mathf.Max(0f, _wallSquashTimer - Time.deltaTime);

        float wallImpact01 = wallImpactSquashSeconds > 0f
            ? Mathf.Clamp01(_wallSquashTimer / wallImpactSquashSeconds)
            : 0f;

        if (!enableAnticipationPose && wallImpact01 <= 0.0001f)
        {
            RestoreVisualScale();
            return;
        }

        if (_dashPoseTimer > 0f)
            _dashPoseTimer = Mathf.Max(0f, _dashPoseTimer - Time.deltaTime);

        float anticipation01 = enableAnticipationPose ? _anticipation01 : 0f;
        float dashPose01 = enableAnticipationPose && dashPoseReleaseSeconds > 0f
            ? Mathf.Clamp01(_dashPoseTimer / dashPoseReleaseSeconds)
            : 0f;

        if (anticipation01 <= 0.0001f && dashPose01 <= 0.0001f && wallImpact01 <= 0.0001f)
        {
            RestoreVisualScale();
            return;
        }

        Transform visual = ResolveVisualRoot();
        if (visual == null)
            return;

        CacheVisualRestScale();

        // 溜め中は後ろへ、突進中は前へ。符号を逆にすることで「引いて → 出る」が生まれる。
        // 壁激突は溜めと同じく「後ろへ」。突進の前傾から一気に符号が反転するので、
        // ぶつかって跳ね返された形になる。
        float leanDegrees = (-anticipationLeanDegrees * anticipation01)
            + (dashLeanDegrees * dashPose01)
            + (-wallImpactLeanDegrees * wallImpact01);

        float squash = (anticipationSquash * anticipation01) + (wallImpactSquash * wallImpact01);
        float stretch = dashStretch * dashPose01;

        float verticalScale = 1f - squash + stretch;
        float lateralScale = 1f + squash * 0.5f - stretch * 0.35f;

        // 回転は相対（Animator が毎フレーム上書きするため）
        visual.localRotation *= Quaternion.AngleAxis(leanDegrees, Vector3.right);

        // スケールは絶対（素の値からの倍率。累積させない）
        visual.localScale = new Vector3(
            _visualRestLocalScale.x * lateralScale,
            _visualRestLocalScale.y * verticalScale,
            _visualRestLocalScale.z * lateralScale);

        _visualScaleApplied = true;
    }

    // -------------------------------------------------- 予兆クリップのスクラブ

    int _windupStateHash;
    bool _windupClipActive;
    float _windupSavedAnimatorSpeed = 1f;
    bool _suppressWindupExitState;

    bool _windFullPulsed;

    void CacheAnimatorParams()
    {
        _hasSpeed = _hasMove = _hasRun = _hasSpinCharging = _hasWallStun = false;
        if (chargeAnimator == null || chargeAnimator.runtimeAnimatorController == null)
            return;

        _idSpeed = Animator.StringToHash(animatorSpeedParam);
        _idMove = Animator.StringToHash(animatorMoveParam);
        _idRun = Animator.StringToHash(animatorRunParam);
        _idSpinCharging = string.IsNullOrEmpty(animatorSpinChargingBoolParam)
            ? 0
            : Animator.StringToHash(animatorSpinChargingBoolParam);
        _idWallStun = string.IsNullOrEmpty(animatorWallStunBoolParam)
            ? 0
            : Animator.StringToHash(animatorWallStunBoolParam);
        foreach (AnimatorControllerParameter p in chargeAnimator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Float && p.name == animatorSpeedParam)
                _hasSpeed = true;
            if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorMoveParam)
                _hasMove = true;
            if (p.type == AnimatorControllerParameterType.Bool && p.name == animatorRunParam)
                _hasRun = true;
            if (!string.IsNullOrEmpty(animatorSpinChargingBoolParam)
                && p.type == AnimatorControllerParameterType.Bool
                && p.name == animatorSpinChargingBoolParam)
                _hasSpinCharging = true;
            if (!string.IsNullOrEmpty(animatorWallStunBoolParam)
                && p.type == AnimatorControllerParameterType.Bool
                && p.name == animatorWallStunBoolParam)
                _hasWallStun = true;
        }
    }
}
