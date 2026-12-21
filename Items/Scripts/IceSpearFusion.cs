using UnityEngine;

/// <summary>
/// アイススピアの<b>融合</b>規則。
///
/// 氷の溜めは本数で払い戻す（<see cref="PlayerStaffVolleySpell"/>）。
/// だが本数だけで伸ばし続けると、溜めの頂点が「連射が少し長くなる」にしかならない ――
/// スタミナを空にした見返りが、画面の上では数の差でしか出ない。
/// そこで <see cref="SpearsPerStage"/> 本ごとに1本の大槍へ融合させる。
/// 同じスタミナが「薙ぎ払う」から「1点を貫く」へ形を変えるので、
/// どこで放すかが本数の問題ではなく<b>使い方の選択</b>になる。
///
/// <b>融合は直撃の威力を少し削る。</b><see cref="StageDamageMultiplier"/> は融合に使った本数（5）より小さい 4 ――
/// 5 本撃てば 25、大槍 1 本は 20 で、直撃だけ見れば大槍は損になる。
/// その代わり大槍は細槍に無いものを持つ: 当たり判定の太さ（<see cref="StageScaleMultiplier"/>）、
/// 長い凍結、広い凍結範囲（<see cref="PlayerStaffVolleySpell"/> の fused〜 の設定）。
/// 融合は『威力を束ねる』のではなく、『凍らせて止める』技へ形を変える選択になる。
///
/// 数字を1箇所に置いているのは、同じ規則を3者が読むから ――
/// 撃つ側（杖）、手元の形成表示（<see cref="IceSpearFormationVfx"/>）、敵の呪文
/// （WizardFireBoltAttack）。どれか1つがずれると、浮かんでいる槍と飛ぶ槍が食い違う。
/// </summary>
public static class IceSpearFusion
{
    /// <summary>
    /// 何本の完成槍で1本の大槍に融合するか。
    ///
    /// 5 なのはスタミナの都合。満タン 100 に対して「初弾 20 ＋ 追加4本 × 20」＝ちょうど5本なので、
    /// <b>スタミナを空にすると大槍1本</b>になる。本数を数えなくても、
    /// ゲージを使い切ったかどうかで融合したかが分かる。
    /// </summary>
    public const int SpearsPerStage = 5;

    /// <summary>
    /// 大槍1本の大きさ倍率。<b>当たり判定も一緒に大きくなる</b>（見た目だけ膨らむと嘘になる）。
    ///
    /// 5本ぶんの威力を1本に集めると、外したときの損が5倍になる。
    /// 太さで当たりやすさを返さないと、融合が「損なだけの選択」になってしまう。
    /// </summary>
    public const float StageScaleMultiplier = 5f;

    /// <summary>
    /// 大槍1本の与ダメージ倍率。<b>融合に使った本数（5）より小さい</b>。
    /// 差ぶんは、大槍の太い判定・長い凍結・広い凍結範囲が返す。
    /// 細槍 5 のとき、大槍は 20。
    /// </summary>
    public const float StageDamageMultiplier = 4f;

    /// <summary>完成本数のうち、大槍になる本数。</summary>
    public static int ResolveFusedCount(int completedSpears) =>
        Mathf.Max(0, completedSpears) / SpearsPerStage;

    /// <summary>完成本数のうち、融合しきれずに細槍のまま飛ぶ本数。</summary>
    public static int ResolveRemainderCount(int completedSpears) =>
        Mathf.Max(0, completedSpears) % SpearsPerStage;
}

/// <summary>
/// 溜め表示に<b>段階（融合）</b>を伝える口。<see cref="IChargeProgressVfx"/> への追加分。
///
/// 進行度（0〜1）と本数（スタミナ溜め）だけでは、敵の呪文が
/// 「最初から一段階溜まった状態で撃つ」を絵にできない ――
/// 敵はスタミナを払わないので overcharge を 0 のまま撃つのに、
/// 出てくる弾は融合済みの大槍、という食い違いが起きる。
///
/// 実装は任意。持っていない溜め表示（火球の形成など）には何も起きない。
/// </summary>
public interface IChargeStageVfx
{
    /// <param name="stages">溜め段階。0 で素撃ち、1 で一段階ぶん融合した姿。</param>
    void OnChargeStages(float stages);
}
