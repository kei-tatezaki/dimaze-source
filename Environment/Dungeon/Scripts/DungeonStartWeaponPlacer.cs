using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 1層の「開始部屋の出口の手前」に、最初の武器を落ちている状態で置く。
    ///
    /// <para>
    /// <b>なぜ持ち物から床へ移したか。</b>
    /// 以前は <see cref="NewGameStartingKit"/> が新規ゲームの時点で鉄の剣を鞄へ入れていた。
    /// そうすると主人公は「目を覚ました瞬間から武装している」ことになり、
    /// 起床演出の丸腰の絵と噛み合わない。床に置けば
    /// 「目を覚ます → 丸腰で立ち上がる → 剣を拾って歩き出す」という順番が画で成立する。
    /// </para>
    ///
    /// <para>
    /// <b>なぜ通路の中央ではなく出口の手前か。</b>
    /// 以前は開始部屋に一番近い通路の床中央へ置いていた。ただし通路の真ん中は
    /// 部屋を出てしばらく歩かないと視界に入らず、起床から最初の 1 本までの間が空きすぎる。
    /// 開始部屋の出口ソケットの少し内側なら、目を覚まして部屋を見回した時点で床の剣が目に入り、
    /// 拾ってそのまま出口へ抜ける動線になる。
    /// </para>
    ///
    /// <para>
    /// <b>毎回置く理由。</b> EASY の死亡復帰（<c>GameSessionState.RestartActiveRunAtCurrentFloor</c>）は
    /// 層を作り直したうえで持ち物を<b>その階層に入った瞬間</b>まで巻き戻す。
    /// つまり 1 層で拾った剣は死ぬと持ち物から消える。ここで「一度置いたらもう置かない」
    /// という旗を持たせると、1 層で死んだ瞬間に丸腰で詰む。
    /// 層を作るたびに無条件で置くのが、巻き戻しと辻褄の合う唯一の作りになる。
    /// </para>
    ///
    /// <para>
    /// <b>既知の割り切り。</b> ギルドから 1 層を選び直して再出撃すると、
    /// 既に剣を持っていてももう 1 本落ちている。所持判定を生成時点で行えないため
    /// （<c>RunSaveRuntimeBridge.TryApplyActiveSlotToRuntime</c> は層の生成より<b>後</b>に走るので、
    /// この時点の ItemBox はまだ空）、ここでは判定せず置く方に倒している。
    /// 増えるのは最下位の武器 1 本なので、丸腰で詰むより害が小さい。
    /// </para>
    /// </summary>
    public static class DungeonStartWeaponPlacer
    {
        /// <summary>床に置く武器の ItemId。</summary>
        public const string StartWeaponItemId = "iron_Sword";

        /// <summary>この深度でだけ置く。0 が 1 層。</summary>
        const int PlaceAtDepth = 0;

        /// <summary>床から浮かせる高さ。ドロップは自分で落下して落ち着くので、少し浮かせてよい。</summary>
        const float SpawnHeightAboveFloor = 0.4f;

        /// <summary>
        /// 出口ソケットから部屋の内側へ戻す距離。
        /// 扉枠・封鎖壁の厚みに埋まらず、かつ部屋の中央から見て「出口の手前」と読める程度に取る。
        /// </summary>
        const float ExitInsetFromSocket = 1.6f;

        /// <summary>
        /// ソケット同士がこの距離より近ければ「実際に接続されている出口」とみなす。
        /// 生成器は接続時に両モジュールのソケットを重ね合わせるので、
        /// 本来はほぼ 0 になる。継ぎ目の誤差を吸収するだけの余裕。
        /// </summary>
        const float ConnectedSocketTolerance = 1.5f;

        public static void Apply(int depth, IReadOnlyList<DungeonModule> modules, Transform lootParent)
        {
            if (depth != PlaceAtDepth)
                return;

            if (modules == null || modules.Count == 0)
                return;

            // 層を作り直した直後などで既に落ちているなら二重に置かない。
            if (HasAlreadyPlacedWeapon(lootParent))
                return;

            GameObject prefab = WorldDropPrefabResolver.ResolveByItemId(StartWeaponItemId);
            if (prefab == null)
            {
                Debug.LogWarning(
                    $"[StartWeapon] DropItem を解決できないので最初の武器を置けません: itemId='{StartWeaponItemId}'",
                    lootParent);
                return;
            }

            if (!TryResolvePlacement(modules, out Vector3 position, out DungeonModule host))
            {
                Debug.LogWarning("[StartWeapon] 置ける床が見つからないので最初の武器を置けません。", lootParent);
                return;
            }

            GameObject instance = VfxPrefabUtility.Instantiate(prefab, position, Quaternion.identity);
            if (instance == null)
                return;

            instance.name = $"StartWeapon_{StartWeaponItemId}";
            if (lootParent != null)
                instance.transform.SetParent(lootParent, true);

            // レア度を固定する。ここを空けると層の深さ抽選に乗り、
            // 1 層目の最初の 1 本なのにレア度が振れて、以後の武器の物差しが崩れる。
            WorldDroppedItem drop = instance.GetComponent<WorldDroppedItem>();
            if (drop != null)
                drop.ConfigureWeaponRarity(ItemRarity.Common, WeaponRarityRules.NeutralRoll);

            Debug.Log(
                $"[StartWeapon] depth={depth} 最初の武器を配置: '{host.name}' {position.ToString("F2")}",
                instance);
        }

        // ================================================================

        /// <summary>この層のルート配下に、既に最初の武器が落ちているか。</summary>
        static bool HasAlreadyPlacedWeapon(Transform lootParent)
        {
            if (lootParent == null)
                return false;

            foreach (WorldDroppedItem drop in lootParent.GetComponentsInChildren<WorldDroppedItem>(true))
            {
                if (drop != null && drop.ItemId == StartWeaponItemId)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 開始部屋の出口ソケットの少し内側を返す。
        ///
        /// <para>
        /// 開始部屋が無い層・出口ソケットが取れない層（手置き層・テスト層）でも丸腰にはしたくないので、
        /// 従来どおり 通路 → 接合 → それ以外 の順で最寄りモジュールの床中央へ落とす。
        /// </para>
        /// </summary>
        static bool TryResolvePlacement(
            IReadOnlyList<DungeonModule> modules,
            out Vector3 position,
            out DungeonModule picked)
        {
            position = Vector3.zero;
            picked = null;

            DungeonModule start = FindStartModule(modules);
            if (start != null && TryResolveStartRoomExitPoint(start, modules, out position))
            {
                picked = start;
                return true;
            }

            Vector3 origin = start != null
                ? start.GetMinimapFootprintBounds().center
                : modules[0].WorldBounds().center;

            picked = FindNearest(modules, start, origin, ModuleKind.Corridor)
                ?? FindNearest(modules, start, origin, ModuleKind.Junction)
                ?? FindNearest(modules, start, origin, null);

            if (picked == null)
                return false;

            return TryResolveFloorPointAt(picked.GetMinimapFootprintBounds().center, picked, out position);
        }

        static DungeonModule FindStartModule(IReadOnlyList<DungeonModule> modules)
        {
            for (int i = 0; i < modules.Count; i++)
            {
                if (modules[i] != null && modules[i].kind == ModuleKind.Start)
                    return modules[i];
            }

            return null;
        }

        /// <summary>
        /// 開始部屋の出口ソケットから <see cref="ExitInsetFromSocket"/> m だけ室内へ戻した床点を返す。
        /// </summary>
        static bool TryResolveStartRoomExitPoint(
            DungeonModule start,
            IReadOnlyList<DungeonModule> modules,
            out Vector3 position)
        {
            position = Vector3.zero;

            DungeonSocket exit = FindConnectedExitSocket(start, modules);
            if (exit == null)
                return false;

            // ソケットの forward は「外向き＝接続方向」の規約。
            // 水平成分だけ使って部屋の内側へ戻す（斜めに置かれたソケットで高さが跳ねないように）。
            Vector3 outward = exit.transform.forward;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.0001f)
                return false;
            outward.Normalize();

            Vector3 probe = exit.DoorPosition - outward * (exit.Doorway != null ? 2f : ExitInsetFromSocket);

            // 内側へ戻した点が床の外に出る形（極端に浅い部屋・変形部屋）なら部屋の中心へ寄せる。
            // 壁の中に置いて拾えなくなるより、中央に転がっている方がまし。
            if (!start.ContainsWorldPositionXZ(probe))
            {
                Bounds footprint = start.GetMinimapFootprintBounds();
                probe = new Vector3(footprint.center.x, probe.y, footprint.center.z);
            }

            return TryResolveFloorPointAt(probe, start, out position);
        }

        /// <summary>
        /// 開始部屋のソケットのうち、他モジュールのソケットと重なっているものを返す。
        ///
        /// <para>
        /// 生成器は接続時に双方のソケットを重ね合わせるので、相手側ソケットとほぼ同位置にあるものが
        /// 「実際に通路へ繋がっている出口」になる。行き止まりを塞いだ未使用ソケットはここで落ちる。
        /// 開始部屋の出口が複数ある層では、最も重なりの良い 1 つを選ぶ。
        /// </para>
        /// </summary>
        static DungeonSocket FindConnectedExitSocket(
            DungeonModule start,
            IReadOnlyList<DungeonModule> modules)
        {
            DungeonSocket best = null;
            float bestSqr = ConnectedSocketTolerance * ConnectedSocketTolerance;

            List<DungeonSocket> mineList = start.Sockets;
            for (int s = 0; s < mineList.Count; s++)
            {
                DungeonSocket mine = mineList[s];
                if (mine == null)
                    continue;

                for (int i = 0; i < modules.Count; i++)
                {
                    DungeonModule other = modules[i];
                    if (other == null || other == start)
                        continue;

                    List<DungeonSocket> theirList = other.Sockets;
                    for (int t = 0; t < theirList.Count; t++)
                    {
                        DungeonSocket theirs = theirList[t];
                        if (theirs == null)
                            continue;

                        float sqr = (theirs.transform.position - mine.transform.position).sqrMagnitude;
                        if (sqr < bestSqr)
                        {
                            bestSqr = sqr;
                            best = mine;
                        }
                    }
                }
            }

            return best;
        }

        /// <summary>kind が null なら種別を問わない（開始部屋と階段・ボスは常に除く）。</summary>
        static DungeonModule FindNearest(
            IReadOnlyList<DungeonModule> modules,
            DungeonModule start,
            Vector3 origin,
            ModuleKind? kind)
        {
            DungeonModule best = null;
            float bestSqr = float.MaxValue;

            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null || m == start)
                    continue;
                if (m.kind == ModuleKind.Start || m.kind == ModuleKind.Stair || m.kind == ModuleKind.Boss)
                    continue;
                if (kind.HasValue && m.kind != kind.Value)
                    continue;

                float sqr = (m.GetMinimapFootprintBounds().center - origin).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = m;
                }
            }

            return best;
        }

        /// <summary>
        /// 指定した XZ 位置で、そのモジュールの床の少し上を返す。
        ///
        /// <para>
        /// NavMesh には頼らない。<see cref="DungeonFloorKeyPlacer"/> と同じ理由で、
        /// この時点の層の NavMesh はベイクされただけで有効化されておらず、
        /// SamplePosition は失敗しうる。床コライダーへのレイキャストで足りる。
        /// </para>
        /// </summary>
        static bool TryResolveFloorPointAt(Vector3 probe, DungeonModule module, out Vector3 position)
        {
            Bounds floor = module.GetMinimapFootprintBounds();
            Vector3 from = new(probe.x, floor.max.y + 3f, probe.z);

            if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, floor.size.y + 8f,
                    ~0, QueryTriggerInteraction.Ignore))
            {
                position = hit.point + Vector3.up * SpawnHeightAboveFloor;
                return true;
            }

            // 床メッシュの上端をそのまま使う。ドロップは重力で落ちて落ち着くので多少高くてよい。
            position = new Vector3(probe.x, floor.max.y + SpawnHeightAboveFloor, probe.z);
            return true;
        }
    }
}
