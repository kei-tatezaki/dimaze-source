using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// TGSデモの固定敵編成。設計: Docs/TGS2026_DemoBuild_Design.md
///
/// 抽選をやめて「どの層のどの部屋に、何を何体」を手で決めるための表。
/// ブースでは編成がブレると体験がブレるので、層ごとに全部書き切る。
///
/// <para><b>roomIndex について。</b>
/// DungeonEnemySpawnPlanner が生成順に数える部屋番号で、Start 部屋も 1 つ数える。
/// つまり Start / 部屋A / 部屋B の層なら 0 / 1 / 2 になる。
/// Start 部屋は敵スポーン自体が除外されるので、実際に書くのは 1 以降。
/// 実際の番号は Play 時のログ <c>[TGS固定編成]</c> で確認できる。</para>
///
/// <para><b>その層に1件でも登録があると、登録の無い部屋は敵ゼロになる。</b>
/// 「書いた部屋だけ湧く」＝書き忘れは静かに空部屋になるので、層まるごと書くこと。</para>
/// </summary>
[CreateAssetMenu(fileName = "TgsFixedSpawnTable", menuName = "DIMAZE/TGS/Fixed Spawn Table")]
public class TgsFixedSpawnTable : ScriptableObject
{
    [System.Serializable]
    public class RoomRoster
    {
        [Tooltip("層の深さ。0=1層目 / 2=3層目 / 4=5層目。")]
        public int depth;

        [Tooltip("部屋番号。Start 部屋も 0 として数えるので、最初の戦闘部屋は通常 1。")]
        public int roomIndex;

        [Tooltip("この部屋に置く敵。並べた順に配置され、体数はこのリストの長さそのもの。")]
        public List<GameObject> prefabs = new List<GameObject>();

        [Tooltip("ON: この部屋の先頭の敵に殻を持たせる（GorotsukiShellGuard を持つ敵だけ。剣を弾いて固まり、奪った技で崩れる）。2026-10-21")]
        public bool firstHasShell;

        [Tooltip("覚え書き。挙動には影響しない。")]
        public string note = "";
    }

    [SerializeField] List<RoomRoster> rooms = new List<RoomRoster>();

    /// <summary>
    /// 部屋を決めずに「その層のどこかの部屋」に出す敵（2026-10-12）。
    /// 層を作るたびに、抽選で埋まる部屋から 1 つを無作為に選んで、その部屋の編成に足す。
    /// </summary>
    [System.Serializable]
    public class AnyRoomSpawn
    {
        [Tooltip("層の深さ。0=1層目。")]
        public int depth;

        [Tooltip("どこかの部屋に足す敵。全部同じ部屋に入る。")]
        public List<GameObject> prefabs = new List<GameObject>();

        [Tooltip("ON: この中の先頭の敵を、その層の鍵持ちに必ずする（DungeonFloorKeyPlacer が見る）。")]
        public bool firstIsKeyholder;

        [Tooltip("覚え書き。挙動には影響しない。")]
        public string note = "";
    }

    [SerializeField] List<AnyRoomSpawn> anyRoomSpawns = new List<AnyRoomSpawn>();

    /// <summary>DungeonRunController.Awake から流し込まれる現在の表。</summary>
    public static TgsFixedSpawnTable Active;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState() => Active = null;

    /// <summary>その層に固定編成の登録が1件でもあるか。</summary>
    public bool HasDepth(int depth)
    {
        for (int i = 0; i < rooms.Count; i++)
        {
            if (rooms[i] != null && rooms[i].depth == depth)
                return true;
        }
        return false;
    }

    /// <summary>その層の「どこかの部屋に出す敵」をまとめて返す。無ければ false。</summary>
    public bool TryGetAnyRoom(int depth, out List<GameObject> prefabs)
    {
        prefabs = null;
        for (int i = 0; i < anyRoomSpawns.Count; i++)
        {
            AnyRoomSpawn a = anyRoomSpawns[i];
            if (a == null || a.depth != depth || a.prefabs == null)
                continue;

            for (int p = 0; p < a.prefabs.Count; p++)
            {
                if (a.prefabs[p] == null)
                    continue;
                prefabs ??= new List<GameObject>();
                prefabs.Add(a.prefabs[p]);
            }
        }

        return prefabs != null && prefabs.Count > 0;
    }

    /// <summary>
    /// その層の「どこかの部屋に出す敵」を、表の行ごとのまとまりで返す（2026-10-22）。
    /// 行ごとに別々の部屋を抽選する（見張りと属性のゴロツキが同じ部屋に固まらない）。
    /// </summary>
    public bool TryGetAnyRoomGroups(int depth, out List<List<GameObject>> groups)
    {
        groups = null;
        for (int i = 0; i < anyRoomSpawns.Count; i++)
        {
            AnyRoomSpawn a = anyRoomSpawns[i];
            if (a == null || a.depth != depth || a.prefabs == null)
                continue;
            List<GameObject> g = null;
            for (int p = 0; p < a.prefabs.Count; p++)
            {
                if (a.prefabs[p] == null) continue;
                g ??= new List<GameObject>();
                g.Add(a.prefabs[p]);
            }
            if (g == null) continue;
            groups ??= new List<List<GameObject>>();
            groups.Add(g);
        }
        return groups != null && groups.Count > 0;
    }

    /// <summary>その層で必ず鍵持ちにする敵のプレハブ。指定が無ければ false。</summary>
    public bool TryGetKeyholderPrefab(int depth, out GameObject prefab)
    {
        for (int i = 0; i < anyRoomSpawns.Count; i++)
        {
            AnyRoomSpawn a = anyRoomSpawns[i];
            if (a == null || a.depth != depth || !a.firstIsKeyholder || a.prefabs == null)
                continue;

            for (int p = 0; p < a.prefabs.Count; p++)
            {
                if (a.prefabs[p] != null)
                {
                    prefab = a.prefabs[p];
                    return true;
                }
            }
        }

        prefab = null;
        return false;
    }

    /// <summary>その部屋の先頭の敵に殻を持たせるか。</summary>
    public bool FirstHasShell(int depth, int roomIndex)
    {
        for (int i = 0; i < rooms.Count; i++)
        {
            RoomRoster r = rooms[i];
            if (r != null && r.depth == depth && r.roomIndex == roomIndex)
                return r.firstHasShell;
        }
        return false;
    }

    public bool TryGet(int depth, int roomIndex, out List<GameObject> prefabs)
    {
        for (int i = 0; i < rooms.Count; i++)
        {
            RoomRoster r = rooms[i];
            if (r == null || r.depth != depth || r.roomIndex != roomIndex)
                continue;

            prefabs = r.prefabs;
            return prefabs != null && prefabs.Count > 0;
        }

        prefabs = null;
        return false;
    }
}
