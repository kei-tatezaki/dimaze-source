using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋の作り込みに使うプレハブをまとめたカタログ。
    /// <see cref="DungeonRoomDresser"/> から参照する。
    ///
    /// レイヤー(草原 / 地下 など)ごとに複製して中身を差し替える想定。
    /// ドレッサー側にはプレハブを直接持たせない。部屋プレハブを何十個も触らずに
    /// 「この層の見た目」を 1 アセットで切り替えたいため。
    /// </summary>
    [CreateAssetMenu(
        menuName = "RogueAI/Dungeon/Room Dressing Catalog",
        fileName = "DungeonRoomDressingCatalog")]
    public class DungeonRoomDressingCatalog : ScriptableObject
    {
        /// <summary>小物 1 種類ぶんの設定。</summary>
        [Serializable]
        public class Entry
        {
            public GameObject prefab;

            [Tooltip("抽選の重み。大きいほど出やすい。0 で出ない。")]
            [Min(0f)] public float weight = 1f;

            [Tooltip("他の小物・柱と重ならないための半径(m)。実物より気持ち大きめが安全。")]
            [Min(0.05f)] public float footprintRadius = 0.8f;

            [Tooltip("壁面からの距離(m)。壁際に置く小物だけ意味を持つ。")]
            public float wallOffset = 0.35f;

            [Tooltip("ON: 壁に背を向けて部屋の中央を向く。OFF: 向きは完全ランダム。")]
            public bool faceRoomCenter = true;

            [Tooltip("faceRoomCenter が ON のときの向きの揺らぎ(度)。")]
            [Min(0f)] public float yawJitter = 8f;

            [Tooltip("スケールの振れ幅。")]
            public Vector2 scaleRange = new Vector2(1f, 1f);

            [Tooltip("部屋の壁がこの高さ(m)以上のときだけ置く。背の高い小物が天井を突き抜けるのを防ぐ。")]
            [Min(0f)] public float requiredWallHeight;

            [Tooltip("ON: 原点がどこにあってもレンダラ境界の底を床に合わせる。\n" +
                     "アセットによって原点が中心だったり上端だったりするので、既定は ON。")]
            public bool snapToGroundByBounds = true;

            [Tooltip("ON: レンダラ境界の XZ 中心を配置点に合わせる。原点が端にあるアセット対策。")]
            public bool centerByBounds = true;

            [Tooltip("ON: NavMesh に焼かれて障害物になる(樽・檻など)。\n" +
                     "OFF: 焼かれない(草・薄い装飾など)。ここを間違えると床の NavMesh が穴だらけになる。")]
            public bool blocksNavigation = true;

            public bool IsUsable(float wallHeight) =>
                prefab != null && weight > 0f && wallHeight + 0.01f >= requiredWallHeight;
        }

        /// <summary>部屋 1 つぶんの「雰囲気」。部屋ごとに 1 つ抽選して、そのセットだけを使う。</summary>
        [Serializable]
        public class Theme
        {
            public string themeName = "Theme";

            [Min(0f)] public float weight = 1f;

            [Tooltip("壁際に並べる小物。壁の走りに沿って配置される。")]
            public List<Entry> wallProps = new List<Entry>();

            [Tooltip("床の内側に散らす小物。部屋の中央(戦闘スペース)は自動で空ける。")]
            public List<Entry> floorProps = new List<Entry>();
        }

        [Header("角・継ぎ目を隠す柱")]
        [Tooltip("壁の突き合わせと開口の脇に立てる。ランダムに 1 つ選ばれる。")]
        public List<GameObject> pillarPrefabs = new List<GameObject>();

        [Header("松明")]
        [Tooltip("壁面に一定間隔で取り付ける。ランダムに 1 つ選ばれる。")]
        public List<GameObject> torchPrefabs = new List<GameObject>();

        [Tooltip("松明に重ねる炎エフェクト。未設定でも動く(その場合はライトだけ)。")]
        public GameObject torchFlamePrefab;

        [Header("テーマ")]
        [Tooltip("部屋ごとに 1 つ抽選される。空なら小物は置かれない。")]
        public List<Theme> themes = new List<Theme>();

        // ------------------------------------------------------------------
        //  抽選
        // ------------------------------------------------------------------
        public Theme PickTheme(System.Random rng)
        {
            if (themes == null || themes.Count == 0)
                return null;

            float total = 0f;
            for (int i = 0; i < themes.Count; i++)
                if (themes[i] != null) total += Mathf.Max(0f, themes[i].weight);

            if (total <= 0f)
                return themes[0];

            float pick = (float)rng.NextDouble() * total;
            for (int i = 0; i < themes.Count; i++)
            {
                if (themes[i] == null) continue;
                pick -= Mathf.Max(0f, themes[i].weight);
                if (pick <= 0f) return themes[i];
            }
            return themes[themes.Count - 1];
        }

        /// <summary>重み付き抽選。壁の高さで弾かれた候補は除外される。</summary>
        public static Entry PickEntry(List<Entry> list, System.Random rng, float wallHeight)
        {
            if (list == null || list.Count == 0)
                return null;

            float total = 0f;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].IsUsable(wallHeight)) total += list[i].weight;

            if (total <= 0f)
                return null;

            float pick = (float)rng.NextDouble() * total;
            for (int i = 0; i < list.Count; i++)
            {
                Entry e = list[i];
                if (e == null || !e.IsUsable(wallHeight)) continue;
                pick -= e.weight;
                if (pick <= 0f) return e;
            }

            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i] != null && list[i].IsUsable(wallHeight)) return list[i];

            return null;
        }

        public static GameObject PickRandom(List<GameObject> list, System.Random rng)
        {
            if (list == null || list.Count == 0)
                return null;

            // null を飛ばして選ぶ。カタログの穴で例外を出さないため。
            int usable = 0;
            for (int i = 0; i < list.Count; i++) if (list[i] != null) usable++;
            if (usable == 0) return null;

            int target = rng.Next(usable);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == null) continue;
                if (target == 0) return list[i];
                target--;
            }
            return null;
        }
    }
}
