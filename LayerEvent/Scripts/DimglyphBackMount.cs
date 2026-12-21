using UnityEngine;

/// <summary>
/// 持っているディムグリフを主人公の背中に逆三角形（▽）で並べる。
/// 上段に 2 枚、下段の中央に 1 枚。1 枚目は下段の中央から置く。
///
/// ボーンは 100 倍スケールで入っているので、インスペクタの値は全部メートルで書き、
/// 実際の localPosition / localScale はボーンの lossyScale で割って求める。
/// </summary>
[DisallowMultipleComponent]
public class DimglyphBackMount : MonoBehaviour
{
    [Header("取り付け")]
    [Tooltip("空なら下の名前で子から探す")]
    [SerializeField] Transform mountBone;
    [SerializeField] string mountBoneName = "chest";

    [Tooltip("ボーンから見た取り付け位置（メートル）。Z のマイナスが背中側")]
    [SerializeField] Vector3 mountLocalOffset = new Vector3(0f, 0.045f, -0.105f);
    [SerializeField] Vector3 mountLocalEuler = new Vector3(0f, 0f, 0f);

    [Header("並べ方（メートル・度）")]
    [Tooltip("石板の大きさ。1 = 元のプレハブのまま（幅 0.34m）")]
    [SerializeField, Min(0.01f)] float tabletScale = 0.30f;
    [Tooltip("上段 2 枚の中心からの左右の振り")]
    [SerializeField] float spreadX = 0.062f;
    [Tooltip("上段と下段の高さの差")]
    [SerializeField] float rowY = 0.105f;
    [Tooltip("外へ開く傾き。下段は 0")]
    [SerializeField] float tiltZ = 9f;
    [Tooltip("背中の丸みに沿わせる前後の押し込み")]
    [SerializeField] float sideZ = 0.012f;

    [Header("浮かせてついてくる（2026-10-12）")]
    [Tooltip("ON: 背中に貼らず、右肩の後ろ上に浮かせて遅れてついてこさせる（NieR のポッド風）")]
    [SerializeField] bool floatFollow = true;
    [Tooltip("追う点（キャラから見たメートル。X+ 右／Y+ 上／Z− 後ろ）")]
    [SerializeField] Vector3 followOffset = new Vector3(0.38f, 1.78f, -0.5f);
    [Tooltip("遅れて追いつくまでの秒数")]
    [SerializeField, Min(0.01f)] float followSmoothTime = 0.12f;
    [Tooltip("これより離れたら瞬間移動（ワープ・層移動）")]
    [SerializeField, Min(1f)] float teleportDistance = 6f;
    [Tooltip("振り向きに追いつく速さ。大きいほど早く追いつく（指数で減速するので止まり際がなめらか）")]
    [SerializeField, Min(0.1f)] float turnSharpness = 5f;
    [Tooltip("回る輪の半径（m）")]
    [SerializeField, Min(0f)] float orbitRadius = 0.3f;
    [Tooltip("輪を回る速さ（度/秒）")]
    [SerializeField] float orbitDegreesPerSecond = 28f;
    [Tooltip("上下にぷかぷかする振れ幅（m）と周期（秒）")]
    [SerializeField, Min(0f)] float bobAmplitude = 0.06f;
    [SerializeField, Min(0.1f)] float bobPeriod = 2.2f;
    [Tooltip("浮かせたときの大きさの倍率（背中のときの tabletScale に掛ける）")]
    [SerializeField, Min(0.1f)] float floatScaleMultiplier = 1.7f;
    [Tooltip("軌道（光の尾）の長さ（秒）・幅（m）")]
    [SerializeField, Min(0f)] float trailSeconds = 0.45f;
    [SerializeField, Min(0f)] float trailWidth = 0.035f;

    [Header("石板のプレハブ")]
    [SerializeField] GameObject dangerPrefab;
    [SerializeField] GameObject rewardPrefab;
    [SerializeField] GameObject bindPrefab;

    [Header("エディタ確認用")]
    [Tooltip("Play していないときに、この枚数で並べて見る（0〜3）")]
    [SerializeField, Range(0, 3)] int previewCount = 0;
    [SerializeField] DimglyphType previewType = DimglyphType.Danger;

    const string HolderName = "__DimglyphBackMount";

    /// <summary>今シーンに居る主人公の背中。取得演出の着弾先を引くのに使う。</summary>
    public static DimglyphBackMount Active { get; private set; }

    Transform holder;
    int lastBuiltCount;
    Vector3 followPos;
    Vector3 followVel;
    Quaternion followRot = Quaternion.identity;
    bool followInit;
    static Material s_trailMaterial;

    void OnEnable()
    {
        Active = this;
        DimglyphRun.Changed += Rebuild;
        Rebuild();
    }

    void OnDisable()
    {
        if (Active == this) Active = null;
        DimglyphRun.Changed -= Rebuild;
    }

    /// <summary>今の所持内容で並べ直す。</summary>
    public void Rebuild()
    {
        Transform bone = ResolveBone();
        if (bone == null)
        {
            Debug.LogWarning("[DimglyphBackMount] 取り付けボーンが見つかりません: " + mountBoneName, this);
            return;
        }

        EnsureHolder(bone);
        ClearHolder();

        int count = Application.isPlaying ? DimglyphRun.Count : previewCount;
        if (count <= 0)
        {
            lastBuiltCount = 0;
            return;
        }

        for (int i = 0; i < count && i < 3; i++)
        {
            DimglyphType type = Application.isPlaying && i < DimglyphRun.Count
                ? DimglyphRun.Held[i]
                : (DimglyphType)(((int)previewType + i) % 3);

            GameObject prefab = PrefabFor(type);
            if (prefab == null)
                continue;

            GameObject go = Instantiate(prefab, holder);
            go.name = "Dimglyph_" + i + "_" + type;
            PlaceSlot(go.transform, i);
            if (UseFloat)
                AddTrail(go, type);

            // 今回増えた 1 枚だけ跳ねる。全部跳ねると何が増えたか分からない
            if (Application.isPlaying && i == count - 1 && count > lastBuiltCount)
                go.AddComponent<DimglyphPopIn>();
        }

        lastBuiltCount = count;
    }

    /// <summary>
    /// スロットの並び。1 枚目は下段の中央、2〜3 枚目が上段の左右。
    /// こうすると 1 枚のときに中央に来て、3 枚で ▽ が完成する。
    /// </summary>
    bool UseFloat => floatFollow && Application.isPlaying;

    void PlaceSlot(Transform t, int index)
    {
        if (UseFloat)
        {
            // 位置は LateUpdate が毎フレーム決める。ここでは大きさだけ。
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one * tabletScale * floatScaleMultiplier * ScaleFactor();
            return;
        }

        Vector3 local;   // メートル。ホルダーから見た位置
        float tilt;
        if (index == 0)
        {
            local = new Vector3(0f, -rowY * 0.5f, 0f);
            tilt = 0f;
        }
        else if (index == 1)
        {
            local = new Vector3(-spreadX, rowY * 0.5f, sideZ);
            tilt = tiltZ;
        }
        else
        {
            local = new Vector3(spreadX, rowY * 0.5f, sideZ);
            tilt = -tiltZ;
        }

        // 石板の原点は下端中央なので、中心が狙った位置に来るよう半分ぶん下げる
        float halfHeight = 0.52f * 0.5f * tabletScale;
        local.y -= halfHeight;

        float k = ScaleFactor();
        t.localPosition = local * k;
        t.localRotation = Quaternion.Euler(0f, 0f, tilt);
        t.localScale = Vector3.one * tabletScale * k;
    }

    Transform ResolveBone()
    {
        if (mountBone != null)
            return mountBone;

        if (string.IsNullOrEmpty(mountBoneName))
            return null;

        Transform[] all = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].name == mountBoneName)
            {
                mountBone = all[i];
                return mountBone;
            }
        }
        return null;
    }

    /// <summary>ボーンが 100 倍で入っているので、メートル → ボーンのローカル単位に直す係数。</summary>
    float ScaleFactor()
    {
        if (holder == null)
            return 1f;

        Transform parent = holder.parent;
        if (parent == null)
            return 1f;

        float s = Mathf.Abs(parent.lossyScale.x);
        return s < 0.0001f ? 1f : 1f / s;
    }

    void EnsureHolder(Transform bone)
    {
        if (UseFloat)
        {
            // 浮かせるときは骨の子にしない（体の揺れに引きずられない）。キャラの直下に置いて、位置は毎フレーム上書きする。
            if (holder == null || holder.parent != transform)
            {
                Transform found = transform.Find(HolderName);
                holder = found != null ? found : new GameObject(HolderName).transform;
                holder.SetParent(transform, false);
                followInit = false;
            }
            holder.localScale = Vector3.one;
            return;
        }

        if (holder != null && holder.parent == bone)
        {
            ApplyHolderTransform();
            return;
        }

        for (int i = bone.childCount - 1; i >= 0; i--)
        {
            if (bone.GetChild(i).name == HolderName)
            {
                holder = bone.GetChild(i);
                ApplyHolderTransform();
                return;
            }
        }

        GameObject go = new GameObject(HolderName);
        holder = go.transform;
        holder.SetParent(bone, false);
        ApplyHolderTransform();
    }

    void LateUpdate()
    {
        if (!UseFloat || holder == null)
            return;

        // 演出（起床など）の間は隠す
        bool hide = DungeonWakeUpSequence.IsPlaying;
        if (holder.gameObject.activeSelf == hide)
            holder.gameObject.SetActive(!hide);
        if (hide)
            return;

        float dt = Time.deltaTime;
        Quaternion yaw = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        // 向きはなめらかに追う（一定速度で追うと振り向きでカクつく）。追う点もこのなめらかな向きで回す。
        // 以前は追う点をキャラの今の向きで回していたので、振り向いた瞬間に追う点が肩の反対側へ飛んでいた。
        float turnBlend = 1f - Mathf.Exp(-turnSharpness * dt);

        if (followInit)
            followRot = Quaternion.Slerp(followRot, yaw, turnBlend);
        Vector3 anchor = transform.position + followRot * followOffset;

        if (!followInit || (followPos - anchor).sqrMagnitude > teleportDistance * teleportDistance)
        {
            anchor = transform.position + yaw * followOffset;
            followPos = anchor;
            followVel = Vector3.zero;
            followRot = yaw;
            followInit = true;
            ClearTrails();
        }

        followPos = Vector3.SmoothDamp(followPos, anchor, ref followVel, followSmoothTime, Mathf.Infinity, dt);
        holder.SetPositionAndRotation(followPos, followRot);

        int n = holder.childCount;
        float time = Time.time;
        float k = ScaleFactor();
        for (int i = 0; i < n; i++)
        {
            Transform t = holder.GetChild(i);
            float phase = n > 0 ? (360f / n) * i : 0f;
            float ang = (phase + time * orbitDegreesPerSecond) * Mathf.Deg2Rad;
            float r = n <= 1 ? orbitRadius * 0.35f : orbitRadius;
            float bob = Mathf.Sin((time / bobPeriod + i * 0.37f) * Mathf.PI * 2f) * bobAmplitude;
            // 輪は少し前に傾けた縦長の楕円（キャラの後ろで見えやすい）
            Vector3 local = new Vector3(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r * 0.45f + bob, Mathf.Sin(ang) * r * 0.6f);
            float halfHeight = 0.52f * 0.5f * tabletScale * floatScaleMultiplier;
            t.localPosition = (local - Vector3.up * halfHeight) * k;
            // 進む向きへ少し傾け、揺れに合わせて首を振る
            float sway = Mathf.Sin((time / bobPeriod + i * 0.37f) * Mathf.PI * 2f) * 4f;
            t.localRotation = Quaternion.Euler(0f, 180f + Mathf.Cos(ang) * 12f, -Mathf.Sin(ang) * 8f + sway);
        }
    }

    void AddTrail(GameObject go, DimglyphType type)
    {
        if (trailSeconds <= 0f || trailWidth <= 0f)
            return;

        var trailGo = new GameObject("Trail");
        trailGo.transform.SetParent(go.transform, false);
        trailGo.transform.localPosition = new Vector3(0f, 0.26f, 0f); // 石板の中心（原点は下端）
        var tr = trailGo.AddComponent<TrailRenderer>();
        tr.time = trailSeconds;
        tr.minVertexDistance = 0.01f;
        tr.widthMultiplier = trailWidth;
        tr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
        tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        tr.receiveShadows = false;
        Color c = type == DimglyphType.Reward ? new Color(1f, 0.78f, 0.3f)
            : type == DimglyphType.Bind ? new Color(0.7f, 0.45f, 1f)
            : new Color(1f, 0.3f, 0.25f);
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(c * 1.4f, 0f), new GradientColorKey(c, 1f) },
            new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
        tr.colorGradient = g;
        if (s_trailMaterial == null)
        {
            Shader sh = Shader.Find("Sprites/Default");
            if (sh != null)
                s_trailMaterial = new Material(sh) { name = "DimglyphTrail" };
        }
        if (s_trailMaterial != null)
            tr.sharedMaterial = s_trailMaterial;
    }

    void ClearTrails()
    {
        if (holder == null)
            return;
        foreach (TrailRenderer tr in holder.GetComponentsInChildren<TrailRenderer>(true))
            tr.Clear();
    }

    void ApplyHolderTransform()
    {
        float k = 1f;
        Transform parent = holder.parent;
        if (parent != null)
        {
            float s = Mathf.Abs(parent.lossyScale.x);
            if (s > 0.0001f) k = 1f / s;
        }
        // 向き補正を位置にも掛ける。こうすると mountLocalOffset の Z が「キャラの真後ろ」になる
        holder.localPosition = (Quaternion.Euler(mountLocalEuler) * mountLocalOffset) * k;
        holder.localRotation = Quaternion.Euler(mountLocalEuler);
        holder.localScale = Vector3.one;
    }

    void ClearHolder()
    {
        if (holder == null)
            return;

        for (int i = holder.childCount - 1; i >= 0; i--)
        {
            GameObject child = holder.GetChild(i).gameObject;
            if (Application.isPlaying)
                Destroy(child);
            else
                DestroyImmediate(child);
        }
    }

    /// <summary>取得演出が同じ見た目を使うための公開版。</summary>
    public GameObject PrefabForType(DimglyphType type) => PrefabFor(type);

    /// <summary>取得演出の着弾先（背中のホルダーの位置）。</summary>
    public Vector3 ResolveFlightTarget()
    {
        Transform bone = ResolveBone();
        if (bone == null)
            return transform.position + Vector3.up * 1.2f;

        EnsureHolder(bone);
        return holder != null ? holder.position : bone.position;
    }

    GameObject PrefabFor(DimglyphType type)
    {
        if (type == DimglyphType.Reward) return rewardPrefab;
        if (type == DimglyphType.Bind) return bindPrefab;
        return dangerPrefab;
    }

    [ContextMenu("並べ直す（プレビュー）")]
    void RebuildFromMenu()
    {
        Rebuild();
    }

    [ContextMenu("消す")]
    void ClearFromMenu()
    {
        Transform bone = ResolveBone();
        if (bone == null) return;
        EnsureHolder(bone);
        ClearHolder();
    }
}
