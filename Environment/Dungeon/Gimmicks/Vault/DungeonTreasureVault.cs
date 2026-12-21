using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 宝物庫（2026-11-04）。行き止まりに付く小部屋で、中に宝箱が 1 つ。出入口は石の扉（<see cref="VaultDoor"/>）でふさがっている。
    ///
    /// <para>
    /// 扉には残りの松明の数がローマ数字で彫ってある。松明（<see cref="VaultTorch"/>・頭巾の石像が持つ）は層の別の部屋に隠れていて、
    /// 器の形に合う魔法を当てると点く。全部点くと扉が沈む。
    /// 松明の数は中の宝箱のレア度で決まる（コモン・アンコモン 2 / レア 3 / エピック 4 / レジェンダリー 5）。
    /// </para>
    ///
    /// <para>
    /// 宝箱は同じモジュールの <see cref="DungeonChestPlacer"/> が置く（<see cref="DungeonChestPlacer.GuaranteeOne"/> を立てる）。
    /// レア度はその層の普通の宝箱より <see cref="rarityBonus"/> 段深く抽選する。
    /// 生成器（<see cref="ModularDungeonGenerator"/>）は宝物庫を置いたときに <see cref="MarkEntrance"/> でつないだ出入口を教える。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(DungeonModule))]
    [DefaultExecutionOrder(100)]
    public sealed class DungeonTreasureVault : MonoBehaviour
    {
        [Header("宝箱")]
        [Tooltip("その層の普通の宝箱より、レア度の抽選を何段深くするか。")]
        [SerializeField, Min(0)] int rarityBonus = 2;
        [Tooltip("宝箱を奥の壁の真ん中に、出入口へ向けて置き直す。奥の壁からの距離（m）。0 以下なら置き直さない。")]
        [SerializeField] float chestBackWallGap = 1.8f;
        [Tooltip("宝箱を照らす金色の光の強さ。0 で付けない。")]
        [SerializeField, Min(0f)] float chestLightIntensity = 2.5f;

        [Header("扉")]
        [Tooltip("扉を置く所（出入口の内側）。未設定なら出入口のソケットから求める。")]
        [SerializeField] Transform sealAnchor;
        [Tooltip("扉の幅と高さ（m）。出入口の開口 4m × 4m に合わせる。")]
        [SerializeField] Vector2 sealSize = new Vector2(4f, 4f);
        [SerializeField, Min(0.1f)] float doorThickness = 0.5f;
        [Tooltip("扉の石の材質。空なら部屋の壁から借りる。")]
        [SerializeField] Material doorMaterial;
        [Tooltip("扉の見た目（VaultDoor_Slab）。出入口の幅と高さに合わせて伸ばす。空なら石の板。")]
        [SerializeField] GameObject doorModel;
        [Tooltip("扉の模型の、札の中心の高さ（扉の高さに対する割合）。数字をここに刻む。")]
        [SerializeField, Range(0f, 1f)] float doorPlaqueHeight01 = 0.575f;
        [Tooltip("扉が割れるときの破片の材質（扉の模型と同じ見た目で、発光を有効にしたもの）。")]
        [SerializeField] Material doorBreakMaterial;
        [Tooltip("扉が割れるとき、割れ目の奥で光る紫の材質。")]
        [SerializeField] Material doorCrackGlowMaterial;

        [Header("松明")]
        [Tooltip("松明が欲しがる魔法の候補。松明ごとに 1 つ選ぶ。")]
        [SerializeField] VaultSpell[] torchSpells = { VaultSpell.Fireball, VaultSpell.IceSpear };
        [Tooltip("層1（体験版の最初の層）での候補。層1で必ず手に入る魔法だけにする（見張りのビーム＝炎の魔法なので炎の器。見張りは層1のどこかの部屋に毎回出る）。空なら上と同じ。")]
        [SerializeField] VaultSpell[] firstLayerTorchSpells = { VaultSpell.Fireball, VaultSpell.IceSpear };
        [SerializeField] GameObject statueModel;
        [SerializeField] GameObject cageModel;
        [SerializeField] GameObject spearModel;
        [SerializeField] GameObject eyeModel;
        [Tooltip("炎の器（炭を入れる火鉢）。空なら丸い籠。2026-11-06")]
        [SerializeField] GameObject fireVesselModel;
        [Tooltip("氷の器（霜の付く水盤）。空なら槍の受け口。")]
        [SerializeField] GameObject iceVesselModel;
        [Tooltip("器の上に浮かべるタイプのアイコン（属性の強化と同じ絵）。")]
        [SerializeField] Sprite fireIcon;
        [SerializeField] Sprite iceIcon;
        [Tooltip("氷の器を包む氷（敵を凍らせたときと同じ FrostStatus の氷柱メッシュと材質）。")]
        [SerializeField] Mesh[] iceCrystalMeshes;
        [SerializeField] Material iceCrystalMaterial;
        [SerializeField] Material iceShellMaterial;
        [Tooltip("器をタイプごとに飾る（炎＝炭、氷＝凍らせる）。切ると全部同じ桶で、違いは頭上のアイコンだけ。")]
        [SerializeField] bool dressVessels = false;
        [Tooltip("灯ったとき桶から燃え上がる炎の絵（炎の舌・根元の柔らかい炎）と、加算の粒の材質。")]
        [SerializeField] Texture2D flameTongueTexture;
        [SerializeField] Texture2D flameBodyTexture;
        [SerializeField] Material particleAddMaterial;
        [Tooltip("灯ったとき桶から突き出す氷の結晶の材質（氷晶石と同じ M_Elem_Crystal_Ice）。")]
        [SerializeField] Material litIceMaterial;
        [Header("骨入りの石像（2026-11-06）")]
        [Tooltip("灯すと松明を掲げる動き（VaultStatue_Rigged の中のクリップ）。石像の模型が骨入りのときだけ使う。")]
        [SerializeField] AnimationClip statueRaiseClip;
        [Tooltip("骨入りの石像の材質（元の VaultStatue_Body と同じ）。")]
        [SerializeField] Material statueMaterial;
        [Tooltip("扉へ伸びる光の線の材質（壁を突き抜けて見える）。")]
        [SerializeField] Material beamMaterial;
        [Tooltip("掲げるときの音: 溜め（石がこすれる）・持ち上がる間（石が擦れ続ける）・頂で止まる（ゴッ）。")]
        [SerializeField] AudioClip statueDipClip;
        [SerializeField] AudioClip statueGrindClip;
        [SerializeField] AudioClip statueThudClip;
        [Tooltip("点いたとき器に収まる見た目。火球・氷槍（弾のプレハブでよい。飛ぶ・当たる部分は外す）。")]
        [SerializeField] GameObject fireballLitVisual;
        [SerializeField] GameObject iceSpearLitVisual;
        [SerializeField] GameObject beamLitVisual;
        [SerializeField, Min(0.5f)] float statueHeight = 1.85f;
        [SerializeField, Min(0.1f)] float vesselHeight = 0.5f;
        [Tooltip("部屋の角からの距離（m）。")]
        [SerializeField, Min(0.5f)] float cornerInset = 2.2f;
        [Tooltip("出入口からこれより近い所には置かない（m）。")]
        [SerializeField, Min(0f)] float doorClear = 4.5f;

        [Header("音")]
        [SerializeField] AudioClip[] openClips;
        [SerializeField] AudioClip[] rejectClips;

        Vector3? _entrance;
        VaultDoor _door;
        readonly List<VaultTorch> _torches = new List<VaultTorch>();

        public VaultDoor Door => _door;
        public IReadOnlyList<VaultTorch> Torches => _torches;

        /// <summary>生成器から: つないだ出入口（ソケット）の位置。</summary>
        public void MarkEntrance(Vector3 worldPosition) => _entrance = worldPosition;

        void Awake()
        {
            var placer = GetComponent<DungeonChestPlacer>();
            if (placer != null)
            {
                placer.GuaranteeOne = true;
                placer.placeOnStart = false;   // 宝物庫が自分で置いて、置き直す
                placer.rarityDepthBonus = Mathf.Max(placer.rarityDepthBonus, rarityBonus);
            }
        }

        void Start()
        {
            if (_door != null)
                return;

            DungeonSocket entrance = ResolveEntranceSocket();
            ItemRarity rarity = PlaceChest(entrance);
            int wanted = TorchCountFor(rarity);

            var rng = new System.Random(Seed());
            int placed = PlaceTorches(rng, wanted);

            // 扉
            Vector3 pos;
            Quaternion rot;
            if (sealAnchor != null)
            {
                pos = sealAnchor.position;
                rot = sealAnchor.rotation;
            }
            else
            {
                if (entrance == null)
                    return;
                Vector3 outward = entrance.transform.forward;
                pos = entrance.transform.position - outward * 6f + Vector3.up * (sealSize.y * 0.5f);
                rot = Quaternion.LookRotation(outward, Vector3.up);
            }
            Vector2 size = sealSize;
            _doorBasePos = pos; _doorRot = rot; _doorBaseSize = size; _doorRarity = rarity;
            if (fitDoorToOpening)
                FitDoorToOpening(ref pos, rot, ref size);
            _doorFitPos = pos; _doorFitSize = size;
            Material stone = doorMaterial != null ? doorMaterial : BorrowWallMaterial();
            _door = VaultDoor.Create(transform, pos, rot, size, doorThickness, stone, placed,
                ItemRarityPalette.GetAccentColor(rarity), openClips, doorModel, doorPlaqueHeight01,
                doorBreakMaterial, doorCrackGlowMaterial);
            foreach (var t in _torches)
                t.SetDoor(_door);
            if (fitDoorToOpening && RefitDoorLater)
                StartCoroutine(CoRefitDoor());

            Debug.Log($"[TreasureVault] {name}: 宝箱 {rarity} / 松明 {placed}/{wanted}", this);
        }

        [Tooltip("ON: 扉の幅と高さを、扉の外側（通路）の壁と天井まで実測して塞ぐ（2026-11-15 本人「扉が通路より小さくて横から入れちゃう」）。通路は 8m 幅・5m 高なのに扉は 4m × 4m だった。OFF で前のまま（sealSize）")]
        [SerializeField] bool fitDoorToOpening = true;

        /// <summary>扉のすぐ外（通路側）で左右の壁と天井までを測り、扉をその開口いっぱいにする。測れなければ元の大きさのまま。</summary>
        void FitDoorToOpening(ref Vector3 pos, Quaternion rot, ref Vector2 size)
        {
            Vector3 outward = rot * Vector3.forward;
            Vector3 right = rot * Vector3.right;
            float floorY = pos.y - size.y * 0.5f;
            Vector3 probe = pos + outward * 0.6f;
            probe.y = floorY + 1.2f;
            float l = NearestWall(probe, -right), r = NearestWall(probe, right), up = NearestWall(probe, Vector3.up);
            if (l <= 0f || r <= 0f)
                return;
            const float overlap = 0.15f;   // 壁に少し埋めて、隙間から抜けられないように
            float w = Mathf.Clamp(l + r + overlap * 2f, size.x, 14f);
            float h = up > 0f ? Mathf.Clamp(up + 1.2f + overlap, size.y, 9f) : size.y;
            pos += right * ((r - l) * 0.5f);
            pos.y = floorY + h * 0.5f;
            if (Mathf.Abs(w - size.x) > 0.05f || Mathf.Abs(h - size.y) > 0.05f)
                Debug.Log($"[TreasureVault] {name}: 扉を出入口に合わせた {size.x:0.#}x{size.y:0.#} → {w:0.#}x{h:0.#}m", this);
            size = new Vector2(w, h);
        }

        /// <summary>
        /// 層ができあがった後で、扉の外の通路をもう一度測り直す（2026-11-16 本人「2 層目の封印部屋の扉がまた通路に合ってなくて横から入れた」）。
        /// Start の時点では通路の壁・出入口の枠（Jamb）がまだ置き直しの途中のことがあり、片側だけ近い物に当たって扉が細く・片寄って作られていた
        /// （実測: 通路 8m に扉 5.8m・中心が 1.25m ずれて、左に隙間）。測り直して大きさか位置が違えば、扉を作り直す。false で前の動き。
        /// </summary>
        public static bool RefitDoorLater = true;
        Vector3 _doorBasePos, _doorFitPos;
        Quaternion _doorRot;
        Vector2 _doorBaseSize, _doorFitSize;
        ItemRarity _doorRarity;

        System.Collections.IEnumerator CoRefitDoor()
        {
            foreach (float wait in new[] { 1.0f, 2.5f })
            {
                yield return new WaitForSeconds(wait);
                if (_door == null || _door.IsOpening || _door.HasBurst)
                    yield break;
                Vector3 pos = _doorBasePos;
                Vector2 size = _doorBaseSize;
                FitDoorToOpening(ref pos, _doorRot, ref size);
                if (Mathf.Abs(size.x - _doorFitSize.x) < 0.25f && Mathf.Abs(size.y - _doorFitSize.y) < 0.25f
                    && (pos - _doorFitPos).sqrMagnitude < 0.25f * 0.25f)
                    continue;
                int remaining = _door.Remaining;
                int total = _door.Total;
                Debug.Log($"[TreasureVault] {name}: 扉を測り直して作り直す {_doorFitSize.x:0.#}x{_doorFitSize.y:0.#} → {size.x:0.#}x{size.y:0.#}m（中心のずれ {(pos - _doorFitPos).magnitude:0.##}m）", this);
                var old = _door;
                old.gameObject.SetActive(false);
                Destroy(old.gameObject);
                Material stone = doorMaterial != null ? doorMaterial : BorrowWallMaterial();
                _door = VaultDoor.Create(transform, pos, _doorRot, size, doorThickness, stone, remaining,
                    ItemRarityPalette.GetAccentColor(_doorRarity), openClips, doorModel, doorPlaqueHeight01,
                    doorBreakMaterial, doorCrackGlowMaterial, total);
                foreach (var t in _torches)
                    if (t != null) t.SetDoor(_door);
                _doorFitPos = pos; _doorFitSize = size;
            }
        }

        float NearestWall(Vector3 origin, Vector3 dir)
        {
            float best = -1f;
            int n = Physics.RaycastNonAlloc(origin, dir, s_wallHits, 16f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = s_wallHits[i].collider;
                if (c == null || c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic)
                    continue;
                if (c.GetComponentInParent<CharacterController>() != null)
                    continue;
                if (best < 0f || s_wallHits[i].distance < best)
                    best = s_wallHits[i].distance;
            }
            return best;
        }

        static readonly RaycastHit[] s_wallHits = new RaycastHit[16];

        // ── 松明が消えていたら置き直す（2026-11-05 Play で、置いた 2 本が層の生成の後始末で消え、扉が開けられなくなっていた） ──
        readonly List<string> _torchRooms = new List<string>();
        float _nextTorchCheck;
        int _torchSeedBump;

        void LateUpdate()
        {
            if (_door == null || _door.IsOpening || _door.HasBurst || Time.unscaledTime < _nextTorchCheck)
                return;
            _nextTorchCheck = Time.unscaledTime + 0.5f;
            int missing = 0;
            for (int i = _torches.Count - 1; i >= 0; i--)
            {
                if (_torches[i] != null) continue;
                missing++;
                Debug.LogWarning($"[TreasureVault] {name}: 松明が消えていた（置いた部屋: {(i < _torchRooms.Count ? _torchRooms[i] : "?")}）→ 置き直す", this);
                _torches.RemoveAt(i);
                if (i < _torchRooms.Count) _torchRooms.RemoveAt(i);
            }
            if (missing == 0)
                return;
            int want = _torches.Count + missing;
            int before = _torches.Count;
            PlaceTorches(new System.Random(Seed() + 7919 * (++_torchSeedBump)), want, false);
            for (int i = before; i < _torches.Count; i++)
                _torches[i].SetDoor(_door);
            int lost = want - _torches.Count;
            if (lost > 0)
                _door.ReduceTorches(lost);   // 置けなかった分は扉の数字から引く（開けられないままにしない）
        }

        public static int TorchCountFor(ItemRarity r)
        {
            switch (r)
            {
                case ItemRarity.Rare: return 3;
                case ItemRarity.Epic: return 4;
                case ItemRarity.Legendary: return 5;
                default: return 2;
            }
        }

        // ------------------------------------------------------------------ 宝箱

        ItemRarity PlaceChest(DungeonSocket entrance)
        {
            var placer = GetComponent<DungeonChestPlacer>();
            if (placer == null)
                return ItemRarity.Common;
            placer.Place();
            Transform chests = transform.Find(DungeonChestPlacer.ChestRootName);
            if (chests == null || chests.childCount == 0)
                return ItemRarity.Common;
            Transform chest = chests.GetChild(0);
            var worldChest = chest.GetComponentInChildren<WorldTreasureChest>(true);
            ItemRarity rarity = worldChest != null ? worldChest.Rarity : ItemRarity.Common;

            if (chestBackWallGap <= 0f || entrance == null)
                return rarity;
            if (!TryGetRoomBounds(GetComponent<DungeonModule>(), out Bounds room))
                return rarity;
            Vector3 outward = entrance.transform.forward; outward.y = 0f; outward.Normalize();
            float half = Mathf.Abs(Vector3.Dot(room.extents, new Vector3(Mathf.Abs(outward.x), 0f, Mathf.Abs(outward.z))));
            Vector3 p = room.center - outward * Mathf.Max(0.5f, half - chestBackWallGap);
            p.y = chest.position.y;
            chest.SetPositionAndRotation(p, Quaternion.LookRotation(outward, Vector3.up));

            if (chestLightIntensity > 0f)
            {
                var lightGo = new GameObject("VaultChestLight");
                lightGo.transform.SetParent(chests, true);
                lightGo.transform.position = p + Vector3.up * 2.4f + outward * 0.6f;
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = new Color(1f, 0.78f, 0.42f);
                l.intensity = chestLightIntensity;
                l.range = 6f;
                l.shadows = LightShadows.None;
            }
            return rarity;
        }

        // ------------------------------------------------------------------ 松明

        /// <summary>
        /// 層の別の部屋（普通の部屋だけ・1 部屋 1 本）の角に石像を置く。置けた数を返す。
        /// 置き場所: 部屋の床の四隅から <see cref="cornerInset"/> 内側。床があり、出入口から離れていて、周りが空いている所。
        /// </summary>
        int PlaceTorches(System.Random rng, int wanted, bool clear = true)
        {
            if (clear) { _torches.Clear(); _torchRooms.Clear(); }
            Transform layerRoot = transform.parent != null ? transform.parent : transform;
            var rooms = new List<DungeonModule>();
            foreach (var m in layerRoot.GetComponentsInChildren<DungeonModule>(true))
                if (m != null && m.kind == ModuleKind.Room && m != GetComponent<DungeonModule>())
                    rooms.Add(m);
            // 混ぜる
            for (int i = rooms.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (rooms[i], rooms[j]) = (rooms[j], rooms[i]);
            }

            foreach (var room in rooms)
            {
                if (_torches.Count >= wanted)
                    break;
                if (room == null || room.GetComponentInChildren<VaultTorch>(true) != null)
                    continue;   // もう松明がある部屋には置かない
                if (!TryFindCorner(room, rng, out Vector3 floor, out Quaternion facing))
                    continue;
                VaultSpell[] pool = SpellPool();
                VaultSpell spell = pool != null && pool.Length > 0 ? pool[rng.Next(pool.Length)] : VaultSpell.Fireball;
                if (spell == VaultSpell.Beam)
                    spell = VaultSpell.Fireball;
                VaultTorch.IceCrystalMeshes = iceCrystalMeshes;
                VaultTorch.IceCrystalMaterial = iceCrystalMaterial;
                VaultTorch.IceShellMaterial = iceShellMaterial;
                VaultTorch.DressVessels = dressVessels;
                VaultTorch.FlameTongueTexture = flameTongueTexture;
                VaultTorch.FlameBodyTexture = flameBodyTexture;
                VaultTorch.ParticleAddMaterial = particleAddMaterial;
                VaultTorch.LitIceMaterial = litIceMaterial;
                VaultTorch.StatueRaiseClip = statueRaiseClip;
                VaultTorch.StatueMaterial = statueMaterial;
                VaultTorch.BeamMaterial = beamMaterial;
                VaultTorch.StatueDipClip = statueDipClip;
                VaultTorch.StatueGrindClip = statueGrindClip;
                VaultTorch.StatueThudClip = statueThudClip;
                // 鳴らす瞬間に読み込むと遅れるので、置いたときに読んでおく
                if (statueDipClip != null) statueDipClip.LoadAudioData();
                if (statueGrindClip != null) statueGrindClip.LoadAudioData();
                if (statueThudClip != null) statueThudClip.LoadAudioData();   // ビームは炎の魔法になった。目のレンズの器は出さない（2026-11-06）
                VaultTorch torch = VaultTorch.Create(room.transform, floor, facing, spell,
                    statueModel, VesselFor(spell), statueHeight, vesselHeight, null,
                    LitVisualFor(spell), openClips, rejectClips, rejectClips, IconFor(spell));
                _torches.Add(torch);
                _torchRooms.Add(room.name);
            }
            return _torches.Count;
        }

        bool TryFindCorner(DungeonModule room, System.Random rng, out Vector3 floor, out Quaternion facing)
        {
            floor = default;
            facing = Quaternion.identity;
            if (!TryGetRoomBounds(room, out Bounds b))
                return false;
            var sockets = room.GetComponentsInChildren<DungeonSocket>(true);
            int start = rng.Next(4);
            // 床の外形（足元の四角）が壁より外へはみ出す部屋（丸い部屋・洞窟）があるので、
            // 角から部屋の中心へ少しずつ寄せながら、壁に囲まれた床を探す
            for (int k = 0; k < 4 * 6; k++)
            {
                int c = (start + k) % 4;
                int step = k / 4;
                float sx = (c & 1) == 0 ? -1f : 1f;
                float sz = (c & 2) == 0 ? -1f : 1f;
                float inX = Mathf.Min(cornerInset + step * 2f, b.extents.x * 0.8f);
                float inZ = Mathf.Min(cornerInset + step * 2f, b.extents.z * 0.8f);
                Vector3 p = new Vector3(b.center.x + sx * (b.extents.x - inX), b.max.y, b.center.z + sz * (b.extents.z - inZ));
                if (!Physics.Raycast(p + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    continue;
                if (hit.normal.y < 0.7f)
                    continue;
                if (!IsEnclosedByWalls(hit.point))
                    continue;
                bool nearDoor = false;
                foreach (var s in sockets)
                {
                    Vector3 d = s.transform.position - hit.point; d.y = 0f;
                    if (d.magnitude < doorClear) { nearDoor = true; break; }
                }
                if (nearDoor)
                    continue;
                // 周りが空いているか（柱・壺・壁にめり込まない）
                if (Physics.CheckCapsule(hit.point + Vector3.up * 0.6f, hit.point + Vector3.up * 1.8f, 0.55f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    continue;
                floor = hit.point;
                Vector3 toCenter = b.center - hit.point; toCenter.y = 0f;
                facing = Quaternion.LookRotation(toCenter.sqrMagnitude > 1e-4f ? toCenter.normalized : Vector3.forward, Vector3.up);
                return true;
            }
            return false;
        }

        // 部屋の中にいるか: 横 8 方向へ光線を飛ばし、ほとんどの方向で壁に当たること。
        // 部屋の外の何もない場所では、どの方向にも壁が無い
        static bool IsEnclosedByWalls(Vector3 floorPoint)
        {
            Vector3 o = floorPoint + Vector3.up * 1.2f;
            int hits = 0;
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 0.25f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                if (Physics.Raycast(o, dir, 40f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    hits++;
            }
            return hits >= 6;
        }

        GameObject VesselFor(VaultSpell s)
        {
            switch (s)
            {
                case VaultSpell.IceSpear: return iceVesselModel != null ? iceVesselModel : spearModel;
                case VaultSpell.Beam: return eyeModel;
                default: return fireVesselModel != null ? fireVesselModel : cageModel;
            }
        }

        Sprite IconFor(VaultSpell s)
        {
            switch (s)
            {
                case VaultSpell.IceSpear: return iceIcon;
                case VaultSpell.Fireball: return fireIcon;
                default: return null;
            }
        }

        GameObject LitVisualFor(VaultSpell s)
        {
            switch (s)
            {
                case VaultSpell.IceSpear: return iceSpearLitVisual;
                case VaultSpell.Beam: return beamLitVisual;
                default: return fireballLitVisual;
            }
        }

        // ------------------------------------------------------------------ 道具

        static bool TryGetRoomBounds(DungeonModule module, out Bounds room)
        {
            room = default;
            var floors = new List<Bounds>();
            if (module == null || module.CollectFloorFootprints(floors) == 0)
                return false;
            room = floors[0];
            foreach (var b in floors) if (b.size.x * b.size.z > room.size.x * room.size.z) room = b;
            return true;
        }

        Material BorrowWallMaterial()
        {
            foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
                if (r.name.StartsWith("Wall_") && r.sharedMaterial != null)
                    return r.sharedMaterial;
            return null;
        }

        /// <summary>この層で求める魔法の候補。層1は <see cref="firstLayerTorchSpells"/>（2026-11-04 体験版の層1に入れる）。</summary>
        VaultSpell[] SpellPool()
        {
            int depth = DungeonRunLootRoot.InferDepthFromHierarchy(transform);
            if (depth == 0 && firstLayerTorchSpells != null && firstLayerTorchSpells.Length > 0)
                return firstLayerTorchSpells;
            return torchSpells;
        }

        int Seed()
        {
            Vector3 p = transform.position;
            return Mathf.RoundToInt(p.x * 7.13f) * 73856093 ^ Mathf.RoundToInt(p.z * 3.71f) * 19349663 ^ ModularDungeonGenerator.LastBuildSeed;
        }

        DungeonSocket ResolveEntranceSocket()
        {
            var sockets = GetComponentsInChildren<DungeonSocket>(true);
            if (sockets.Length == 0)
                return null;
            if (!_entrance.HasValue)
                return sockets[0];
            DungeonSocket best = null;
            float bestD = float.MaxValue;
            foreach (var s in sockets)
            {
                float d = (s.transform.position - _entrance.Value).sqrMagnitude;
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }
    }
}
