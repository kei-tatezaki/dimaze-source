using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 衝撃値バス。世界で起きた「揺れ」を1本の入口に集める。
///
/// なぜ作るのか（Docs/IcicleRoom_Design.md §3-1）:
/// ・「ダッシュしたら落ちる」で実装すると、装置がダッシュ専用の配線になる。
///   攻撃でもスキルでも落とせるようにするには、**落ちる理由を1本化する**必要がある。
/// ・ここを通しておけば、以後に足す装置（崩れる床、揺れる吊り橋、落石）は
///   受け手を実装して <see cref="Register"/> するだけで動く。つらら専用の配線を作らないための投資。
///
/// 設計上の決めごと:
/// ・**衝撃はプレイヤーからのみ出る。敵は出さない。**（§3-2）
///   敵が勝手に衝撃を出すと、つららが勝手に落ちて勝手に敵に刺さる。
///   それは駆け引きではなく自動処理で、背骨が却下している「確定成功する中断」に落ちる。
///   敵に刺すには、プレイヤーが自分の足で正しい位置まで行く必要がある。
/// ・**カメラシェイクと同じ入口にする。**（§3-1）
///   画面が揺れる出来事と天井が落ちる出来事が別実装だと、必ずズレて
///   「揺れたのに落ちない」「落ちたのに揺れない」が起きて因果が読めなくなる。
///
/// 実装方針:
/// ・<see cref="WorldCombatSound"/> と同じ「位置と半径を持つ世界イベント」の形にしてある。
///   ただしあちらは受け手が毎フレーム問い合わせる**ポーリング**式で、こちらは**プッシュ**式。
///   つららは値を**蓄積**するので、ポーリングだと「どのイベントをもう食べたか」を
///   受け手ごとに覚える必要が出てきて無駄に複雑になる。
/// ・発火は多くても毎秒数回、受け手は1部屋あたり数十個。素直な線形走査で足りる。
/// </summary>
public interface IDungeonVibrationReceiver
{
    /// <summary>距離減衰の基準になる位置。</summary>
    Vector3 VibrationWorldPosition { get; }

    /// <summary>もう反応しない状態（落下済みなど）なら false を返す。走査から自動で外れる。</summary>
    bool WantsVibration { get; }

    /// <summary>
    /// 距離減衰済みの値を受け取る。<paramref name="amount"/> は 0 より大きいことが保証される。
    /// </summary>
    void ReceiveVibration(float amount, in DungeonVibration.Pulse pulse);
}

public static class DungeonVibration
{
    /// <summary>
    /// 何が起こした衝撃か。受け手が種類で挙動を変えたいときのために渡す。
    /// つらら自身は種類を見ていない（見た瞬間に「ダッシュ専用装置」に逆戻りするので）。
    /// </summary>
    public enum Kind
    {
        Generic = 0,
        Step = 1,        // 歩き。既定では衝撃 0
        DashStep = 2,    // ダッシュの接地1歩
        WeaponHit = 3,   // 通常攻撃の命中
        Skill = 4,       // スキル発動・命中
        Landing = 5,     // 落下からの着地
        Debris = 6,      // 落ちた物の着弾（つららが次のつららを起こす）
    }

    public readonly struct Pulse
    {
        public readonly Vector3 Position;
        public readonly float Strength;
        public readonly float Radius;
        public readonly Kind Sort;
        public readonly Transform Source;

        public Pulse(Vector3 position, float strength, float radius, Kind sort, Transform source)
        {
            Position = position;
            Strength = strength;
            Radius = radius;
            Sort = sort;
            Source = source;
        }
    }

    // ---------------------------------------------------------------------
    // 調律値（Docs/IcicleRoom_Design.md §3-5 の表がそのまま入っている）
    //
    // 強さは「つららの落下閾値 1.0」を基準に正規化してある。
    // 1.0 を投げれば、その真下（距離0）のつららは即落ちる。
    // ---------------------------------------------------------------------

    /// <summary>歩き。**0 のままにすること。**「歩けば安全」がこの部屋の契約。</summary>
    public const float StepStrength = 0f;

    /// <summary>
    /// ダッシュの接地1歩。**1.0 ＝ 真上のつららは1歩で落ちる。**
    /// 走った瞬間に答えが出るのが狙い。
    ///
    /// 半径 3.0 で試したら**走っても手応えが無かった**。
    /// 32m の部屋に 49 本が散っているので、半径 3m だと1歩で反応するのは
    /// ほぼ真上の1本だけ。岩棚の隙間を走ると何も起きないまま抜けてしまう。
    ///
    /// 6.0 にすると1歩の効きはこうなる（歩幅 0.32 秒 / 自然減衰 0.35 毎秒）:
    ///   真上   1.00 → **1歩**
    ///   3.0 m  0.50 → 2歩（約0.64秒）
    ///   4.5 m  0.25 → 4歩
    ///   6.0 m  0.00 → 届かない
    /// 走り出してすぐ頭上が崩れ始め、落下が波になって追ってくる。
    /// </summary>
    public const float DashStepStrength = 1.0f;
    public const float DashStepRadius = 6.0f;

    /// <summary>通常攻撃の命中。2〜3発で落ちる。コンボを繋ぐと勝手に天井が落ちてくる。</summary>
    public const float WeaponHitStrength = 0.45f;
    public const float WeaponHitRadius = 4.0f;

    /// <summary>吸収。ほぼ落ちない。**吸収を罰したくない。**</summary>
    public const float DodgeStrength = 0.15f;
    public const float DodgeRadius = 2.0f;

    /// <summary>スキルの既定値。技ごとに個別調整する前提（設計 保留事項5）。</summary>
    public const float SkillStrength = 0.55f;
    public const float SkillRadius = 3.5f;

    /// <summary>高所からの着地。</summary>
    public const float LandingStrength = 0.6f;
    public const float LandingRadius = 3.5f;

    /// <summary>
    /// **プレイヤーの被弾では衝撃を出さない。** 被弾に罰を重ねると理不尽になる。
    /// この定数は「意図的に 0 である」ことを残すために置いてある。
    /// </summary>
    public const float PlayerDamagedStrength = 0f;

    // ---------------------------------------------------------------------
    // カメラシェイク
    //
    // 種類ごとの既定値。Emit に cameraShake を明示すればそちらが勝つ。
    // 歩きと攻撃を 0 にしてあるのは、攻撃側には既に専用のヒット演出があるから。
    // ここで二重に揺らすと画面が落ち着かなくなる。
    // ---------------------------------------------------------------------
    static float DefaultCameraShake(Kind kind)
    {
        switch (kind)
        {
            case Kind.DashStep: return 0.012f;  // 自分の体重を感じる程度。毎歩入るので必ず小さく
            case Kind.Landing:  return 0.13f;
            case Kind.Debris:   return 0.09f;
            default:            return 0f;
        }
    }

    /// <summary>カメラシェイクが減衰しきる距離。これを超えると揺れない。</summary>
    const float ShakeFalloffRadiusMultiplier = 3.5f;

    /// <summary>
    /// **減衰は水平距離で測る。高さは数えない。**
    ///
    /// 最初 3D 距離で実装したら、つらら1本も反応しなかった。
    /// 足音は床（y=0）、つららは岩棚（y=4）なので、**真上にあっても距離が 4.02m** になり、
    /// 影響半径 3m に永久に入らなかった。
    ///
    /// 物理的にも水平が正しい。衝撃は床と壁を伝って上がってくるのであって、
    /// 空気中を直線で飛ぶわけではない。そして設計が要求しているのは
    /// 「**真上**のつららは1歩で落ちる」なので、真上が最大値になる必要がある。
    ///
    /// 高さは <see cref="DefaultVerticalRange"/> の打ち切りだけで面倒を見る。
    /// これが無いと、2階層ある部屋で下の階の足音が上の階の天井を落としてしまう。
    /// </summary>
    public const float DefaultVerticalRange = 8f;

    static readonly List<IDungeonVibrationReceiver> Receivers = new List<IDungeonVibrationReceiver>(64);

    /// <summary>デバッグ表示用。</summary>
    public static int ReceiverCount => Receivers.Count;

    // 調査用の計測値。「発信していないのか / 届いていないのか」を切り分けるために置いてある。
    public static int   EmitCount        { get; private set; }
    public static int   LastDeliveredTo  { get; private set; }
    public static float LastEmitTime     { get; private set; }
    public static Vector3 LastEmitPos    { get; private set; }
    public static Kind  LastEmitKind     { get; private set; }

    public static void Register(IDungeonVibrationReceiver receiver)
    {
        if (receiver == null || Receivers.Contains(receiver)) return;
        Receivers.Add(receiver);
    }

    public static void Unregister(IDungeonVibrationReceiver receiver)
    {
        if (receiver == null) return;
        Receivers.Remove(receiver);
    }

    /// <summary>
    /// 衝撃を投げる。
    /// </summary>
    /// <param name="position">発生地点。**プレイヤーの現在地**であることが多い。</param>
    /// <param name="strength">強さ。1.0 で距離0のつららが落ちる。</param>
    /// <param name="radius">影響半径。ここで 0 になる線形減衰。</param>
    /// <param name="cameraShake">
    /// 負の値なら <paramref name="kind"/> の既定値を使う。0 を明示すれば揺らさない。
    /// </param>
    public static void Emit(Vector3 position, float strength, float radius,
                            Kind kind = Kind.Generic, Transform source = null,
                            float cameraShake = -1f, float verticalRange = DefaultVerticalRange)
    {
        float shake = cameraShake < 0f ? DefaultCameraShake(kind) : cameraShake;
        if (shake > 0f) ShakeCamera(position, shake, radius);

        EmitCount++;
        LastEmitTime = Time.time;
        LastEmitPos  = position;
        LastEmitKind = kind;
        LastDeliveredTo = 0;

        if (strength <= 0f || radius <= 0.001f || Receivers.Count == 0) return;

        var pulse = new Pulse(position, strength, radius, kind, source);
        float sqrRadius = radius * radius;

        // 受け手が ReceiveVibration の中で Unregister する可能性があるので後ろから回す
        for (int i = Receivers.Count - 1; i >= 0; i--)
        {
            var r = Receivers[i];
            if (r == null) { Receivers.RemoveAt(i); continue; }
            if (!r.WantsVibration) continue;

            Vector3 d = r.VibrationWorldPosition - position;

            // 高さは「届くかどうか」だけに使い、減衰には使わない（上のコメント参照）
            if (verticalRange > 0f && Mathf.Abs(d.y) > verticalRange) continue;

            d.y = 0f;
            float sqr = d.sqrMagnitude;
            if (sqr > sqrRadius) continue;

            float amount = strength * (1f - Mathf.Sqrt(sqr) / radius);
            if (amount <= 0f) continue;

            LastDeliveredTo++;
            r.ReceiveVibration(amount, in pulse);
        }
    }

    /// <summary>
    /// 距離が離れるほど弱く揺れる。振り返らなくても「どのくらい近くで起きたか」が体で分かる。
    /// StoneBallTrap の地響きと同じ考え方。
    /// </summary>
    static void ShakeCamera(Vector3 position, float amplitude, float radius)
    {
        var cam = Camera.main;
        float near = 1f;
        if (cam != null)
        {
            float far = Mathf.Max(0.01f, radius * ShakeFalloffRadiusMultiplier);
            float d = Vector3.Distance(cam.transform.position, position);
            near = Mathf.Clamp01(1f - d / far);
            near *= near;                       // 近いときだけしっかり揺れる
        }
        float amp = amplitude * near;
        if (amp < 0.002f) return;               // ほぼ見えない揺れは呼ばない
        GameplayCameraShake.Impulse(amp, 0.22f + amp * 0.6f, 26f, amp * 2.2f);
    }

    // ---------------------------------------------------------------------
    // 呼び出し側を読みやすくするための入口。
    // 数値をここに集めておかないと、調整のたびに全部の呼び出し元を探すことになる。
    // ---------------------------------------------------------------------

    /// <summary>足音1歩ぶん。<paramref name="running"/> が false なら何も起きない（＝歩けば安全）。</summary>
    public static void EmitFootstep(Vector3 position, bool running, Transform source = null)
    {
        if (!running) return;   // StepStrength が 0 なので実質同じだが、意図を明示しておく
        Emit(position, DashStepStrength, DashStepRadius, Kind.DashStep, source);
    }

    public static void EmitWeaponHit(Vector3 position, Transform source = null, float scale = 1f)
        => Emit(position, WeaponHitStrength * scale, WeaponHitRadius, Kind.WeaponHit, source);

    public static void EmitSkill(Vector3 position, Transform source = null, float scale = 1f)
        => Emit(position, SkillStrength * scale, SkillRadius, Kind.Skill, source);

    /// <param name="fallSpeed">落下の速さ。速いほど強い衝撃になる。</param>
    public static void EmitLanding(Vector3 position, float fallSpeed = 6f, Transform source = null)
    {
        float scale = Mathf.Clamp(fallSpeed / 6f, 0.4f, 2.2f);
        Emit(position, LandingStrength * scale, LandingRadius, Kind.Landing, source,
             DefaultCameraShake(Kind.Landing) * scale);
    }

    /// <summary>落ちた物の着弾。つららが隣のつららを起こす（連鎖）。</summary>
    public static void EmitDebrisImpact(Vector3 position, float strength, float radius, Transform source = null)
        => Emit(position, strength, radius, Kind.Debris, source);
}
