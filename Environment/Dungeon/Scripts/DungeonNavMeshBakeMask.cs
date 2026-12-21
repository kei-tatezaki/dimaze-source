using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace DungeonGen
{
    /// <summary>
    /// NavMesh ベイク直前に「床以外のメッシュ」を NotWalkable でマークする。
    ///
    /// ■ 何のために要るのか
    /// <see cref="DungeonRunController"/> のベイクは
    /// <see cref="NavMeshCollectGeometry.RenderMeshes"/> ／ layerMask = Everything なので、
    /// 壁・天井・梁・アーチの描画メッシュがそのまま焼き対象になる。
    /// 天井の「上面」は頭上が開いていてクリアランス無限なので、Unity は平然と天井の上に
    /// NavMesh を張る。壁の上端も同様。その結果、敵のスポーン座標解決や
    /// <see cref="NavMeshAgentSnapUtility"/> の吸着が屋根の上を掴み、
    /// 敵がダンジョンの外に湧いたように見える。
    ///
    /// ■ なぜ ignoreFromBuild ではなく overrideArea なのか
    /// ignoreFromBuild で壁を焼き対象から外すと、壁が障害物でなくなり
    /// NavMesh が床の端まで（＝壁の内部まで）広がってしまう。
    /// NotWalkable は「ジオメトリとしては拾うが、その上は歩けない」なので、
    /// 壁は障害物のまま残しつつ上面の NavMesh だけを消せる。
    ///
    /// ■ 既存の NavMeshModifier は壊さない
    /// 壺・草・宝箱・松明などは各スクリプトが自前で
    /// <see cref="NavMeshModifier.ignoreFromBuild"/> を宣言している。
    /// それらの配下は意図が既にあるものとして触らない。
    /// </summary>
    public static class DungeonNavMeshBakeMask
    {
        const string NotWalkableAreaName = "Not Walkable";

        /// <summary>Unity 組み込みの NotWalkable エリア index。名前引きに失敗したときの保険。</summary>
        const int NotWalkableAreaFallback = 1;

        static int cachedNotWalkableArea = -1;

        /// <summary>床マーカーの縁ぴったりを「またいでいる」と認めるための許容幅(m)。</summary>
        const float MarkerSpanTolerance = 0.2f;

        /// <summary>床マーカーの真上に乗っていると認める、メッシュ自身の水平被覆率。</summary>
        const float MarkerCoverageThreshold = 0.6f;

        /// <summary>床マーカーの天面より上にあると見なす余裕(m)。</summary>
        const float MarkerTopSlack = 0.05f;

        static readonly List<Bounds> markerBoundsBuffer = new List<Bounds>(8);

        static int NotWalkableArea
        {
            get
            {
                if (cachedNotWalkableArea >= 0)
                    return cachedNotWalkableArea;

                int area = NavMesh.GetAreaFromName(NotWalkableAreaName);
                cachedNotWalkableArea = area >= 0 ? area : NotWalkableAreaFallback;
                return cachedNotWalkableArea;
            }
        }

        /// <summary>
        /// 層内の全モジュールに対してマスクを適用する。ベイクの直前に 1 回呼ぶ。
        /// 同じモジュールへ二重に呼んでも安全（既に Modifier があるものは触らない）。
        /// </summary>
        /// <param name="modules">対象モジュール。</param>
        /// <param name="walkableNameKeywords">
        /// 床名でなくても歩けるままにしたいメッシュ名の部分一致キーワード。
        /// null／空なら「床メッシュだけが歩ける」厳密モードになる。
        /// </param>
        /// <returns>NotWalkable にしたレンダラの数。</returns>
        /// <param name="floorMarkers">
        /// <see cref="EnableFloorRenderersForBake"/> が一時的に有効化した「見えない床マーカー」。
        /// このマーカーを丸ごとまたいでいる非床メッシュ（洞窟通路の筒など）は、
        /// NotWalkable ではなく焼き対象そのものから外す。理由は <see cref="IsSupersededByFloorMarker"/>。
        /// null のときは「今 enabled == false の床レンダラ」をマーカーと見なす。
        /// </param>
        public static int Apply(
            IReadOnlyList<DungeonModule> modules,
            IReadOnlyList<string> walkableNameKeywords = null,
            IReadOnlyList<MeshRenderer> floorMarkers = null)
        {
            if (modules == null || modules.Count == 0)
                return 0;

            var buffer = new List<MeshRenderer>(64);
            int marked = 0;
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module == null)
                    continue;

                marked += ApplyToModule(module, walkableNameKeywords, buffer, floorMarkers);
            }

            return marked;
        }

        /// <summary>
        /// 無効化されている床マーカーの MeshRenderer を一時的に有効化する。
        ///
        /// ■ なぜ要るのか
        /// <see cref="UnityEngine.AI.NavMeshCollectGeometry.RenderMeshes"/> のベイクは
        /// enabled == false の MeshRenderer を収集しない。
        /// モジュール Prefab の床マーカー（見た目には出さない薄板）は Renderer を切ってあるため、
        /// そのままでは「歩ける床」がベイクに 1 枚も渡らない。
        /// 結果として <see cref="Apply"/> が壁・天井を NotWalkable にした分だけが残り、
        /// 部屋全体の NavMesh 面積が 0 になる（StoneBallRoom で実測 0.0 m2）。
        ///
        /// ベイクは同期呼び出しなので、有効化 → BuildNavMesh → <see cref="RestoreRenderers"/> を
        /// 同一フレーム内で完結させれば描画には一切出ない。
        /// </summary>
        /// <returns>呼び出し側が <see cref="RestoreRenderers"/> に渡す復元対象。</returns>
        public static List<MeshRenderer> EnableFloorRenderersForBake(
            IReadOnlyList<DungeonModule> modules)
        {
            var restored = new List<MeshRenderer>();
            if (modules == null || modules.Count == 0)
                return restored;

            var buffer = new List<MeshRenderer>(64);
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module == null)
                    continue;

                buffer.Clear();
                module.GetComponentsInChildren(true, buffer);
                for (int j = 0; j < buffer.Count; j++)
                {
                    MeshRenderer renderer = buffer[j];
                    if (renderer == null || renderer.enabled)
                        continue;

                    if (!DungeonModule.IsFloorRenderer(renderer))
                        continue;

                    if (renderer.GetComponent<MeshFilter>() == null)
                        continue;

                    renderer.enabled = true;
                    restored.Add(renderer);
                }
            }

            return restored;
        }

        /// <summary>
        /// <see cref="EnableFloorRenderersForBake"/> で有効化したレンダラを元に戻す。
        /// ベイク直後、同一フレーム内で必ず呼ぶこと。
        /// </summary>
        public static void RestoreRenderers(List<MeshRenderer> restored)
        {
            if (restored == null)
                return;

            for (int i = 0; i < restored.Count; i++)
            {
                if (restored[i] != null)
                    restored[i].enabled = false;
            }

            restored.Clear();
        }


        static int ApplyToModule(
            DungeonModule module,
            IReadOnlyList<string> walkableNameKeywords,
            List<MeshRenderer> buffer,
            IReadOnlyList<MeshRenderer> floorMarkers)
        {
            buffer.Clear();
            module.GetComponentsInChildren(true, buffer);
            if (buffer.Count == 0)
                return 0;

            // 固定ボス層の円形ボス部屋は床・壁が 1 枚の Geometry に焼き込まれていて、床名のメッシュが無い。
            // ここでマスクをかけると部屋ごと NotWalkable になりボスが動けなくなるので、
            // 以前（ボス部屋が DungeonModule を持っていなかった頃）と同じく手を付けずに焼く。
            // ボス部屋に DungeonModule を付けたのはミニマップと探索判定に載せるためだけ。
            if (module.kind == ModuleKind.Boss && !HasFloorMeshRenderer(buffer))
                return 0;

            markerBoundsBuffer.Clear();
            CollectFloorMarkerBounds(buffer, floorMarkers, markerBoundsBuffer);

            int marked = 0;
            int walkable = 0;
            int considered = 0;
            int ignored = 0;

            for (int i = 0; i < buffer.Count; i++)
            {
                MeshRenderer renderer = buffer[i];
                if (renderer == null)
                    continue;

                // MeshFilter が無いものは RenderMeshes ベイクが拾わない。触るだけ無駄。
                if (renderer.GetComponent<MeshFilter>() == null)
                    continue;

                // 壺・草・宝箱など、既に焼き方が宣言されている枝には手を出さない。
                if (IsGovernedByExistingModifier(renderer.transform, module.transform))
                    continue;

                considered++;

                if (IsWalkable(renderer, walkableNameKeywords))
                {
                    walkable++;
                    continue;
                }

                if (IsSupersededByFloorMarker(renderer.bounds, markerBoundsBuffer))
                {
                    var ignore = renderer.gameObject.AddComponent<NavMeshModifier>();
                    ignore.ignoreFromBuild = true;
                    ignore.applyToChildren = false;
                    ignored++;
                    continue;
                }

                var modifier = renderer.gameObject.AddComponent<NavMeshModifier>();
                modifier.overrideArea = true;
                modifier.area = NotWalkableArea;
                modifier.applyToChildren = false;
                marked++;
            }

            // 床名のメッシュが 1 枚も無いモジュールは、このマスクによって
            // 部屋まるごと歩行不能になる。黙って通すと「敵が動かない部屋」になるので警告する。
            if (considered > 0 && walkable == 0 && ignored == 0)
            {
                Debug.LogWarning(
                    $"[DungeonNavMeshBakeMask] モジュール '{module.name}' に床メッシュ"
                    + "（名前に floor を含む MeshRenderer）が 1 枚もありません。"
                    + "この部屋は NavMesh が張られず敵が移動できなくなります。"
                    + " 床メッシュの名前を見直すか、DungeonRunController の"
                    + " navMeshWalkableNameKeywords に例外を追加してください。",
                    module);
            }

            return marked;
        }

        /// <summary>
        /// 「見えない床マーカー」のワールド境界を集める。
        /// ベイク直前は <see cref="EnableFloorRenderersForBake"/> がマーカーを有効化した後なので、
        /// enabled では判別できない。呼び出し側から渡された一覧を正とする。
        /// </summary>
        static void CollectFloorMarkerBounds(
            List<MeshRenderer> moduleRenderers,
            IReadOnlyList<MeshRenderer> floorMarkers,
            List<Bounds> outBounds)
        {
            for (int i = 0; i < moduleRenderers.Count; i++)
            {
                MeshRenderer renderer = moduleRenderers[i];
                if (renderer == null || !DungeonModule.IsFloorRenderer(renderer))
                    continue;

                if (renderer.GetComponent<MeshFilter>() == null)
                    continue;

                bool isMarker = floorMarkers != null
                    ? ContainsRenderer(floorMarkers, renderer)
                    : !renderer.enabled;
                if (!isMarker)
                    continue;

                outBounds.Add(renderer.bounds);
            }
        }

        static bool HasFloorMeshRenderer(List<MeshRenderer> renderers)
        {
            for (int i = 0; i < renderers.Count; i++)
            {
                MeshRenderer renderer = renderers[i];
                if (renderer != null
                    && DungeonModule.IsFloorRenderer(renderer)
                    && renderer.GetComponent<MeshFilter>() != null)
                    return true;
            }

            return false;
        }

        static bool ContainsRenderer(IReadOnlyList<MeshRenderer> list, MeshRenderer target)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == target)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// この非床メッシュが「床マーカーの床面を横取りしてしまう筒」かどうか。
        ///
        /// ■ 何が起きていたか
        /// 洞窟系の部屋（IcicleRoom / VolcanoRoom / SpiderWebRoom / PackRoom_HexGrass）の通路は、
        /// 岩の筒メッシュ Tunnel_* 1 本で床・壁・天井をまとめて表現し、
        /// 歩ける面は中に置いた薄板 Floor_Tunnel_* が担当する、という作りになっている。
        /// ところが薄板の天面は筒の床面のわずか 0.1m 上で、
        /// NavMesh の agentClimb は 0.75m ある。
        /// この 2 つは同じ列の 1 つのスパンに統合され、NotWalkable にした筒の側が勝つ。
        /// 結果、通路だけ NavMesh が張られず、
        ///   ・敵が通路を通れない
        ///   ・床占有グリッドに通路が出ないのでミニマップで部屋が孤島になる
        /// （実測: IcicleRoom は半径 21.7m の通路のうち 16.1m までしか焼けていなかった）。
        ///
        /// ■ なぜ NotWalkable ではなく ignoreFromBuild なのか
        /// 筒を NotWalkable のままにすると上記のとおり床を食う。
        /// かといって歩けるままにすると、筒の「外側の天面」にも NavMesh が張られて
        /// 敵が通路の屋根の上に湧く（実測で高さ 4.2m まで張られた）。
        /// 焼き対象から外せば、歩ける面は薄板だけになり、幅も通路の実寸ちょうどに収まる。
        /// 筒を障害物として残す必要も無い（薄板の外にはそもそも床が無い）。
        ///
        /// ■ 部屋の壁を巻き込まない条件
        /// 「マーカーを短辺ごとまたいでいる」ことを必須にしている。
        /// 通路の筒はマーカーの幅いっぱいをまたぐが、
        /// 部屋の床マーカー（例: PlainRoom_A の 24m 角）を丸ごとまたぐ壁は存在しない。
        /// </summary>
        static bool IsSupersededByFloorMarker(Bounds bounds, List<Bounds> markers)
        {
            for (int i = 0; i < markers.Count; i++)
            {
                Bounds marker = markers[i];

                // マーカーより完全に上にあるもの（天井・梁）は床を横取りしない。
                if (bounds.min.y > marker.max.y + MarkerTopSlack)
                    continue;

                float overlapX = Mathf.Min(bounds.max.x, marker.max.x)
                    - Mathf.Max(bounds.min.x, marker.min.x);
                float overlapZ = Mathf.Min(bounds.max.z, marker.max.z)
                    - Mathf.Max(bounds.min.z, marker.min.z);
                if (overlapX <= 0f || overlapZ <= 0f)
                    continue;

                bool spansMarker = overlapX >= marker.size.x - MarkerSpanTolerance
                    || overlapZ >= marker.size.z - MarkerSpanTolerance;
                if (!spansMarker)
                    continue;

                float coverage = (overlapX * overlapZ)
                    / Mathf.Max(0.0001f, bounds.size.x * bounds.size.z);
                if (coverage < MarkerCoverageThreshold)
                    continue;

                return true;
            }

            return false;
        }

        /// <summary>
        /// 自分自身に NavMeshModifier がある、または
        /// モジュール直下までの祖先に applyToChildren な NavMeshModifier がある場合は true。
        /// </summary>
        static bool IsGovernedByExistingModifier(Transform target, Transform moduleRoot)
        {
            if (target.TryGetComponent(out NavMeshModifier _))
                return true;

            Transform cursor = target.parent;
            while (cursor != null)
            {
                if (cursor.TryGetComponent(out NavMeshModifier ancestor) && ancestor.applyToChildren)
                    return true;

                if (cursor == moduleRoot)
                    break;

                cursor = cursor.parent;
            }

            return false;
        }

        static bool IsWalkable(Renderer renderer, IReadOnlyList<string> walkableNameKeywords)
        {
            if (DungeonModule.IsFloorRenderer(renderer))
                return true;

            if (walkableNameKeywords == null || walkableNameKeywords.Count == 0)
                return false;

            string name = renderer.gameObject.name;
            if (string.IsNullOrEmpty(name))
                return false;

            for (int i = 0; i < walkableNameKeywords.Count; i++)
            {
                string keyword = walkableNameKeywords[i];
                if (string.IsNullOrEmpty(keyword))
                    continue;

                if (name.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }
    }
}
