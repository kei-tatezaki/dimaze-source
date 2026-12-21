using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 全スキル定義の一覧。セーブから skillId でスキルを戻すときに使う（<see cref="PlayerSkillDefinitionLookup"/>）。
///
/// <para>
/// 以前は <c>Resources.FindObjectsOfTypeAll</c> だけで探していたが、あれは
/// <b>その時点でメモリに読み込まれている</b>定義しか見つけない。
/// 再開直後（拠点・層の入口）は、スキルを持つ敵がまだ出ていないので定義が読まれておらず、
/// セーブにファイアボールが入っていても空枠になって消えていた（2026-09-16 自分の報告）。
/// Resources に置いたこの一覧から参照を持つことで、いつでも必ず読める。
/// </para>
///
/// <para>
/// 中身はエディタが自動で埋める（ビルド前・メニュー DIMAZE/スキル/スキル一覧を更新）。
/// 手で並べ替える必要は無い。
/// </para>
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/Skills/Skill Definition Catalog", fileName = "PlayerSkillDefinitionCatalog")]
public sealed class PlayerSkillDefinitionCatalog : ScriptableObject
{
    /// <summary>Resources.Load に渡す名前（拡張子なし）。</summary>
    public const string ResourcePath = "PlayerSkillDefinitionCatalog";

    public List<PlayerSkillDefinition> skills = new List<PlayerSkillDefinition>();
}
