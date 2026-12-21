using UnityEngine;

/// <summary>
/// 竜爪ナックル（籠手＋光る爪）の演出。装備プレハブのルートに付ける。
///
///   1) 振りに残る爪の光の筋: 爪の先ごとに TrailRenderer。攻撃中に爪の先が速く動いた区間だけ出す
///   2) 当たった所の引っかき傷: 近接が当たった瞬間、振った向きに沿って光の爪痕を 4 本出してすぐ消す
///   3) 爪の光の色: 装備中の武器のレア度の色（コモンはつららと同じ氷色）
///
/// 手に持っていないとき（地面に落ちている・アイコン撮影）は何もしない。
/// トレイルは Start で作る: 装備直後に PlayerEquipmentSync が武器の子の TrailRenderer を全部切るため。
/// </summary>
[DisallowMultipleComponent]
public class ClawGauntletFx : MonoBehaviour
{
    [Header("爪")]
    [Tooltip("爪の先（トレイルの出る位置）。ビルダーが ClawTip_0〜3 を入れる。")]
    [SerializeField] Transform[] clawTips = System.Array.Empty<Transform>();
    [Tooltip("光る爪のレンダラーとマテリアル番号（色をレア度に合わせる）。")]
    [SerializeField] Renderer clawRenderer;
    [SerializeField] int clawMaterialIndex = 2;
    [Tooltip("コモンのときの光の色（つららと同じ氷色）。")]
    [SerializeField] Color commonGlowColor = new Color(0.45f, 0.8f, 1f, 1f);
    [SerializeField, Min(0f)] float glowIntensity = 4.5f;

    [Header("振りの光の筋")]
    [SerializeField] Material trailMaterial;
    [SerializeField, Min(0.02f)] float trailSeconds = 0.13f;
    [SerializeField, Min(0.002f)] float trailWidth = 0.06f;
    [Tooltip("爪の先がこの速さ（m/秒）を超えている間だけ筋を出す。")]
    [SerializeField, Min(0f)] float trailMinSpeed = 3.2f;

    [Header("引っかき傷")]
    [SerializeField] bool spawnSwipeMarks = true;
    [SerializeField] Material swipeMaterial;
    [SerializeField, Min(0.05f)] float swipeLength = 0.95f;
    [SerializeField, Min(0.005f)] float swipeWidth = 0.08f;
    [SerializeField, Min(0.01f)] float swipeSpacing = 0.14f;
    [SerializeField, Min(0.05f)] float swipeLifeSeconds = 0.26f;
    [Tooltip("同じ振りで何度も出さないための間隔（秒・実時間）。")]
    [SerializeField, Min(0f)] float swipeCooldownSeconds = 0.08f;

    [Header("音（当たったとき。振る音は ItemData.swingSfxClips）")]
    [Tooltip("裂ける音。当たるたびにどれか 1 つ。")]
    [SerializeField] AudioClip[] rakeSfxClips = System.Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 2f)] float rakeSfxVolume = 0.8f;
    [Tooltip("爪が食い込む金属の音。裂ける音に重ねる。")]
    [SerializeField] AudioClip[] biteSfxClips = System.Array.Empty<AudioClip>();
    [SerializeField, Range(0f, 2f)] float biteSfxVolume = 0.55f;
    [Tooltip("3 段目とダッシュ攻撃だけに重ねる、刃が鳴る音。")]
    [SerializeField] AudioClip finisherSfx;
    [SerializeField, Range(0f, 2f)] float finisherSfxVolume = 0.5f;

    /// <summary>
    /// 左手の複製（PlayerEquipmentSync が作る）。筋と光だけ出し、引っかき傷と音は右手に任せる
    /// （同じ一撃で 2 回鳴らない・2 枚出ないように）。
    /// </summary>
    public bool IsOffhand { get; set; }

    SimpleSwordAttack owner;
    TrailRenderer[] trails;
    Vector3[] lastTipPos;
    Vector3 swingVelocity;
    float nextSwipeAt;
    Color glowColor;
    MaterialPropertyBlock mpb;
    bool rarityApplied;

    public Color GlowColor => glowColor;

    void Awake()
    {
        glowColor = commonGlowColor;
    }

    void OnEnable()
    {
        SimpleSwordAttack.GlobalSwordHit += OnSwordHit;
    }

    void OnDisable()
    {
        SimpleSwordAttack.GlobalSwordHit -= OnSwordHit;
        if (trails != null)
            foreach (TrailRenderer t in trails)
                if (t != null)
                    t.emitting = false;
    }

    void Start()
    {
        owner = GetComponentInParent<SimpleSwordAttack>();
        if (!rarityApplied)
            ApplyGlow();
        if (owner == null)
            return;

        trails = new TrailRenderer[clawTips.Length];
        lastTipPos = new Vector3[clawTips.Length];
        for (int i = 0; i < clawTips.Length; i++)
        {
            if (clawTips[i] == null)
                continue;
            TrailRenderer tr = clawTips[i].GetComponent<TrailRenderer>();
            if (tr == null)
                tr = clawTips[i].gameObject.AddComponent<TrailRenderer>();
            tr.enabled = true;
            tr.emitting = false;
            tr.time = trailSeconds;
            tr.minVertexDistance = 0.02f;
            tr.widthMultiplier = trailWidth;
            tr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.alignment = LineAlignment.View;
            if (trailMaterial != null)
                tr.sharedMaterial = trailMaterial;
            trails[i] = tr;
            lastTipPos[i] = clawTips[i].position;
        }
        ApplyTrailColor();
    }

    /// <summary>装備中の武器のレア度から、爪・筋・引っかき傷の色を決める。PlayerEquipmentSync が呼ぶ。</summary>
    public void SetRarity(ItemRarity rarity)
    {
        glowColor = rarity == ItemRarity.Common ? commonGlowColor : WeaponRarityRules.GetAccentColor(rarity);
        glowColor.a = 1f;
        rarityApplied = true;
        ApplyGlow();
        ApplyTrailColor();
    }

    void ApplyGlow()
    {
        if (clawRenderer == null)
            return;
        mpb ??= new MaterialPropertyBlock();
        clawRenderer.GetPropertyBlock(mpb, clawMaterialIndex);
        Color baseCol = Color.Lerp(glowColor, Color.white, 0.55f);
        mpb.SetColor("_BaseColor", baseCol);
        mpb.SetColor("_EmissionColor", glowColor * glowIntensity);
        clawRenderer.SetPropertyBlock(mpb, clawMaterialIndex);
    }

    void ApplyTrailColor()
    {
        if (trails == null)
            return;
        var g = new Gradient();
        Color head = Color.Lerp(glowColor, Color.white, 0.35f);
        g.SetKeys(
            new[] { new GradientColorKey(head, 0f), new GradientColorKey(glowColor, 1f) },
            new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0f, 1f) });
        foreach (TrailRenderer t in trails)
            if (t != null)
                t.colorGradient = g;
    }

    void LateUpdate()
    {
        if (owner == null || trails == null)
            return;

        bool attacking = owner.IsMeleeAttackMotionActive;
        float dt = Time.deltaTime;
        Vector3 velSum = Vector3.zero;
        int n = 0;

        for (int i = 0; i < trails.Length; i++)
        {
            if (trails[i] == null || clawTips[i] == null)
                continue;
            Vector3 p = clawTips[i].position;
            Vector3 v = dt > 1e-5f ? (p - lastTipPos[i]) / dt : Vector3.zero;
            lastTipPos[i] = p;
            velSum += v;
            n++;
            trails[i].emitting = attacking && v.magnitude >= trailMinSpeed;
        }

        // ヒットストップ中は dt≈0 で速度が取れない。最後に動いていた向きを残しておく
        if (n > 0 && dt > 1e-4f)
        {
            Vector3 avg = velSum / n;
            if (avg.sqrMagnitude > 0.25f)
                swingVelocity = avg;
        }
    }

    // ------------------------------------------------------------------ 引っかき傷

    void OnSwordHit(Collider hit)
    {
        if (IsOffhand || owner == null || hit == null || !isActiveAndEnabled)
            return;
        if (!owner.IsMeleeAttackMotionActive)
            return;
        if (Time.unscaledTime < nextSwipeAt)
            return;
        nextSwipeAt = Time.unscaledTime + swipeCooldownSeconds;

        Vector3 tipCenter = TipCenter();
        Vector3 point = hit.ClosestPoint(tipCenter);
        if ((point - tipCenter).sqrMagnitude < 1e-6f)
            point = hit.bounds.ClosestPoint(tipCenter);

        PlayHitSounds(point);

        if (!spawnSwipeMarks)
            return;
        Vector3 dir = swingVelocity.sqrMagnitude > 1e-4f ? swingVelocity.normalized : -owner.transform.right;
        ClawSwipeMark.Spawn(point, dir, glowColor, swipeMaterial != null ? swipeMaterial : trailMaterial,
            swipeLength, swipeWidth, swipeSpacing, swipeLifeSeconds, clawTips.Length > 0 ? clawTips.Length : 4);
    }

    void PlayHitSounds(Vector3 point)
    {
        PlayRandom(rakeSfxClips, point, rakeSfxVolume, 0.94f, 1.08f);
        PlayRandom(biteSfxClips, point, biteSfxVolume, 0.9f, 1.1f);
        bool finisher = owner.ActiveComboStageIndex >= 2 || owner.IsDashAttackSwing;
        if (finisher && finisherSfx != null)
            CombatOneShotAudio.PlayAtPoint(finisherSfx, point, finisherSfxVolume, 0.96f, 1.04f);
    }

    static void PlayRandom(AudioClip[] clips, Vector3 point, float volume, float pMin, float pMax)
    {
        if (clips == null || clips.Length == 0 || volume <= 0f)
            return;
        AudioClip c = clips[Random.Range(0, clips.Length)];
        if (c != null)
            CombatOneShotAudio.PlayAtPoint(c, point, volume, pMin, pMax);
    }

    Vector3 TipCenter()
    {
        Vector3 sum = Vector3.zero;
        int n = 0;
        foreach (Transform t in clawTips)
        {
            if (t == null)
                continue;
            sum += t.position;
            n++;
        }
        return n > 0 ? sum / n : transform.position;
    }
}

/// <summary>
/// 光の爪痕。カメラに向いた細いひし形を数本並べ、一瞬で伸びてから薄れて消える。
/// ヒットストップ中も見えるように実時間で動かす。
/// </summary>
public class ClawSwipeMark : MonoBehaviour
{
    static Mesh s_diamond;

    Transform[] strokes;
    Renderer[] renderers;
    MaterialPropertyBlock mpb;
    Color color;
    float born;
    float life;
    float grow = 0.05f;

    public static void Spawn(Vector3 point, Vector3 swipeDir, Color color, Material mat,
        float length, float width, float spacing, float life, int count)
    {
        Camera cam = Camera.main;
        Vector3 toCam = cam != null ? (cam.transform.position - point).normalized : Vector3.up;
        // 振った向きをカメラの面に寝かせる
        Vector3 along = Vector3.ProjectOnPlane(swipeDir, toCam);
        if (along.sqrMagnitude < 1e-6f)
            along = Vector3.ProjectOnPlane(Vector3.right, toCam);
        along.Normalize();
        Vector3 across = Vector3.Cross(toCam, along).normalized;

        var go = new GameObject("ClawSwipeMark");
        go.transform.position = point + toCam * 0.15f; // 体に埋まらないよう少し手前へ
        var mark = go.AddComponent<ClawSwipeMark>();
        mark.Build(along, across, toCam, color, mat, length, width, spacing, life, Mathf.Clamp(count, 1, 6));
    }

    void Build(Vector3 along, Vector3 across, Vector3 normal, Color c, Material mat,
        float length, float width, float spacing, float lifeSeconds, int count)
    {
        color = c;
        life = lifeSeconds;
        born = Time.unscaledTime;
        mpb = new MaterialPropertyBlock();
        strokes = new Transform[count];
        renderers = new Renderer[count];
        Quaternion rot = Quaternion.LookRotation(-normal, across); // メッシュの X が along になる
        Vector3 xAxis = rot * Vector3.right;
        if (Vector3.Dot(xAxis, along) < 0f)
            rot = Quaternion.LookRotation(-normal, -across);

        for (int i = 0; i < count; i++)
        {
            var s = new GameObject("stroke" + i);
            s.transform.SetParent(transform, false);
            float off = (i - (count - 1) * 0.5f) * spacing;
            // 爪痕らしく、1 本ずつ少しずらす
            float slide = (i - (count - 1) * 0.5f) * spacing * 0.35f;
            s.transform.position = transform.position + across * off + along * slide;
            s.transform.rotation = rot;
            s.transform.localScale = new Vector3(0.001f, width, 1f);
            var mf = s.AddComponent<MeshFilter>();
            mf.sharedMesh = Diamond();
            var mr = s.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            strokes[i] = s.transform;
            renderers[i] = mr;
        }

        targetLength = length;
        baseWidth = width;
        Tick();
    }

    float targetLength;
    float baseWidth;

    void Update() => Tick();

    void Tick()
    {
        float t = Time.unscaledTime - born;
        if (t >= grow + life)
        {
            Destroy(gameObject);
            return;
        }

        float g = Mathf.Clamp01(t / grow);
        g = 1f - (1f - g) * (1f - g);
        float a = t <= grow ? 1f : 1f - Mathf.Clamp01((t - grow) / life);
        a *= a;

        for (int i = 0; i < strokes.Length; i++)
        {
            // 端の爪ほど短く
            float k = 1f - Mathf.Abs(i - (strokes.Length - 1) * 0.5f) / Mathf.Max(1f, strokes.Length) * 0.5f;
            Vector3 sc = strokes[i].localScale;
            sc.x = Mathf.Max(0.001f, targetLength * k * g);
            sc.y = baseWidth * Mathf.Lerp(0.55f, 1f, a); // 消えるときに少し細く
            strokes[i].localScale = sc;

            Color c = Color.Lerp(color, Color.white, 0.4f * a);
            c.a = a;
            mpb.SetColor("_BaseColor", c * new Color(1.6f, 1.6f, 1.6f, 1f));
            renderers[i].SetPropertyBlock(mpb);
        }
    }

    /// <summary>X 方向に長さ 1（-0.5〜0.5）、Y 方向に幅 1 のひし形。</summary>
    static Mesh Diamond()
    {
        if (s_diamond != null)
            return s_diamond;
        s_diamond = new Mesh { name = "ClawSwipeDiamond" };
        s_diamond.vertices = new[]
        {
            new Vector3(-0.5f, 0f, 0f), new Vector3(0.1f, 0.5f, 0f),
            new Vector3(0.5f, 0f, 0f), new Vector3(0.1f, -0.5f, 0f),
        };
        s_diamond.uv = new[] { new Vector2(0f, 0.5f), new Vector2(0.6f, 1f), new Vector2(1f, 0.5f), new Vector2(0.6f, 0f) };
        s_diamond.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
        s_diamond.RecalculateBounds();
        return s_diamond;
    }
}
