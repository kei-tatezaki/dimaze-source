/// <summary>
/// ボス登場演出の節目を受け取る音響リグ。
///
/// <para>
/// <see cref="DungeonGen.BossEncounterDefinition"/> にも SE の欄はあるが、あれは
/// 「1 拍に 1 本鳴らす」だけの口。マジャークの咆哮のように、前振り → 地響きを引かせて無音 →
/// 叫び、という<b>時間の構造</b>を持つ音は、クリップ 1 本では表現できない。
/// そういうボスは自前の音響リグを持ち、このインタフェースで演出と同期する。
/// </para>
///
/// <para>
/// ボスのプレハブのどこかにこれを実装したコンポーネントがあれば、
/// <c>DungeonBossRoomDirector</c> が自動で見つけて呼ぶ。無ければ何も起きない。
/// ボスごとに director を書き換えないための口である。
/// </para>
/// </summary>
public interface IBossIntroAudio
{
    /// <summary>
    /// 叫びを鳴らすよう合図してから、実際に叫ぶまでの秒数。
    ///
    /// <para>
    /// 前振りを持つ音は、合図と同時には吼えない。director はこの値を見て、
    /// <b>アニメの吼える瞬間に叫びが重なるよう逆算して</b>合図を早める。
    /// 前振りを持たないリグは 0 を返せばよい。
    /// </para>
    /// </summary>
    float RoarCueLeadSeconds { get; }

    /// <summary>落下前の予兆に入った。地鳴りを立ち上げる。</summary>
    void OnBossIntroPremonition();

    /// <summary>着地した瞬間。</summary>
    void OnBossIntroLanded();

    /// <summary>
    /// 咆哮の合図。<see cref="RoarCueLeadSeconds"/> 後に叫びが来るように鳴らす。
    /// </summary>
    void OnBossIntroRoarCue();

    /// <summary>演出が終わり、戦闘へ移った。</summary>
    void OnBossIntroFinished();
}
