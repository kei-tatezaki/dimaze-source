using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボス1体ぶんの定義。実体・出現条件・登場演出をまとめて持つ。
    ///
    /// <para>
    /// ボスを増やすときは、このアセットを1枚作って
    /// <see cref="BossEncounterCatalog"/> に足すだけで済むようにしている。
    /// コードの改修もシーンの再配線も不要。
    /// </para>
    /// </summary>
    [CreateAssetMenu(fileName = "BossEncounterDefinition", menuName = "Dungeon/Boss Encounter Definition")]
    public class BossEncounterDefinition : ScriptableObject
    {
        [Header("識別")]
        [Tooltip("撃破済み判定に使う一意のID。アセット名ではなくこの値で識別する。")]
        public string bossId = "slime_mushroom";
        public string displayName = "ボススライムキノコ";

        [Header("実体")]
        public GameObject bossPrefab;
        [Tooltip("空なら共通のボス床を使う。専用の部屋を持たせたいボスだけ指定する。")]
        public GameObject roomPrefabOverride;

        [Header("出現条件")]
        [Tooltip("この深度以上で出現する。0 が1層。")]
        [Min(0)] public int minAppearanceDepth;
        [Tooltip("この深度以下で出現する。-1 で上限なし。")]
        public int maxAppearanceDepth = -1;
        [Tooltip("抽選の重み。大きいほど出やすい。")]
        [Min(0f)] public float pickWeight = 100f;
        [Tooltip("このランで既に倒したときの重み倍率。0 にすると二度と出ない。")]
        [Range(0f, 1f)] public float defeatedWeightScale = 0.18f;

        [Header("登場演出：段取り（新方式）")]
        [Tooltip("設定すると、暗闇 → 松明1本目 → 落下 → 足元から顔への舐め上げ →\n" +
                 "咆哮しながら引き → 斜めの2ショット、という一連の演出を再生する。\n" +
                 "カメラはコードが動かすので CinematicShotRig は使わない。\n" +
                 "未設定なら従来の Wide → Close の2台切り替えに落ちる。")]
        public BossIntroStagingProfile introStaging;

        [Tooltip("ワンカット版の登場演出（2026-10-17）。刺さっていれば introStaging より優先。外せば従来の段取り演出に戻る。")]
        public BossIntroOneTakeProfile introOneTake;

        [Tooltip("登場演出の構図が基準にするボスの身長（m）。0 なら実行時に自動計測する。\n" +
                 "自動計測は当たり判定のコライダを見る。コライダが実際の体より大きい／小さいボスは、\n" +
                 "ここに見た目の身長を直接入れる。顔ショットが空を狙う・床を狙うときはこの値を疑う。")]
        [Min(0f)] public float bossHeightOverride;

        [Tooltip("ボスの体格の倍率（2026-10-17）。生成時にルートの localScale に掛ける。当たり判定・攻撃範囲のコライダも一緒に大きくなる。\n" +
                 "1 で元の大きさ。演出の身長（bossHeightOverride）にも自動で掛かる。")]
        [Range(0.5f, 2f)] public float bossScale = 1f;

        /// <summary>演出が使う身長（bossScale を掛けた値）。</summary>
        public float ScaledBossHeight(float fallback) => (bossHeightOverride > 0.1f ? bossHeightOverride : fallback) * Mathf.Max(0.1f, bossScale);

        [Tooltip("ボスの向きに足す角度（度・Y軸）。\n" +
                 "ボスは「プレイヤーの入口を向く」向きで生成されるが、これはプレハブのルートの\n" +
                 "前方（+Z）が見た目の正面と一致していることを前提にしている。\n" +
                 "モデルによってはルートが 180° 回った状態で作られていて、その場合ボスだけが\n" +
                 "背中を向けて出てくる。そのときここに 180 を入れる。\n" +
                 "カメラの構図もこの向きを基準に組まれるので、ここが合っていないと\n" +
                 "カメラが部屋の反対側へ回り込む。")]
        [Range(-180f, 180f)] public float bossFacingYawOffsetDegrees;

        [Header("登場演出：カメラ（旧方式・introStaging 未設定時のみ）")]
        [Tooltip("ボスのプレハブ配下にある CinematicShotRig を探して使う。" +
                 "ボスごとに体格が違うので、カメラはボスに同梱するのが基本。")]
        public bool useShotRigOnBossPrefab = true;
        [Tooltip("上を OFF にしたとき、部屋側の introShotRig を使う。")]
        public bool fallBackToRoomShotRig = true;

        [Header("登場演出：落下")]
        [Tooltip("ON: 上空から落ちてくる。OFF: 立ち位置にそのまま出現する。")]
        public bool useDropEntrance = true;
        [Tooltip("立ち位置から何メートル上に出現させるか。")]
        [Min(0.5f)] public float dropHeight = 14f;
        [Tooltip("落下にかける秒数。")]
        [Min(0.05f)] public float dropSeconds = 0.85f;
        [Tooltip("カメラが回り始めてから落下を開始するまでの待ち。空の部屋を見せる間。")]
        [Min(0f)] public float dropStartDelaySeconds = 0.5f;
        [Tooltip("落下カーブ。重力っぽく加速させるので既定は 2（二次）。1 で等速。")]
        [Range(1f, 4f)] public float dropAccelerationPower = 2f;
        [Tooltip("着地してから咆哮までの溜め。")]
        [Min(0f)] public float landingHoldSeconds = 0.35f;
        [Tooltip("落下開始時にボスの Animator へ打つトリガー名（空中姿勢）。空なら何も打たない。")]
        public string dropTriggerName = "Fall";

        [Tooltip("着地した瞬間に戻す Animator ステート名。空なら何も戻さない。\n\n" +
                 "空中姿勢のステートは出口を持っていないことが多い（Majak の Fall は遷移 0 本）。\n" +
                 "その場合、着地しても足が地に着いた絵にならず、宙に浮いた姿勢のまま\n" +
                 "次のトリガー（咆哮）まで数秒固まる。ここで明示的に地上の姿勢へ戻す。")]
        public string landedStateName = "Idle";

        [Tooltip("着地の姿勢へ戻すときのクロスフェード秒数。0 で瞬間切り替え。")]
        [Min(0f)] public float landedCrossFadeSeconds = 0.12f;

        [Header("登場演出：落下前の予兆")]
        [Tooltip("落下の前に、部屋が揺れて足元から砂埃が立つ間を挟む。\n" +
                 "封鎖した直後にいきなり降ってくると、観客が身構える時間が無く、\n" +
                 "『何か出た』で処理されてしまう。")]
        public bool dropPremonition = true;
        [Tooltip("予兆の長さ（秒）。この分だけ演出全体が伸びるので、\n" +
                 "CinematicShotRig の wideHoldSeconds も同じだけ足すこと。\n" +
                 "足さないと予兆の途中でカメラが寄りへ切り替わり、落下を寄りで見ることになる。")]
        [Min(0f)] public float premonitionSeconds = 1.8f;
        [Tooltip("予兆のあいだボスを消しておく。上空に出したボスが引きの絵に映り込むのを防ぐ。")]
        public bool hideBossDuringPremonition = true;

        [Tooltip("砂埃に使う VFX。空なら着地の VFX を流用する。")]
        public GameObject premonitionDustVfxPrefab;
        [Tooltip("砂埃のスケール。着地（既定 6）より小さくして、着地との差を作る。")]
        [Min(0.01f)] public float premonitionDustScale = 1.3f;
        [Tooltip("砂埃 1 つあたりの寿命（秒）。")]
        [Min(0.1f)] public float premonitionDustLifetimeSeconds = 2.2f;
        [Tooltip("着地点からどれだけ広く撒くか（メートル）。")]
        [Min(0f)] public float premonitionDustRadius = 4.5f;
        [Tooltip("最初の湧き間隔（秒）。まばらに始める。")]
        [Min(0.02f)] public float premonitionDustIntervalStart = 0.45f;
        [Tooltip("最後の湧き間隔（秒）。落下直前ほど密になる。")]
        [Min(0.02f)] public float premonitionDustIntervalEnd = 0.12f;

        [Tooltip("予兆の揺れ：始まりの振幅（メートル）。")]
        [Min(0f)] public float premonitionShakeStartAmplitude = 0.02f;
        [Tooltip("予兆の揺れ：落下直前の振幅（メートル）。着地の揺れ（既定 0.22）より弱くする。")]
        [Min(0f)] public float premonitionShakeEndAmplitude = 0.13f;
        [Tooltip("予兆の揺れの細かさ。地鳴りなので着地より細かくする。")]
        [Min(1f)] public float premonitionShakeFrequency = 28f;
        [Tooltip("予兆の揺れに混ぜる回転量（度）。")]
        [Min(0f)] public float premonitionShakeRotationDegrees = 0.45f;

        [Tooltip("地鳴りの音。未設定なら無音で進む。")]
        public AudioClip premonitionSfx;
        [Range(0f, 1.5f)] public float premonitionSfxVolume = 0.85f;

        [Header("登場演出：着地の衝撃")]
        public GameObject landingVfxPrefab;
        [Min(0.1f)] public float landingVfxScale = 1.5f;
        [Min(0.1f)] public float landingVfxLifetimeSeconds = 3f;
        public AudioClip landingSfx;
        [Range(0f, 1f)] public float landingSfxVolume = 0.95f;

        [Header("登場演出：着地のヒットストップ")]
        [Tooltip("接地の瞬間だけ時間をほぼ止めて、衝撃の重さを出す。\n\n" +
                 "揺れとエフェクトは『何かが起きた』を伝えるが、重さは伝えない。\n" +
                 "重さは、当たった瞬間に時間が持っていかれる感覚で作る。")]
        public bool hitStopOnLanding = true;

        [Tooltip("止める長さ（秒・timeScale 非依存）。0.1 を超えると『固まった』に見える。")]
        [Min(0f)] public float landingHitStopSeconds = 0.09f;

        [Tooltip("止めている間の時間の流れ。0 で完全停止だが、少し流したほうが自然。")]
        [Range(0f, 0.5f)] public float landingHitStopTimeScale = 0.04f;

        [Header("登場演出：着地のカメラシェイク")]
        public bool shakeCameraOnLanding = true;
        [Tooltip("揺れ幅（メートル）。大きすぎると酔うので 0.2 前後が目安。")]
        [Min(0f)] public float landingShakeAmplitude = 0.22f;
        [Tooltip("揺れが収まるまでの秒数。")]
        [Min(0.05f)] public float landingShakeSeconds = 0.55f;
        [Tooltip("揺れの細かさ。大きいほど細かく震える。")]
        [Min(1f)] public float landingShakeFrequency = 24f;
        [Tooltip("首振りの角度。0 で平行移動だけの揺れになる。")]
        [Min(0f)] public float landingShakeRotationDegrees = 1.2f;

        [Header("登場演出：咆哮")]
        [Tooltip("ボスの Animator に打つトリガー名。空なら何も打たない。")]
        public string introTriggerName = "IntroRoar";

        [Tooltip("咆哮の Animator ステート名。段取り演出が『咆哮が何秒あるか』を実測するのに使う。\n" +
                 "カメラの寄り／引きの尺をこの長さに合わせるので、ここが違うと\n" +
                 "吼え終わった棒立ちのボスをカメラが延々と撮り続ける。\n" +
                 "空にすると実測をやめ、プロファイルの固定秒数を使う。")]
        public string introRoarStateName = "Roar";
        [Tooltip("ボス出現からトリガーを打つまでの待ち。カメラが寄り始める頃に合わせる。")]
        [Min(0f)] public float introTriggerDelaySeconds = 0.6f;
        public AudioClip roarSfx;
        [Range(0f, 1f)] public float roarSfxVolume = 0.9f;
        [Tooltip("(未使用) 咆哮はカットシーン中なので距離減衰なしで鳴らす。")]
        public Vector3 roarSfxWorldOffset = new Vector3(0f, 2f, 0f);

        [Tooltip("Animator トリガーを打ってから、ボスが<b>実際に口を開ける</b>までの秒数。\n\n" +
                 "音響リグ（IBossIntroAudio）を持つボスは、叫び声がこの瞬間に重なるよう\n" +
                 "前振りの開始時刻を逆算する。ここがズレると、吼える絵と声が別々に来る。\n\n" +
                 "測り方はアニメの頭のピッチ。Majak の boss_roar は 0.4秒で立ち上がり始め、\n" +
                 "1.00秒で頭を最も反らし（＝吼えている）、1.3秒から戻り始める。\n\n" +
                 "ここに置くのは<b>クリップの再生開始</b>であって、聞こえるピークではない。\n" +
                 "Majak の咆哮クリップは頭に約0.5秒の立ち上がりを持ち、ピッチ0.75で鳴らすと\n" +
                 "実尺 0.67秒に伸びる。0.95 だと最大になるのが 1.62秒で、頭を反らし終えた\n" +
                 "あとに声が来て「遅い」と感じる。0.70 にして、反らす動きに声を重ねている。\n\n" +
                 "0 にすると roarDistortionDelaySeconds で代用する。")]
        [Min(0f)] public float roarVoicePeakSeconds = 0.7f;

        [Header("登場演出：咆哮のエフェクト")]
        [Tooltip("咆哮のピークで足元に出す VFX。画面が歪んで揺れても、部屋の空気が動いていないと\n" +
                 "「音量が上がっただけ」に見える。砂埃と衝撃波で、声が空間を押した事実を残す。")]
        public GameObject roarVfxPrefab;
        [Min(0.01f)] public float roarVfxScale = 1f;
        [Min(0.1f)] public float roarVfxLifetimeSeconds = 4f;
        [Tooltip("Animator トリガーを打ってから VFX が出るまでの待ち（秒）。\n" +
                 "画面の歪み（roarDistortionDelaySeconds）と揃えるのが基本。")]
        [Min(0f)] public float roarVfxDelaySeconds = 1.55f;
        [Tooltip("VFX を出す高さ（足元から m）。0 で足元。口元から吹き出させたいなら身長の 0.8 倍あたり。\n\n" +
                 "咆哮の瞬間、カメラは顔に寄って見上げているので、<b>足元は画面に入っていない</b>。\n" +
                 "0 のままだと閃光（0.2秒）とリング（0.6秒）は誰にも見られずに消え、\n" +
                 "引きに移ったころに砂埃の尾だけが残る。着地の VFX が効いて見えるのは\n" +
                 "あちらが足元のカットで足元に出るからで、同じ値をここに使い回すと外す。")]
        public float roarVfxHeightOffset;

        [Header("登場演出：咆哮の画面歪み")]
        [Tooltip("咆哮に合わせて画面全体を歪ませる（BossRoarDistortion が必要）。")]
        public bool roarScreenDistortion = true;
        [Tooltip("Animator トリガーを打ってから歪みが走るまでの待ち。実際に声を上げる瞬間に合わせる。")]
        [Min(0f)] public float roarDistortionDelaySeconds = 0.9f;
        [Tooltip("歪みの強さ倍率。小型個体は下げる。")]
        [Range(0f, 2f)] public float roarDistortionScale = 1f;

        [Header("登場演出：咆哮のカメラ揺れ")]
        [Tooltip("咆哮のピークでカメラを揺らす。着地の揺れとは別に持つ。\n" +
                 "着地だけ揺れて咆哮が揺れないと、声を上げても部屋が反応していないように見える。")]
        public bool shakeCameraOnRoar = true;
        [Tooltip("Animator トリガーを打ってから揺れ始めるまでの待ち。歪みと同じ瞬間に合わせるのが基本。")]
        [Min(0f)] public float roarShakeDelaySeconds = 1.55f;
        [Tooltip("揺れ幅（メートル）。咆哮は着地ほど瞬発的ではないので、着地より小さめで長めにする。")]
        [Min(0f)] public float roarShakeAmplitude = 0.14f;
        [Tooltip("揺れが収まるまでの秒数。")]
        [Min(0.05f)] public float roarShakeSeconds = 1.1f;
        [Tooltip("揺れの細かさ。大きいほど細かく震える。")]
        [Min(1f)] public float roarShakeFrequency = 17f;
        [Tooltip("揺れに混ぜる回転量（度）。")]
        [Min(0f)] public float roarShakeRotationDegrees = 0.8f;

        [Header("登場演出：咆哮のヒットストップ")]
        [Tooltip("声が最大になる瞬間だけ時間をほぼ止めて、咆哮に重さを出す。\n\n" +
                 "着地と同じ理屈。揺れ・歪み・エフェクトは『何かが起きた』を伝えるが、\n" +
                 "重さは伝えない。重さは時間が持っていかれる感覚でしか作れない。\n\n" +
                 "ただし着地の衝撃と違って咆哮は音が続くので、止めすぎると\n" +
                 "『再生が引っかかった』ように見える。着地より短く浅くする。")]
        public bool hitStopOnRoar = true;

        [Tooltip("Animator トリガーを打ってから止めるまでの待ち（秒）。\n" +
                 "揺れ（roarShakeDelaySeconds）と同じ瞬間に置くのが基本。\n" +
                 "ここだけ早いと、まだ声が小さいうちに画面が固まって理由が読めなくなる。")]
        [Min(0f)] public float roarHitStopDelaySeconds = 1.3f;

        [Tooltip("止める長さ（秒・timeScale 非依存）。着地の 0.09 より短く。")]
        [Min(0f)] public float roarHitStopSeconds = 0.06f;

        [Tooltip("止めている間の時間の流れ。着地（0.04）より少し流して、完全停止を避ける。")]
        [Range(0f, 0.5f)] public float roarHitStopTimeScale = 0.08f;

        [Header("登場演出：肩越し構図")]
        [Tooltip("引きの絵を主人公の肩越しにする。スケール比較の基準が画面に入るぶん、ボスが大きく見える。")]
        public bool overShoulderWideShot = true;
        [Tooltip("主人公の後ろへ何 m 引くか。小さいほど主人公が大きく写り、ボスとの対比が強くなる。")]
        [Min(0.5f)] public float shoulderBackDistance = 8f;
        [Tooltip("横のずらし幅。正で主人公が画面左に寄る（カメラが右肩側に立つ）。0 だと主人公がボスを隠す。")]
        public float shoulderSideOffset = 2.6f;
        [Tooltip("カメラの高さ（主人公の足元から）。低いほど見上げる絵になり、主人公は下に切れる。")]
        [Min(0.2f)] public float shoulderHeight = 2.2f;

        [Header("演出の安全弁")]
        [Tooltip("演出がこの秒数を超えたら打ち切って戦闘へ移る。")]
        [Min(1f)] public float introTimeoutSeconds = 20f;

        [Header("撃破後")]
        [Tooltip("撃破からアセンドゲートが出るまでの待ち。ボスの消滅演出の尺に合わせる。")]
        [Min(0f)] public float ascendGateDelaySeconds = 2.5f;

        public bool IsEligibleAtDepth(int depth) =>
            depth >= minAppearanceDepth
            && (maxAppearanceDepth < 0 || depth <= maxAppearanceDepth);

        public bool HasIntroTrigger => !string.IsNullOrEmpty(introTriggerName);

        public bool HasDropTrigger => !string.IsNullOrEmpty(dropTriggerName);

        public bool WantsDropEntrance => useDropEntrance && dropHeight > 0.01f;

        void OnValidate()
        {
            if (string.IsNullOrWhiteSpace(bossId))
                bossId = name;
        }
    }
}
