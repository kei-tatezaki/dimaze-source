using System;
using System.Collections;
using Unity.AI.Navigation;
using UnityEngine;

/// <summary>
/// Stylized Fantasy Chest 等の宝箱。近づくとインタラクション一覧に表示され、E で開いてドロップする。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public class WorldTreasureChest : MonoBehaviour, IWorldInteractable, IForcedCombatRoomTrigger
{
    [Header("表示")]
    [SerializeField] string displayLabel = "interact.chest.open";
    [SerializeField] Sprite displayIcon;

    [Header("接近判定")]
    [SerializeField] BoxCollider interactVolume;

    [Header("蓋アニメ")]
    [Tooltip("sf_chest_*_empty 用。Assets/3D Assets/Stylized Fantasy Chest/Animation/chest_opening.anim を割り当てる")]
    [SerializeField] AnimationClip openClip;
    [SerializeField] Animator lidAnimator;
    [SerializeField] string openAnimationState = "chest_opening";
    [SerializeField, Min(0f)] float dropDelayAfterOpen = 0.35f;

    /// <summary>レア度 1 段階ぶんの中身。<see cref="rarityDrops"/> の 1 行。</summary>
    [Serializable]
    public class RarityDropTable
    {
        public ItemRarity rarity = ItemRarity.Common;

        [Tooltip("重み抽選の表。spawnChance が重み（相対確率）として使われる")]
        public LootBurstDropSpawner.DropEntry[] drops = Array.Empty<LootBurstDropSpawner.DropEntry>();

        [Tooltip("1 個出したあと、もう 1 回引く確率。0 なら ChestRarityRules の既定を使う")]
        [Range(0f, 1f)] public float continueDropChance;
    }

    [Header("ドロップ")]
    [Tooltip("レア度ごとの中身。該当する行があればこちらを使う。\n" +
             "DIMAZE > Items > Setup Chest Loot Tables で既定値を流し込める")]
    [SerializeField] RarityDropTable[] rarityDrops = Array.Empty<RarityDropTable>();

    [Tooltip("rarityDrops に該当行が無いときの表（手で置いた特別な宝箱向け）")]
    [SerializeField] LootBurstDropSpawner.DropEntry[] drops = Array.Empty<LootBurstDropSpawner.DropEntry>();
    [Tooltip("1 個出たあと、もう 1 回抽選するかどうか（外れるまで繰り返す）")]
    [SerializeField, Range(0f, 1f)] float continueDropChance = 0.45f;
    [SerializeField] LootBurstDropSpawner.Settings dropSettings = LootBurstDropSpawner.Settings.Default;
    [Tooltip("武器のレア度抽選を「実際より深い層」として扱う下駄。\n" +
             "強制戦闘のクリア報酬など、特別な宝箱で 2〜4 くらいに上げると当たりが出やすくなる。")]
    [SerializeField, Min(0)] int rarityDepthBonus;

    [Header("レア度")]
    [Tooltip("この宝箱のレア度。見た目・出る武器の最低レア度・量がこれで決まる。\n" +
             "ダンジョンでは DungeonChestPlacer が層の深さで抽選して上書きする。")]
    [SerializeField] ItemRarity rarity = ItemRarity.Common;

    [Tooltip("ON(既定): レア度でドロップの質と量を底上げする。\n" +
             "OFF: 上のドロップ設定をそのまま使う（手で置いた特別な宝箱向け）")]
    [SerializeField] bool useRarityTuning = true;

    [Tooltip("ON: 「開ける《レジェンダリー》」のようにレア度を添える")]
    [SerializeField] bool showRarityInLabel = true;

    [Header("物理判定")]
    [Tooltip("ON(既定): 実行時に体当たり用の当たり判定を作る。\n" +
             "OFF にするとすり抜けられる（ルートの BoxCollider は接近判定用のトリガーなので塞がない）")]
    [SerializeField] bool buildSolidCollider = true;

    [Tooltip("見た目より少しだけ細く作る。棘の先まで塞ぐと宝箱の横が通りにくくなる")]
    [SerializeField, Range(0.6f, 1f)] float solidHorizontalShrink = 0.86f;

    [Tooltip("ON(既定): 開けて中身が出きったら、沈んで消える。\n" +
             "残したままにすると、扉の前に湧いた宝箱が通せんぼになって詰む")]
    [SerializeField] bool disappearAfterOpen = true;

    [Tooltip("中身が飛び出しきるまでの待ち。ここを短くすると、拾う前に宝箱が沈み始める")]
    [SerializeField, Min(0f)] float disappearDelay = 0.9f;

    [Tooltip("沈んで消えるまでの時間")]
    [SerializeField, Min(0.05f)] float disappearDuration = 0.8f;

    [Tooltip("沈む距離(m)。宝箱の高さ(約1.1m)より大きくしないと床から頭が出る")]
    [SerializeField, Min(0.1f)] float disappearSinkDistance = 1.5f;

    [Tooltip("disappearAfterOpen が OFF のときだけ意味がある。\n" +
             "ON にすると、開けたあとも体当たりで止まったままになる")]
    [SerializeField] bool keepSolidAfterOpen;

    [Header("見た目")]
    [Tooltip("開いたときに表示する内側の装飾（任意）")]
    [SerializeField] GameObject innerLootVisual;

    [Header("口の光")]
    [Tooltip("開いたとき、宝箱の口をレア度の色に光らせる。光ってから中身が出る。")]
    [SerializeField] bool glowMouthOnOpen = true;

    [Tooltip("光の位置（宝箱のローカル座標）。口の内側あたりに置く。")]
    [SerializeField] Vector3 mouthLocalOffset = new Vector3(0f, 0.55f, 0f);

    [Tooltip("光が立ち上がるまでの秒数。中身はこのあとに出る。")]
    [SerializeField, Min(0f)] float mouthGlowRiseSeconds = 0.45f;

    ChestMouthGlow mouthGlow;

    ChestRarityVisual rarityVisual;
    BoxCollider solidCollider;

    const string SolidBodyName = "SolidBody (runtime)";

    /// <summary>
    /// 体当たり用の判定を置くレイヤー。
    ///
    /// Default に置くと、開けて飛び出したドロップがこの箱の上に落ちて<b>そこで着地扱いになる</b>。
    /// <see cref="WorldDroppedItem"/> は Default だけを床とみなす（当たり判定も、床を探すレイも）ので、
    /// 宝箱の蓋が床に見えてしまう。着地したドロップは静止するため、
    /// そのあと宝箱が沈んで消えると、アイテムだけ宙に浮いて残る。
    ///
    /// Default から外せば、ドロップはこの箱をすり抜けて床まで落ちる。
    /// プレイヤー(Human)との当たりは Physics の組み合わせ表が既定で有効なので、今までどおり塞ぐ。
    /// </summary>
    const string SolidBodyLayerName = "ChestBody";

    IWorldInteractGate openGate;

    bool opened;
    bool opening;

    void Reset()
    {
        interactVolume = GetComponent<BoxCollider>();
        if (interactVolume == null)
            interactVolume = gameObject.AddComponent<BoxCollider>();

        interactVolume.isTrigger = true;
        interactVolume.size = new Vector3(2.2f, 2.2f, 2.2f);
        interactVolume.center = new Vector3(0f, 1f, 0f);
    }

    void Awake()
    {
        if (interactVolume == null)
            interactVolume = GetComponent<BoxCollider>();

        // 近づいたかを見るトリガー（2.6m 角）が、カメラ・杭の照準・投げた杭などの光線に当たって
        // 「宝箱の周りに透明な当たりがある」状態だった（2026-11-10 本人報告。プロジェクトは queriesHitTriggers=ON）。
        // 近づいたかの判定は形の計算（WorldInteractableVolume.IsInside）なので、光線から外れる層へ移す。
        if (gameObject.layer == 0)
            gameObject.layer = 2;   // Ignore Raycast

        if (dropSettings.burstHorizontalMax <= 0f)
            dropSettings = LootBurstDropSpawner.Settings.Default;

        EnsureExcludedFromNavMeshBuild();
        HideInnerLootVisual();
        ResetLidToClosedPose();
        ApplyRarityToVisual();

        // 蓋を閉じた姿勢にしてから測ること。開いた蓋まで含めると当たり判定が伸びる
        EnsureSolidCollider();
    }

    /// <summary>
    /// 体当たり用の当たり判定を子に作る。
    ///
    /// ルートの BoxCollider は「近づいたか」を見るトリガー（2.2m 角）なので、
    /// これだけだと宝箱をすり抜けられる。見た目どおりに塞ぐ判定は別に要る。
    ///
    /// 子オブジェクトに置くのは、ルートに 2 つ目の BoxCollider を足すと
    /// <see cref="Reset"/> や <c>GetComponent&lt;BoxCollider&gt;()</c> がどちらを掴むか
    /// 分からなくなるため。実行時に作るのでプレハブは汚れない。
    /// </summary>
    void EnsureSolidCollider()
    {
        if (!buildSolidCollider || solidCollider != null)
            return;

        if (!TryComputeShellLocalBounds(out Bounds local))
            return;

        var go = new GameObject(SolidBodyName);
        go.transform.SetParent(transform, false);

        // ドロップが乗らないよう Default から外す（理由は SolidBodyLayerName を参照）。
        int solidLayer = LayerMask.NameToLayer(SolidBodyLayerName);
        if (solidLayer < 0)
        {
            solidLayer = gameObject.layer;
            Debug.LogWarning(
                $"[{nameof(WorldTreasureChest)}] レイヤー {SolidBodyLayerName} が未設定です。" +
                "ドロップが宝箱の上に乗ったままになります。",
                this);
        }

        go.layer = solidLayer;

        solidCollider = go.AddComponent<BoxCollider>();
        solidCollider.isTrigger = false;
        solidCollider.center = local.center;

        float shrink = Mathf.Clamp(solidHorizontalShrink, 0.6f, 1f);
        solidCollider.size = new Vector3(
            local.size.x * shrink,
            local.size.y,
            local.size.z * shrink);
    }

    /// <summary>
    /// 蓋と本体のメッシュ境界を、宝箱のルートのローカル空間でまとめる。
    ///
    /// <c>Renderer.bounds</c>（ワールドの AABB）を使うと、配置時のランダムな Y 回転のぶんだけ
    /// 箱が膨らんでしまう。メッシュ境界の 8 隅をルートのローカルへ移して測れば回転に左右されない。
    /// </summary>
    bool TryComputeShellLocalBounds(out Bounds local)
    {
        local = new Bounds();
        bool first = true;

        MeshFilter[] filters = GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            MeshFilter mf = filters[i];
            if (mf == null || mf.sharedMesh == null)
                continue;

            // 蓋(1_chest_top)と本体(1_chest_bottom)だけ。ChestRarityVisual と同じ見分け方
            if (!mf.gameObject.name.Contains("chest_"))
                continue;

            Bounds mesh = mf.sharedMesh.bounds;
            for (int c = 0; c < 8; c++)
            {
                var corner = new Vector3(
                    (c & 1) == 0 ? mesh.min.x : mesh.max.x,
                    (c & 2) == 0 ? mesh.min.y : mesh.max.y,
                    (c & 4) == 0 ? mesh.min.z : mesh.max.z);

                Vector3 p = transform.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (first)
                {
                    local = new Bounds(p, Vector3.zero);
                    first = false;
                }
                else
                {
                    local.Encapsulate(p);
                }
            }
        }

        return !first;
    }

    /// <summary>この宝箱のレア度。</summary>
    public ItemRarity Rarity => rarity;

    /// <summary>
    /// レア度を決める。生成直後（配置役・ディムグリフの効果など）から呼ぶ。
    /// 開けたあとに呼んでも中身は変わらない。
    /// </summary>
    public void ConfigureRarity(ItemRarity value)
    {
        rarity = ChestRarityRules.Clamp(value);
        ApplyRarityToVisual();
    }

    /// <summary>
    /// 素材箱にする（2026-11-17 本人「素材宝箱とかも追加して、そこからは素材がもらえる」）。
    /// ぼろい木箱の見た目になり、開けると素材だけが出る（<see cref="SanctumPartDropRules.OnMaterialChestOpened"/>）。レア度は無い。
    /// </summary>
    public void ConfigureAsMaterialChest()
    {
        materialChest = true;
        rarity = ItemRarity.Common;
        ApplyRarityToVisual();
    }

    /// <summary>
    /// 宝箱の本体を隠して、ぼろい木箱（<see cref="materialCrateVisual"/>）を被せる
    /// （2026-11-17 本人「これだと素材箱ってわからなくない？違うモデルが必要。ぼろい木箱とかね」）。
    /// </summary>
    void EnsureMaterialCrate()
    {
        if (materialCrateVisual == null || crateInstance != null)
            return;
        crateInstance = Instantiate(materialCrateVisual, transform);
        crateInstance.name = "MaterialCrate";
        crateInstance.transform.localPosition = Vector3.zero;
        crateInstance.transform.localRotation = Quaternion.identity;
        crateLidHinge = crateInstance.transform.Find("LidHinge");
        if (rarityVisual != null)
            rarityVisual.SetShellVisible(false);
        if (innerLootVisual != null)
            innerLootVisual.SetActive(false);
    }

    /// <summary>木箱のふたを、後ろの辺を軸に跳ね上げる（開いたまま）。</summary>
    IEnumerator CoOpenCrateLid()
    {
        if (crateLidHinge == null)
            yield break;
        Quaternion closed = crateLidHinge.localRotation;
        const float seconds = 0.32f;
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            float k = Mathf.Clamp01(t / seconds);
            float e = 1f - (1f - k) * (1f - k);
            float overshoot = Mathf.Sin(k * Mathf.PI) * 0.08f;
            crateLidHinge.localRotation = closed * Quaternion.Euler(-materialCrateLidAngle * (e + overshoot), 0f, 0f);
            yield return null;
        }
        crateLidHinge.localRotation = closed * Quaternion.Euler(-materialCrateLidAngle, 0f, 0f);
    }

    GameObject crateInstance;
    Transform crateLidHinge;

    public bool IsMaterialChest => materialChest;

    [Header("素材箱（2026-11-17）")]
    [Tooltip("ON: 開けると素材だけが出る木の箱。ふつうは配置役が ConfigureAsMaterialChest で立てる")]
    [SerializeField] bool materialChest;
    [SerializeField] string materialChestLabel = "interact.chest.material";
    [Tooltip("素材箱の見た目（ぼろい木箱）。子に \"LidHinge\"（ふたの軸）を持つ。DIMAZE/Items/Build Material Crate が入れる")]
    [SerializeField] GameObject materialCrateVisual;
    [SerializeField, Range(10f, 150f)] float materialCrateLidAngle = 105f;

    /// <summary>
    /// そのレア度の登録表を返す。<see cref="LootBurstDropSpawner.SpawnChainedBurstByRarity"/> に渡す。
    /// 表が空の段は、旧来の <see cref="drops"/> で代用する。
    /// </summary>
    LootBurstDropSpawner.DropEntry[] ResolveTierDrops(ItemRarity tier)
    {
        RarityDropTable table = FindDropTable(tier);
        if (table != null && table.drops != null && table.drops.Length > 0)
            return table.drops;

        return tier == ItemRarity.Common ? drops : null;
    }

    /// <summary>
    /// 口をレア度の色に光らせる。光りきるまで待ってから中身を出す。
    /// </summary>
    /// <param name="shown">光らせるレア度。実際に出る品のうち、いちばん高いもの。</param>
    IEnumerator CoGlowMouth(ItemRarity shown)
    {
        if (!glowMouthOnOpen)
            yield break;

        if (mouthGlow == null)
            mouthGlow = ChestMouthGlow.Attach(transform, mouthLocalOffset);

        if (mouthGlow == null)
            yield break;

        yield return mouthGlow.CoRise(
            ChestRarityRules.GetAccentColor(shown),
            ChestRarityRules.GetBeaconStrength(shown),
            mouthGlowRiseSeconds);
    }

    RarityDropTable FindDropTable(ItemRarity value)
    {
        if (rarityDrops == null)
            return null;

        for (int i = 0; i < rarityDrops.Length; i++)
            if (rarityDrops[i] != null && rarityDrops[i].rarity == value)
                return rarityDrops[i];

        return null;
    }

    void ApplyRarityToVisual()
    {
        if (rarityVisual == null)
            rarityVisual = GetComponent<ChestRarityVisual>();

        if (rarityVisual != null)
        {
            rarityVisual.ApplyRarity(rarity);
        }
        if (materialChest)
            EnsureMaterialCrate();
    }

    void EnsureExcludedFromNavMeshBuild()
    {
        NavMeshModifier modifier = GetComponent<NavMeshModifier>();
        if (modifier == null)
            modifier = gameObject.AddComponent<NavMeshModifier>();

        modifier.ignoreFromBuild = true;
        modifier.applyToChildren = true;
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);

    void OnDisable() => WorldInteractableRegistry.Unregister(this);

    public bool IsAvailable(Transform player)
    {
        if (opened || opening || !isActiveAndEnabled)
            return false;

        return WorldInteractableVolume.IsInside(interactVolume, player);
    }

    public string GetDisplayLabel()
    {
        if (materialChest)
            return GameStrings.ResolveLabel(materialChestLabel);

        string label = GameStrings.ResolveLabel(displayLabel);
        if (!showRarityInLabel)
            return label;

        // 色と形でも分かるが、遠目の色だけだと「銀か紫か」が暗所で紛れる。
        // 触れる距離まで来たら文字でも出す
        return WeaponRarityRules.FormatWithRarity(label, rarity);
    }

    public Sprite GetDisplayIcon() => displayIcon;

    public float GetDistanceSqr(Transform player) =>
        WorldInteractableVolume.GetDistanceSqr(interactVolume, player);

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player))
            return false;

        if (openGate != null && !openGate.CanInteract(player))
        {
            openGate.OnInteractBlocked(player);
            return true;
        }

        StartCoroutine(CoOpenAndDrop());
        return true;
    }

    public void SetInteractGate(IWorldInteractGate gate) => openGate = gate;

    public void ClearInteractGate() => openGate = null;

    public bool IsTriggerConsumed => opened;

    public Transform TriggerTransform => transform;

    /// <summary>強制戦闘開始時。宝箱は蓋を閉じたまま待つので何もしない。</summary>
    public void OnEncounterBegan()
    {
    }

    /// <summary>強制戦闘クリア時。報酬として自動で開く。</summary>
    public void OnEncounterCleared() => ForceOpen();

    /// <summary>ゲートを通さず開く（強制戦闘クリア報酬など）。</summary>
    public void ForceOpen()
    {
        if (opened || opening || !isActiveAndEnabled)
            return;

        StartCoroutine(CoOpenAndDrop());
    }

    public bool IsOpened => opened;
    public bool IsOpening => opening;

    [Header("開ける前の溜め（2026-11-09）")]
    [Tooltip("開ける直前に宝箱がガタガタ震える長さ。0 で無し")]
    [SerializeField, Min(0f)] float anticipationSeconds = 0.38f;

    IEnumerator CoAnticipation()
    {
        if (anticipationSeconds <= 0f)
            yield break;
        Quaternion baseRot = transform.localRotation;
        Vector3 basePos = transform.localPosition;
        for (float t = 0f; t < anticipationSeconds; t += Time.deltaTime)
        {
            float k = t / anticipationSeconds;
            float amp = Mathf.Lerp(0.5f, 2.4f, k);   // だんだん強く
            transform.localRotation = baseRot * Quaternion.Euler(Mathf.Sin(t * 53f) * amp * 0.4f, 0f, Mathf.Sin(t * 47f) * amp);
            transform.localPosition = basePos + Vector3.up * (Mathf.Abs(Mathf.Sin(t * 31f)) * 0.02f * k);
            yield return null;
        }
        transform.localRotation = baseRot;
        transform.localPosition = basePos;
    }

    IEnumerator CoOpenAndDrop()
    {
        opening = true;
        yield return CoAnticipation();

        if (materialChest)
        {
            // 素材箱: 武器や薬は出さず、素材だけ。木箱を被せてある時は、そのふたを開ける
            // 目印の白い粒は、開けたら止める（残っている粒は消えるまで昇る）
            if (crateInstance != null)
                foreach (ParticleSystem sparkle in crateInstance.GetComponentsInChildren<ParticleSystem>())
                    sparkle.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (crateLidHinge != null)
                yield return CoOpenCrateLid();
            else
                yield return CoPlayLidOpenAnimation();
            if (dropDelayAfterOpen > 0f)
                yield return new WaitForSeconds(dropDelayAfterOpen);
            SanctumPartDropRules.OnMaterialChestOpened(transform, dropSettings);
            opened = true;
            opening = false;
            if (disappearAfterOpen)
                yield return CoSinkAndVanish();
            yield break;
        }

        ShowInnerLootVisual();
        yield return CoPlayLidOpenAnimation();

        // 中身を先に引いておく。光る色を『実際に出る品』に合わせるため（自分・2026-09-24）。
        // 宝箱のレア度で光らせると、白い宝箱が白く光ったのに緑の武器が出る、という嘘になる。
        int depthBonusForPlan = rarityDepthBonus;
        float continueChanceForPlan = continueDropChance;

        RarityDropTable ownTableForPlan = FindDropTable(rarity);
        if (ownTableForPlan != null && ownTableForPlan.continueDropChance > 0f)
            continueChanceForPlan = ownTableForPlan.continueDropChance;

        if (useRarityTuning)
        {
            depthBonusForPlan += ChestRarityRules.GetWeaponDepthBonus(rarity);
            continueChanceForPlan = Mathf.Max(
                continueChanceForPlan, ChestRarityRules.GetContinueDropChance(rarity));
        }

        System.Collections.Generic.List<LootBurstDropSpawner.PlannedDrop> plan =
            LootBurstDropSpawner.PlanChainedBurstByRarity(
                transform, ResolveTierDrops, continueChanceForPlan, rarity, depthBonusForPlan);

        // 蓋が開いたら、まず口が『出る品の』レア度の色に光る。
        // 中身より先に色を見せたいので、光りきるまでここで待つ（自分・2026-09-23）。
        yield return CoGlowMouth(LootBurstDropSpawner.ResolveBestRarity(plan, rarity));

        if (dropDelayAfterOpen > 0f)
            yield return new WaitForSeconds(dropDelayAfterOpen);

        // レア度は「質」と「量」の両方に効く。
        //   質: 出る武器の最低レア度 = 宝箱のレア度（GetWeaponRarityFloor）
        //       ＋ 実際より深い層として扱う下駄（下限に張り付かせないため）
        //   量: もう 1 個引く確率が上がる
        // 上で引いておいた中身をそのまま出す。
        // rarityDrops は「そのレア度が出たときに何が入っているか」の登録表として読む
        // （LootBurstDropSpawner 側に経緯）。
        LootBurstDropSpawner.SpawnPlannedBurst(
            transform, plan, dropSettings, null, depthBonusForPlan);

        // 素材を上乗せで出す（2026-11-17）
        SanctumPartDropRules.OnChestOpened(transform, rarity, dropSettings);

        opened = true;
        opening = false;

        if (disappearAfterOpen)
        {
            yield return CoSinkAndVanish();
            yield break;
        }

        if (!keepSolidAfterOpen && solidCollider != null)
            solidCollider.enabled = false;
    }

    /// <summary>
    /// 開け終わった宝箱を沈めて消す。
    ///
    /// <b>残すと詰む。</b> 扉の前や細い通り道に湧いた宝箱が、開けたあとも体当たり判定を
    /// 持ったまま居座ると、そこを通れなくなる（自分の指摘: 鍵部屋の前に湧いたら詰む）。
    /// かといって開けた瞬間に消すとポンと消えて不自然なので、
    /// 中身が飛び出しきるのを待ってから床に沈める。
    ///
    /// 消し方は <c>Destroy</c> ではなく <c>SetActive(false)</c>。
    /// 強制戦闘部屋（<see cref="IForcedCombatRoomTrigger"/>）がこの宝箱を握っているので、
    /// 参照ごと消すと向こうが null を掴む。無効にするだけなら
    /// <see cref="IsTriggerConsumed"/> は今までどおり読める。
    /// </summary>
    IEnumerator CoSinkAndVanish()
    {
        if (disappearDelay > 0f)
            yield return new WaitForSeconds(disappearDelay);

        // 沈み始めた時点で通れるようにする。沈みきるまで塞いだままだと、
        // 見た目は消えているのに壁が残っている状態になる
        if (solidCollider != null)
            solidCollider.enabled = false;

        Vector3 from = transform.position;
        Vector3 to = from + Vector3.down * disappearSinkDistance;
        Vector3 baseScale = transform.localScale;

        float duration = Mathf.Max(0.05f, disappearDuration);
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            // はじめゆっくり、最後に落ちる。等速だとエレベーターに見える
            float k = Mathf.Clamp01(t / duration);
            float ease = k * k;

            transform.position = Vector3.Lerp(from, to, ease);
            transform.localScale = baseScale * Mathf.Lerp(1f, 0.82f, ease);
            yield return null;
        }

        gameObject.SetActive(false);
    }

    IEnumerator CoPlayLidOpenAnimation()
    {
        if (TryPlayWithExistingAnimator(out float animatorLength))
        {
            if (animatorLength > 0f)
                yield return new WaitForSeconds(animatorLength);
            yield break;
        }

        if (openClip == null)
        {
            Debug.LogWarning($"[{nameof(WorldTreasureChest)}] Open Clip が未設定です: {name}", this);
            yield break;
        }

        Transform lid = FindLidTransform();
        if (lid == null)
        {
            Debug.LogWarning($"[{nameof(WorldTreasureChest)}] 蓋 (1_chest_top) が見つかりません: {name}", this);
            yield break;
        }

        yield return CoSampleClipOnLid(lid, openClip);
    }

    bool TryPlayWithExistingAnimator(out float clipLength)
    {
        clipLength = 0f;
        ResolveLidAnimator();
        if (lidAnimator == null || lidAnimator.runtimeAnimatorController == null)
            return false;

        if (!lidAnimator.enabled)
            lidAnimator.enabled = true;

        if (!string.IsNullOrEmpty(openAnimationState))
            lidAnimator.Play(openAnimationState, 0, 0f);

        clipLength = ResolveAnimatorClipLength(lidAnimator, openAnimationState, openClip);
        return true;
    }

    void ResolveLidAnimator()
    {
        if (lidAnimator != null)
            return;

        Animator[] animators = GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < animators.Length; i++)
        {
            if (animators[i] != null)
            {
                lidAnimator = animators[i];
                return;
            }
        }
    }

    static float ResolveAnimatorClipLength(Animator animator, string stateName, AnimationClip fallbackClip)
    {
        if (animator == null || animator.runtimeAnimatorController == null)
            return fallbackClip != null ? fallbackClip.length : 0f;

        AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i];
            if (clip != null && clip.name == stateName)
                return clip.length;
        }

        if (clips.Length > 0 && clips[0] != null)
            return clips[0].length;

        return fallbackClip != null ? fallbackClip.length : 0f;
    }

    static IEnumerator CoSampleClipOnLid(Transform lid, AnimationClip clip)
    {
        float duration = Mathf.Max(clip.length, 0.01f);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            clip.SampleAnimation(lid.gameObject, Mathf.Min(elapsed, duration));
            yield return null;
        }

        clip.SampleAnimation(lid.gameObject, duration);
    }

    Transform FindLidTransform()
    {
        Transform[] children = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            Transform child = children[i];
            if (child != null && child.name.Contains("chest_top"))
                return child;
        }

        return null;
    }

    void ResetLidToClosedPose()
    {
        ResolveLidAnimator();
        if (lidAnimator != null)
            lidAnimator.enabled = false;

        if (openClip == null)
            return;

        Transform lid = FindLidTransform();
        if (lid != null)
            openClip.SampleAnimation(lid.gameObject, 0f);
    }

    void HideInnerLootVisual()
    {
        if (innerLootVisual == null)
            innerLootVisual = FindInnerLootVisual();

        if (innerLootVisual != null)
            innerLootVisual.SetActive(false);
    }

    void ShowInnerLootVisual()
    {
        if (innerLootVisual == null)
            innerLootVisual = FindInnerLootVisual();

        if (innerLootVisual != null)
            innerLootVisual.SetActive(true);
    }

    GameObject FindInnerLootVisual()
    {
        Transform[] children = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            Transform child = children[i];
            if (child == null || child == transform)
                continue;

            string name = child.name;
            if (name.Contains("inner") || name.Contains("threasure") || name.Contains("treasure"))
                return child.gameObject;
        }

        return null;
    }

    void OnDrawGizmosSelected()
    {
        BoxCollider box = interactVolume != null ? interactVolume : GetComponent<BoxCollider>();
        if (box != null)
        {
            Gizmos.color = new Color(0.95f, 0.72f, 0.15f, 0.35f);
            Gizmos.matrix = box.transform.localToWorldMatrix;
            Gizmos.DrawCube(box.center, box.size);
        }

        LootBurstDropSpawner.DrawGizmos(transform, dropSettings);
    }
}
