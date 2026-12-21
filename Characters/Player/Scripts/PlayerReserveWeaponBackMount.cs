using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 控えの武器（装備枠 6）を背中に背負って見せる（2026-10-12 自分「今控えにある武器は背中に背負うようにしてほしい」）。
///
/// <para>
/// 参考: モンスターハンター（大剣・太刀を背中に斜め）、エルデンリング／ダークソウル（使っていない武器を背中に）。
/// 持ち替えモーション（<see cref="PlayerWeaponSwapInput"/>）が「右肩越しに背中へ手を回す → 前へ抜く」なので、
/// <b>柄が右肩の上に来て、刃先が左の腰へ下がる斜め</b>に置く。手が背中へ回った瞬間に、
/// 手の武器と背中の武器が入れ替わる（ItemBox.EquipmentChanged で両方が張り替わる）。
/// </para>
///
/// <para>
/// 背中の武器は<b>ただの飾り</b>。生成は休ませた親の下で行い、Awake が走る前に
/// メッシュ以外のスクリプト・コライダー・音・パーティクルを全部取り除く。
/// 当たり判定や斬撃の尾が背中で動いたり、手の武器として登録されたりしないようにするため。
/// </para>
///
/// <para>
/// 置き方は「握り（Grip）の位置」と「刃の向き（握りから見たメッシュの中心の方向）」「刃の平らな面（一番薄い軸）」から
/// 自動で合わせるので、武器ごとのモデルの向きの違いを気にしなくてよい。値は種類ごとに Inspector で詰める。
/// ボーンは 100 倍スケールで入っているので、値はすべてメートルで書き、ボーンの lossyScale で割って使う。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public class PlayerReserveWeaponBackMount : MonoBehaviour
{
    [System.Serializable]
    public class KindPose
    {
        public WeaponKind kind = WeaponKind.Sword;
        [Tooltip("握りを置く位置（ボーンから見たメートル。X+ 右／Y+ 上／Z− 背中側）")]
        public Vector3 gripPosition = new Vector3(0.16f, 0.20f, -0.17f);
        [Tooltip("刃の向き（同じ座標）。既定は左下へ")]
        public Vector3 bladeDirection = new Vector3(-0.55f, -0.83f, 0f);
        [Tooltip("刃の平らな面が向く方向。既定は真後ろ（背中に平らに付ける）")]
        public Vector3 flatNormal = new Vector3(0f, 0f, -1f);
        [Tooltip("手で持つときの大きさに掛ける倍率")]
        [Min(0.05f)] public float scale = 1f;
    }

    [Header("取り付け")]
    [Tooltip("空なら下の名前で子から探す")]
    [SerializeField] Transform mountBone;
    [SerializeField] string mountBoneName = "chest";

    [Header("種類ごとの置き方（無い種類は先頭の置き方を使う）")]
    [SerializeField] List<KindPose> poses = new List<KindPose>
    {
        new KindPose { kind = WeaponKind.Sword },
        new KindPose { kind = WeaponKind.Axe, gripPosition = new Vector3(0.14f, 0.22f, -0.17f), bladeDirection = new Vector3(-0.45f, -0.89f, 0f) },
        new KindPose { kind = WeaponKind.Staff, gripPosition = new Vector3(0.10f, 0.05f, -0.17f), bladeDirection = new Vector3(-0.35f, 0.94f, 0f) },
        new KindPose { kind = WeaponKind.Bow, gripPosition = new Vector3(0f, 0.05f, -0.18f), bladeDirection = new Vector3(-0.55f, 0.83f, 0f) },
        new KindPose { kind = WeaponKind.Knuckle, gripPosition = new Vector3(0.22f, -0.42f, -0.06f), bladeDirection = new Vector3(0f, -1f, 0f), flatNormal = new Vector3(1f, 0f, 0f), scale = 0.8f },
    };

    [Header("表示")]
    [Tooltip("起床演出の間は隠す（倒れた姿勢で床にめり込むとき用）")]
    [SerializeField] bool hideDuringWakeUp;

    const string HolderName = "__ReserveWeaponBack";

    Transform holder;
    GameObject visual;
    string lastRaw = "\0";

    /// <summary>今背中に出ている武器（無ければ null）。</summary>
    public GameObject Visual => visual;

    void OnEnable()
    {
        ItemBox.EquipmentChanged += Refresh;
        lastRaw = "\0";
        Refresh();
    }

    void OnDisable()
    {
        ItemBox.EquipmentChanged -= Refresh;
    }

    void OnDestroy()
    {
        ClearVisual();
    }

    void LateUpdate()
    {
        // ItemBox が後から生まれる（セーブ復元）ことがあるので、出ていないうちは見張る。
        if (lastRaw == "\0")
            Refresh();

        if (visual != null && hideDuringWakeUp)
        {
            bool show = !DungeonWakeUpSequence.IsPlaying;
            if (visual.activeSelf != show)
                visual.SetActive(show);
        }
    }

    /// <summary>控えの枠を読み直して背中を張り替える。</summary>
    public void Refresh()
    {
        ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
        if (box == null)
            return;

        string raw = box.GetEquippedSlotRaw(ItemBox.EquipSlotWeaponReserve) ?? "";
        if (raw == lastRaw && (visual != null || string.IsNullOrEmpty(raw)))
            return;
        lastRaw = raw;

        ClearVisual();

        string id = box.GetEquippedReserveWeaponItemId();
        if (string.IsNullOrEmpty(id))
            return;

        ItemData data = box.GetItemData(id);
        if (data == null || !data.IsWeapon || data.EquipBodyPrefab == null)
            return;

        Transform bone = ResolveBone();
        if (bone == null)
        {
            Debug.LogWarning("[ReserveWeaponBack] 取り付けボーンが見つかりません: " + mountBoneName, this);
            return;
        }

        EnsureHolder(bone);
        visual = BuildDecorativeVisual(data);
        if (visual == null)
            return;

        Place(visual.transform, data);
    }

    // ------------------------------------------------------------------ 生成

    GameObject BuildDecorativeVisual(ItemData data)
    {
        // 休ませた親の下で作る。こうすると中のスクリプトの Awake が走らない。
        var staging = new GameObject("__staging");
        staging.SetActive(false);
        staging.transform.SetParent(holder, false);

        GameObject root = WeaponEquipAnchor.InstantiateEquipVisual(data.EquipBodyPrefab, staging.transform);
        if (root == null)
        {
            Destroy(staging);
            return null;
        }

        WeaponEquipAnchor.StripDropOnlyVisualChildrenForHandAttach(root.transform);
        StripToMeshesOnly(root);

        root.name = "ReserveWeapon_" + data.itemId;
        root.transform.SetParent(holder, false);
        Destroy(staging);
        return root;
    }

    /// <summary>メッシュの描画だけ残す。パーティクル・尾・光は子ごと休ませ、それ以外の部品は取り除く。</summary>
    static void StripToMeshesOnly(GameObject root)
    {
        // パーティクル・尾・線・光は、その子ごと休ませる（部品を外すより安全）。
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r is MeshRenderer || r is SkinnedMeshRenderer)
                continue;
            r.gameObject.SetActive(false);
        }
        foreach (Light l in root.GetComponentsInChildren<Light>(true))
            l.gameObject.SetActive(false);

        // スクリプトは依存があると消えないので、消えるまで数回回す。
        for (int pass = 0; pass < 4; pass++)
        {
            bool any = false;
            foreach (Component c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null || c is Transform || c is MeshFilter || c is MeshRenderer
                    || c is SkinnedMeshRenderer || c is LODGroup)
                    continue;
                if (!c.gameObject.activeSelf && !(c is MonoBehaviour) && !(c is Collider))
                    continue; // 休ませた子の中の描画部品はそのまま

                try
                {
                    DestroyImmediate(c);
                    any = true;
                }
                catch
                {
                    // RequireComponent で止まったものは次の周で
                }
            }
            if (!any)
                break;
        }

        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            if (r is SkinnedMeshRenderer smr)
                smr.updateWhenOffscreen = true;
        }
    }

    // ------------------------------------------------------------------ 置き方

    void Place(Transform root, ItemData data)
    {
        KindPose pose = ResolvePose(data.weaponKind);
        float k = ScaleFactor();   // メートル → ボーンのローカル単位

        // 測るときは素の状態（親から見て原点・回転なし・等倍）にしておく。
        root.localPosition = Vector3.zero;
        root.localRotation = Quaternion.identity;
        root.localScale = Vector3.one;

        Vector3 gripLocal = Vector3.zero;   // root のローカル
        if (WeaponEquipAnchor.TryResolveGrip(root, out Transform grip))
            gripLocal = root.InverseTransformPoint(grip.position);

        if (!TryMeasureLocalBounds(root, out Bounds b))
        {
            b = new Bounds(gripLocal + Vector3.up * 0.5f, new Vector3(0.05f, 1f, 0.05f));
        }

        // 刃の向き = 握りから見て、メッシュの遠い端の方向。一番長い軸に沿わせる。
        Vector3 longAxis = LongestAxis(b.size);
        Vector3 toCenter = b.center - gripLocal;
        Vector3 bladeLocal = Vector3.Dot(toCenter, longAxis) >= 0f ? longAxis : -longAxis;
        if (toCenter.sqrMagnitude > 1e-6f && Vector3.Dot(toCenter.normalized, longAxis) * Vector3.Dot(toCenter.normalized, longAxis) < 0.25f)
            bladeLocal = toCenter.normalized; // 握りが端に無い（中心に近い）形は中心方向を使う
        Vector3 flatLocal = ShortestAxis(b.size);

        Quaternion weaponBasis = Quaternion.LookRotation(bladeLocal, Vector3.ProjectOnPlane(flatLocal, bladeLocal).normalized);
        Vector3 bladeWanted = pose.bladeDirection.sqrMagnitude > 1e-6f ? pose.bladeDirection.normalized : Vector3.down;
        Vector3 flatWanted = Vector3.ProjectOnPlane(pose.flatNormal, bladeWanted);
        if (flatWanted.sqrMagnitude < 1e-6f)
            flatWanted = Vector3.ProjectOnPlane(Vector3.back, bladeWanted);
        Quaternion wantedBasis = Quaternion.LookRotation(bladeWanted, flatWanted.normalized);
        Quaternion rot = wantedBasis * Quaternion.Inverse(weaponBasis);

        // 大きさは手で持つときと同じワールドの大きさ × 倍率。
        Vector3 world = WeaponEquipAnchor.ResolveHandAttachWorldScale(data) * pose.scale;
        Vector3 localScale = WeaponEquipAnchor.ComputeHandAttachLocalScale(holder, world);

        root.localRotation = rot;
        root.localScale = localScale;
        Vector3 gripAfter = rot * Vector3.Scale(gripLocal, localScale);
        root.localPosition = pose.gripPosition * k - gripAfter;
    }

    KindPose ResolvePose(WeaponKind kind)
    {
        for (int i = 0; i < poses.Count; i++)
            if (poses[i] != null && poses[i].kind == kind)
                return poses[i];
        return poses.Count > 0 && poses[0] != null ? poses[0] : new KindPose();
    }

    static bool TryMeasureLocalBounds(Transform root, out Bounds bounds)
    {
        bounds = default;
        bool has = false;
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || !mf.gameObject.activeSelf && mf.transform != root)
                continue;
            Encapsulate(root, mf.transform, mf.sharedMesh.bounds, ref bounds, ref has);
        }
        foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr.sharedMesh == null)
                continue;
            Encapsulate(root, smr.transform, smr.sharedMesh.bounds, ref bounds, ref has);
        }
        return has;
    }

    static void Encapsulate(Transform root, Transform t, Bounds local, ref Bounds into, ref bool has)
    {
        Vector3 c = local.center, e = local.extents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            Vector3 p = root.InverseTransformPoint(t.TransformPoint(corner));
            if (!has) { into = new Bounds(p, Vector3.zero); has = true; }
            else into.Encapsulate(p);
        }
    }

    static Vector3 LongestAxis(Vector3 s) =>
        s.x >= s.y && s.x >= s.z ? Vector3.right : (s.y >= s.z ? Vector3.up : Vector3.forward);

    static Vector3 ShortestAxis(Vector3 s) =>
        s.x <= s.y && s.x <= s.z ? Vector3.right : (s.y <= s.z ? Vector3.up : Vector3.forward);

    // ------------------------------------------------------------------ 骨

    Transform ResolveBone()
    {
        if (mountBone != null)
            return mountBone;
        if (string.IsNullOrEmpty(mountBoneName))
            return null;

        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == mountBoneName)
            {
                mountBone = t;
                return t;
            }
        }
        return null;
    }

    void EnsureHolder(Transform bone)
    {
        if (holder != null && holder.parent == bone)
            return;

        for (int i = 0; i < bone.childCount; i++)
        {
            if (bone.GetChild(i).name == HolderName)
            {
                holder = bone.GetChild(i);
                return;
            }
        }

        holder = new GameObject(HolderName).transform;
        holder.SetParent(bone, false);
        holder.localPosition = Vector3.zero;
        holder.localRotation = Quaternion.identity;
        holder.localScale = Vector3.one;
    }

    float ScaleFactor()
    {
        if (holder == null)
            return 1f;
        float s = Mathf.Abs(holder.lossyScale.x);
        return s < 0.0001f ? 1f : 1f / s;
    }

    void ClearVisual()
    {
        if (visual != null)
            Destroy(visual);
        visual = null;
    }

    [ContextMenu("置き直す")]
    void ReplaceFromMenu()
    {
        lastRaw = "\0";
        Refresh();
    }
}
