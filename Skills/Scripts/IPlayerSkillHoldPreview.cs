/// <summary>
/// 押している間に「ここに出る」を見せる効果（<see cref="PlayerSkillDefinition.fireOnRelease"/> の技）。
/// 撃ち手（PlayerSwordQiSkill）が、押している間の毎フレーム <see cref="UpdateHoldPreview"/> を呼び、
/// 離して撃つ直前・中断したときに <see cref="HideHoldPreview"/> を呼ぶ。
/// 見せる位置は、実際に出す位置と<b>同じ式</b>で解くこと（予兆と実物がずれないように）。
/// </summary>
public interface IPlayerSkillHoldPreview
{
    void UpdateHoldPreview(in PlayerAimPreviewContext context);
    void HideHoldPreview();
}
