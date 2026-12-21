using System;
using DungeonGen;
using UnityEngine;

/// <summary>
/// 鍵の祭壇（2026-10-15）。鍵を敵に持たせない層（魔法仕掛けの層・静寂の層）で、層の奥の部屋に 1 つ置く。
///
/// <b>F（インタラクト）で取る</b>（10/16）。近づくだけで取れると、罠や待ち伏せが勝手に始まってしまい、
/// 「準備してから、覚悟を決めて取る」という選択にならないため。
///
/// 取ると鍵が台座から外れ、いつもの「落ちた鍵」（<see cref="DungeonKeyPickup"/>）になって体に吸われる。
/// 鍵の付与・扉の開き方は敵が落とした鍵と同じ経路なので、扉・HUD・クエストは何も変えずに済む。
///
/// 目立たせ方: 大きめの鍵、蛍のように上へ昇る金の粒、明滅する灯り（横に飛ぶ粒は攻撃と紛らわしいので使わない）。
/// 拾った瞬間に <see cref="Taken"/> が鳴る。魔法仕掛けの層はこれで罠と待ち伏せを起こす。
/// </summary>
public sealed class DungeonKeyAltar : MonoBehaviour, IWorldInteractable
{
    const float InteractRadius = 2.6f;
    const string SettingsResource = "Dungeon/DungeonFloorThemeSettings";
    static readonly Color Gold = new Color(1f, 0.78f, 0.32f, 1f);

    static readonly System.Collections.Generic.List<DungeonKeyAltar> s_all = new System.Collections.Generic.List<DungeonKeyAltar>();

    /// <summary>
    /// 今の層の祭壇。番人・カメラ・地図はここを見る。
    /// 次の層を先に作っておく仕組みがあるので「最後に作られた祭壇」ではなく「今いる層の祭壇」を返す（10/16）。
    /// </summary>
    public static DungeonKeyAltar Active
    {
        get
        {
            int depth = RunGoal.Depth;
            for (int i = s_all.Count - 1; i >= 0; i--)
            {
                DungeonKeyAltar a = s_all[i];
                if (a != null && a._depth == depth)
                    return a;
            }
            return null;
        }
    }

    /// <summary>鍵を取った（引数＝祭壇）。</summary>
    public static event Action<DungeonKeyAltar> Taken;

    /// <summary>祭壇を置いた（引数＝祭壇）。鍵を取る前から見せておく物（封鎖のケーブル）はここで用意する（10/16）。</summary>
    public static event Action<DungeonKeyAltar> Placed;

    int _depth;
    bool _taken;
    Transform _keyModel;
    Light _light;
    float _lightBase;
    Material _stoneMat;
    Material _glowMat;
    readonly System.Collections.Generic.List<ParticleSystem> _fx = new System.Collections.Generic.List<ParticleSystem>();

    public bool IsTaken => _taken;
    public int Depth => _depth;
    public Vector3 KeyWorldPosition => _keyModel != null ? _keyModel.position : transform.position + Vector3.up * 1.5f;

    public static DungeonKeyAltar Place(Vector3 floorPosition, Quaternion rotation, Transform parent, int depth)
    {
        var go = new GameObject("DungeonKeyAltar");
        go.transform.SetParent(parent, true);
        go.transform.SetPositionAndRotation(floorPosition, rotation);
        var altar = go.AddComponent<DungeonKeyAltar>();
        altar._depth = depth;
        altar.Build();
        Placed?.Invoke(altar);
        return altar;
    }

    void OnEnable()
    {
        if (!s_all.Contains(this))
            s_all.Add(this);
        WorldInteractableRegistry.Register(this);
    }

    void OnDisable()
    {
        WorldInteractableRegistry.Unregister(this);
        s_all.Remove(this);
    }

    void OnDestroy()
    {
        if (_stoneMat != null) Destroy(_stoneMat);
        if (_glowMat != null) Destroy(_glowMat);

        // 取られないまま消えた（層の作り直しなど）。開かない層を作らないため、鍵を渡しておく
        if (!_taken && FloorKeyState.CurrentDepth == _depth && FloorKeyState.IsLayerLocked)
            FloorKeyState.GrantKeyForDepth(_depth);
    }

    void Update()
    {
        if (_taken)
            return;

        float t = Time.time;
        if (_keyModel != null)
        {
            _keyModel.localPosition = new Vector3(0f, 1.55f + Mathf.Sin(t * 1.6f) * 0.08f, 0f);
            _keyModel.localRotation = Quaternion.Euler(0f, t * 50f, 0f) * DungeonKeyMarkerUtility.HangingRotation;
        }

        if (_light != null)
            _light.intensity = _lightBase * (0.8f + 0.35f * (Mathf.Sin(t * 2.4f) * 0.5f + 0.5f));
    }

    // ---------------------------------------------------------------- インタラクト（F）

    public bool IsAvailable(Transform player)
    {
        if (_taken || player == null)
            return false;
        return GetDistanceSqr(player) <= InteractRadius * InteractRadius;
    }

    public string GetDisplayLabel() => GameStrings.Get("interact.altar.take_key");

    public Sprite GetDisplayIcon() => null;

    public float GetDistanceSqr(Transform player)
    {
        if (player == null)
            return float.MaxValue;
        Vector3 d = player.position - transform.position;
        if (Mathf.Abs(d.y) > 2.5f)
            return float.MaxValue;
        d.y = 0f;
        return d.sqrMagnitude;
    }

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player))
            return false;
        TakeKey();
        return true;
    }

    void TakeKey()
    {
        if (_taken)
            return;
        _taken = true;

        Vector3 from = KeyWorldPosition;
        if (_keyModel != null)
            Destroy(_keyModel.gameObject);
        if (_light != null)
            _light.intensity = _lightBase * 0.2f;
        for (int i = 0; i < _fx.Count; i++)
        {
            if (_fx[i] != null)
                _fx[i].Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        // いつもの落ちた鍵にして吸わせる（付与・扉・HUD は既存の経路）
        DungeonKeyPickup.Spawn(from - Vector3.up * 0.9f, DungeonKeyVisuals.Load());
        Debug.Log($"[KeyAltar] depth={_depth} 祭壇の鍵を取った", this);
        Taken?.Invoke(this);
    }

    // ---------------------------------------------------------------- 見た目

    void Build()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        _stoneMat = new Material(lit);
        _stoneMat.SetColor("_BaseColor", new Color(0.16f, 0.15f, 0.17f));
        _stoneMat.SetFloat("_Smoothness", 0.15f);

        _glowMat = new Material(lit);
        _glowMat.SetColor("_BaseColor", new Color(0.05f, 0.04f, 0.03f));
        _glowMat.EnableKeyword("_EMISSION");
        _glowMat.SetColor("_EmissionColor", new Color(1f, 0.72f, 0.3f) * 3f);

        // 台座: 太い下段 → 細い柱 → 上の皿（皿の縁が光る）
        AddPart(PrimitiveType.Cylinder, new Vector3(0f, 0.12f, 0f), new Vector3(1.3f, 0.12f, 1.3f), _stoneMat);
        AddPart(PrimitiveType.Cylinder, new Vector3(0f, 0.55f, 0f), new Vector3(0.45f, 0.42f, 0.45f), _stoneMat);
        AddPart(PrimitiveType.Cylinder, new Vector3(0f, 1.0f, 0f), new Vector3(0.95f, 0.06f, 0.95f), _stoneMat);
        AddPart(PrimitiveType.Cylinder, new Vector3(0f, 1.065f, 0f), new Vector3(0.7f, 0.01f, 0.7f), _glowMat);

        // 台座は通れない（敵もプレイヤーも回り込む）
        var col = gameObject.AddComponent<CapsuleCollider>();
        col.center = new Vector3(0f, 0.55f, 0f);
        col.radius = 0.5f;
        col.height = 1.1f;

        var obstacle = gameObject.AddComponent<UnityEngine.AI.NavMeshObstacle>();
        obstacle.shape = UnityEngine.AI.NavMeshObstacleShape.Capsule;
        obstacle.center = col.center;
        obstacle.radius = 0.6f;
        obstacle.height = 1.1f;
        obstacle.carving = true;

        DungeonKeyVisuals visuals = DungeonKeyVisuals.Load();
        _keyModel = DungeonKeyMarkerUtility.CreateKeyModel(visuals, transform, "AltarKey");
        if (_keyModel != null)
        {
            _keyModel.localPosition = new Vector3(0f, 1.55f, 0f);
            _keyModel.localScale *= 1.6f;
        }

        var lightGo = new GameObject("AltarLight");
        lightGo.transform.SetParent(transform, false);
        lightGo.transform.localPosition = new Vector3(0f, 2.0f, 0f);
        _light = lightGo.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.range = 8f;
        _lightBase = (visuals != null ? visuals.headIconLightIntensity : 2.2f) * 1.8f;
        _light.intensity = _lightBase;
        _light.color = visuals != null ? visuals.headIconLightColor : Gold;
        _light.shadows = LightShadows.None;

        BuildParticles();
    }

    void BuildParticles()
    {
        // 10/16 改: 金の丸い粒が蛍のようにふわふわ上へ昇るだけにする。
        // 横に飛び散る粒は攻撃（爆発・罠）と見分けがつかないため使わない。
        var set = Resources.Load<DungeonFloorThemeSettings>(SettingsResource);
        Material glow = set != null ? set.altarGlowMaterial : null;
        if (glow == null)
            return;

        ParticleSystem ps = NewSystem("KeyFireflies", new Vector3(0f, 0.3f, 0f), Quaternion.identity, glow);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(3.0f, 5.0f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.07f, 0.14f);
        main.startColor = new ParticleSystem.MinMaxGradient(Gold, new Color(1f, 0.9f, 0.55f, 1f));
        main.maxParticles = 80;
        main.prewarm = true;

        var em = ps.emission;
        em.rateOverTime = 11f;

        // 台座のまわりの低い円柱の中から湧く
        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(1.8f, 1.2f, 1.8f);
        shape.position = new Vector3(0f, 0.5f, 0f);

        // ゆっくり上へ。左右はわずかに漂うだけ
        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.y = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.18f;
        noise.frequency = 0.6f;
        noise.scrollSpeed = 0.3f;
        noise.damping = true;

        // ふっと灯って、ふっと消える（明滅も少し）
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.55f, 0.5f),
                    new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
        col.color = g;

        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;
        ps.Clear();
        ps.Play();
    }

    ParticleSystem NewSystem(string name, Vector3 localPos, Quaternion localRot, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        ps.Play();
        _fx.Add(ps);
        return ps;
    }

    static void Fade(ParticleSystem ps)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
    }

    void AddPart(PrimitiveType type, Vector3 localPos, Vector3 scale, Material mat)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = "AltarPart";
        part.transform.SetParent(transform, false);
        part.transform.localPosition = localPos;
        part.transform.localScale = scale;
        Collider c = part.GetComponent<Collider>();
        if (c != null)
            Destroy(c);
        part.GetComponent<Renderer>().sharedMaterial = mat;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_all.Clear();
        Taken = null;
        Placed = null;
    }
}
