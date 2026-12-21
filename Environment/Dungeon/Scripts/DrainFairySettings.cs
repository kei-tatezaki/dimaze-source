using UnityEngine;

/// <summary>
/// 回復の妖精（<see cref="DungeonGen.DrainFairy"/>）の見た目と回復の演出（2026-10-17）。
/// Resources/DrainFairy/DrainFairySettings に 1 つ置く。無くても妖精は出る（光の粒と回復の光が出ないだけ）。
/// 回復の光・音は回復薬（Effect_HealPotion）と同じものを使う ―― 「回復した」が同じ絵で読めるように。
/// </summary>
[CreateAssetMenu(fileName = "DrainFairySettings", menuName = "DIMAZE/Drain Fairy Settings")]
public sealed class DrainFairySettings : ScriptableObject
{
    public const string ResourcePath = "DrainFairy/DrainFairySettings";

    [Header("見た目")]
    [Tooltip("光の粒（後光と渦を巻く尾）に使う、ふわっとした丸い粒の材質。")]
    public Material glowMaterial;

    [Header("回復（回復薬と同じ光と音）")]
    public GameObject healVfxPrefab;
    public HealPresentation.VfxAnchor healVfxAnchor = HealPresentation.VfxAnchor.Feet;
    public Vector3 healVfxLocalOffset = Vector3.zero;
    [Min(0f)] public float healVfxLifetime = 3f;
    public HealBodyGlow.Settings bodyGlow = HealBodyGlow.Settings.Large;
    public AudioClip healSfx;
    [Range(0f, 2f)] public float healSfxVolume = 0.8f;

    [Header("魔力（青い妖精）")]
    [Tooltip("青い妖精を吸ったときの光。回復の光（赤）の水色版。")]
    public GameObject manaVfxPrefab;
    public HealBodyGlow.Settings manaBodyGlow = HealBodyGlow.Settings.Large;
    [Tooltip("青い妖精を V で吸ったときに戻る魔力（上限に対する割合）。2026-10-18: 0.5 → 0.1（最初からあふれる寸前になるため、本人「10 ぐらい」）")]
    [Range(0f, 1f)] public float manaFairyFraction = 0.1f;

    [Header("妖精の音（柔らかく）")]
    [Tooltip("漂っている間、近くでだけ聞こえる小さな鈴のきらめき（ループ）。")]
    public AudioClip hoverLoop;
    [Range(0f, 1f)] public float hoverLoopVolume = 0.16f;
    [Tooltip("この距離より遠いと聞こえない。")]
    [Min(1f)] public float hoverLoopMaxDistance = 6f;
    [Tooltip("渦に引っ張られて抵抗する「キュッ」。")]
    public AudioClip tugClip;
    [Range(0f, 1f)] public float tugVolume = 0.35f;
    [Tooltip("振り切って逃げる、ひゅっ。")]
    public AudioClip fleeClip;
    [Range(0f, 1f)] public float fleeVolume = 0.35f;
    [Tooltip("吸い込まれた瞬間の「ポン」（赤＝体力）。少し温かい音。")]
    public AudioClip popHealthClip;
    [Tooltip("吸い込まれた瞬間の「ポン」（青＝魔力）。澄んだ音。")]
    public AudioClip popManaClip;
    [Range(0f, 1f)] public float popVolume = 0.45f;

    [Header("取得演出（2026-10-17 v2）")]
    [Tooltip("ON: ワンカットのカメラ・剣を収める・絡み付く音と渦の音・名前の表示・低体力の赤い縁取りを止める。\nOFF: 前の 4 カットの版に戻る。")]
    public bool ritualV2 = true;
    [Tooltip("黒い筋が腕に絡み付くときの音。")]
    public AudioClip ritualCoilClip;
    [Range(0f, 2f)] public float ritualCoilVolume = 0.8f;
    [Tooltip("取得したあと、拳と名前を見せて止める秒数。")]
    [Min(0f)] public float ritualNameHoldSeconds = 1.6f;
    [Tooltip("取得演出が終わってから、鍵持ちを映す演出までに操作させる秒数（3 連続の演出にしない）。0 で前と同じくすぐ映す。")]
    [Min(0f)] public float keyShotGapAfterRitual = 3.5f;

    [Header("取得演出（2026-10-18 v3）")]
    [Tooltip("ON: 主人公の手付けのクリップ・カメラ A→B の 1 回だけ・真球の球・中央の名前と使い方。\nOFF: v2（上の設定）に戻る。")]
    public bool ritualV3 = true;
    [Tooltip("v3 で主人公に流すクリップ（hero_drainRitual。DIMAZE > Animation > Build Drain Ritual Clip で作る）。")]
    public AnimationClip ritualPlayerClip;
    [Tooltip("v3: 体を覆う墨の煙の材質（アルファ合成の柔らかい粒）。空なら煙は出ない。")]
    public Material ritualSmokeMaterial;
    [Tooltip("v3: 飛びつかれた瞬間に全身を覆う（触手と煙）→ 左腕へ集まる。OFF で腕だけに絡み付く。")]
    public bool ritualEngulf = true;

    /// <summary>v3 の効果音。演出の時刻（秒）を越えたら、距離で小さくならない 2D で鳴らす（2026-10-18 本人「音が小さいしクオリティが低い」）。</summary>
    [System.Serializable]
    public struct RitualCue
    {
        public AudioClip clip;
        [Tooltip("演出の時刻（秒）。DrainRitualTimes と同じ時計。")]
        public float time;
        [Range(0f, 2f)] public float volume;
    }

    [Tooltip("v3 の効果音の並び。空にすると前の音だけになる。")]
    public RitualCue[] ritualCues;
    [Tooltip("v3: 飛びかかられる所のスロー、捕まった瞬間の止め、拍ごとのカメラの押し込み（躍動感）。OFF で一定の速さ・止まったカメラ。")]
    public bool ritualDynamics = true;
    [Tooltip("v3: 拍ごとのカメラの振り付け（触れて寄る・ビクッで引く・もがく間に回る・吸う間に肩の後ろで弧を描く・拳で下から見上げる）。OFF で前のカメラ。")]
    public bool ritualCamChoreo = true;
    [Tooltip("v3: 吸う間、左腕を次に吸う妖精へ振り向け、渦がその妖精に届いた瞬間に吸い込む。吸うたびに腕と胸が引っぱられる。OFF で腕はクリップのまま・時間で吸う。")]
    public bool ritualAimArm = true;
    [Tooltip("v3: カメラをカット割りにする（引き → 手のアップ → 顔のアップ → 引きのアクション → 肩越しの横 → 斜め前 → 腕のアップ → 下からの見上げ）。OFF で 1 本の長い回り込み。")]
    public bool ritualCamCuts = true;
    [Tooltip("v9: カット割りのとき、最後は操作カメラへスッと切り替える（剣もその瞬間に戻す）。OFF で前のまま、見上げのカメラから回り込んで戻る（途中で剣が見える）。")]
    public bool ritualCutBackToGameplay = true;
    [Tooltip("v9: 技を覚える（技の枠が出る・使えるようになる・次の目標へ進む）のは、取得演出が終わって操作カメラに戻ってから。OFF で前のまま、演出の途中（取得の瞬間）に覚える。")]
    public bool ritualAcquireAfterCinematic = true;
    [Tooltip("v3: 吸う間、右手で左の前腕をつかんで必死に引き戻そうとする（体を反らせ、右腕は力んで震える。吸い込むたびに引きずられる）。OFF で右腕はクリップのまま。")]
    public bool ritualBraceArm = true;
    [Tooltip("v3: 触れた（F）瞬間に、主人公を渦に対して毎回同じ位置・向きへ移す（どこから触れても妖精・カメラとの位置関係が同じになる）。OFF でその場から歩いて近づく。")]
    public bool ritualFixedStart = true;
    [Tooltip("v3: 始まる前に渦の前まで歩く（v8 まで）。Blender のアニメ（v9）は近づく歩きを中に持っているので OFF")]
    public bool ritualWalkToOrb = false;
    [Tooltip("ドレインホールと妖精を、主人公が起き上がる前から部屋に置いておく（2026-10-18 本人「後から出てくるのは違和感」）。OFF で起き上がった後に空間が裂けて生まれる（前の動き）")]
    public bool orbPresentFromStart = true;
    [Tooltip("置いてある渦を、最初から取得演出と同じ見た目（紫の球・床の輪なし）にする（2026-10-18 本人「演出が始まった瞬間に見た目が変わるのが違和感」）。OFF で最初は白っぽい青、F で紫に変わる（前の動き）")]
    public bool orbRitualLookFromStart = true;
    [Tooltip("上の見た目の縁の色。プレイヤーのドレインホール（Player の PlayerDrainHoleSkill の vortexRimColor）と同じ色にしておく")]
    public Color orbRitualRimColor = new Color(0.62f, 0.26f, 1f, 1f);
    [Tooltip("腕を確かめる間に、太い触手が薄れながら、いつもの細い触手が手から胸へ巻き上がっていく秒数（取得の瞬間から）。0 で前のまま、取得の瞬間に入れ替わる")]
    [Min(0f)] public float ritualCoilSettleSeconds = 1.4f;
    [Tooltip("固定の立ち位置: 渦から見た向き（渦の部屋の向き基準。y は無視）と距離 m。2026-10-18 の撮影で使っていた位置")]
    public Vector3 ritualStartDir = new Vector3(-0.107f, 0f, -0.994f);
    public float ritualStartDist = 1.4f;

    static DrainFairySettings s_cached;
    static bool s_loaded;

    public static DrainFairySettings Load()
    {
        if (!s_loaded)
        {
            s_cached = Resources.Load<DrainFairySettings>(ResourcePath);
            s_loaded = true;
        }
        return s_cached;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_cached = null;
        s_loaded = false;
    }
}
