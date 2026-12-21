using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋の型の抽選（2026-10-01）。
    ///
    /// 敵を 1 体ずつ引くと、同じ部屋に何が並ぶかを誰も決めていない。
    /// 層2で「氷結＋見張り＋業火」のような重い部屋が偶然できて、急に難しくなっていた。
    ///
    /// ここでは先に「部屋の型」（慣らし・吸わせ・盾 …）を引き、中身はその型の範囲で引く。
    /// 抽選のやり方は firstDepth 以降のどの層でも同じで、深さで変わるのは型の出やすさ（weightByDepth）だけ。
    /// 新しい敵を足すときは、その敵が入る型を足す（または既存の型の候補に混ぜる）。
    /// </summary>
    [CreateAssetMenu(fileName = "DungeonRoomTemplatePool", menuName = "Dungeon/Room Template Pool")]
    public class DungeonRoomTemplatePool : ScriptableObject
    {
        [System.Serializable]
        public class Slot
        {
            [Tooltip("メモ用の名前（例: 取り巻き）。")]
            public string label;
            [Tooltip("この枠に入る候補。1 体ごとに候補から等確率で引く。")]
            public List<GameObject> candidates = new List<GameObject>();
            [Min(0)] public int min = 1;
            [Min(0)] public int max = 1;
        }

        [System.Serializable]
        public class Template
        {
            [Tooltip("保証の指定に使う ID（英数字）。")]
            public string id;
            public string displayName;
            [Tooltip("この型でプレイヤーに何を感じてほしいか。調整するときの基準。")]
            [TextArea(1, 3)] public string intent;
            public List<Slot> slots = new List<Slot>();
            [Tooltip("層ごとの出やすさ。要素番号＝depth（0=1層目、1=2層目）。\n" +
                     "最後の要素より深い層は最後の値を使う。0 ならその層では出ない。")]
            public List<float> weightByDepth = new List<float>();

            public float WeightAt(int depth)
            {
                if (weightByDepth == null || weightByDepth.Count == 0 || depth < 0)
                    return 0f;
                int i = Mathf.Min(depth, weightByDepth.Count - 1);
                return Mathf.Max(0f, weightByDepth[i]);
            }
        }

        [System.Serializable]
        public class Guarantee
        {
            [Tooltip("この depth の層で（0=1層目）。")]
            [Min(0)] public int depth;
            [Tooltip("この番号の戦闘部屋を（1 始まり。生成順なので小さいほど入口に近い）。")]
            [Min(1)] public int battleRoomIndex = 1;
            [Tooltip("必ずこの型にする。")]
            public string templateId;
            [TextArea(1, 2)] public string note;
        }

        [Tooltip("この depth 以降の層で使う（0=1層目）。それより浅い層は従来の抽選・固定編成。")]
        [Min(0)] public int firstDepth = 1;
        public List<Template> templates = new List<Template>();
        [Tooltip("特定の層の特定の部屋を、必ずある型にする。初めて会う敵を分かりやすい部屋で見せるため。")]
        public List<Guarantee> guarantees = new List<Guarantee>();

        public bool AppliesTo(int depth) => depth >= firstDepth && templates != null && templates.Count > 0;

        public Template FindById(string id)
        {
            if (string.IsNullOrEmpty(id) || templates == null)
                return null;
            for (int i = 0; i < templates.Count; i++)
            {
                if (templates[i] != null && templates[i].id == id)
                    return templates[i];
            }
            return null;
        }

        /// <summary>この部屋の型を決める。保証があればそれ、無ければ重みで抽選。</summary>
        public Template Pick(int depth, int battleRoomIndex, out bool guaranteed)
        {
            guaranteed = false;
            if (guarantees != null)
            {
                for (int i = 0; i < guarantees.Count; i++)
                {
                    Guarantee g = guarantees[i];
                    if (g == null || g.depth != depth || g.battleRoomIndex != battleRoomIndex)
                        continue;
                    Template t = FindById(g.templateId);
                    if (t != null)
                    {
                        guaranteed = true;
                        return t;
                    }
                    Debug.LogWarning($"[部屋の型] 保証の型 '{g.templateId}' が見つからない（depth={depth} 部屋{battleRoomIndex}）。抽選にする。", this);
                }
            }

            // 区切りの最初の層の 1 つ目の戦闘部屋＝新しい敵の顔見せ（FloorSectionPlan・2026-11-14）
            string sectionFirst = FloorSectionPlan.GuaranteedTemplate(depth, battleRoomIndex);
            if (!string.IsNullOrEmpty(sectionFirst))
            {
                Template st = FindById(sectionFirst);
                if (st != null) { guaranteed = true; return st; }
            }

            return RollTemplate(depth);
        }

        public Template RollTemplate(int depth)
        {
            if (templates == null)
                return null;

            float total = 0f;
            for (int i = 0; i < templates.Count; i++)
            {
                if (templates[i] != null && FloorSectionPlan.TemplateAllowed(templates[i].id, depth))
                    total += templates[i].WeightAt(depth);
            }
            if (total <= 0f)
                return null;

            float roll = Random.Range(0f, total);
            for (int i = 0; i < templates.Count; i++)
            {
                Template t = templates[i];
                if (t == null)
                    continue;
                float w = FloorSectionPlan.TemplateAllowed(t.id, depth) ? t.WeightAt(depth) : 0f;   // その型を解く区切りより前は出さない
                if (w <= 0f)
                    continue;
                roll -= w;
                if (roll <= 0f)
                    return t;
            }
            return null;
        }

        /// <summary>型の中身を引く。枠ごとに min〜max 体、1 体ずつ候補から引く。</summary>
        public List<GameObject> RollRoster(Template template)
        {
            var roster = new List<GameObject>();
            if (template?.slots == null)
                return roster;

            for (int s = 0; s < template.slots.Count; s++)
            {
                Slot slot = template.slots[s];
                if (slot?.candidates == null || slot.candidates.Count == 0)
                    continue;

                int lo = Mathf.Max(0, slot.min);
                int hi = Mathf.Max(lo, slot.max);
                int count = Random.Range(lo, hi + 1);
                for (int n = 0; n < count; n++)
                {
                    GameObject pick = null;
                    for (int attempt = 0; attempt < slot.candidates.Count && pick == null; attempt++)
                        pick = slot.candidates[Random.Range(0, slot.candidates.Count)];
                    if (pick != null)
                        roster.Add(pick);
                }
            }
            return roster;
        }
    }
}
