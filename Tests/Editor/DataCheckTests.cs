using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 設定データの点検。おかしな値があれば、全部の名前を並べて落ちる。
/// 数値の決まり: design/魔力とスキル_再設計.md
/// </summary>
[Category("Quick")]
public class DataCheckTests
{
    const string Root = "Assets/_Project";

    static List<PlayerSkillDefinition> AllSkills()
    {
        var list = new List<PlayerSkillDefinition>();
        foreach (string guid in AssetDatabase.FindAssets("t:PlayerSkillDefinition", new[] { Root }))
        {
            var s = AssetDatabase.LoadAssetAtPath<PlayerSkillDefinition>(AssetDatabase.GUIDToAssetPath(guid));
            if (s != null)
                list.Add(s);
        }
        return list;
    }

    /// <summary>敵プレハブ（一番上に EnemyCombatVitality があるもの）。</summary>
    static List<GameObject> AllEnemyPrefabs()
    {
        var list = new List<GameObject>();
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (go != null && go.GetComponent<EnemyCombatVitality>() != null)
                list.Add(go);
        }
        return list;
    }

    /// <summary>敵から奪える技（敵プレハブの奪取表に載っているもの）と、その敵の名前。</summary>
    static Dictionary<PlayerSkillDefinition, string> StealableSkills()
    {
        var map = new Dictionary<PlayerSkillDefinition, string>();
        foreach (GameObject enemy in AllEnemyPrefabs())
        {
            foreach (var reward in enemy.GetComponentsInChildren<EnemySkillRewardOnDeath>(true))
            {
                var so = new SerializedObject(reward);
                SerializedProperty arr = so.FindProperty("stealSkills");
                for (int i = 0; arr != null && i < arr.arraySize; i++)
                {
                    var skill = arr.GetArrayElementAtIndex(i).FindPropertyRelative("skill").objectReferenceValue as PlayerSkillDefinition;
                    if (skill != null && !map.ContainsKey(skill))
                        map[skill] = enemy.name;
                }
            }
        }
        return map;
    }

    [Test]
    public void スキルの魔力の値が正しい()
    {
        var bad = new StringBuilder();
        foreach (var s in AllSkills())
        {
            if (s.manaPerUse <= 0)
                bad.AppendLine($"{s.name}: 1 回の魔力が {s.manaPerUse}（1 以上にする）");
            if (s.manaOnAbsorb < 0)
                bad.AppendLine($"{s.name}: 吸ったときの魔力が {s.manaOnAbsorb}（0 以上にする）");
            if (s.carriesMagic && s.manaOnAbsorb <= 0)
                bad.AppendLine($"{s.name}: 奪える技なのに、吸っても魔力が入らない（manaOnAbsorb 0）");
        }
        Assert.IsTrue(bad.Length == 0, "\n" + bad);
    }

    [Test]
    public void 魔法陣を吸って覚えたら_その場で1発撃てる()
    {
        // 魔法陣を吸う = 覚える＋魔力 2 倍。それが 1 回ぶんに届かないと、覚えたのに暗いままになる。
        var bad = new StringBuilder();
        foreach (var kv in StealableSkills())
        {
            PlayerSkillDefinition s = kv.Key;
            if (!s.carriesMagic)
                continue;
            float gain = PlayerSkillAbsorbSteal.ResolveGain(s, fromCircle: true, known: false).Mana;
            if (gain + 0.001f < s.ManaUnit)
                bad.AppendLine($"{s.name}（{kv.Value}）: 魔法陣で +{gain:0}、1 回 {s.ManaUnit}");
        }
        Assert.IsTrue(bad.Length == 0, "\n" + bad);
    }

    [Test]
    public void 弾で覚える技は_覚えたその場で1発撃てる()
    {
        // 魔法陣を出さない技（learnFromCircleOnly OFF）は弾を吸って覚える。そのときの魔力は 1 倍。
        var bad = new StringBuilder();
        foreach (var kv in StealableSkills())
        {
            PlayerSkillDefinition s = kv.Key;
            if (!s.carriesMagic || s.learnFromCircleOnly)
                continue;
            float gain = PlayerSkillAbsorbSteal.ResolveGain(s, fromCircle: false, known: false).Mana;
            if (gain + 0.001f < s.ManaUnit)
                bad.AppendLine($"{s.name}（{kv.Value}）: 弾で +{gain:0}、1 回 {s.ManaUnit}");
        }
        Assert.IsTrue(bad.Length == 0, "\n" + bad);
    }

    [Test]
    public void 敵の当たり判定は_その敵自身を指す()
    {
        // 吸ったときに「誰の攻撃か」が部屋全体にならないこと（2026-10-16 の不具合）。
        var bad = new StringBuilder();
        foreach (GameObject enemy in AllEnemyPrefabs())
        {
            foreach (var hb in enemy.GetComponentsInChildren<MeleeDamageHitbox>(true))
            {
                if (hb.transform.GetComponentInParent<EnemyCombatVitality>(true) != enemy.GetComponent<EnemyCombatVitality>())
                    continue; // 中に別の敵（召喚など）を抱えている場合はその子の担当
                Transform who = EnemyAbsorbCancelUtility.ResolveSingleEnemyRoot(hb.transform);
                if (who != enemy.transform)
                    bad.AppendLine($"{enemy.name}/{hb.name}: {(who != null ? who.name : "null")} を指している");
            }
        }
        Assert.IsTrue(bad.Length == 0, "\n" + bad);
    }

    [Test]
    public void 敵の奪取表に穴がない()
    {
        var bad = new StringBuilder();
        foreach (GameObject enemy in AllEnemyPrefabs())
        {
            foreach (var reward in enemy.GetComponentsInChildren<EnemySkillRewardOnDeath>(true))
            {
                var so = new SerializedObject(reward);
                SerializedProperty arr = so.FindProperty("stealSkills");
                for (int i = 0; arr != null && i < arr.arraySize; i++)
                {
                    SerializedProperty e = arr.GetArrayElementAtIndex(i);
                    string id = e.FindPropertyRelative("attackId").stringValue;
                    var skill = e.FindPropertyRelative("skill").objectReferenceValue as PlayerSkillDefinition;
                    if (string.IsNullOrEmpty(id))
                        bad.AppendLine($"{enemy.name}: {i} 番目の攻撃 ID が空");
                    if (skill == null)
                        bad.AppendLine($"{enemy.name}: 攻撃 '{id}' の技が空");
                    else if (!skill.carriesMagic)
                        bad.AppendLine($"{enemy.name}: 攻撃 '{id}' の技 {skill.name} は魔力を帯びていない（奪えない）");
                }
            }
        }
        Assert.IsTrue(bad.Length == 0, "\n" + bad);
    }

    // 2026-11-18 夜: 設備の効果 ID は「定義したのにゲームが読まない」が黙って起きる。
    // 未接続の設備（本棚・鍛冶・転移の環・物置・円窓）の分は、まだゲームに無いので一覧に載せて許す。
    // 接続したらこの一覧から消す（消し忘れは下のテストが教える）。
    static readonly string[] KnownNotWiredStatIds =
    {
        "spell_stock", "craft_evolve", "craft_armor", "craft_tier",
        "portal_checkpoint", "carry_over_items",
    };

    /// <summary>ゲームのコードが SanctumEffects.Get / GetInt で読んでいる効果 ID（リテラルと const 経由）。</summary>
    static HashSet<string> SanctumStatIdsReadByCode()
    {
        var read = new HashSet<string>();
        var files = new List<string>();
        foreach (string f in Directory.GetFiles(Application.dataPath + "/_Project/RogueAI", "*.cs", SearchOption.AllDirectories))
        {
            string p = f.Replace('\\', '/');
            if (p.Contains("/Tests/") || p.Contains("/Editor/"))
                continue;
            files.Add(File.ReadAllText(f));
        }

        var literal = new Regex("SanctumEffects\\.Get(?:Int)?\\(\\s*\"([^\"]+)\"");
        var ident = new Regex("SanctumEffects\\.Get(?:Int)?\\(\\s*([A-Za-z_][A-Za-z0-9_]*)\\s*\\)");
        var constDef = new Regex("const\\s+string\\s+([A-Za-z_][A-Za-z0-9_]*)\\s*=\\s*\"([^\"]+)\"");

        var consts = new Dictionary<string, string>();
        foreach (string text in files)
            foreach (Match m in constDef.Matches(text))
                consts[m.Groups[1].Value] = m.Groups[2].Value;

        foreach (string text in files)
        {
            foreach (Match m in literal.Matches(text))
                read.Add(m.Groups[1].Value);
            // SanctumBed の StatHealRatio のように、定数名で渡している読み方。
            foreach (Match m in ident.Matches(text))
                if (consts.TryGetValue(m.Groups[1].Value, out string id))
                    read.Add(id);
        }
        return read;
    }

    [Test]
    public void 聖域の設備の効果は_コードが読んでいるか_未接続の一覧に載っている()
    {
        var defined = new HashSet<string>();
        foreach (var st in Resources.LoadAll<SanctumStationDefinition>("Sanctum/Stations"))
        {
            if (st == null || st.stages == null)
                continue;
            foreach (var stage in st.stages)
            {
                if (stage == null || stage.effects == null)
                    continue;
                foreach (var e in stage.effects)
                    if (e != null && !string.IsNullOrEmpty(e.statId))
                        defined.Add(e.statId);
            }
        }

        HashSet<string> read = SanctumStatIdsReadByCode();
        var notWired = new HashSet<string>(KnownNotWiredStatIds);

        var orphan = defined.Where(id => !read.Contains(id) && !notWired.Contains(id)).OrderBy(x => x).ToList();
        Assert.IsTrue(orphan.Count == 0,
            "\n定義されているのにゲームのコードが読んでいない効果 ID: " + string.Join(", ", orphan)
            + "\n（コードで SanctumEffects.Get する、または未接続の一覧に足す）");

        var nowRead = notWired.Where(id => read.Contains(id)).OrderBy(x => x).ToList();
        Assert.IsTrue(nowRead.Count == 0,
            "\n未接続の一覧に載っているが、もうコードが読んでいる効果 ID: " + string.Join(", ", nowRead)
            + "\n（接続済みなので、一覧から消す）");
    }
}
