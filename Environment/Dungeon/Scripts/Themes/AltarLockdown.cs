using System.Collections.Generic;
using DungeonGen;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 祭壇の鍵と部屋の封鎖（2026-10-16）。
///
/// <b>鍵を取る前</b>: 祭壇から部屋の出入口すべてへ、魔力の通っていない暗いケーブルが床を這っている。
///   「鍵を取ったらこの出入口が塞がれる」と、取る前に読めるようにするため（10/16 自分「通る前のケーブルが無いと分からない」）。
///   中の芯がかすかに脈打つだけで、光は流れない。
/// <b>鍵を取る</b>: 祭壇から魔力がケーブルを駆け抜け、届いた出入口から魔法壁（<see cref="MagicWall"/>）が立ち上がる。
///   以降は光の粒が祭壇から壁へ流れ続ける。
/// <b>待ち伏せを全滅させる</b>: 壁は崩れ、ケーブルは消える。
///
/// 壁は割れる・吸えるので、敵を倒さずに抜け出すこともできる（詰まない）。
/// 割られた・吸われた壁のケーブルはその場で消え、「そこは開いた」と分かる。
///
/// 祭壇を置いた時点（<see cref="DungeonKeyAltar.Placed"/>）で <see cref="Prepare"/> され、
/// NavMesh が焼けるのを待ってからケーブルを敷く。鍵を取ったら <see cref="Activate"/>。
/// </summary>
public sealed class AltarLockdown : MonoBehaviour
{
    const float SampleStep = 0.3f;
    const float BodyLift = 0.035f;
    const float CoreLift = 0.05f;
    const float ExistingWallMatch = 1.6f;
    const float WatchInterval = 0.5f;
    const float BuildRetryInterval = 0.5f;
    const float BuildGiveUpSeconds = 30f;
    const float DormantCoreAlpha = 0.22f;

    static readonly List<AltarLockdown> s_all = new List<AltarLockdown>();

    sealed class Seal
    {
        public Vector3 center;
        public Vector3 socketCenter;
        public Vector3 outward;
        public Vector2 size;
        public MagicWall wall;
        public bool ownsWall;
        public LineRenderer body;
        public LineRenderer core;
        public LineRenderer glow;
        public Vector3[] path;
        public float grow;      // 0..1 魔力がどこまで来たか
        public float fade = 1f; // 1 = 点いている
        public bool dead;       // 壁が割られた・吸われた
    }

    readonly List<Seal> _seals = new List<Seal>();
    readonly List<Health> _enemies = new List<Health>();
    DungeonKeyAltar _altar;
    DungeonFloorThemeSettings _set;
    bool _built;
    bool _active;
    bool _spawningDone;
    bool _released;
    float _releaseT;
    float _nextWatch;
    float _nextBuildTry;
    float _preparedAt;
    Material _bodyMat;
    Material _coreMat;
    Material _glowMat;
    Texture2D _dashTex;
    readonly Gradient _coreGrad = new Gradient();
    readonly Gradient _glowGrad = new Gradient();
    readonly GradientColorKey[] _white = { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) };

    // ---------------------------------------------------------------- 入口

    /// <summary>祭壇を置いたときに呼ぶ。魔力の通っていないケーブルを敷く（NavMesh が焼けるまで待つ）。</summary>
    public static AltarLockdown Prepare(DungeonKeyAltar altar, DungeonFloorThemeSettings set, Transform parent)
    {
        if (altar == null || set == null)
            return null;
        if (SpellEaterMinimalRules.NoMagicWalls) return null;   // 2026-11-14 魔法壁を出さない → 鍵を取っても閉じ込めない
        AltarLockdown existing = FindFor(altar);
        if (existing != null)
            return existing;

        var go = new GameObject("AltarLockdown");
        if (parent != null)
            go.transform.SetParent(parent, false);
        var lockdown = go.AddComponent<AltarLockdown>();
        lockdown._altar = altar;
        lockdown._set = set;
        lockdown._preparedAt = Time.time;
        lockdown.BuildMaterials();
        lockdown.TryBuild();
        return lockdown;
    }

    public static AltarLockdown FindFor(DungeonKeyAltar altar)
    {
        for (int i = 0; i < s_all.Count; i++)
        {
            if (s_all[i] != null && s_all[i]._altar == altar)
                return s_all[i];
        }
        return null;
    }

    /// <summary>鍵を取った。魔力を流して出入口を塞ぐ。</summary>
    public void Activate()
    {
        if (_active)
            return;
        if (!_built)
            TryBuild();
        _active = true;
        Debug.Log($"[AltarLockdown] 魔力を流す。出入口 {_seals.Count} か所を封鎖する", this);
    }

    /// <summary>待ち伏せで出した敵を数に入れる。</summary>
    public void TrackEnemy(GameObject enemy)
    {
        if (enemy == null)
            return;
        Health h = enemy.GetComponentOrNull<Health>() ?? enemy.GetComponentInChildren<Health>(true);
        if (h != null && !h.IsDead)
            _enemies.Add(h);
    }

    /// <summary>待ち伏せの敵を出し終えた。ここから「全滅したら解放」の判定を始める。</summary>
    public void MarkSpawningDone() => _spawningDone = true;

    void OnEnable()
    {
        if (!s_all.Contains(this))
            s_all.Add(this);
    }

    void OnDisable() => s_all.Remove(this);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_all.Clear();

    // ---------------------------------------------------------------- 組み立て

    static DungeonModule FindRoom(Vector3 p)
    {
        DungeonModule best = null;
        float bestVolume = float.MaxValue;
        foreach (DungeonModule m in FindObjectsByType<DungeonModule>(FindObjectsSortMode.None))
        {
            if (m == null || !m.gameObject.activeInHierarchy || !m.ContainsWorldPositionXZ(p))
                continue;
            Bounds b = m.WorldBounds();
            if (p.y < b.min.y - 2f || p.y > b.max.y + 2f)
                continue;
            float v = b.size.x * b.size.z;
            // 部屋を優先（通路と重なっていることがある）
            if (m.kind == ModuleKind.Room)
                v *= 0.01f;
            if (v < bestVolume)
            {
                bestVolume = v;
                best = m;
            }
        }
        return best;
    }

    /// <summary>NavMesh が祭壇のまわりにあればケーブルを敷く。まだなら後で試し直す。</summary>
    void TryBuild()
    {
        if (_built || _altar == null)
            return;

        Vector3 altarPos = _altar.transform.position;
        if (!NavMesh.SamplePosition(altarPos, out _, 3f, NavMesh.AllAreas))
            return; // NavMesh がまだ焼けていない

        DungeonModule room = FindRoom(altarPos);
        if (room == null)
            return;

        _built = true;
        DungeonMagicWallSettings wallSettings = DungeonMagicWallSettings.Instance;
        MagicWall[] existing = FindObjectsByType<MagicWall>(FindObjectsSortMode.None);

        List<DungeonSocket> sockets = room.Sockets;
        for (int i = 0; i < sockets.Count; i++)
        {
            DungeonSocket s = sockets[i];
            if (s == null || s.ClosedByWall || !s.gameObject.activeInHierarchy)
                continue;
            if (s.GetComponent<DungeonStairDescentSocket>() != null || s.GetComponent<DungeonStairUpSocket>() != null)
                continue;

            Vector3 outward = s.transform.forward;
            outward.y = 0f;
            if (outward.sqrMagnitude < 1e-4f)
                continue;
            outward.Normalize();

            Vector3 floor = s.transform.position;
            if (Physics.Raycast(floor + Vector3.up, Vector3.down, out RaycastHit g, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                floor.y = g.point.y;

            var seal = new Seal { outward = outward };
            if (wallSettings != null)
                seal.size = DungeonMagicWallPlacer.MeasureOpening(wallSettings, floor, outward, out seal.center);
            else
            {
                seal.size = new Vector2(3.2f, 3f);
                seal.center = floor;
            }

            // 出入口の穴の途中ではなく、部屋の壁の面にそろえて立てる（2026-10-16 自分「壁と並行に」）
            Vector3 socketCenter = seal.center;
            seal.socketCenter = socketCenter;
            seal.center = SnapToRoomWallFace(seal.center, outward, seal.size.x);

            // 層の生成で既に魔法壁が立っている口は、その壁をそのまま使う（二重に立てない）
            for (int k = 0; k < existing.Length; k++)
            {
                MagicWall w = existing[k];
                if (w != null && w.IsSolid && !w.IsPlayerWall
                    && ((w.transform.position - seal.center).sqrMagnitude < ExistingWallMatch * ExistingWallMatch
                        || (w.transform.position - socketCenter).sqrMagnitude < ExistingWallMatch * ExistingWallMatch))
                {
                    seal.wall = w;
                    break;
                }
            }

            seal.path = BuildCablePath(altarPos, seal.center, outward);
            CreateLines(seal, i);
            _seals.Add(seal);
        }

        Debug.Log($"[AltarLockdown] 部屋 '{room.name}' の出入口 {_seals.Count} か所へケーブルを敷いた（まだ魔力は通っていない）", this);
    }

    /// <summary>
    /// 出入口の穴を部屋の内側へたどり、左右の壁が途切れた所（＝部屋の壁の面）を返す。
    /// ソケットは穴の外側の端にあるので、そのまま立てると通路の途中に壁が浮いて見える。
    /// </summary>
    static Vector3 SnapToRoomWallFace(Vector3 center, Vector3 outward, float openingWidth)
    {
        Vector3 right = Vector3.Cross(Vector3.up, outward).normalized;
        float half = Mathf.Max(0.5f, openingWidth * 0.5f);
        float reach = half + 0.8f;
        const float Step = 0.1f;
        const float MaxDepth = 6f;

        float edge = 0f;
        for (float d = 0f; d <= MaxDepth; d += Step)
        {
            Vector3 probe = center - outward * d + Vector3.up * 1.2f;
            bool l = Physics.Raycast(probe, -right, out RaycastHit hl, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            bool r = Physics.Raycast(probe, right, out RaycastHit hr, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            // 両脇に壁がある間は、まだ穴の中
            if (l && r && hl.distance < half + 0.5f && hr.distance < half + 0.5f)
            {
                edge = d;
                continue;
            }
            break;
        }

        // 面ぴったりだと部屋側の壁と重なってちらつくので、ほんの少しだけ穴の中に入れる
        float depth = Mathf.Max(0f, edge - 0.12f);
        return center - outward * depth;
    }

    void BuildMaterials()
    {
        // 光の粒が並んだ帯。Tile で貼って横に流すと、祭壇から壁へエネルギーが流れて見える。
        _dashTex = new Texture2D(64, 8, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            name = "AltarCableDash",
        };
        var px = new Color[64 * 8];
        for (int x = 0; x < 64; x++)
        {
            float u = x / 63f;
            // 1 枚に 1 つの明るい塊（前が鋭く後ろが尾を引く）＋ うっすらした地
            float d = u - 0.7f;
            float pulse = d < 0f ? Mathf.Exp(d * 9f) : Mathf.Exp(-d * 40f);
            float a = Mathf.Clamp01(0.28f + pulse);
            for (int y = 0; y < 8; y++)
            {
                float v = Mathf.Abs(y / 7f - 0.5f) * 2f;
                float edge = 1f - v * v;
                px[y * 64 + x] = new Color(1f, 1f, 1f, a * edge);
            }
        }
        _dashTex.SetPixels(px);
        _dashTex.Apply();

        // ケーブルの外皮。魔力が通る前から見えている暗い石の管（祭壇の台座と同じ作り方）
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit != null)
        {
            _bodyMat = new Material(lit) { name = "AltarCableBody" };
            _bodyMat.SetColor("_BaseColor", new Color(0.11f, 0.12f, 0.15f));
            _bodyMat.SetFloat("_Smoothness", 0.55f);
            _bodyMat.SetFloat("_Metallic", 0.3f);
        }

        Material src = _set.altarCableMaterial;
        if (src == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            src = sh != null ? new Material(sh) : null;
        }
        if (src == null)
            return;

        _coreMat = new Material(src) { name = "AltarCableCore" };
        _coreMat.mainTexture = _dashTex;
        SetColor(_coreMat, _set.cableColor);

        _glowMat = new Material(src) { name = "AltarCableGlow" };
        _glowMat.mainTexture = null;
        SetColor(_glowMat, _set.cableColor * new Color(1f, 1f, 1f, 0.22f));
    }

    static void SetColor(Material m, Color c)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
    }

    void CreateLines(Seal seal, int index)
    {
        // 外皮（暗い管）→ 芯（魔力）→ にじみ の順に重ねる
        Vector3[] bodyPts = Lift(seal.path, BodyLift);
        Vector3[] corePts = Lift(seal.path, CoreLift);

        seal.body = MakeLine("CableBody_" + index, _bodyMat, _set.cableWidth * 1.7f);
        seal.body.textureMode = LineTextureMode.Stretch;
        seal.body.positionCount = bodyPts.Length;
        seal.body.SetPositions(bodyPts);
        // 管は横から見ても板に見えないよう、床に寝かせる
        seal.body.alignment = LineAlignment.TransformZ;
        seal.body.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);

        seal.core = MakeLine("Cable_" + index, _coreMat, _set.cableWidth);
        seal.core.textureMode = LineTextureMode.Tile;
        seal.core.positionCount = corePts.Length;
        seal.core.SetPositions(corePts);

        seal.glow = MakeLine("CableGlow_" + index, _glowMat, _set.cableWidth * 3.2f);
        seal.glow.positionCount = corePts.Length;
        seal.glow.SetPositions(corePts);

        ApplyLine(seal);
    }

    static Vector3[] Lift(Vector3[] src, float lift)
    {
        var dst = new Vector3[src.Length];
        for (int i = 0; i < src.Length; i++)
            dst[i] = src[i] + Vector3.up * lift;
        return dst;
    }

    LineRenderer MakeLine(string name, Material mat, float width)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.sharedMaterial = mat;
        lr.widthMultiplier = width;
        lr.numCornerVertices = 3;
        lr.numCapVertices = 3;
        lr.alignment = LineAlignment.View;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.textureScale = new Vector2(1f / 1.2f, 1f); // 1.2m に 1 粒
        return lr;
    }

    /// <summary>祭壇から出入口まで、歩ける道に沿って床を這う線（高さは床そのもの）。</summary>
    static Vector3[] BuildCablePath(Vector3 from, Vector3 wallCenter, Vector3 outward)
    {
        Vector3 inside = wallCenter - outward * 0.6f;
        var corners = new List<Vector3>();
        var navPath = new NavMeshPath();
        if (NavMesh.SamplePosition(from, out NavMeshHit a, 2f, NavMesh.AllAreas)
            && NavMesh.SamplePosition(inside, out NavMeshHit b, 2f, NavMesh.AllAreas)
            && NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, navPath)
            && navPath.status != NavMeshPathStatus.PathInvalid
            && navPath.corners.Length >= 2)
        {
            corners.Add(from);
            corners.AddRange(navPath.corners);
        }
        else
        {
            corners.Add(from);
            corners.Add(inside);
        }
        corners.Add(wallCenter);

        // 角を丸める（Chaikin 2 回）
        for (int it = 0; it < 2; it++)
        {
            var next = new List<Vector3> { corners[0] };
            for (int i = 0; i < corners.Count - 1; i++)
            {
                next.Add(Vector3.Lerp(corners[i], corners[i + 1], 0.25f));
                next.Add(Vector3.Lerp(corners[i], corners[i + 1], 0.75f));
            }
            next.Add(corners[corners.Count - 1]);
            corners = next;
        }

        // 細かく刻んで床に貼り付ける
        var pts = new List<Vector3>();
        for (int i = 0; i < corners.Count - 1; i++)
        {
            Vector3 p0 = corners[i];
            Vector3 p1 = corners[i + 1];
            int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(p0, p1) / SampleStep));
            for (int k = 0; k < n; k++)
                pts.Add(Stick(Vector3.Lerp(p0, p1, k / (float)n)));
        }
        pts.Add(Stick(corners[corners.Count - 1]));
        return pts.ToArray();
    }

    static Vector3 Stick(Vector3 p)
    {
        // 高さは NavMesh（＝床）から取る。物理の下向きレイだと祭壇・壺・敵の上に乗ってケーブルが跳ねる
        if (NavMesh.SamplePosition(p, out NavMeshHit nav, 1.2f, NavMesh.AllAreas))
            p.y = nav.position.y;
        else if (Physics.Raycast(p + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            p.y = hit.point.y;
        return p;
    }

    // ---------------------------------------------------------------- 毎フレーム

    void Update()
    {
        if (!_built)
        {
            if (Time.time >= _nextBuildTry)
            {
                _nextBuildTry = Time.time + BuildRetryInterval;
                TryBuild();
                if (!_built && Time.time - _preparedAt > BuildGiveUpSeconds && !_active)
                {
                    Debug.LogWarning("[AltarLockdown] 祭壇のまわりに NavMesh が無いままなのでケーブルを諦める", this);
                    Destroy(gameObject);
                }
            }
            return;
        }

        float dt = Time.deltaTime;
        float grow = dt / Mathf.Max(0.05f, _set.cableGrowSeconds);

        // 光の粒を祭壇 → 壁へ流す（魔力が通ってから）
        if (_coreMat != null && _active)
            _coreMat.mainTextureOffset = new Vector2(-Time.time * _set.cableFlowSpeed / 1.2f, 0f);

        for (int i = 0; i < _seals.Count; i++)
        {
            Seal s = _seals[i];
            if (s.core == null)
                continue;

            if (_active && !_released && s.grow < 1f)
            {
                s.grow = Mathf.Min(1f, s.grow + grow);
                if (s.grow >= 1f)
                    RaiseWall(s);
            }

            if (_active && !s.dead && s.grow >= 1f && (s.wall == null || !s.wall.IsSolid))
                s.dead = true; // 割られた・吸われた（または立てられなかった）

            if (s.dead || _released)
                s.fade = Mathf.Max(0f, s.fade - dt / 0.5f);

            ApplyLine(s);
        }

        if (_released)
        {
            _releaseT += dt;
            if (_releaseT > 0.8f)
                Destroy(gameObject);
            return;
        }

        if (_active && Time.time >= _nextWatch)
        {
            _nextWatch = Time.time + WatchInterval;
            if (_spawningDone)
            {
                _enemies.RemoveAll(h => h == null || h.IsDead);
                if (_enemies.Count == 0)
                    Release();
            }
        }
    }

    void ApplyLine(Seal s)
    {
        float k = s.fade;
        if (s.fade < 1f)
            k *= 0.6f + 0.4f * Mathf.Sin(Time.time * 40f); // 消えるときは明滅しながら

        if (s.body != null)
            s.body.widthMultiplier = _set.cableWidth * 1.7f * (s.fade > 0.001f ? 1f : 0f);

        if (!_active)
        {
            // 魔力が通る前: 芯がかすかに、ゆっくり脈打つだけ
            float breathe = DormantCoreAlpha * (0.7f + 0.3f * Mathf.Sin(Time.time * 1.6f));
            SetFlat(s.core, breathe);
            SetFlat(s.glow, 0f);
            return;
        }

        // 魔力が来た所までは明るく、先端は一段と明るく、その先はまだ暗い
        float head = Mathf.Clamp01(Mathf.SmoothStep(0f, 1f, s.grow));
        float tail = Mathf.Clamp01(head + 0.02f);
        float dim = DormantCoreAlpha * k;
        _coreGrad.SetKeys(_white, new[]
        {
            new GradientAlphaKey(k, 0f),
            new GradientAlphaKey(k, Mathf.Max(0f, head - 0.04f)),
            new GradientAlphaKey(k, head),
            new GradientAlphaKey(dim, tail),
            new GradientAlphaKey(dim, 1f),
        });
        _glowGrad.SetKeys(_white, new[]
        {
            new GradientAlphaKey(k, 0f),
            new GradientAlphaKey(k, head),
            new GradientAlphaKey(0f, tail),
            new GradientAlphaKey(0f, 1f),
        });
        s.core.colorGradient = _coreGrad;
        s.glow.colorGradient = _glowGrad;

        // 魔力が駆け抜ける間は芯を少し太く（勢い）、通い切ったら落ち着く
        float surge = s.grow < 1f ? 1.35f : 1f;
        s.core.widthMultiplier = _set.cableWidth * surge * Mathf.Lerp(0.4f, 1f, s.fade);
        s.glow.widthMultiplier = _set.cableWidth * 3.2f * surge * Mathf.Lerp(0.4f, 1f, s.fade);
    }

    static void SetFlat(LineRenderer lr, float alpha)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(alpha, 0f), new GradientAlphaKey(alpha, 1f) });
        lr.colorGradient = g;
    }

    void RaiseWall(Seal s)
    {
        if (s.wall != null)
        {
            // 層の生成で立っていた壁をそのまま使う。穴の奥に立っていたら部屋の壁の面まで引き寄せる
            if (s.wall.IsSolid)
                s.wall.transform.SetPositionAndRotation(s.center, Quaternion.LookRotation(s.outward, Vector3.up));
            return;
        }

        // ケーブルを敷いた後で、層の生成がこの出入口の穴に魔法壁を立てていることがある。
        // 二重に塞ぐと抜けるのに 2 枚割ることになるので、その壁を部屋の壁の面まで引き寄せて使う。
        foreach (MagicWall w in FindObjectsByType<MagicWall>(FindObjectsSortMode.None))
        {
            if (w == null || !w.IsSolid || w.IsPlayerWall)
                continue;
            if (DistanceToSegmentXZ(w.transform.position, s.center, s.socketCenter) > 1.0f
                || Mathf.Abs(w.transform.position.y - s.center.y) > 1.5f)
                continue;
            w.transform.SetPositionAndRotation(s.center, Quaternion.LookRotation(s.outward, Vector3.up));
            s.wall = w;
            return;
        }

        DungeonMagicWallSettings ws = DungeonMagicWallSettings.Instance;
        if (ws == null || ws.wallPrefab == null)
            return;

        MagicWall wall = Instantiate(ws.wallPrefab, transform);
        wall.name = "MagicWall_AltarLockdown";
        wall.transform.SetPositionAndRotation(s.center, Quaternion.LookRotation(s.outward, Vector3.up));
        wall.ConfigureAsDungeonWall(s.size);
        s.wall = wall;
        s.ownsWall = true;
    }

    static float DistanceToSegmentXZ(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector2 P = new Vector2(p.x, p.z), A = new Vector2(a.x, a.z), B = new Vector2(b.x, b.z);
        Vector2 ab = B - A;
        float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(P - A, ab) / ab.sqrMagnitude) : 0f;
        return Vector2.Distance(P, A + ab * t);
    }

    /// <summary>敵を全部倒した。自分で立てた壁は崩し、ケーブルは消す。</summary>
    void Release()
    {
        if (_released)
            return;
        _released = true;
        _releaseT = 0f;

        for (int i = 0; i < _seals.Count; i++)
        {
            Seal s = _seals[i];
            if (s.wall == null || !s.ownsWall || !s.wall.IsSolid)
                continue;
            s.wall.BeginDissolve();
            // 壁はこの封鎖の子なので、封鎖が消える前に外へ出して崩れ切るのを待つ
            s.wall.transform.SetParent(transform.parent, true);
            Destroy(s.wall.gameObject, 2.5f);
        }
        Debug.Log("[AltarLockdown] 待ち伏せを全滅させた。封鎖を解く", this);
    }

    void OnDestroy()
    {
        if (_bodyMat != null) Destroy(_bodyMat);
        if (_coreMat != null) Destroy(_coreMat);
        if (_glowMat != null) Destroy(_glowMat);
        if (_dashTex != null) Destroy(_dashTex);
    }
}
