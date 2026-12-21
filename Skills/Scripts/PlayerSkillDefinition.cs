using System;
using UnityEngine;

/// <summary>スキル発動時の Animator 指定。</summary>
[Serializable]
public class PlayerSkillCastAnimation
{
    [Tooltip("このスキル専用のモーション。SkillPlayablePlayer がロコモーションの上に重ねて再生する。Animator の Skill ステートには固定クリップを入れない。")]
    public AnimationClip clip;
    [Tooltip("clip 使用時のブレンドイン・アウト秒数。")]
    [Min(0f)] public float blendDuration = 0.12f;
    [Tooltip("clip 再生時のプレハブ出現タイミング（0=開始, 1=終了）。SkillPlayablePlayer.OnSpawnPoint と同期。")]
    public float[] spawnNormalizedTimes = new float[] { 0.3f };

    public string triggerName = "Skill";
    public string stateName = "";
    public int animatorLayer = 0;
    public bool preferDirectCrossFade = true;
    public float crossFadeSeconds = 0.06f;
    [Tooltip("clip 未使用時、または spawnNormalizedTimes 未設定時の発射遅延（秒）。")]
    [Min(0f)] public float projectileSpawnDelaySeconds = 0f;
    [Tooltip("clip の再生速度。1=通常、0.3 などでスロー。")]
    [Min(0.01f)] public float playbackSpeed = 1f;

    [Header("溜め（構えポーズで止める）")]
    [Tooltip("構えポーズで止める clip 上の位置（0〜1）。負なら止めない。spawnNormalizedTimes[0] より前に置く ―― 後ろだと撃った後に止まる。")]
    public float windupHoldNormalizedTime = -1f;
    [Tooltip("構えで止めておく実時間（秒）。0 なら止めない。プレイヤーが「構えた」と読めるだけの長さにする。")]
    [Min(0f)] public float windupHoldSeconds = 0f;
    [Tooltip("止めている間の再生速度（clip 秒 / 実秒）。0 で完全静止。少しだけ進めると固まって見えず、力を溜めている感じになる。")]
    [Range(0f, 0.5f)] public float windupHoldPlaybackSpeed = 0.06f;
    [Tooltip("ON: スキルボタンを押し続けていれば構えを飛ばしてすぐ撃つ（短く押したときだけ構える）。奪った氷槍など。")]
    public bool holdButtonSkipsWindup;
    [Tooltip("押してからこの秒数ボタンを離していなければ「長押し」とみなして構えを飛ばす。")]
    [Min(0f)] public float holdButtonSkipSeconds = 0.12f;
    [Tooltip("突進など接触時に重ねる攻撃モーション（任意）。")]
    public AnimationClip impactClip;
    [Min(0f)] public float impactBlendDuration = 0.06f;
    [Tooltip("impactClip の再生速度。")]
    [Min(0.01f)] public float impactPlaybackSpeed = 1f;
    [Tooltip("impactClip 再生中だけキャラを Y 軸で回す（180=前後反転）。クリップの倒れ方向が進行と逆のときに使う。")]
    public float impactYawOffsetDegrees = 0f;

    public string ResolvedStateName =>
        string.IsNullOrEmpty(stateName) ? triggerName : stateName;

    /// <summary>構えで止める設定が有効か。</summary>
    public bool HasWindupHold =>
        clip != null && windupHoldSeconds > 0f
                     && windupHoldNormalizedTime >= 0f && windupHoldNormalizedTime < 1f;

    public float ResolvedPlaybackSpeed => playbackSpeed > 0f ? playbackSpeed : 1f;

    /// <summary>溜めで増える実時間（秒）。溜めが無ければ 0。</summary>
    public float ResolveWindupHoldSeconds() => HasWindupHold ? windupHoldSeconds : 0f;

    /// <summary>
    /// clip 上の時刻（秒）に届くまでの実時間。再生速度と構えの溜めを含む。
    /// <see cref="SkillPlayablePlayer"/> の進め方と同じ計算にしておく ――
    /// ずれると、アニメの発射点より先にタイマーで弾が出る。
    /// </summary>
    public float ClipTimeToRealSeconds(float clipTime)
    {
        float speed = ResolvedPlaybackSpeed;
        clipTime = Mathf.Max(0f, clipTime);
        if (!HasWindupHold)
            return clipTime / speed;

        float holdAt = clip.length * windupHoldNormalizedTime;
        if (clipTime <= holdAt)
            return clipTime / speed;

        float holdSpeed = Mathf.Max(0f, windupHoldPlaybackSpeed);
        float drift = holdSpeed * windupHoldSeconds;
        float afterHold = clipTime - holdAt;
        if (afterHold <= drift && holdSpeed > 1e-5f)
            return holdAt / speed + afterHold / holdSpeed;

        return holdAt / speed + windupHoldSeconds + Mathf.Max(0f, afterHold - drift) / speed;
    }

    /// <summary>clip の正規化時刻、または projectileSpawnDelaySeconds から発射遅延（秒）を算出。</summary>
    public float ResolveSpawnDelaySeconds()
    {
        if (clip != null
            && spawnNormalizedTimes != null
            && spawnNormalizedTimes.Length > 0)
        {
            float clipTime = clip.length * Mathf.Clamp01(spawnNormalizedTimes[0]);
            // 溜め無しの技は従来の計算のまま（既存の技の間合いを変えない）。
            if (HasWindupHold)
                return ClipTimeToRealSeconds(clipTime);

            return Mathf.Max(0f, clipTime);
        }

        return Mathf.Max(0f, projectileSpawnDelaySeconds);
    }
}

/// <summary>習得後のアクティブ条件。0 / None は「条件なし」。習得（スキルブック使用）には使わない。</summary>
[Serializable]
public class PlayerSkillRequirement
{
    [Tooltip("None 以外のとき、ItemBox の武器枠の weaponKind と一致が必要")]
    public WeaponKind requiredWeaponKind = WeaponKind.None;

    [Tooltip("UnitStats.AttackWithoutEquipment がこの値以上")]
    [Min(0f)] public float minPower = 0f;

    [Tooltip("UnitStats.MoveSpeedWithoutEquipment がこの値以上")]
    [Min(0f)] public float minSpeed = 0f;
}

/// <summary>SE 再生タイミング（実時間ベース）。</summary>
public enum PlayerSkillCastSfxTiming
{
    [Tooltip("スキル入力と同時")]
    Immediate,
    [Tooltip("入力から delaySeconds 後")]
    FixedDelay,
    [Tooltip("castAnimation.clip の animationNormalizedTime（0〜1）")]
    AnimationNormalized,
    [Tooltip("剣気/VFX と同じ spawnNormalizedTimes[0]")]
    MatchCastSpawn
}

/// <summary>スキル発動時の SE（PlayerSkillDefinition ごとに設定）。</summary>
[Serializable]
public class PlayerSkillCastSfx
{
    [Tooltip("スキルボタン押下を起点にした再生タイミング")]
    public PlayerSkillCastSfxTiming timing = PlayerSkillCastSfxTiming.Immediate;

    [Tooltip("FixedDelay のときの遅延秒数（実時間）。AnimationNormalized で clip 未設定時のフォールバックにも使う。")]
    [Min(0f)] public float delaySeconds = 0f;

    [Tooltip("AnimationNormalized のとき、castAnimation.clip 上の位置（0=開始, 1=終了）")]
    [Range(0f, 1f)] public float animationNormalizedTime = 0f;

    public AudioClip clip;

    [Tooltip("clip と併用。ランダムで1つ選ぶ")]
    public AudioClip[] clipVariants;

    [Range(0f, 1f)]
    public float volume = 0.85f;

    [Range(0.85f, 1.15f)]
    public float pitchMin = 0.95f;

    [Range(0.85f, 1.15f)]
    public float pitchMax = 1.05f;
}

/// <summary>
/// 詠唱（溜め）付きの発射スキル設定。
///
/// <b>「押した瞬間に出る」を捨てる代わりに何を買うのか。</b>
/// 溜めがあると、撃つ前に「どこへ飛ぶか」を見せられる。予兆を見た敵は避けられるし、
/// 撃つ側も外す前に狙い直せる。押した瞬間に飛ぶ弾には、この読み合いの間が作れない。
///
/// <b>溜め中もプレイヤーは止まらない。</b>ロコモーションを固めないので、
/// 溜めながら回り込む・下がる、が普通にできる。銃口も予兆も毎フレーム追従する。
///
/// <b>次を撃つのに前の弾を待たない。</b>詠唱は同時に何本でも走る。
/// 連打の上限は <see cref="recastIntervalSeconds"/> だけ ――
/// クールダウンは「同じ技をもう一度」の間隔で、こちらは「手が空くまで」の間隔。
/// 混ぜると、技を並べて撃つテンポがクールダウンの都合で決まってしまう。
/// </summary>
[Serializable]
public class PlayerSkillChargedCast
{
    [Tooltip("ON: 溜めてから撃つ。OFF なら従来どおり（アニメの発射タイミングでそのまま出る）。")]
    public bool enabled = false;

    [Tooltip("押してから弾が出るまで（秒）。この間ずっと溜め球と予兆が出る。\n"
        + "短すぎると予兆を読む間が無く、長すぎると差し込まれる。0.4〜0.8 あたりが目安。")]
    [Min(0.05f)] public float chargeSeconds = 0.55f;

    [Tooltip("次の技を撃てるようになるまでの最短間隔（秒）。\n\n"
        + "<b>前の弾の発射を待たない。</b>詠唱中でもこの間隔さえ空いていれば次を撃てる。"
        + " 0.15 くらいで「連射できるが1フレームで全部溶けはしない」になる。")]
    [Min(0.02f)] public float recastIntervalSeconds = 0.2f;

    [Header("予兆")]
    [Tooltip("ON: 軌道ラインと着弾サークルを出す。敵の攻撃予兆と同じ『輪が満ちたら来る』表示。")]
    public bool showTelegraph = true;

    public Color telegraphColor = new(1f, 0.62f, 0.2f, 1f);

    [Tooltip("着弾サークルの半径（m）の既定値。\n\n"
        + "<b>予兆を答える効果・呪文が自前の半径を持っていれば、そちらが勝つ。</b>"
        + "半径は弾の当たり方に紐づく値なので、弾を知っている側が決めるのが正しい ――"
        + "ここは予兆源が半径を持たない技のための置き場。")]
    [Min(0.15f)] public float impactMarkerRadius = 0.85f;

    [Header("照準線（ガーディアン風）")]
    [Tooltip("ON: 溜め中に手元から着弾点まで赤い照準線と輪を出し、溜めが満ちるにつれて白く点滅する（敵の見張りと同じ見た目）。\n" +
        "軌道ラインと二重にならないよう、使うときは showTelegraph を OFF にする。")]
    public bool laserSight;
    [Tooltip("照準線と輪のマテリアル（長さ方向に均一な帯）。空なら出さない。")]
    public Material laserSightMaterial;
    [Tooltip("着弾点の中心の点用マテリアル（加算の丸ぼかし）。空なら点なし。")]
    public Material laserSightFlareMaterial;
    [Tooltip("溜めのここまで進んだら『ロック』（白く点滅）にする。")]
    [Range(0.1f, 0.95f)] public float laserSightLockAt = 0.6f;

    [Header("溜め球")]
    [Tooltip("銃口に出す溜めの見た目。空なら光る球を手続き生成する。")]
    public GameObject chargeVfxPrefab;

    public Color chargeColor = new(1f, 0.55f, 0.15f, 1f);
    [Min(0.01f)] public float chargeStartScale = 0.12f;
    [Min(0.01f)] public float chargeEndScale = 0.4f;

    [Header("音")]
    [Tooltip("溜めている間ループで鳴らす。発射で切る。空なら無音。")]
    public AudioClip chargeLoopClip;
    [Range(0f, 1f)] public float chargeVolume = 0.5f;

    [Tooltip("溜め始めのピッチ。\n\n"
        + "<b>ピッチを動かさないループ音は『鳴っているだけ』になる。</b>"
        + "溜めの重さは見た目より耳のほうが早く伝わるので、"
        + "上がっていく音が無いと、どれだけ絵を作っても軽く感じる。")]
    [Range(0.4f, 1.5f)] public float chargePitchStart = 0.75f;

    [Tooltip("基本詠唱を満たした時点のピッチ。")]
    [Range(0.5f, 2f)] public float chargePitchFull = 1.15f;

    [Tooltip("スタミナ溜めを上限まで注いだときのピッチ。\n"
        + "満タンより明確に上へ振ると、限界が近いことが画面を見ずに分かる。")]
    [Range(0.5f, 2.5f)] public float chargePitchOvercharged = 1.6f;

    [Tooltip("基本詠唱が満ちて<b>スタミナ溜めに入れる</b>ようになった合図。空なら無音。\n\n"
        + "ここが鳴らないと、押し続けてよいことに気づけない ――"
        + " 溜めは『気づいた人だけの機能』になってしまう。")]
    public AudioClip chargeReadyClip;
    [Range(0f, 1f)] public float chargeReadyVolume = 0.6f;

    public float ResolveChargeSeconds() => Mathf.Max(0f, chargeSeconds);

    public float ResolveRecastIntervalSeconds() => Mathf.Max(0.02f, recastIntervalSeconds);
}

/// <summary>与ダメージは<b>固定値</b>。プレイヤーの Attack は一切乗らない。</summary>
[Serializable]
public class PlayerSkillDamageScaling
{
    [Tooltip("この技の与ダメージ（固定値）。\n\n"
        + "<b>プレイヤーの攻撃力は乗らない。</b>ここにある技は全部"
        + "<b>敵から奪った物</b>であって、プレイヤーが鍛えた物ではない ――"
        + " 自分の筋力で振る剣とは出所が違う。\n\n"
        + "Attack を乗せると、同じ技でも持ち主によって威力が変わる。"
        + "そうすると『この技は何ダメージか』が敵を見ても分からなくなり、"
        + "<b>撃ってくる敵の脅威度と、奪った後の使い勝手が別物</b>になる。"
        + " 固定にしておけば、敵の攻撃を見た時点で奪った後の威力も読める。\n\n"
        + "剣（Attack 依存）とスキル（固定）で成長のさせ方が分かれるのも狙い ――"
        + " Power を伸ばす選択とスキルを集める選択が食い合わない。\n\n"
        + "<b>0 = ダメージなし。</b>盾・バフなど攻撃しない技はここを 0 にする。")]
    [Min(0f)] public float baseDamage = 20f;
}

/// <summary>登録スキル1件（スキルブックで習得）。Create → Combat/Player Skill Definition</summary>
[CreateAssetMenu(fileName = "Skill_", menuName = "Combat/Player Skill Definition")]
public class PlayerSkillDefinition : ScriptableObject
{
    [Tooltip("この技の属性（2026-10-21 属性の鎧）。水 → 炎 → 風 → 水。None ＝ 無属性。")]
    public ElementMask element = ElementMask.None;

    public string skillId;
    public string displayName;
    public Sprite icon;
    [Header("スキル画面（持ち物 → スキル）")]
    [Tooltip("スキル画面に出す説明。GameStrings に skill.{skillId}.desc があればそちらが優先（日英の切り替え用）。")]
    [TextArea(2, 5)] public string description;
    [Tooltip("ストック 1 つを売ったときの値段（G）。スキル画面に「1つ ○G／全部で ○G」と出す。0 なら「売れない」。\n"+
             "目安: 回復薬 30G・かすかな魔石 10G。")]
    [Min(0)] public int sellPricePerStock;
    public PlayerSkillCastAnimation castAnimation = new PlayerSkillCastAnimation();
    public PlayerSkillCastSfx castSfx = new PlayerSkillCastSfx();
    public PlayerSkillRequirement requirement = new PlayerSkillRequirement();
    public PlayerSkillDamageScaling damageScaling = new PlayerSkillDamageScaling();
    [Tooltip("溜めてから撃つ技の設定。enabled を切ると従来どおり即発射に戻る。")]
    public PlayerSkillChargedCast chargedCast = new PlayerSkillChargedCast();
    [Tooltip("再発動までの待ち時間（秒）。0 ならスキル実装側のフォールバック値を使う。")]
    [Min(0f)] public float cooldownSeconds = 0.32f;
    [Tooltip("発動時に上から順番に実行する効果。未設定の場合は各スキル実装のフォールバックを使う。")]
    public PlayerSkillEffect[] effects = Array.Empty<PlayerSkillEffect>();
    [Header("詠唱 VFX")]
    [Tooltip("スキル入力直後〜効果発動まで体にまとわせる VFX（例: Buff_shield）。")]
    public GameObject castAuraVfxPrefab;
    public Vector3 castAuraLocalOffset = Vector3.zero;
    [Tooltip("ON のとき剣気スラッシュ等のデフォルト発動 VFX を出さない。")]
    public bool suppressDefaultCastVfx;
    [Tooltip("ON のとき、詠唱アニメ中に被弾すると効果を発動せず中断する（クールダウン・魔力は消費済み）。")]
    public bool cancelOnDamageDuringCast;
    [Header("壁衝突（突進スキル等）")]
    [Tooltip("壁に当たったときの SE。未設定なら PlayerSpinChargeSkill 側のフォールバックを使う。")]
    public AudioClip wallImpactClip;
    [Min(0f)] public float wallStunSeconds;
    public string behaviourKey = "SwordQi";

    [Header("長押しで連射（2026-10-03）")]
    [Tooltip("ON: スキルボタンを押している間、この技を<b>ストック 1 つにつき 1 発</b>ずつ撃ち続ける。\n"
        + "撃っていない間は holdStanceClip で腕を前に構え続け、撃つ瞬間は castAnimation が流れる。\n"
        + "ストックが尽きたら空撃ち（スカッ）の演出で止まる。押しっぱなしでも次のスキルへは進まない。")]
    public bool holdToRapidFire;
    [Tooltip("ON: ボタンを<b>離した瞬間に</b>発動する（2026-10-14・魔法壁）。押している間は構えたまま、\n"
        + "効果が IPlayerSkillHoldPreview なら『ここに出る』の予兆を出し続ける。\n"
        + "構えのクリップは holdStanceClip を使う。holdToRapidFire とは併用しない。")]
    public bool fireOnRelease;
    [Tooltip("ON: 長押しでストックを注ぎ込んで大きくする（2026-10-14）。\n"
        + "押した瞬間にストック 1 つ。押し続けると chargeStepSeconds ごとにストックを 1 つずつ足して段階が上がり、\n"
        + "離した瞬間に、その段階の大きさ・威力で 1 発だけ撃つ。短く押せば今までどおりの 1 発。holdToRapidFire とは併用しない。")]
    public bool holdToChargeStacks;
    [Tooltip("段階が 1 つ上がる（ストックを 1 つ足す）間隔（秒・実時間）。")]
    [Min(0.05f)] public float chargeStepSeconds = 0.45f;
    [Tooltip("段階の上限（＝1 発に注ぎ込めるストックの最大数）。0 なら上限なし（ストックがある限り大きくなる・2026-10-14）。")]
    [Min(0)] public int maxChargeLevel = 0;
    [Tooltip("腕を上げきる段階。ここで手元の魔法が実弾と同じ大きさになり、頭上に掲げる。これより先は大きさだけが伸び続ける。")]
    [Min(2)] public int fullChargeLevel = 5;

    [Tooltip("溜めている間、手元の魔法から鳴り続ける音（ループ）。段階が上がるほど大きく・高くなり、段階と段階の間はだんだん高まる（溜めている感じ）。空なら鳴らさない。")]
    public AudioClip chargeHoldLoopClip;
    [Range(0f, 1f)] public float chargeHoldLoopVolume = 0.5f;

    /// <summary>上限なしか。</summary>
    public bool ChargeIsUnlimited => maxChargeLevel <= 0;
    [Tooltip("段階 1 つごとに増える大きさ（見た目・当たり・着弾の輪）。段階 n の大きさ = 1 + これ × (n − 1)。")]
    [Min(0f)] public float chargeSizePerLevel = 0.35f;
    [Tooltip("注ぎ込んだストック 1 つあたりの上乗せ（威力）。段階 n の威力 = 1 発の威力 × n × (1 + これ × (n − 1))。\n"
        + "0 なら、ばらばらに撃ったときの合計と同じ。少し上乗せして、溜めて撃つ得を作る。")]
    [Min(0f)] public float chargeBonusPerLevel = 0.1f;

    /// <summary>段階 <paramref name="level"/>（1〜）の大きさの倍率。</summary>
    public float ResolveChargeSizeScale(int level) => 1f + Mathf.Max(0f, chargeSizePerLevel) * Mathf.Max(0, level - 1);

    /// <summary>段階 <paramref name="level"/>（1〜）の威力の倍率（1 発ぶんに対して）。</summary>
    public float ResolveChargeDamageScale(int level)
    {
        int n = Mathf.Max(1, level);
        return n * (1f + Mathf.Max(0f, chargeBonusPerLevel) * (n - 1));
    }
    [Tooltip("連射の構えで流し続けるクリップ（ループ推奨）。例: hero_spellCastB。未設定なら構えずに連射だけする。")]
    public AnimationClip holdStanceClip;
    [Tooltip("連射の間隔（秒・実時間）。前の 1 発を撃ち始めてから次の 1 発まで。")]
    [Min(0.05f)] public float rapidFireIntervalSeconds = 0.38f;
    [Tooltip("連射の<b>最短間隔</b>（秒・実時間）。<b>0 なら加速しない</b>（rapidFireIntervalSeconds のまま）。\n\n"
        + "rapidFireIntervalSeconds より小さい値を入れると、押し続けるほどだんだん速くなって、この間隔に近づく（ガトリング）。\n"
        + "速くなるぶん、ストックの減りも速い（1 発につき 1 つ）。")]
    [Min(0f)] public float rapidFireMinIntervalSeconds;
    [Tooltip("押し始めから最短間隔に達するまでの秒数。離すとやり直し（次に押すとまたゆっくりから始まる）。")]
    [Min(0.1f)] public float rapidFireRampSeconds = 2f;

    [Header("魔法陣")]
    [Tooltip("発動位置に出す魔法陣（色・向き・層・閃光はこの設定）。空なら出さない。")]
    public MagicCircleStyle magicCircle;

    [Tooltip("ON: 撃つと自動で浅い右肩越しの構えになる（SpellCastStanceCamera）。連射中は構えたまま、撃たなくなって 0.8 秒で戻る。")]
    public bool castStanceCamera;

    [Tooltip("構えカメラの横ずらし（m）。正で右肩越し、負で左肩越し。\n\n"
        + "左手で撃つ技は負にする ―― 右肩越しだと、構えた左手が体に隠れて映らない。")]
    public float castStanceShoulderMeters = 0.6f;

    [Tooltip("構えるとき、撃つ腕（左腕）を外へ開く角度（度）。上半身だけで流す技のみ。\n\n"
        + "右肩越しのカメラだと、胸の正面に突き出した左手は体の陰に隠れる。外へ開くと、手と魔法陣が体の横に出て映る（50° で体から約 10cm 離れる）。")]
    [Range(0f, 90f)] public float castArmOutwardDegrees;

    [Tooltip("ON: 詠唱と連射の構えを<b>上半身だけ</b>で流し、足は普段の移動のまま ―― 撃ちながら歩ける。\n\n"
        + "OFF: これまでどおり全身で流し、その間は足を止める（回転斬りのように全身で動く技向け）。")]
    public bool castUpperBodyOnly;

    [Tooltip("ON: 長押しの技（holdToChargeStacks / fireOnRelease）で、押している間は holdStanceClip を構えとして流し、"
        + "<b>離した瞬間に castAnimation を頭から流して、その発射点で撃つ</b>（投げる・叩きつける動きが撃つ瞬間に来る）。\n\n"
        + "OFF: 押した瞬間に castAnimation を流し、離したらすぐ撃つ（前の動き）。2026-11-04。")]
    public bool castOnRelease;

    [Tooltip("全身で構える技（castUpperBodyOnly OFF）で、長押しで溜めるほど撃つ腕（左）を上へ掲げる角度（度）。上限まで溜めてこの角度。0 で掲げない。\n\n"
        + "ファイアーボール: 大きくするほど頭上へ持ち上げる。上半身だけの技はプレイヤー側の chargeArmRaiseMaxDegrees を使う。2026-11-04。")]
    [Range(0f, 120f)] public float fullBodyChargeArmRaiseDegrees;

    [Tooltip("上半身だけで流すときに、背骨を戻す向き（全身で流したときの背骨の向き・時間 0〜1）。詠唱のクリップ用。\n\n"
        + "上半身だけで流すと、背骨は下半身の姿勢を受け継ぐ ―― 胴のひねり（torsoControl）が抜けて体が開き、走りの前傾で前へ倒れる。"
        + "全身で流したときの向きへ戻して、本来の詠唱の姿勢にする。メニュー『RogueAI/Skills/上半身のひねり補正を測り直す』で自動で測る。")]
    public UpperBodyPoseCurve castUpperBodyPose = new UpperBodyPoseCurve();

    [Tooltip("同じく、連射の構え（holdStanceClip）用。")]
    public UpperBodyPoseCurve stanceUpperBodyPose = new UpperBodyPoseCurve();

    /// <summary>押している間だんだん速くなる連射（ガトリング）か。</summary>
    public bool RapidFireAccelerates =>
        holdToRapidFire
        && rapidFireMinIntervalSeconds > 0.001f
        && rapidFireMinIntervalSeconds < rapidFireIntervalSeconds - 0.001f;

    /// <summary>
    /// 押し始めから <paramref name="heldSeconds"/> 経ったときの連射の間隔（秒）。加速しない技は一定。
    /// 立ち上がりはゆっくり、途中で一気に速くなり、最後は最短間隔に落ち着く（smoothstep）。
    /// </summary>
    public float ResolveRapidFireInterval(float heldSeconds)
    {
        float start = Mathf.Max(0.05f, rapidFireIntervalSeconds);
        if (!RapidFireAccelerates)
            return start;

        float u = Mathf.Clamp01(Mathf.Max(0f, heldSeconds) / Mathf.Max(0.1f, rapidFireRampSeconds));
        float eased = u * u * (3f - 2f * u);
        return Mathf.Lerp(start, Mathf.Max(0.02f, rapidFireMinIntervalSeconds), eased);
    }
    [Tooltip("構えへ入るブレンド（秒）。")]
    [Min(0f)] public float holdStanceBlendSeconds = 0.1f;

    [Header("魔力")]
    [Tooltip("ON: この技は<b>魔力を帯びている</b>。ドレインホールが飲めるのはこれだけ。\n\n"
        + "渦は攻撃を消す盾ではなく、<b>魔力を啜る口</b>。"
        + " 突進や体当たりのような、質量と速度でしかない攻撃には飲む物が無いので素通りする"
        + "（プレイヤーはそれを回避で捌く）。\n\n"
        + "<b>奪取も同じ条件で切れる。</b>飲めない物は奪えない ――"
        + " 吸収と奪取は同じ瞬間に起きる1つの出来事なので、片方だけ通すと"
        + "「飲めないのに奪える」という説明のつかない状態ができる。\n\n"
        + "<b>既定は ON。</b>OFF が例外側になるようにしてある ――"
        + " 既定を OFF にすると、フラグを書き忘れた新しいスキルが"
        + "『なぜか渦が反応しない』という形で静かに壊れる。"
        + " 逆向きなら『飲めるはずのない物が飲めた』として気づける。\n\n"
        + "見た目との約束: ON の攻撃は光らせること。"
        + " 飲めるかどうかがプレイヤーに<b>飛んでくる前に</b>読めないと、"
        + " このルールはただの理不尽になる。")]
    public bool carriesMagic = true;

    [Header("魔力（2026-10-16 ストック制 → 魔力制）")]
    [Tooltip("1 回ぶんの魔力。スキルキーを押すと 1 回ぶん払う。溜め撃ちは段階が 1 つ上がるたびに 1 回ぶん払う。\n"
        + "枠の数字（あと何回）は floor(魔力 ÷ これ)。")]
    [Min(1)] public int manaPerUse = 25;
    [Tooltip("撃った後の弾・ビームを吸ったときに増える魔力。詠唱中の魔法陣を吸ったときは 2 倍。")]
    [Min(0)] public int manaOnAbsorb = 15;
    [Tooltip("ON: 詠唱中の魔法陣を吸ったときだけ覚える（弾を吸っても魔力だけ）。\n"
        + "OFF: 魔法陣を出さない技なので、弾を吸っても覚える（覚える道が無くならないように）。")]
    public bool learnFromCircleOnly;

    /// <summary>1 回ぶんの魔力（最低 1）。</summary>
    public int ManaUnit => Mathf.Max(1, manaPerUse);

    /// <summary>長押しで注ぐ魔力（毎秒）。</summary>
    public float ManaPourPerSecond => ManaUnit / Mathf.Max(0.05f, chargeStepSeconds) * PlayerMana.ChargePourSpeedDefault;

    /// <summary>説明文＋魔力の行（1 回の魔力・長押しで毎秒どれだけ注ぐか）。スキル画面の説明に使う（2026-10-16）。</summary>
    public string ResolveDescriptionWithMana()
    {
        string text = ResolveDescription();
        // 1 回の魔力は詳細の行に出ているので、ここでは長押しの注ぎ量だけ足す
        if (!holdToChargeStacks)
            return text;
        string lines = GameStrings.Format("skills.detail.hold_line", Mathf.RoundToInt(ManaPourPerSecond), ManaUnit);
        return string.IsNullOrEmpty(text) ? lines : text + "\n\n" + lines;
    }

    [Header("奪取スキル残像（任意）")]
    [Tooltip("発動時にプレイヤーへ重ねる敵見た目プレハブ。未設定なら残像なし。")]
    public GameObject companionVisualPrefab;
    [Tooltip("残像が再生する敵攻撃クリップ。未設定ならポーズのまま寿命だけ追従。")]
    public AnimationClip companionAttackClip;
    [Tooltip("残像マテリアルの不透明度（1=不透明）。")]
    [Range(0.05f, 1f)] public float companionOpacity = 0.35f;
    [Tooltip("プレイヤー基準の微小オフセット（Z-fighting 回避）。")]
    public Vector3 companionLocalOffset = new Vector3(0f, 0.02f, 0.03f);
    [Tooltip("companionAttackClip の再生速度。")]
    [Min(0.01f)] public float companionPlaybackSpeed = 1f;
    [Tooltip("終了時のフェード秒数（実時間）。")]
    [Min(0f)] public float companionFadeOutSeconds = 0.22f;

    public bool HasValidId => !string.IsNullOrEmpty(skillId);

    /// <summary>残像プレハブが設定されていれば true。</summary>
    public bool HasCompanionVisual => companionVisualPrefab != null;

    /// <summary>castSfx 設定から再生までの遅延秒数（実時間）。</summary>
    public float ResolveCastSfxDelaySeconds(PlayerSkillCastAnimation castAnimation)
    {
        if (castSfx == null)
            return 0f;

        switch (castSfx.timing)
        {
            case PlayerSkillCastSfxTiming.FixedDelay:
                return Mathf.Max(0f, castSfx.delaySeconds);
            case PlayerSkillCastSfxTiming.AnimationNormalized:
                if (castAnimation != null && castAnimation.clip != null)
                {
                    float clipTime = castAnimation.clip.length * Mathf.Clamp01(castSfx.animationNormalizedTime);
                    if (castAnimation.HasWindupHold)
                        return castAnimation.ClipTimeToRealSeconds(clipTime);

                    return Mathf.Max(0f, clipTime);
                }

                return Mathf.Max(0f, castSfx.delaySeconds);
            case PlayerSkillCastSfxTiming.MatchCastSpawn:
                return castAnimation != null ? castAnimation.ResolveSpawnDelaySeconds() : 0f;
            default:
                return 0f;
        }
    }

    /// <summary>castSfx が設定されていればワンショット再生。</summary>
    public bool TryPlayCastSfx(Vector3 worldPosition)
    {
        if (castSfx == null)
            return false;

        AudioClip picked = CombatOneShotAudio.PickRandom(castSfx.clip, castSfx.clipVariants);
        return CombatOneShotAudio.PlayAtPoint(
            picked,
            worldPosition,
            castSfx.volume,
            castSfx.pitchMin,
            castSfx.pitchMax);
    }

    /// <summary>壁衝突 SE（wallImpactClip が設定されているスキルのみ）。</summary>
    public bool TryPlayWallImpactSfx(Vector3 worldPosition, float volume = 0.92f)
    {
        if (wallImpactClip == null || volume <= 0.0001f)
            return false;

        return CombatOneShotAudio.PlayAtPoint(
            wallImpactClip,
            worldPosition,
            volume,
            0.94f,
            1.06f);
    }

    /// <summary>壁衝突スタン秒数。0 なら behaviour 側フォールバック。</summary>
    public float ResolveWallStunSeconds(float behaviourFallback) =>
        wallStunSeconds > 0f ? wallStunSeconds : Mathf.Max(0.05f, behaviourFallback);

    /// <summary>
    /// この技の与ダメージ（固定値）。
    ///
    /// <b>撃ち手のステータスは一切見ない。</b>引数に UnitStats を取らないのは
    /// 意図的で、取れるようにしておくと「ここだけ Attack を足す」が必ず後で生える。
    /// 奪った技はプレイヤーの物ではないので、誰が撃っても同じ威力になる。
    ///
    /// <paramref name="minDamage"/> は撃つ側が持つ下限。
    /// ただし baseDamage が 0 の技（盾・バフ）は「攻撃しない」という設定なので、
    /// 下限を適用せず 0 のまま返す ―― ここで 1 に持ち上げると
    /// 盾を張っただけで敵が削れる。
    /// </summary>
    public float ResolveOutgoingDamage(float minDamage = 1f)
    {
        PlayerSkillDamageScaling scaling = damageScaling ?? new PlayerSkillDamageScaling();
        if (scaling.baseDamage <= 0f)
            return 0f;

        return Mathf.Max(minDamage, scaling.baseDamage);
    }

    /// <summary>スキルデータのクールダウン。0 のとき behaviourFallback を使う。</summary>
    public float ResolveCooldownSeconds(float behaviourFallback = 0.32f) =>
        cooldownSeconds > 0f ? cooldownSeconds : Mathf.Max(0f, behaviourFallback);

    /// <summary>表示名。GameStrings の skill.{skillId}.name → displayName → skillId の順。</summary>
    public string ResolveDisplayName()
    {
        if (GameStrings.TryGet(GameStrings.SkillNameKey(skillId), out string localized))
            return localized;
        return string.IsNullOrEmpty(displayName) ? skillId : displayName;
    }

    /// <summary>説明文。GameStrings の skill.{skillId}.desc → description の順。</summary>
    public string ResolveDescription()
    {
        if (GameStrings.TryGet(GameStrings.SkillDescriptionKey(skillId), out string localized))
            return localized;
        return description ?? string.Empty;
    }

    /// <summary>ストック <paramref name="stock"/> 個を全部売ったときの値段。</summary>
    public int ResolveSellPrice(int stock) => Mathf.Max(0, sellPricePerStock) * Mathf.Max(0, stock);

    void OnValidate()
    {
        if (string.IsNullOrEmpty(displayName) && !string.IsNullOrEmpty(name))
            displayName = name;
    }
}
