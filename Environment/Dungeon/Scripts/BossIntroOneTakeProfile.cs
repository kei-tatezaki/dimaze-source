using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボス登場演出の「ワンカット版」（2026-10-17）。カメラを 1 台も切り替えず、1 本の道筋で撮る。
    ///
    /// <para>
    /// 流れ: 入室・封鎖（肩越し）→ 引き上がって部屋の全景 → 頭上に傾いたゲートが開く →
    /// 赤い目 → 落下を追って下を向く → 着地（止め・揺れ・ズームの押し込み）→
    /// 主人公の後ろの低い位置から望遠で見上げる（重く立ち上がる）→ 主人公が構える →
    /// 咆哮の瞬間に顔まで一気に寄る → 名前の帯 → 操作カメラへ回り込んで戻す。
    /// </para>
    ///
    /// <para>
    /// <see cref="BossEncounterDefinition.introOneTake"/> に刺したときだけ使われる。外せば従来の段取り演出に戻る。
    /// 設計: claude/cinematics_plan_1017.md
    /// </para>
    /// </summary>
    [CreateAssetMenu(menuName = "DIMAZE/Boss/Intro One-Take Profile", fileName = "BossIntroOneTake")]
    public sealed class BossIntroOneTakeProfile : ScriptableObject
    {
        [Header("全体")]
        [Tooltip("始まった時点で部屋の松明を全部点けておく（全景を見せるため）。")]
        public bool litTorchesAtStart = true;
        [Tooltip("入室で BGM を消す秒数。静寂が「嫌な予感」を作る。")]
        [Min(0f)] public float bgmFadeOutSeconds = 1.2f;
        [Tooltip("着地で BGM を戻す秒数。")]
        [Min(0f)] public float bgmFadeInSeconds = 0.6f;

        [Tooltip("封鎖と同時に松明を一斉に消し、全景へ引いていく間に一本ずつ灯す。")]
        public bool extinguishOnSeal = true;

        [Header("緊張の音（入室〜着地）")]
        public AudioClip heartbeatLoop;
        public AudioClip droneLoop;
        [Range(0f, 1f)] public float heartbeatVolume = 0.5f;
        [Range(0f, 1f)] public float droneVolume = 0.4f;
        [Tooltip("ゲートが開いたあとの心音の速さ（ピッチ）。")]
        [Range(0.5f, 2f)] public float heartbeatGatePitch = 1.22f;
        [Tooltip("ゲートの奥から聞こえる獣の息。")]
        public AudioClip gateBreathSfx;

        [Header("① 入室・封鎖（低い肩越し）")]
        [Min(0f)] public float settleSeconds = 1.0f;
        public float shoulderBack = 2.3f;
        public float shoulderSide = 0.95f;
        public float shoulderHeight = 1.5f;
        [Range(20f, 80f)] public float shoulderFov = 50f;

        [Header("② 全景（後ろへ下がりながら上がる）")]
        [Min(0.1f)] public float craneSeconds = 2.6f;
        public float craneBack = 4.5f;
        public float craneSide = 2.6f;
        public float craneHeight = 3.4f;
        [Range(20f, 80f)] public float craneFov = 58f;
        [Min(0f)] public float wideHoldSeconds = 0.5f;

        [Header("③ 頭上のゲート")]
        [Tooltip("着地点からゲートの中心までの高さ（m）。")]
        public float gateHeight = 7.4f;
        [Tooltip("ゲートの面をカメラの方へ傾ける角度。真横（0°）だとカメラから線にしか見えない。")]
        [Range(0f, 70f)] public float gateTiltTowardCamera = 38f;
        [Min(0.1f)] public float gateScale = 1.8f;
        [Min(0.05f)] public float gateOpenSeconds = 1.0f;
        [Min(0.1f)] public float tiltUpSeconds = 1.5f;
        [Range(20f, 80f)] public float gateFov = 52f;
        [Min(0f)] public float gateHoldSeconds = 0.9f;
        public float rumbleStartAmplitude = 0.01f;
        public float rumbleEndAmplitude = 0.08f;
        public AudioClip gateOpenSfx;
        public AudioClip gateGrowlSfx;
        [Range(0f, 1f)] public float gateSfxVolume = 0.85f;
        public Color eyeLightColor = new Color(1f, 0.12f, 0.06f);
        [Min(0f)] public float eyeLightIntensity = 60f;
        [Min(0f)] public float eyeLightRange = 9f;

        [Header("④ 落下・着地")]
        [Min(0.05f)] public float dropSeconds = 0.6f;
        [Tooltip("落下を追いながら寄せる画角（望遠）。着地を大きく見せる。")]
        [Range(10f, 80f)] public float landFov = 32f;
        [Range(1f, 4f)] public float dropPower = 2.2f;
        [Min(0f)] public float landHitStopSeconds = 0.13f;
        [Range(0f, 1f)] public float landHitStopTimeScale = 0.02f;
        [Tooltip("着地の瞬間に画角を狭めて押し込む量（度）。")]
        public float impactFovPunch = 7f;
        [Min(0f)] public float impactHoldSeconds = 0.7f;
        [Min(0f)] public float gateCloseDelay = 0.25f;
        [Min(0.05f)] public float gateCloseSeconds = 0.8f;

        [Header("⑤ 立ち上がり（主人公の後ろの低い位置から望遠で見上げる）")]
        [Min(0.1f)] public float riseSeconds = 2.2f;
        [Tooltip("着地姿勢から立ち上がるあいだの Animator の速さ。遅いほど重く見える。")]
        [Range(0.1f, 1f)] public float riseAnimatorSpeed = 0.35f;
        public float lowBack = 2.8f;
        public float lowSide = 0.85f;
        public float lowHeight = 0.6f;
        [Range(10f, 80f)] public float lowFov = 30f;

        [Header("⑥ 主人公の構え")]
        [Min(0.1f)] public float braceSeconds = 1.0f;
        public float braceBack = 3.0f;
        public float braceSide = 1.7f;
        public float braceHeight = 1.45f;
        [Range(10f, 80f)] public float braceFov = 40f;
        public AudioClip braceClothSfx;
        public AudioClip braceWeaponSfx;
        public AudioClip braceBreathSfx;
        [Range(0f, 1f)] public float braceVolume = 0.8f;

        [Header("⑦ 咆哮（顔まで一気に寄る）")]
        [Tooltip("咆哮のトリガーから、寄り始めるまで。胸を引いて溜めるあいだ。")]
        [Min(0f)] public float roarDollyDelay = 1.0f;
        [Min(0.05f)] public float roarDollySeconds = 0.3f;
        public float faceDistance = 7.5f;
        [Range(10f, 80f)] public float faceFov = 38f;
        [Min(0f)] public float roarHoldSeconds = 2.0f;
        [Tooltip("顔へ寄っている間の、頭の炎の光（FlameLight）の上限。顔が白く飛ばないように。")]
        [Min(0f)] public float faceFlameLightMax = 10f;

        [Header("名前の帯")]
        public bool showNamePlate = true;
        public string epithetJa = "炎髪の門番";
        public string nameJa = "マジャーク";
        public string epithetEn = "The Flame-Haired Warden";
        public string nameEn = "MAJAK";
        [Min(0f)] public float namePlateDelay = 1.45f;
        [Min(0.1f)] public float namePlateSeconds = 2.6f;

        [Header("⑧ 戻し")]
        [Tooltip("操作カメラへ戻す秒数。負なら CinematicCameraDirector の既定。")]
        public float returnBlendSeconds = 1.4f;

        [Header("カメラの追従")]
        [Tooltip("目標の姿勢へ追いつく速さ（秒）。大きいほど重い（ゆったり）カメラ。")]
        [Min(0.01f)] public float followSmooth = 0.32f;
        [Min(0.01f)] public float fastFollowSmooth = 0.07f;
        [Min(0f)] public float wallMargin = 0.6f;

        [Header("体の作り込み（アニメの上に足す）")]
        public bool bodyAccents = true;
        [Tooltip("強さの倍率。0 で無効。")]
        [Range(0f, 2f)] public float bodyAccentScale = 1f;

        // =====================================================================
        [Header("v2（2026-10-17 午後）: OFF で午前の版に戻る")]
        [Tooltip("下の追加演出をまとめて使う。OFF にすると、午前の版（v5 動画）と同じ流れに戻る。")]
        public bool v2 = true;

        [Header("v2 A: ゲートの面で体を切る")]
        [Tooltip("落下の始めに、体をゲートの面で切って「面を抜けた所から」見せる。")]
        public bool v2CutAtGatePlane = true;
        [Tooltip("落下を始める位置（足元）の、ゲート中心からの高さ（身長の何倍）。面の奥に体が全部隠れる高さにする。")]
        public float v2DropStartAboveGate = 0.75f;

        [Header("v2 B: 闇の中の赤い目")]
        public bool v2Eyes = true;
        public Material v2EyeMaterial;
        [ColorUsage(false, true)] public Color v2EyeColor = new Color(6f, 0.35f, 0.15f);
        [Tooltip("目の幅（m）と、左右の間隔（m）。")]
        public float v2EyeWidth = 0.95f;
        public float v2EyeSpacing = 1.5f;
        [Tooltip("細く開く → まばたき → 見開いて睨む、の合計秒数。")]
        [Min(0.5f)] public float v2EyeSeconds = 2.0f;
        public AudioClip v2EyeGrowlSfx;
        [Tooltip("睨んだあとに Bark（叫び声）を鳴らす。出てくる前に叫ぶのは不自然なので既定は OFF（2026-10-17 本人）。")]
        public bool v2GateBark = false;
        [Tooltip("睨んだ瞬間、心音を止める「間」（秒）。")]
        [Min(0f)] public float v2GlareSilence = 0.55f;

        [Header("v2 C2: 溜め（刃が縁に掛かる → 石と砂が落ちる → 静寂）")]
        public bool v2Grip = true;
        [Min(0f)] public float v2GripSeconds = 1.1f;
        [Tooltip("刃を掛ける縁の位置（ゲートの円周上の角度）と、半径の倍率（見た目の渦の縁に合わせる）。")]
        public float v2GripAngleA = 58f;
        public float v2GripAngleB = 122f;
        [Range(0.2f, 1.2f)] public float v2GripRimFactor = 0.5f;
        public AudioClip v2GripSfx;
        public AudioClip v2DebrisSfx;
        public Material v2RockMaterial;
        [Tooltip("落下の直前の完全な無音（秒）。")]
        [Min(0f)] public float v2PreDropSilence = 0.4f;

        [Header("v2 C3: 落下と着地")]
        public bool v2FallStreaks = true;
        public Material v2StreakMaterial;
        public AudioClip v2FallWhooshSfx;
        [Tooltip("着地の直前に時間を遅くする。床からの高さ（身長の何倍）で始まる。")]
        public bool v2PreLandSlowMo = true;
        public float v2SlowMoAtHeight = 0.55f;
        [Min(0f)] public float v2SlowMoSeconds = 0.22f;
        [Range(0.05f, 1f)] public float v2SlowMoScale = 0.18f;
        public AudioClip v2SuckInSfx;
        public bool v2GroundCrack = true;
        public Material v2CrackMaterial;
        public Material v2CrackGlowMaterial;
        public float v2CrackSize = 11f;
        public bool v2ShockRing = true;
        public Material v2RingMaterial;
        public float v2RingRadius = 15f;
        public bool v2FlyingRocks = true;
        [Min(0)] public int v2RockCount = 18;
        public bool v2TorchGustOnLand = true;
        [Tooltip("着地で画面を歪ませる（色収差・歪み・白飛び）。咆哮のほうは v2RoarPressure。")]
        public bool v2LandScreenPulse = false;
        [Tooltip("着地と咆哮のあとにも石と砂が降る音を鳴らす（溜めの音は別）。")]
        public bool v2DebrisSfxAfterGrip = false;
        [Range(0f, 1f)] public float v2TorchGustDim = 0.12f;

        [Header("v2 C4: 咆哮の圧")]
        public bool v2RoarPressure = true;
        [Tooltip("咆哮のトリガーから、声の山（画面が歪む瞬間）まで。")]
        public float v2RoarPeakDelay = 1.3f;
        [Range(0f, 1f)] public float v2ChromaticPeak = 1f;
        [Range(-1f, 1f)] public float v2LensDistortionPeak = -0.45f;
        public float v2WhiteFlashExposure = 1.6f;
        public Material v2SandMaterial;
        public bool v2PlayerShield = true;
        [Tooltip("咆哮で天井から砂を降らせる。")]
        public bool v2CeilingSand = false;

        [Header("v2 C5: 光と色")]
        public bool v2LightColor = true;
        public Color v2GateRedTint = new Color(1f, 0.25f, 0.18f);
        [Range(0f, 1f)] public float v2GateRedAmount = 0.7f;
        public Color v2BossFireColor = new Color(1f, 0.55f, 0.25f);
        public float v2BossFireIntensity = 22f;
        public float v2BossFireRange = 22f;

        [Header("v2 C6〜8: 間・刃の火花・ボス曲の一打")]
        [Tooltip("咆哮の直前の無音（秒）。")]
        [Min(0f)] public float v2PreRoarSilence = 0.4f;
        public bool v2BladeSparks = true;
        public Material v2SparkMaterial;
        public AudioClip v2BladeClashSfx;
        [Tooltip("着地に合わせて鳴らす強い一打。BGM は咆哮の山で入れる。")]
        public AudioClip v2BossHitSfx;
        public bool v2BgmOnRoar = true;

        [Header("v2 D: 音")]
        [Tooltip("着地の音を 1 本にまとめたもの（一撃・胴・短い超低音・地鳴り・瓦礫・暗い残響の尾。約 4.8 秒）。2026-10-17 15:10。")]
        public AudioClip v2LandHeavySfx;
        [Range(0f, 1.5f)] public float v2LandHeavyVolume = 1f;
        public AudioClip v2LandBoomSfx;
        public AudioClip v2RockCrushSfx;
        public AudioClip v2GateHumLoop;
        [Range(0f, 1f)] public float v2GateHumVolume = 0.7f;
        public AudioClip v2RoarSubSfx;
        public AudioClip v2TinnitusSfx;
        [Range(0f, 1f)] public float v2TinnitusVolume = 0.25f;
        [Tooltip("演出のあいだ、部屋に残響を付ける。")]
        public bool v2Reverb = true;
        public AudioReverbPreset v2ReverbPreset = AudioReverbPreset.Cave;
        [Range(0f, 1.5f)] public float v2ImpactVolume = 1f;
        [Tooltip("ほかの音を絞る量（衝撃の直前）。")]
        [Range(0f, 1f)] public float v2DuckLevel = 0.08f;
        [Tooltip("鼓動と持続音の音量の倍率。")]
        [Range(0.5f, 2f)] public float v2TensionLoopBoost = 1.5f;

        // =====================================================================
        [Header("v3 アニメ（2026-10-17 15:45）: 重さと生きている感じ。OFF で v2 の動きに戻る")]
        [Tooltip("落下の重力・落下中の体・立ち上がりの緩急・呼吸と視線と腕の遅れ、をまとめて使う。")]
        public bool v3Anim = true;
        [Tooltip("落下の重力（m/s²）。9.8 が本物。大きい体は本物の重力で落とすと重く見える。")]
        public float v3FallGravity = 9.8f;
        [Tooltip("落下にかける時間の下限と上限（秒）。")]
        public float v3FallMinSeconds = 0.9f;
        public float v3FallMaxSeconds = 1.8f;
        [Tooltip("着地から立ち上がるまでの Animator の速さ（横: 立ち上がりの時間 0〜1、縦: 速さ）。一律に遅くするとスローに見えるので、溜め → 押し上げ → 収まりの緩急を付ける。")]
        public AnimationCurve v3RiseSpeed = new AnimationCurve(
            new Keyframe(0f, 0.12f), new Keyframe(0.3f, 0.12f), new Keyframe(0.42f, 0.35f),
            new Keyframe(0.55f, 1.0f), new Keyframe(0.72f, 0.9f), new Keyframe(0.85f, 0.35f), new Keyframe(1f, 0.6f));
        [Tooltip("呼吸・体重移動・主人公を目で追う首・腕の遅れ（BossIdleLife）を、着地のあと戦闘中もずっと付ける。")]
        public bool v3IdleLife = true;

        // =====================================================================
        [Header("v4（2026-10-17 16:40）: 落下〜咆哮を 1 本のアニメで流す。OFF で v3 の段ごとの切り替えに戻る")]
        [Tooltip("Blender で作った 1 本の登場アニメ（Boss@Intro.fbx の majak_intro）を、落下の瞬間から咆哮の終わりまで切り替えずに流す。")]
        public bool v4SingleClip = true;
        [Tooltip("Animator のステート名。")]
        public string v4StateName = "Intro";
        [Tooltip("クリップの中で着地するコマ（30fps）。落下の時間をこれに合わせる。")]
        public int v4LandFrame = 45;
        [Tooltip("クリップの中で咆哮が始まるコマ（30fps）。咆哮の音と画面の合図をここに合わせる。")]
        public int v4RoarFrame = 170;

        [Header("v4 咆哮のエフェクト（調べた結果で作り直し）: OFF で古いリングと画面の歪みに戻る")]
        public bool v4RoarFx = true;
        [Tooltip("縁だけが歪む球の衝撃波（DIMAZE/BossIntroShockwave）。")]
        public Material v4ShockwaveMaterial;
        [Range(0f, 0.4f)] public float v4ShockStrength = 0.05f;
        [Tooltip("火の粉（吸気と吹き流し）。")]
        public Material v4EmberMaterial;
        [Tooltip("地面を低く這う土埃。")]
        public Material v4DustMaterial;
        public float v4MouthLightIntensity = 30f;

        [Header("v5（2026-10-17 17:00）: 咆哮の動きを付け直したクリップ（Intro2）に合わせた強いエフェクト。OFF で v4 のエフェクトのまま")]
        [Tooltip("口から前へ噴き出す火の粉と熱の光、大きい吸気、明るく立ち上がる土埃。v4StateName を Intro に、v4RoarFrame を 170 に戻すと v4 のアニメに戻る。")]
        public bool v5RoarFx = true;
        [Tooltip("口から噴き出す火の粉の数。")]
        public int v5BurstCount = 520;
        [Tooltip("v4 の 1 本アニメのとき、咆哮の声を何秒早く合図するか。叫びの音の頭に 0.8 秒ほどの立ち上がりがあり、声の山が口の開きより遅れていた（録音で測った値）。0 で前の合わせ方。")]
        public float v5RoarAudioAdvance = 0.8f;
        [Tooltip("v4 の 1 本アニメのとき、顔への寄りを咆哮の山（声の頭・口が開き切る瞬間）に合わせる。溜めの間はわずかに寄り続け、山で一気に寄る。OFF で前の『合図から roarDollyDelay 秒後』に戻る。")]
        public bool v5DollyOnPeak = true;
        [Tooltip("溜めの間に寄る割合（0〜1）。山までの残りの距離のうち、これだけ先に寄っておく。")]
        [Range(0f, 0.5f)] public float v5DollyCreep = 0.12f;
        [Tooltip("山より何秒早く寄り始めるか。寄りの動きの一番速い所が声の頭に重なるように少しだけ先に出す。")]
        [Range(0f, 0.3f)] public float v5DollyLead = 0.06f;
        [Tooltip("ゲートから出てくるとき、カメラはゲートを映した位置のまま、体がゲートを抜けて見え始めてから追い始める。OFF で前の『落下の頭で、まだゲートの奥にいるボスへ一気に見上げる』動き（本人 17:04『急に上がるのでバグかと思う』）。")]
        public bool v5GateFollowFix = true;
        [Tooltip("見る先をゲートからボスへ移すのにかける秒。")]
        [Min(0.05f)] public float v5GateHandoffSeconds = 0.45f;
        [Tooltip("落下の瞬間に、ゲートの赤い目と縁に掛けた刃をその場で消さない。目は落ちていく頭について闇の中を下がり、顔がゲートを抜けた所で消える。刃は縁から外れて奥へ引き込まれる。OFF で前の『落下の瞬間に消える』（本人 17:22）。")]
        public bool v5GateContinuity = true;

        [Header("デバッグ")]
        public bool log = true;
    }
}
