using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace DungeonGen
{
    /// <summary>
    /// 層ごとに「鍵持ちの敵 1 体」と「階段部屋の扉」を必ず配置する。
    ///
    /// 鍵持ちの決め方は 2 段構え:
    ///   1. <b>既に湧いている敵から 1 体を鍵持ちに昇格させる</b>（既定）
    ///   2. その部屋に敵が居なければ、別枠で 1 体を追加生成する（フォールバック）
    ///
    /// 1 を優先する理由:
    /// 層プロファイルの enemiesPerRoomSequence / enemiesPerRoom は「部屋ごとの敵数」を
    /// 設計値として固定しているのに、鍵持ちを常に追加生成すると、その部屋だけ必ず +1 体になる。
    /// （1 層目アイス部屋が 3 体設計なのに 4 体湧いていたのがこれ）
    /// 既存の敵に <see cref="DungeonKeyholder"/> を後付けすれば、総数は設計値のまま保たれる。
    ///
    /// 2 を残す理由:
    /// 危険度ベースのスポーンは部屋に入った時に湧く遅延方式なので、層の生成時点では
    /// その部屋に敵が 1 体も存在しない。そこで諦めると鍵が存在しない層ができて詰む。
    ///
    /// 安全上の絶対規則:
    /// <b>鍵持ちの配置に失敗したら、扉は置かない。</b>
    /// 逆順にすると「開けられない層」が生まれて詰む。
    /// </summary>
    public static class DungeonFloorKeyPlacer
    {
        /// <summary>ソケットが水平（=通路の出入口）とみなす閾値。上向きの降下ソケットを除外する。</summary>
        const float HorizontalSocketMaxY = 0.5f;

        /// <summary>
        /// 既存の敵が「その部屋の敵」かを判定するときの水平方向の許容。
        /// 敵は NavMesh へ吸着した後の座標なので、部屋の bounds から僅かにはみ出ることがある。
        /// </summary>
        const float AdoptHorizontalMargin = 1.5f;

        /// <summary>同じく垂直方向の許容。段差のある部屋で床から浮く/沈むぶんを吸収する。</summary>
        const float AdoptVerticalMargin = 3f;

        public static void Apply(
            int depth,
            IReadOnlyList<DungeonModule> modules,
            DungeonLayerProfile profile,
            Transform enemyParent,
            DungeonModule entryStair,
            Vector2 doorSize,
            float doorThickness)
        {
            FloorKeyState.ResetForLayer(depth);

            // 施錠できたときだけ HUD の鍵枠を出す。
            // 先に消しておき、扉を立て終えた時点で改めて出す。
            DungeonKeySlotUI.NotifyLayerLocked(false);

            if (modules == null || modules.Count == 0 || profile == null)
                return;

            List<DungeonModule> exitStairs = CollectExitStairs(modules, entryStair);
            if (exitStairs.Count == 0)
            {
                // 出口が無い層（最下層など）は施錠しない。詰ませないことを優先する。
                Debug.Log($"[FloorKey] depth={depth} 出口階段が無いので施錠しない", enemyParent);
                return;
            }

            // 入口から遠い順に候補を並べ、置けるまで順に試す。
            // 1 部屋だけ選んで失敗したら諦める作りだと、その部屋がたまたま
            // 立ち位置を出せない形（IcicleRoom 等）だっただけで層が丸ごと施錠されなくなる。
            List<DungeonModule> keyRooms = CollectKeyholderRooms(modules, exitStairs, entryStair, depth);
            if (keyRooms.Count == 0)
            {
                Debug.LogWarning($"[FloorKey] depth={depth} 鍵持ちを置ける部屋が無い → 施錠しない", enemyParent);
                return;
            }

            // まずは既存の敵からの昇格を全候補部屋で試す。
            // 部屋ごとに「昇格 → 駄目なら追加生成」と交互にやると、遠い部屋に敵が居ないだけで
            // すぐ追加生成へ落ちてしまい、+1 体を消すという目的を達しない。
            GameObject keyholder = null;
            DungeonModule keyRoom = null;
            bool adopted = false;

            // 層を作り直した等で既に鍵持ちが居るなら、それを使う。
            // DungeonKeyholder.Active は static なので、2 体作ると片方が迷子になる。
            // 鍵を祭壇に置く層（2026-10-15・魔法仕掛けの層／静寂の層）。入口から一番遠い部屋の真ん中に置く
            if (DungeonFloorTheme.UsesKeyAltar(depth))
            {
                for (int i = 0; i < keyRooms.Count && keyholder == null; i++)
                {
                    if (keyRooms[i].kind != ModuleKind.Room || !TryResolveAltarPosition(keyRooms[i], out Vector3 altarPos))
                        continue;
                    DungeonKeyAltar altar = DungeonKeyAltar.Place(altarPos, Quaternion.identity, enemyParent, depth);
                    keyholder = altar.gameObject;
                    keyRoom = keyRooms[i];
                    adopted = true;
                }
            }

            if (keyholder == null)
                keyholder = FindExistingKeyholder(enemyParent);
            if (keyholder != null && keyRoom == null)
            {
                adopted = true;
                keyRoom = ResolveOwningRoom(keyRooms, keyholder.transform.position) ?? keyRooms[0];
            }

            // 固定編成表で「この層の鍵持ちはこの敵」と決めている層（体験版の層1＝見張り）。
            // 部屋ごとの昇格より先に、層全体からその種類の敵を探す。
            // 部屋ごとに試すと、遠い部屋のゴロツキが先に鍵持ちになってしまう（2026-10-12 の不具合）。
            if (keyholder == null)
            {
                keyholder = TryAssignForcedKeyholder(depth, keyRooms, enemyParent, out keyRoom, out bool forcedAdopted);
                if (keyholder != null)
                    adopted = forcedAdopted;
            }

            for (int i = 0; i < keyRooms.Count && keyholder == null; i++)
            {
                keyholder = TryAdoptKeyholder(keyRooms[i], enemyParent);
                if (keyholder != null)
                {
                    keyRoom = keyRooms[i];
                    adopted = true;
                }
            }

            // 遅延スポーンの層など、どの候補部屋にも敵がまだ居ない場合だけ追加生成する。
            for (int i = 0; i < keyRooms.Count && keyholder == null; i++)
            {
                keyholder = SpawnKeyholder(keyRooms[i], profile, enemyParent, depth);
                if (keyholder != null)
                    keyRoom = keyRooms[i];
            }

            if (keyholder == null)
            {
                Debug.LogWarning(
                    $"[FloorKey] depth={depth} 候補 {keyRooms.Count} 部屋すべてで鍵持ちの確保に失敗 → 施錠しない",
                    enemyParent);
                return;
            }

            // 鍵持ちを確保できた時点で「この層は施錠されている」と記録する。
            // 扉が置けたかどうかとは分ける（扉が無くても鍵は取れるので、
            // 上りゲート側の最終ガードは効かせたままにしたい）。
            // 逆にここへ来られなかった層＝鍵持ちが居ない層では、
            // 上りゲートが鍵を要求してはならない。要求すると詰む。
            FloorKeyState.SetLayerLocked(true);

            int doors = 0;
            for (int i = 0; i < exitStairs.Count; i++)
                doors += PlaceDoorsOnModule(exitStairs[i], doorSize, doorThickness);

            if (doors == 0)
            {
                // 扉が 1 枚も置けないなら鍵は意味を持たない。鍵持ちは残しても害が無いのでそのままにする。
                Debug.LogWarning($"[FloorKey] depth={depth} 扉を置ける開口が無かった", enemyParent);
                return;
            }

            DungeonKeySlotUI.NotifyLayerLocked(true);

            Debug.Log(
                $"[FloorKey] depth={depth} 鍵持ち='{keyholder.name}' 部屋='{keyRoom.name}' 扉={doors}枚"
                + $" 方式={(adopted ? "既存敵から昇格（総数±0）" : "追加生成（その部屋 +1 体）")}",
                enemyParent);
        }

        // ================================================================

        static List<DungeonModule> CollectExitStairs(
            IReadOnlyList<DungeonModule> modules,
            DungeonModule entryStair)
        {
            var result = new List<DungeonModule>();
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null || m.kind != ModuleKind.Stair || m == entryStair)
                    continue;
                result.Add(m);
            }

            return result;
        }

        /// <summary>
        /// 鍵持ちを置ける部屋を<b>入口から遠い順</b>に並べて返す。
        ///
        /// 遠い順である理由:
        /// 以前は「階段から一番遠い部屋」にしていたが、一本道の層だとそれは
        /// 入口のすぐ隣＝1 部屋目になり、開幕で鍵が手に入って扉が意味を失っていた。
        /// （1 部屋目の敵数が設計より 1 体多く見えるのもこれが原因だった）
        /// 入口から遠い＝踏破の最後に来るので、そこが層の山場になる。
        ///
        /// 1 つに絞らず並べて返す理由:
        /// 選んだ部屋が形の都合で立ち位置を出せないことがある。
        /// そこで諦めると層に鍵持ちも扉も存在しなくなり、施錠という仕組み自体が
        /// 消える。次善の部屋へ降りられるようにしておく。
        /// Room 以外（通路など）は最後に回す。置けないよりは置けたほうがよい。
        /// </summary>
        static List<DungeonModule> CollectKeyholderRooms(
            IReadOnlyList<DungeonModule> modules,
            List<DungeonModule> exitStairs,
            DungeonModule entryStair,
            int depth)
        {
            Vector3 originCenter = ResolveEntryCenter(modules, entryStair, exitStairs);

            var rooms = new List<DungeonModule>();
            var others = new List<DungeonModule>();

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null || m == entryStair)
                    continue;
                if (m.kind == ModuleKind.Stair || m.kind == ModuleKind.Boss)
                    continue;
                if (m.kind == ModuleKind.Start && depth == 0)
                    continue; // 開幕の安全地帯には置かない
                if (m.GetComponentInChildren<DungeonForcedCombatRoom>(true) != null)
                    continue; // 封鎖される部屋に入れると鍵が取り出せなくなる

                // アスレの部屋・静かな部屋には敵を出さない決まり → 後回し（2026-11-13 見回り）
                if (m.kind == ModuleKind.Room && !DungeonAthleticRooms.IsQuiet(m))
                    rooms.Add(m);
                else
                    others.Add(m);
            }

            System.Comparison<DungeonModule> farthestFirst = (a, b) =>
            {
                float da = (a.WorldBounds().center - originCenter).sqrMagnitude;
                float db = (b.WorldBounds().center - originCenter).sqrMagnitude;
                return db.CompareTo(da);
            };
            rooms.Sort(farthestFirst);
            others.Sort(farthestFirst);

            rooms.AddRange(others);
            return rooms;
        }

        /// <summary>層の入口の位置。depth0 は Start 部屋、2 層目以降は入口階段。</summary>
        static Vector3 ResolveEntryCenter(
            IReadOnlyList<DungeonModule> modules,
            DungeonModule entryStair,
            List<DungeonModule> exitStairs)
        {
            if (entryStair != null)
                return entryStair.WorldBounds().center;

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m != null && m.kind == ModuleKind.Start)
                    return m.WorldBounds().center;
            }

            // どちらも取れない層では、せめて出口階段から遠い所に置く（従来動作）。
            return exitStairs[0].WorldBounds().center;
        }

        /// <summary>
        /// 層内に既に存在する<b>生きた</b>鍵持ち。無ければ null。
        ///
        /// 非アクティブ・死亡済みを弾くのは、層を作り直した直後に
        /// Destroy 予約済み（この時点ではまだ null にならない）の旧鍵持ちを掴んで、
        /// 鍵の落ちない層を作ってしまわないため。
        /// </summary>
        static GameObject FindExistingKeyholder(Transform parent)
        {
            if (parent == null)
                return null;

            DungeonKeyholder[] found = parent.GetComponentsInChildren<DungeonKeyholder>(true);
            for (int i = 0; i < found.Length; i++)
            {
                DungeonKeyholder k = found[i];
                if (k == null || !k.gameObject.activeInHierarchy)
                    continue;

                Health health = k.GetComponentOrNull<Health>() ?? k.GetComponentInChildren<Health>(true);
                if (health != null && health.IsDead)
                    continue;

                return k.gameObject;
            }

            return null;
        }

        /// <summary>座標がどの候補部屋に属するかを返す。ログ表示用なので厳密でなくてよい。</summary>
        static DungeonModule ResolveOwningRoom(List<DungeonModule> rooms, Vector3 position)
        {
            for (int i = 0; i < rooms.Count; i++)
            {
                Bounds b = rooms[i].WorldBounds();
                if (position.x < b.min.x - AdoptHorizontalMargin || position.x > b.max.x + AdoptHorizontalMargin)
                    continue;
                if (position.z < b.min.z - AdoptHorizontalMargin || position.z > b.max.z + AdoptHorizontalMargin)
                    continue;
                return rooms[i];
            }

            return null;
        }

        /// <summary>
        /// その部屋に既に湧いている敵から 1 体を鍵持ちに昇格させる。居なければ null。
        ///
        /// 敵は層の enemyRoot 直下にフラットに並ぶ（部屋ごとの入れ子にはならない）ので、
        /// 「どの部屋の敵か」は座標で判定するしかない。
        /// DungeonRunController.PlaceFloorKeyForLayer は SpawnEnemiesForLayer の<b>後に</b>
        /// 呼ばれるので、固定数スポーンの層ならこの時点で敵は揃っている。
        ///
        /// 部屋の中心に一番近い敵を選ぶ理由:
        /// 乱数を挟むとシード固定の再現性が崩れる。中心優先なら決定的で、かつ
        /// 隅に貼り付いた敵が鍵持ちになって見つけにくくなる事故も避けられる。
        /// </summary>
        static GameObject TryAdoptKeyholder(DungeonModule room, Transform parent)
        {
            if (room == null || parent == null)
                return null;

            Bounds bounds = room.WorldBounds();
            Vector3 center = bounds.center;

            GameObject best = null;
            float bestSqr = float.MaxValue;

            // TGSデモでは鍵持ちを固定したい。優先種が部屋に居ればその中から選び、
            // 居なければ従来どおり部屋の中心に近い敵を選ぶ。
            GameObject preferred = null;
            float preferredSqr = float.MaxValue;

            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child == null || !child.gameObject.activeInHierarchy)
                    continue;

                // 二重付与の防止。層全体の重複は Apply 側の FindExistingKeyholder が見る。
                if (child.GetComponent<DungeonKeyholder>() != null)
                    continue;

                // Health が無いと OnDeath を拾えず鍵が落ちない。演出用の子オブジェクト等も弾ける。
                Health health = child.GetComponentOrNull<Health>() ?? child.GetComponentInChildren<Health>(true);
                if (health == null || health.IsDead)
                    continue;

                Vector3 p = child.position;
                if (p.x < bounds.min.x - AdoptHorizontalMargin || p.x > bounds.max.x + AdoptHorizontalMargin)
                    continue;
                if (p.z < bounds.min.z - AdoptHorizontalMargin || p.z > bounds.max.z + AdoptHorizontalMargin)
                    continue;
                if (p.y < bounds.min.y - AdoptVerticalMargin || p.y > bounds.max.y + AdoptVerticalMargin)
                    continue;

                float sqr = (p - center).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = child.gameObject;
                }

                if (TgsDemoMode.IsPreferredKeyholder(child.gameObject) && sqr < preferredSqr)
                {
                    preferredSqr = sqr;
                    preferred = child.gameObject;
                }
            }

            if ((TgsDemoMode.Enabled || TgsDemoMode.PreferWatcherKeyholder) && preferred != null)
                best = preferred;

            if (best == null)
                return null;

            // AddComponent した時点で Awake / OnEnable が走り、頭上アイコンと OnDeath 購読が入る。
            best.AddComponent<DungeonKeyholder>();
            return best;
        }

        /// <summary>
        /// 固定編成表（<see cref="TgsFixedSpawnTable.TryGetKeyholderPrefab"/>）で鍵持ちの種類が決まっている層だけ働く。
        /// 1. 候補部屋に居るその種類の敵から、入口から一番遠い 1 体を鍵持ちにする
        /// 2. 居なければ、その種類を無作為な部屋に 1 体追加して鍵持ちにする
        /// どちらも駄目なら null（呼び出し側の従来の手順へ落ちる）。
        /// </summary>
        static GameObject TryAssignForcedKeyholder(
            int depth,
            List<DungeonModule> keyRooms,
            Transform parent,
            out DungeonModule keyRoom,
            out bool adopted)
        {
            keyRoom = null;
            adopted = false;

            TgsFixedSpawnTable table = TgsFixedSpawnTable.Active;
            if (!TgsDemoMode.UseFixedSpawnTable || table == null || parent == null)
                return null;
            if (!table.TryGetKeyholderPrefab(depth, out GameObject prefab) || prefab == null)
                return null;

            // 1. 既に湧いている同じ種類の敵。keyRooms は入口から遠い順なので、index が小さいほど遠い。
            GameObject best = null;
            int bestRank = int.MaxValue;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform child = parent.GetChild(i);
                if (child == null || !child.gameObject.activeInHierarchy)
                    continue;
                if (child.GetComponent<DungeonKeyholder>() != null)
                    continue;
                if (!IsSameKind(child.gameObject, prefab))
                    continue;

                Health health = child.GetComponentOrNull<Health>() ?? child.GetComponentInChildren<Health>(true);
                if (health == null || health.IsDead)
                    continue;

                DungeonModule room = ResolveOwningRoom(keyRooms, child.position);
                if (room == null)
                    continue;

                int rank = keyRooms.IndexOf(room);
                if (rank < bestRank)
                {
                    bestRank = rank;
                    best = child.gameObject;
                    keyRoom = room;
                }
            }

            if (best != null)
            {
                best.AddComponent<DungeonKeyholder>();
                adopted = true;
                Debug.Log($"[FloorKey] depth={depth} 鍵持ちは指定の種類 '{prefab.name}'（層全体から選択）: {best.name}", best);
                return best;
            }

            // 2. 居ないので足す。Room を優先し、無作為な順で置けるまで試す。
            var order = new List<DungeonModule>();
            for (int i = 0; i < keyRooms.Count; i++)
                if (keyRooms[i] != null && keyRooms[i].kind == ModuleKind.Room)
                    order.Add(keyRooms[i]);
            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            if (order.Count == 0)
                order.AddRange(keyRooms);

            // 入口に一番近い部屋（＝1 部屋目）には足さない（2026-10-12 自分の指示）。
            // keyRooms は「Room を遠い順」→「それ以外」の並びなので、最後の Room が一番近い部屋。
            if (order.Count > 1)
            {
                for (int i = keyRooms.Count - 1; i >= 0; i--)
                {
                    if (keyRooms[i] != null && keyRooms[i].kind == ModuleKind.Room)
                    {
                        order.Remove(keyRooms[i]);
                        break;
                    }
                }
            }

            for (int i = 0; i < order.Count; i++)
            {
                if (!TryResolveSpawnPosition(order[i], out Vector3 position))
                    continue;

                GameObject instance = EnemyPrefabInstantiate.Instantiate(prefab, position, Quaternion.identity);
                if (instance == null)
                    continue;

                instance.transform.SetParent(parent, true);
                instance.name = $"{prefab.name}_Keyholder_D{depth}";
                if (instance.GetComponent<DungeonKeyholder>() == null)
                    instance.AddComponent<DungeonKeyholder>();

                keyRoom = order[i];
                Debug.Log($"[FloorKey] depth={depth} 指定の種類 '{prefab.name}' が居ないので部屋 '{order[i].name}' に足して鍵持ちにした", instance);
                return instance;
            }

            return null;
        }

        /// <summary>同じ種類の敵か。見張りは名前が変わっても AI で見分ける。</summary>
        static bool IsSameKind(GameObject go, GameObject prefab)
        {
            if (prefab.GetComponentInChildren<BeholderWatcherAI>(true) != null)
                return go.GetComponentInChildren<BeholderWatcherAI>(true) != null;

            return go.name.StartsWith(prefab.name);
        }

        static GameObject SpawnKeyholder(
            DungeonModule room,
            DungeonLayerProfile profile,
            Transform parent,
            int depth)
        {
            // 鍵持ちも深度プールから引く。層で解禁されていない敵が鍵持ちとして出ると、
            // 「この層で見たことのない敵が必須戦闘に出てくる」ことになって出現順の設計が壊れる。
            GameObject prefab = profile.RollEnemyPrefab(depth);
            if (prefab == null)
            {
                Debug.LogWarning("[FloorKey] Layer Profile から敵プレハブを引けなかった");
                return null;
            }

            if (!TryResolveSpawnPosition(room, out Vector3 position))
                return null;

            GameObject instance = Object.Instantiate(prefab, position, Quaternion.identity, parent);
            instance.name = $"{prefab.name}_Keyholder_D{depth}";

            if (instance.GetComponent<DungeonKeyholder>() == null)
                instance.AddComponent<DungeonKeyholder>();

            return instance;
        }

        /// <summary>
        /// 鍵持ちの立ち位置を決める。
        ///
        /// NavMesh に頼り切らない理由:
        /// この処理が走る時点では、その層の NavMesh はまだ<b>ベイクされただけで有効化されていない</b>
        /// （DungeonRunController は BakeNavMeshForLayer でデータを作り、
        ///  実際に NavMesh へ載せるのは後の ApplyActiveLayerNavMesh）。
        /// つまり NavMesh.SamplePosition は失敗しうるし、実際に失敗していた。
        /// そこで諦めると鍵持ちも扉も置かれず、層から施錠という仕組みごと消える。
        ///
        /// よって 3 段構えにする:
        ///   1. NavMesh に乗るならそこへ（一番正しい）
        ///   2. 床コライダーへレイキャストして着地点を取る
        ///   3. それも駄目なら部屋の床面高さをそのまま使う
        /// 2 と 3 で多少ずれても、NavMeshAgent は有効化時に自分で最寄りの
        /// NavMesh へ吸着する。<b>置けないより遥かにまし</b>。
        /// </summary>
        /// <summary>
        /// 祭壇の置き場所（10/16）。部屋の中に収まっている所だけを採る。
        /// 敵の立ち位置と同じ探し方（NavMesh を 8m で探す）だと、部屋の真ん中に床が無い・NavMesh がまだ無いときに
        /// 隣の通路の NavMesh を拾ってしまい、祭壇が通路に出ていた。
        /// </summary>
        static bool TryResolveAltarPosition(DungeonModule room, out Vector3 position)
        {
            Bounds bounds = room.WorldBounds();
            float floorY = bounds.min.y + 0.5f;
            float ex = bounds.extents.x;
            float ez = bounds.extents.z;
            const float Inset = 2.0f; // 壁際・出入口に寄りすぎない

            Vector3[] candidates =
            {
                new(bounds.center.x, floorY, bounds.center.z),
                new(bounds.center.x + ex * 0.25f, floorY, bounds.center.z),
                new(bounds.center.x - ex * 0.25f, floorY, bounds.center.z),
                new(bounds.center.x, floorY, bounds.center.z + ez * 0.25f),
                new(bounds.center.x, floorY, bounds.center.z - ez * 0.25f),
                new(bounds.center.x + ex * 0.25f, floorY, bounds.center.z + ez * 0.25f),
                new(bounds.center.x - ex * 0.25f, floorY, bounds.center.z - ez * 0.25f),
                new(bounds.center.x + ex * 0.25f, floorY, bounds.center.z - ez * 0.25f),
                new(bounds.center.x - ex * 0.25f, floorY, bounds.center.z + ez * 0.25f),
            };

            // 1. NavMesh（候補の真下・部屋の床の上だけ）
            // 部屋の Bounds の下端は床より下にあることがある（PlainRoom_Tee は 2.8m 下）。
            // 縦は広く探し、横は候補からほぼ動かないものだけ採る（隣の通路の NavMesh を拾わない）。
            // 2026-10-16: 縦 1.5m で探していたため床に届かず、2. のレイが廊下の天井に祭壇を載せていた。
            float vertical = Mathf.Max(3f, bounds.size.y);
            for (int i = 0; i < candidates.Length; i++)
            {
                if (NavMesh.SamplePosition(candidates[i], out NavMeshHit hit, vertical, NavMesh.AllAreas)
                    && HorizontallyClose(candidates[i], hit.position, 0.75f)
                    && room.ContainsWorldPositionXZ(hit.position)
                    && InsideRoom(bounds, hit.position, Inset))
                {
                    position = hit.position;
                    return true;
                }
            }

            // 2. 床へレイキャスト（部屋の内側だけ）
            // 上から最初に当たった面は天井や梁の上のことがある（廊下の天井に載った例あり）。
            // 当たった面を全部見て、一番低い上向きの面＝床を採る。
            float rayHeight = Mathf.Max(4f, bounds.size.y);
            for (int i = 0; i < candidates.Length; i++)
            {
                if (!room.ContainsWorldPositionXZ(candidates[i]))
                    continue;
                Vector3 from = new(candidates[i].x, bounds.max.y + 0.5f, candidates[i].z);
                RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, rayHeight + 2f, ~0, QueryTriggerInteraction.Ignore);
                bool found = false;
                Vector3 lowest = default;
                for (int k = 0; k < hits.Length; k++)
                {
                    RaycastHit h = hits[k];
                    if (h.normal.y <= 0.8f || !InsideRoom(bounds, h.point, Inset))
                        continue;
                    if (!found || h.point.y < lowest.y)
                    {
                        lowest = h.point;
                        found = true;
                    }
                }
                if (found)
                {
                    position = lowest + Vector3.up * 0.05f;
                    return true;
                }
            }

            position = default;
            return false;
        }

        static bool HorizontallyClose(Vector3 a, Vector3 b, float max)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz <= max * max;
        }

        static bool InsideRoom(Bounds bounds, Vector3 p, float inset)
        {
            return p.x > bounds.min.x + inset && p.x < bounds.max.x - inset
                && p.z > bounds.min.z + inset && p.z < bounds.max.z - inset
                && p.y > bounds.min.y - 1f && p.y < bounds.max.y;
        }

        static bool TryResolveSpawnPosition(DungeonModule room, out Vector3 position)
        {
            Bounds bounds = room.WorldBounds();

            // 床の高さで探す。部屋の bounds は天井まで含むので、中心の高さは宙に浮いている。
            float floorY = bounds.min.y + 0.5f;
            float ex = bounds.extents.x;
            float ez = bounds.extents.z;

            Vector3[] candidates =
            {
                new(bounds.center.x, floorY, bounds.center.z),
                new(bounds.center.x + ex * 0.35f, floorY, bounds.center.z),
                new(bounds.center.x - ex * 0.35f, floorY, bounds.center.z),
                new(bounds.center.x, floorY, bounds.center.z + ez * 0.35f),
                new(bounds.center.x, floorY, bounds.center.z - ez * 0.35f),
                new(bounds.center.x + ex * 0.35f, floorY, bounds.center.z + ez * 0.35f),
                new(bounds.center.x - ex * 0.35f, floorY, bounds.center.z - ez * 0.35f),
                bounds.center,
            };

            // 1. NavMesh
            for (int i = 0; i < candidates.Length; i++)
            {
                if (NavMesh.SamplePosition(candidates[i], out NavMeshHit hit, 8f, NavMesh.AllAreas))
                {
                    position = hit.position;
                    return true;
                }
            }

            // 2. 床へレイキャスト
            float rayHeight = Mathf.Max(4f, bounds.size.y);
            for (int i = 0; i < candidates.Length; i++)
            {
                Vector3 from = new(candidates[i].x, bounds.max.y + 0.5f, candidates[i].z);
                // 最初に当たった面だと天井・梁の上面になる → 上向きの面のうち一番低い所（祭壇と同じ・2026-11-13 見回り）
                RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, rayHeight + 2f, ~0, QueryTriggerInteraction.Ignore);
                bool found = false;
                RaycastHit floor = default;
                for (int h = 0; h < hits.Length; h++)
                {
                    if (hits[h].normal.y < 0.8f || hits[h].collider == null || hits[h].collider.attachedRigidbody != null) continue;
                    if (!found || hits[h].point.y < floor.point.y) { floor = hits[h]; found = true; }
                }
                if (found)
                {
                    position = floor.point + Vector3.up * 0.05f;
                    Debug.Log(
                        $"[FloorKey] NavMesh 未有効のため床レイキャストで立ち位置を決めた: {room.name}", room);
                    return true;
                }
            }

            // 3. 部屋の床面
            position = new Vector3(bounds.center.x, bounds.min.y + 0.05f, bounds.center.z);
            Debug.LogWarning(
                $"[FloorKey] 立ち位置を測れないので部屋の床中心に置く: {room.name}", room);
            return true;
        }

        /// <summary>野外の層の出口（ゲート部屋）にも、迷宮と同じ鍵付きの扉を立てる（2026-10-27）。</summary>
        public static int PlaceDoorsOnExit(DungeonModule stair, Vector2 doorSize, float doorThickness) =>
            stair != null ? PlaceDoorsOnModule(stair, doorSize, doorThickness) : 0;

        /// <summary>階段モジュールの水平な開口すべてに扉を立てる。</summary>
        static int PlaceDoorsOnModule(DungeonModule stair, Vector2 doorSize, float doorThickness)
        {
            List<DungeonSocket> sockets = stair.Sockets;
            if (sockets == null || sockets.Count == 0)
                return 0;

            int placed = 0;
            for (int i = 0; i < sockets.Count; i++)
            {
                DungeonSocket socket = sockets[i];
                if (socket == null)
                    continue;

                // 上向き＝上の層へ伸ばす降下ソケット。ここを塞ぐと層移動そのものが壊れる。
                if (Mathf.Abs(socket.transform.forward.y) > HorizontalSocketMaxY)
                    continue;

                // 使われずに壁で埋められた出入口。ここに立てると壁から錠前だけが飛び出す
                if (socket.ClosedByWall)
                    continue;

                if (socket.GetComponentInChildren<DungeonKeyDoor>(true) != null)
                    continue;

                var go = new GameObject("KeyDoor");
                go.transform.SetParent(socket.transform, false);
                go.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

                DungeonKeyDoor door = go.AddComponent<DungeonKeyDoor>();
                // 折れ曲がりトンネルの出入口（開口 8m・高さ 5m・2026-11-09）は扉も開口いっぱいに
                Vector2 size = socket.Doorway != null ? new Vector2(Mathf.Max(doorSize.x, 8.6f), Mathf.Max(doorSize.y, 5.4f)) : doorSize;
                door.Fit(size.x, size.y, doorThickness);
                placed++;
            }

            return placed;
        }
    }
}
