using System.Collections;
using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 層に自然（木・茂み・シダ・草）を生やす。木と茂みには <see cref="NatureSoundEmitter"/> を付け、
    /// そこから葉擦れ・鳥の声が聞こえるようにする（2026-09-30 自分「音を鳴らす自然を置いてほしい」）。
    ///
    /// <para>
    /// <b>置き方。</b> 部屋ごとに「塊」を 2〜3 個。塊は壁際の木（天井が低ければ茂み）を芯に、
    /// 足元へシダ・花・草を散らしたもの。加えて壁の根元に草。通路は草だけ少し。
    /// 開口の前・部屋の中央は空ける（戦う場所と通り道を塞がない）。
    /// </para>
    ///
    /// <para>
    /// <b>いつ置くか。</b> <see cref="DungeonRunController"/> が層を作った直後に <see cref="Apply"/> を呼ぶ。
    /// 実際の配置は各モジュールに付けた <see cref="DungeonNatureDresser"/> が
    /// 壺・宝箱の配置（Start）のあとに行う。壺・宝箱・敵・小物とは物理判定で重ならないようにする。
    /// </para>
    /// </summary>
    /// <summary>1 モジュール分の自然を置く。モジュールのプレハブに付けておく（実行時には足さない）。</summary>
    [DefaultExecutionOrder(150)]
    public sealed class DungeonNatureDresser : MonoBehaviour
    {
        public const string RootName = "Nature";

        DungeonNatureKit _kit;
        DungeonModule _module;
        Transform _root;
        System.Random _rng;
        readonly List<Bounds> _floors = new List<Bounds>(16);
        readonly List<Vector4> _placed = new List<Vector4>(64); // xyz + 半径
        Bounds _total;
        bool _started;

        [SerializeField] DungeonNatureKit kit;
        [Tooltip("OFF の部屋（VolcanoRoom / IcicleRoom など）は自然を生やさない")]
        [SerializeField] bool dressOnStart = true;

        /// <summary>この部屋が「苔むした部屋」になったか（置いたあとに分かる）。</summary>
        public bool IsOvergrown { get; private set; }

        List<Vector2> _trails;
        Vector2 _trailCenter;

        public void Setup(DungeonNatureKit kit)
        {
            _kit = kit;
            if (_started)
                StartCoroutine(CoPlace());
        }

        void Start()
        {
            _started = true;
            // ダンジョンの種類で自然の飾りを使わない層（霊廟など・2026-11-09）
            var theme = DungeonTheme.ForDepth(WeaponRarityRules.ResolveCurrentDepth(transform));
            if (theme != null && theme.disableNatureDresser)
                return;
            if (_kit == null && dressOnStart && kit != null && ContainsDepth(kit.depths, WeaponRarityRules.ResolveCurrentDepth(transform)))
                _kit = kit;
            if (_kit != null)
                StartCoroutine(CoPlace());
        }

        bool _pending;

        void OnEnable()
        {
            // 置いている途中でモジュールが非アクティブにされたら（コルーチンが止まる）、戻ったときにやり直す
            if (_pending && _kit != null)
                StartCoroutine(CoPlace());
        }

        IEnumerator CoPlace()
        {
            _pending = true;
            // 壺・宝箱・敵が置かれ終わるのを待つ（それらを物理判定で避けるため）
            yield return null;
            yield return new WaitForFixedUpdate();
            Place();
            _pending = false;
        }

        void Place()
        {
            Clear();
            _module = GetComponent<DungeonModule>();
            if (_module == null || _kit == null)
                return;

            // 開始部屋・ゲート（階段）部屋・ボス部屋には生やさない。dressOnStart を切った部屋（つらら・火山）も同じ。
            // Setup() から呼ばれても必ずここで止める（2026-10-16 自分「スタート部屋とゲート部屋、つらら部屋は自然を生成しないように」）。
            if (!dressOnStart || _module.kind == ModuleKind.Start || _module.kind == ModuleKind.Stair || _module.kind == ModuleKind.Boss
                || _module.kind == ModuleKind.Vault)   // 宝物庫に木が生えて宝箱の横を塞いでいた（2026-11-10 見回り）
                return;

            _floors.Clear();
            if (_module.CollectFloorFootprints(_floors) == 0)
                return;
            _total = _floors[0];
            for (int i = 1; i < _floors.Count; i++)
                _total.Encapsulate(_floors[i]);

            _rng = new System.Random(ResolveSeed());
            _root = new GameObject(RootName).transform;
            _root.SetParent(transform, false);
            NavMeshModifier nav = _root.gameObject.AddComponent<NavMeshModifier>();
            nav.ignoreFromBuild = true;
            nav.applyToChildren = true;

            Physics.SyncTransforms();

            switch (_module.kind)
            {
                case ModuleKind.Corridor:
                case ModuleKind.Junction:
                    ScatterWallGrass(Range(_kit.grassPerCorridor));
                    break;
                default:
                    PrepareTrails();
                    bool overgrown = ShouldBeOvergrown();
                    // 野生の生き物が暮らしている跡（骨・巣・燃え尽きた焚き火）。草より先に置く（草はその上に生える）
                    PlaceWildDen(overgrown);
                    // 自然は「部屋まるごと」か「無し」。点々と置くと置物っぽく見える（2026-10-16 自分）。
                    if (overgrown)
                    {
                        PlaceOvergrown();
                        PlacePuddles(Range(_kit.puddlesPerRoom));
                    }
                    else if (_kit.clustersInPlainRooms)
                    {
                        int clusters = Range(_kit.clustersPerRoom);
                        for (int i = 0; i < clusters; i++)
                            PlaceCluster(allowTree: true);
                        ScatterWallGrass(Range(_kit.wallGrassPerRoom));
                        PlacePuddles(Range(_kit.puddlesPerRoom));
                    }
                    break;
            }
        }

        // ------------------------------------------------------------ 塊

        void PlaceCluster(bool allowTree, bool forceTree = false)
        {
            bool wantTree = allowTree && Has(_kit.trees) && (forceTree || _rng.NextDouble() < _kit.treeChance);

            for (int attempt = 0; attempt < 30; attempt++)
            {
                bool tree = wantTree && attempt < 20;
                float inset = tree ? _kit.treeWallInset : _kit.bushWallInset;
                float radius = tree ? 1.3f : 1.0f;

                bool nearCrack = attempt < 15 && _rng.NextDouble() < _kit.nearCrackBias;
                Vector3 p;
                if (!(nearCrack && TryPickNearCrack(inset, out p)) && !TryPickWallPoint(inset, out p))
                    continue;
                if (!IsClear(p, radius, _kit.centerClearRadius))
                    continue;
                if (_trails != null && TrailDistance(p, _trails, _trailCenter) < _kit.trailHalfWidth + 3f)
                    continue;

                GameObject prefab = tree ? Pick(_kit.trees) : Pick(_kit.bushes);
                if (prefab == null)
                    continue;

                float scale = tree ? Lerp(_kit.treeScale) : Lerp(_kit.plantScale);
                if (tree && !FitsUnderCeiling(p, prefab, scale))
                    continue;

                // 葉擦れの音源（NatureSoundEmitter）は 10/1 からプレハブ側に付いている（実行時に AddComponent しない）
                Spawn(prefab, p, scale);
                Mark(p, radius);

                // 足元の植物
                int n = Range(_kit.undergrowthPerCluster);
                for (int i = 0; i < n; i++)
                    PlaceSmallNear(p, _rng.NextDouble() < 0.6 ? _kit.undergrowth : _kit.grass);
                // 茂みを 1 つ添えて厚みを出す
                if (tree && Has(_kit.bushes))
                    PlaceSmallNear(p, _kit.bushes, 0.8f);
                return;
            }
        }

        // ------------------------------------------------------------ 苔むした部屋

        /// <summary>部屋ごとに決まった乱数で「苔むした部屋」にするか決める（同じ部屋なら毎回同じ結果）。</summary>
        bool ShouldBeOvergrown()
        {
            if (_kit.overgrownRoomChance <= 0f)
                return false;
            // 六角の草原部屋は自前で床を草で埋める
            if (GetComponent<DungeonGrassFieldRoom>() != null)
                return false;
            // System.Random は近い種だと最初の値がほぼ同じになる（隣の部屋がそろって外れる）ので、整数ハッシュで散らす
            uint h = unchecked((uint)ResolveSeed() ^ 0x4F5647u);
            h ^= h >> 16; h = unchecked(h * 0x7feb352du);
            h ^= h >> 15; h = unchecked(h * 0x846ca68bu);
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f < _kit.overgrownRoomChance;
        }

        /// <summary>
        /// 部屋まるごと自然にする。床と壁を苔の素材に替え、木を壁ぎわに数本、壁ぎわに茂みの帯、
        /// 床一面に草（濃淡あり）。出入口から中心への線は踏み分け道として草を薄くする。
        /// </summary>
        void PlaceOvergrown()
        {
            IsOvergrown = true;
            ApplyMossMaterials();

            Bounds room = LargestFloor();
            List<Vector2> trails = _trails;
            Vector2 center = _trailCenter;

            int trees = Range(_kit.overgrownTrees);
            for (int i = 0; i < trees; i++)
                PlaceCluster(allowTree: true, forceTree: true);

            PlaceWallBushBand(room, trails, center);
            PlaceCarpet(room, trails, center);
        }

        void PlaceWallBushBand(Bounds room, List<Vector2> trails, Vector2 center)
        {
            if (!Has(_kit.bushes))
                return;
            float inset = _kit.bushWallInset;
            float step = _kit.wallBushSpacing;
            // 4 辺を順に歩く（x 方向の 2 辺、z 方向の 2 辺）
            for (int side = 0; side < 4; side++)
            {
                bool alongX = side < 2;
                float len = alongX ? room.size.x : room.size.z;
                for (float a = inset; a <= len - inset + 0.01f; a += step)
                {
                    float t = a + ((float)_rng.NextDouble() - 0.5f) * step * 0.5f;
                    Vector3 p = alongX
                        ? new Vector3(room.min.x + t, room.max.y, side == 0 ? room.min.z + inset : room.max.z - inset)
                        : new Vector3(side == 2 ? room.min.x + inset : room.max.x - inset, room.max.y, room.min.z + t);
                    if (TrailDistance(p, trails, center) < _kit.trailHalfWidth + 1.2f)
                        continue;
                    if (!TryFloor(ref p) || !IsClear(p, 0.8f, 0f))
                        continue;
                    GameObject set = _rng.NextDouble() < 0.7 ? Pick(_kit.bushes) : Pick(_kit.undergrowth);
                    if (set == null)
                        continue;
                    Spawn(set, p, Lerp(_kit.plantScale));
                    Mark(p, 0.8f);
                }
            }
        }

        void PlaceCarpet(Bounds room, List<Vector2> trails, Vector2 center)
        {
            if (!Has(_kit.grass))
                return;
            float step = _kit.carpetSpacing;
            float ox = (float)_rng.NextDouble() * 100f, oz = (float)_rng.NextDouble() * 100f;
            for (float x = room.min.x + 0.6f; x <= room.max.x - 0.6f; x += step)
            {
                for (float z = room.min.z + 0.6f; z <= room.max.z - 0.6f; z += step)
                {
                    var p = new Vector3(
                        x + ((float)_rng.NextDouble() - 0.5f) * step * 0.8f, room.max.y,
                        z + ((float)_rng.NextDouble() - 0.5f) * step * 0.8f);
                    float trail = TrailDistance(p, trails, center);
                    float noise = Mathf.PerlinNoise(p.x * 0.18f + ox, p.z * 0.18f + oz);
                    float wallD = Mathf.Min(Mathf.Min(p.x - room.min.x, room.max.x - p.x), Mathf.Min(p.z - room.min.z, room.max.z - p.z));
                    float keep = 0.55f + noise * 0.6f
                                 - (trail < _kit.trailHalfWidth ? 0.75f : trail < _kit.trailHalfWidth + 1f ? 0.35f : 0f)
                                 + (wallD < 2.5f ? 0.3f : 0f);
                    if (_rng.NextDouble() > keep)
                        continue;
                    if (!TryFloor(ref p))
                        continue;
                    // 柱・壺・宝箱・木の幹とは重ねない（草は当たり判定なし。床は球の下なので当たらない）
                    if (Physics.CheckSphere(p + Vector3.up * 0.55f, 0.35f, ~0, QueryTriggerInteraction.Ignore))
                        continue;

                    bool nearWall = wallD < 3f;
                    bool mid = Has(_kit.undergrowth) && _rng.NextDouble() < (nearWall ? 0.4 : 0.1);
                    // 戦う場所（壁から離れた所）の草は膝下まで。背の高い草は壁ぎわだけ（敵とプレイヤーが草に埋もれないように）
                    float scale = nearWall ? Lerp(_kit.plantScale) : Mathf.Lerp(0.5f, 0.75f, (float)_rng.NextDouble());
                    GameObject go = Spawn(mid ? Pick(_kit.undergrowth) : Pick(_kit.grass), p, scale);
                    // 草は数が多いので影を落とさない（負荷対策）
                    foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
        }

        /// <summary>出入口（ソケット）から部屋の中心への線を用意する。木・巣・骨はこの線（通り道）を避ける。</summary>
        void PrepareTrails()
        {
            Bounds room = LargestFloor();
            _trails = new List<Vector2>();
            foreach (DungeonSocket s in GetComponentsInChildren<DungeonSocket>(true))
                _trails.Add(new Vector2(s.DoorPosition.x, s.DoorPosition.z));
            _trailCenter = new Vector2(room.center.x, room.center.z);
        }

        // ------------------------------------------------------------ 野生の巣

        /// <summary>
        /// 人ではなく野生の生き物が暮らしている跡（2026-10-16 自分「人間が暮らしてるというより、野生の生物が暮らしてる感じ」）。
        /// 壁ぎわに骨の塊を 1〜3 個。たまに部屋の角に巣、または燃え尽きた焚き火を 1 つ。部屋の真ん中と通り道は空ける。
        /// </summary>
        void PlaceWildDen(bool overgrown)
        {
            if (!_kit.wildDenEnabled)
                return;

            Bounds room = LargestFloor();
            double roll = _rng.NextDouble();
            Vector3 featureAt;
            if (_kit.denNest != null && roll < _kit.nestChance)
            {
                if (TryPlaceDenFeature(_kit.denNest, room, true, 1.7f, out featureAt) && Has(_kit.denBones))
                    for (int i = 0; i < 2; i++)
                        PlaceSmallNear(featureAt, _kit.denBones, 0.3f);
            }
            else if (!overgrown && _kit.denBurntFire != null && roll < _kit.nestChance + _kit.burntFireChance)
            {
                if (TryPlaceDenFeature(_kit.denBurntFire, room, false, 1.3f, out featureAt) && Has(_kit.denBones))
                    PlaceSmallNear(featureAt, _kit.denBones, 0.3f);
            }

            if (!Has(_kit.denBones))
                return;
            int spots = Range(_kit.boneSpotsPerRoom);
            for (int i = 0; i < spots; i++)
                PlaceBoneSpot();
        }

        bool TryPlaceDenFeature(GameObject prefab, Bounds room, bool corner, float radius, out Vector3 at)
        {
            at = default;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                Vector3 p;
                if (corner)
                {
                    float ix = 2.6f + (float)_rng.NextDouble() * 1.2f;
                    float iz = 2.6f + (float)_rng.NextDouble() * 1.2f;
                    p = new Vector3(_rng.Next(2) == 0 ? room.min.x + ix : room.max.x - ix, room.max.y,
                                    _rng.Next(2) == 0 ? room.min.z + iz : room.max.z - iz);
                    if (!TryFloor(ref p))
                        continue;
                }
                else if (!TryPickWallPoint(3f + (float)_rng.NextDouble() * 1.5f, out p))
                {
                    continue;
                }

                if (_trails != null && TrailDistance(p, _trails, _trailCenter) < _kit.trailHalfWidth + 2.2f)
                    continue;
                if (!IsClear(p, radius, _kit.centerClearRadius))
                    continue;

                Spawn(prefab, p, 1f);
                Mark(p, radius);
                at = p;
                return true;
            }
            return false;
        }

        void PlaceBoneSpot()
        {
            for (int attempt = 0; attempt < 15; attempt++)
            {
                if (!TryPickWallPoint(0.9f + (float)_rng.NextDouble() * 1.6f, out Vector3 p))
                    continue;
                if (_trails != null && TrailDistance(p, _trails, _trailCenter) < _kit.trailHalfWidth + 0.6f)
                    continue;
                if (!IsClear(p, 0.6f, _kit.centerClearRadius * 0.6f))
                    continue;

                int pieces = 1 + _rng.Next(3);
                for (int i = 0; i < pieces; i++)
                {
                    Vector3 q = i == 0 ? p : p + new Vector3(((float)_rng.NextDouble() - 0.5f) * 1.2f, 0f, ((float)_rng.NextDouble() - 0.5f) * 1.2f);
                    if (i > 0 && !TryFloor(ref q))
                        continue;
                    Spawn(Pick(_kit.denBones), q, 0.85f + (float)_rng.NextDouble() * 0.4f);
                }
                Mark(p, 0.6f);
                return;
            }
        }

        /// <summary>出入口（ソケット）から部屋の中心へ引いた線までの水平距離の最小。</summary>
        static float TrailDistance(Vector3 p, List<Vector2> trails, Vector2 center)
        {
            var q = new Vector2(p.x, p.z);
            float best = float.PositiveInfinity;
            for (int i = 0; i < trails.Count; i++)
            {
                Vector2 a = trails[i], ab = center - a;
                float t = ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector2.Dot(q - a, ab) / ab.sqrMagnitude) : 0f;
                best = Mathf.Min(best, (q - (a + ab * t)).magnitude);
            }
            return best;
        }

        Bounds LargestFloor()
        {
            Bounds best = _floors[0];
            for (int i = 1; i < _floors.Count; i++)
                if (_floors[i].size.x * _floors[i].size.z > best.size.x * best.size.z)
                    best = _floors[i];
            return best;
        }

        /// <summary>床タイル・壁・角・出入口の枠の素材を苔のものに替える（このインスタンスだけ。アセットは触らない）。</summary>
        void ApplyMossMaterials()
        {
            if (_kit.mossFloorMaterial == null && _kit.mossWallMaterial == null)
                return;
            foreach (MeshRenderer r in GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r == null || !r.enabled)
                    continue;
                Transform top = r.transform;
                while (top.parent != null && top.parent != transform)
                    top = top.parent;
                if (top.parent != transform)
                    continue;
                string n = top.name;
                Material m = null;
                if (n.StartsWith("Floor_") && !n.StartsWith("Floor_PlainRoom") && !n.StartsWith("Floor_Tunnel"))
                    m = _kit.mossFloorMaterial;
                else if (n.StartsWith("Wall_") || n.StartsWith("Corner_") || n.StartsWith("Jamb_") || n.StartsWith("Header_"))
                    m = _kit.mossWallMaterial;
                if (m == null)
                    continue;
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                    mats[i] = m;
                r.sharedMaterials = mats;
            }
        }

        void PlaceSmallNear(Vector3 center, GameObject[] set, float radius = 0.45f)
        {
            if (!Has(set))
                return;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                float ang = (float)_rng.NextDouble() * Mathf.PI * 2f;
                float dist = Mathf.Lerp(0.9f, _kit.clusterRadius, (float)_rng.NextDouble());
                Vector3 p = center + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * dist;
                if (!TryFloor(ref p))
                    continue;
                if (!IsClear(p, radius, _kit.centerClearRadius * 0.7f))
                    continue;
                Spawn(Pick(set), p, Lerp(_kit.plantScale));
                Mark(p, radius);
                return;
            }
        }

        void ScatterWallGrass(int count)
        {
            if (!Has(_kit.grass))
                return;
            for (int i = 0; i < count; i++)
            {
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    if (!TryPickWallPoint(_kit.grassWallInset, out Vector3 p))
                        continue;
                    if (!IsClear(p, 0.4f, 0f))
                        continue;
                    GameObject set = _rng.NextDouble() < 0.25 && Has(_kit.undergrowth) ? Pick(_kit.undergrowth) : Pick(_kit.grass);
                    Spawn(set, p, Lerp(_kit.plantScale));
                    Mark(p, 0.4f);
                    break;
                }
            }
        }

        void PlacePuddles(int count)
        {
            if (_kit.puddlePrefab == null)
                return;
            for (int i = 0; i < count; i++)
            {
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    Bounds f = PickFloorByArea();
                    Vector3 p = new Vector3(
                        Mathf.Lerp(f.min.x + 1.5f, f.max.x - 1.5f, (float)_rng.NextDouble()), f.max.y,
                        Mathf.Lerp(f.min.z + 1.5f, f.max.z - 1.5f, (float)_rng.NextDouble()));
                    if (!TryFloor(ref p))
                        continue;
                    if (!IsClear(p, 1.1f, 0f))
                        continue;
                    GameObject go = Instantiate(_kit.puddlePrefab, _root);
                    go.transform.SetPositionAndRotation(p + Vector3.up * 0.01f, Quaternion.Euler(0f, (float)_rng.NextDouble() * 360f, 0f));
                    Mark(p, 1.1f);
                    break;
                }
            }
        }

        // ------------------------------------------------------------ 場所

        /// <summary>この部屋の壁の裂け目（WindOpening）の近くの床。風の当たる場所に植物を寄せる。</summary>
        bool TryPickNearCrack(float inset, out Vector3 p)
        {
            p = default;
            WindOpening[] cracks = GetComponentsInChildren<WindOpening>(false);
            if (cracks.Length == 0)
                return false;
            WindOpening c = cracks[_rng.Next(cracks.Length)];
            Vector3 fwd = c.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f)
                return false;
            fwd.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, fwd);
            float along = Mathf.Lerp(-_kit.nearCrackRadius, _kit.nearCrackRadius, (float)_rng.NextDouble());
            float outFromWall = inset + (float)_rng.NextDouble() * _kit.nearCrackRadius * 0.5f;
            p = c.transform.position + side * along + fwd * outFromWall;
            p.y = _total.max.y;
            return TryFloor(ref p);
        }

        bool TryPickWallPoint(float inset, out Vector3 p)
        {
            p = default;
            Bounds floor = PickFloorByArea();
            float ix = Mathf.Min(inset, floor.size.x * 0.45f);
            float iz = Mathf.Min(inset, floor.size.z * 0.45f);
            float x, z;
            switch (_rng.Next(4))
            {
                case 0: x = Mathf.Lerp(floor.min.x + ix, floor.max.x - ix, (float)_rng.NextDouble()); z = floor.min.z + iz; break;
                case 1: x = Mathf.Lerp(floor.min.x + ix, floor.max.x - ix, (float)_rng.NextDouble()); z = floor.max.z - iz; break;
                case 2: x = floor.min.x + ix; z = Mathf.Lerp(floor.min.z + iz, floor.max.z - iz, (float)_rng.NextDouble()); break;
                default: x = floor.max.x - ix; z = Mathf.Lerp(floor.min.z + iz, floor.max.z - iz, (float)_rng.NextDouble()); break;
            }
            p = new Vector3(x, floor.max.y, z);
            return TryFloor(ref p);
        }

        Bounds PickFloorByArea()
        {
            float total = 0f;
            for (int i = 0; i < _floors.Count; i++)
                total += _floors[i].size.x * _floors[i].size.z;
            float pick = (float)_rng.NextDouble() * total;
            for (int i = 0; i < _floors.Count; i++)
            {
                pick -= _floors[i].size.x * _floors[i].size.z;
                if (pick <= 0f)
                    return _floors[i];
            }
            return _floors[_floors.Count - 1];
        }

        /// <summary>真下に床があるか。床の高さに合わせる。穴・段差の縁では置かない。</summary>
        static bool TryFloor(ref Vector3 p)
        {
            Vector3 from = new Vector3(p.x, p.y + 2f, p.z);
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 4f, ~0, QueryTriggerInteraction.Ignore))
                return false;
            if (Mathf.Abs(hit.point.y - p.y) > 0.4f || hit.normal.y < 0.8f)
                return false;
            p.y = hit.point.y;
            return true;
        }

        bool IsClear(Vector3 p, float radius, float centerClear)
        {
            if (centerClear > 0f)
            {
                float dx = p.x - _total.center.x, dz = p.z - _total.center.z;
                if (dx * dx + dz * dz < centerClear * centerClear)
                    return false;
            }

            float door = _kit.doorClearRadius * _kit.doorClearRadius;
            DungeonSocket[] sockets = GetComponentsInChildren<DungeonSocket>(true);
            for (int i = 0; i < sockets.Length; i++)
            {
                Vector3 d = sockets[i].DoorPosition - p;
                d.y = 0f;
                if (d.sqrMagnitude < door)
                    return false;
            }

            for (int i = 0; i < _placed.Count; i++)
            {
                Vector4 o = _placed[i];
                float dx = o.x - p.x, dz = o.z - p.z, min = o.w + radius * 0.6f;
                if (dx * dx + dz * dz < min * min)
                    return false;
            }

            // 壁・柱・壺・宝箱・敵・落ちている武器と重ならない（床は球の下なので当たらない）
            Vector3 c = new Vector3(p.x, p.y + radius + 0.15f, p.z);
            return !Physics.CheckSphere(c, radius, ~0, QueryTriggerInteraction.Ignore)
                   && !HasItemNear(p, 1.5f);
        }

        static bool HasItemNear(Vector3 p, float r)
        {
            // 拾える物（最初の剣など）は当たり判定がトリガーのことがあるので、トリガー込みで見る
            Collider[] hits = Physics.OverlapSphere(p + Vector3.up * 0.5f, r, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i] != null && hits[i].isTrigger && hits[i].attachedRigidbody != null)
                    return true;
            }
            return false;
        }

        bool FitsUnderCeiling(Vector3 p, GameObject prefab, float scale)
        {
            float h = PrefabHeight(prefab) * scale;
            if (Physics.Raycast(p + Vector3.up * 0.3f, Vector3.up, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore))
                return hit.distance + 0.3f >= h + _kit.ceilingClearance;
            return true; // 天井なし
        }

        static readonly Dictionary<GameObject, float> s_heights = new Dictionary<GameObject, float>();

        static float PrefabHeight(GameObject prefab)
        {
            if (s_heights.TryGetValue(prefab, out float h))
                return h;
            GameObject tmp = Object.Instantiate(prefab);
            Renderer[] rs = tmp.GetComponentsInChildren<Renderer>();
            h = 0f;
            foreach (Renderer r in rs)
                h = Mathf.Max(h, r.bounds.max.y - tmp.transform.position.y);
            Object.Destroy(tmp);
            s_heights[prefab] = h;
            return h;
        }

        // ------------------------------------------------------------ 生成

        GameObject Spawn(GameObject prefab, Vector3 p, float scale)
        {
            GameObject go = Instantiate(prefab, _root);
            go.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, (float)_rng.NextDouble() * 360f, 0f));
            go.transform.localScale = prefab.transform.localScale * scale;
            Lighten(go, prefab);
            return go;
        }

        /// <summary>
        /// 置いた植物を軽くする（2026-10-17 自分「植物がめっちゃ重い」）。
        /// ・1 本ごとの葉擦れの音（NatureSoundEmitter＋AudioSource）を外す。踏んだときの足音（FootstepSurfaceZone）は残す
        /// ・影を落とさない（松明が影つきの点光源なので、影を落とす物は 1 灯ごとに何度も描き直される）。木だけはキットの設定で残せる
        /// ・小さく見えたら消える（LODGroup の最後の段の高さを上げる）。草は画面の 5%、花・シダ 3.5%、茂み 2% を下回ったら描かない
        /// </summary>
        void Lighten(GameObject go, GameObject prefab)
        {
            bool tree = Contains(_kit.trees, prefab);
            bool bush = Contains(_kit.bushes, prefab);
            bool grass = Contains(_kit.grass, prefab);
            bool plant = tree || bush || grass || Contains(_kit.undergrowth, prefab);

            if (!_kit.plantSounds)
            {
                foreach (NatureSoundEmitter e in go.GetComponentsInChildren<NatureSoundEmitter>(true))
                    DestroyImmediate(e);
                foreach (AudioSource a in go.GetComponentsInChildren<AudioSource>(true))
                    DestroyImmediate(a);
            }

            bool castShadows = tree && _kit.treeShadows;
            if (!castShadows)
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            if (!plant)
                return;
            float cull = tree ? 0f : bush ? _kit.bushCullScreenHeight : grass ? _kit.grassCullScreenHeight : _kit.plantCullScreenHeight;
            LODGroup lg = go.GetComponent<LODGroup>();
            if (lg == null || cull <= 0f)
                return;
            LOD[] lods = lg.GetLODs();
            if (lods.Length == 0 || lods[lods.Length - 1].screenRelativeTransitionHeight >= cull)
                return;
            lods[lods.Length - 1].screenRelativeTransitionHeight = cull;
            // 段の高さは上から順に下がっていなければならない
            for (int i = lods.Length - 2; i >= 0; i--)
                if (lods[i].screenRelativeTransitionHeight <= lods[i + 1].screenRelativeTransitionHeight)
                    lods[i].screenRelativeTransitionHeight = Mathf.Min(0.99f, lods[i + 1].screenRelativeTransitionHeight * 1.6f);
            lg.SetLODs(lods);
        }

        static bool Contains(GameObject[] set, GameObject prefab)
        {
            if (set == null)
                return false;
            for (int i = 0; i < set.Length; i++)
                if (set[i] == prefab)
                    return true;
            return false;
        }

        void Mark(Vector3 p, float r) => _placed.Add(new Vector4(p.x, p.y, p.z, r));

        void Clear()
        {
            _placed.Clear();
            IsOvergrown = false;
            _trails = null;
            Transform old = transform.Find(RootName);
            if (old != null)
                Destroy(old.gameObject);
        }

        int ResolveSeed()
        {
            Vector3 p = transform.position;
            unchecked
            {
                int h = 0x4E41; // "NA"
                h = h * 397 ^ Mathf.RoundToInt(p.x * 2f);
                h = h * 397 ^ Mathf.RoundToInt(p.y * 2f);
                h = h * 397 ^ Mathf.RoundToInt(p.z * 2f);
                return h;
            }
        }

        int Range(Vector2Int r) => _rng.Next(Mathf.Min(r.x, r.y), Mathf.Max(r.x, r.y) + 1);
        float Lerp(Vector2 r) => Mathf.Lerp(r.x, r.y, (float)_rng.NextDouble());
        static bool Has(GameObject[] a) => a != null && a.Length > 0;

        static bool ContainsDepth(int[] depths, int depth)
        {
            if (depths == null)
                return false;
            for (int i = 0; i < depths.Length; i++)
                if (depths[i] == depth)
                    return true;
            return false;
        }
        GameObject Pick(GameObject[] a) => Has(a) ? a[_rng.Next(a.Length)] : null;
    }
}
