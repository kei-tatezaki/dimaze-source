using UnityEngine;

/// <summary>
/// 敵から落ちる素材（2026-11-13 夜・本人「武器とかごろつきの殻などの素材をアイテムにして、ちゃんと落ちるようにする」）。
///
/// <para>
/// 敵のプレハブ（EnemyLootDropper の一覧）は触らずに、出た時（Awake）にここで落とす物を足す。数字は仮。
/// </para>
/// <list type="bullet">
/// <item><b>ゴロツキの殻</b>（素材・<see cref="ShellItemId"/>）: ゴロツキ 1 個、ゴロツキ主 3 個、子ゴロツキ 30%。殻は割れない（最小版）ので、倒した時に剥がれて落ちる</item>
/// <item><b>虚ろの核</b>（素材・<see cref="WizardCoreItemId"/>）: ウィザード（業火・氷結）が 1 つ。頭の中で渦巻いていた黒い核
/// （本人 20:41「ウィザードは杖落とさないよ？ 別にウィザードの素材をドロップする様にしたい」→ 杖はやめた）</item>
/// </list>
/// 素材の使い道（合成・聖域の修繕）はまだ。今は売れるだけ（売値は道具データ）。
/// 設計: design/素材とドロップ_設計_1113.md
/// </summary>
public static class MaterialDropRules
{
    public const string ShellItemId = "gorotsuki_shell";
    public static bool Enabled = true;
    public const string WizardCoreItemId = "wizard_core";
    public static float WizardCoreChance = 1f;
    public static float KidShellChance = 0.3f;

    /// <summary>EnemyLootDropper.Awake から。名前で敵の種類を見分ける（プレハブ名＝ゴロツキ／ゴロツキ_炎／ゴロツキ主／Wizard_Trash／Wizard_Trash_Red …）。</summary>
    public static void Apply(EnemyLootDropper dropper)
    {
        if (!Enabled || dropper == null) return;
        string n = dropper.gameObject.name;
        if (n.Contains("ゴロツキ"))
        {
            if (WorldDropPrefabResolver.ResolveByItemId(ShellItemId) == null) return;   // まだ道具が作られていない（ビルダー未実行）
            if (n.Contains("主")) dropper.EnsureDropItemId(ShellItemId, 3, 1f);
            else if (n.Contains("子")) dropper.EnsureDropItemId(ShellItemId, 1, KidShellChance);
            else dropper.EnsureDropItemId(ShellItemId, 1, 1f);
        }
        else if (n.StartsWith("Wizard_Trash"))
        {
            if (WorldDropPrefabResolver.ResolveByItemId(WizardCoreItemId) == null) return;
            dropper.EnsureDropItemId(WizardCoreItemId, 1, WizardCoreChance);
        }
    }
}
