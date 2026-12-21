using System;
using UnityEngine;

/// <summary>
/// 武器ごとの攻撃のタイミング（2026-10-11）。<see cref="ItemData.comboTiming"/> に入れた武器は、装備したときに
/// <see cref="SimpleSwordAttack"/> がこの値を段（1〜3 撃目）ごとに使う。入れていない武器は今までどおりプレイヤーの既定値。
/// <para>
/// 前は刀の値が刀専用のスクリプト（KatanaFx）の中に直接書いてあり、ほかの武器は数値を変えられなかった。
/// 新しい武器も、ここに数値を入れるだけで当たり判定・次の攻撃の受付・踏み込みを合わせられる。
/// 当たり判定の時間は、剣筋の記録（<see cref="SlashArcProfile"/>）から入れることもできる（ItemData の画面のボタン）。
/// </para>
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/武器/攻撃のタイミング (WeaponComboTiming)", fileName = "ComboTiming_")]
public sealed class WeaponComboTiming : ScriptableObject
{
    [Serializable]
    public sealed class Stage
    {
        public string label;
        [Tooltip("当たり判定が出る時間（段の再生位置 0〜1）。どちらかが負ならプレイヤーの既定値")]
        public Vector2 hitWindow = new Vector2(-1f, -1f);
        [Tooltip("次の攻撃を受け付け始める時間（0〜1）。負ならプレイヤーの既定値")]
        public float comboGate = -1f;
        [Tooltip("刃が走り出す時間（0〜1）。振りの音・軌跡をここで出す。負なら攻撃の出だし")]
        public float swingStart = -1f;
        [Tooltip("踏み込みの距離の倍率（プレイヤーの段別の値に掛ける）")]
        [Min(0f)] public float lungeScale = 1f;
        [Tooltip("踏み込みの加速の倍率（大きいほど一気に出る）")]
        [Min(0.1f)] public float lungeAccelScale = 1f;
        [Tooltip("踏み込みの時間の倍率（小さいほど速く踏み込んで止まる）")]
        [Range(0.1f, 4f)] public float lungeDurationScale = 1f;
        [Tooltip("踏み込みの埃を出さない")]
        public bool disableStepDust;
        [Tooltip("この段は回避でしか切れない（スキルでは切れない）")]
        public bool dodgeOnlyCancel;
    }

    [Tooltip("1〜3 撃目")]
    public Stage[] stages = { new Stage { label = "1 撃目" }, new Stage { label = "2 撃目" }, new Stage { label = "3 撃目" } };

    public Stage Get(int stage) => stages != null && stage >= 0 && stage < stages.Length ? stages[stage] : null;
}

/// <summary>
/// 武器のスクリプトが、データのタイミングを状況で上書きしたいとき（刀: 連打の早回し納刀の間は 2 撃目から本体に進ませない）。
/// 武器の物（装備した武器の子）に付ける。<see cref="SimpleSwordAttack.RefreshWeaponComboTiming"/> のたびに呼ばれる。
/// </summary>
public interface IWeaponComboTimingOverride
{
    void ModifyStageTiming(int stage, ref float hitMin, ref float hitMax, ref float comboGate);
}

/// <summary>
/// ダッシュ攻撃（走りながらの初撃）を、共通の突きではなくコンボの段にする武器（2026-10-12）。
/// 例: 刀はダッシュ攻撃で 3 撃目の居合いを出す。武器のスクリプト（装備の子）に付ける。
/// </summary>
public interface IWeaponDashAttackOverride
{
    /// <summary>true なら、ダッシュ攻撃の代わりにこの段（0 = 1 段目）を普通に振る。</summary>
    bool TryGetDashAttackComboStage(out int comboStageIndex);
}
