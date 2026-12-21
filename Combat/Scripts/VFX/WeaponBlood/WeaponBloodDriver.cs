using UnityEngine;

/// <summary>
/// 武器に付く血（2026-10-11）。<see cref="SimpleSwordAttack"/> と同じ物に付く（無ければ SimpleSwordAttack が足す）。
/// <para>
/// 装備中の武器の <see cref="ItemData.bloodProfile"/> があるときだけ動く。
/// 当たるたびに <see cref="NotifyHit"/> で血が溜まり（色は斬った敵の <see cref="EnemyBloodProfile"/>）、
/// 刃と同じメッシュを重ねて描く「BloodCoat」で見せる（元の素材には触らない）。
/// 血振りの区間（<see cref="WeaponBloodProfile.flings"/>）では、刃の各点の動きの向きへ粒を飛ばして血を減らす。
/// 上半身だけ攻撃を続けているとき（脚は移動）も、<see cref="SimpleSwordAttack.TryGetSwingPhase"/> で同じように飛ぶ。
/// </para>
/// </summary>
[DefaultExecutionOrder(220)]
public sealed class WeaponBloodDriver : MonoBehaviour
{
    static readonly int CoatId = Shader.PropertyToID("_Coat");
    static readonly int ColorId = Shader.PropertyToID("_BloodColor");
    static readonly int BaseId = Shader.PropertyToID("_BaseOS");
    static readonly int TipId = Shader.PropertyToID("_TipOS");
    static readonly int SeedId = Shader.PropertyToID("_Seed");
    static readonly int RangeId = Shader.PropertyToID("_Range");
    static readonly int TipBiasId = Shader.PropertyToID("_TipBias");
    static readonly int DarkenId = Shader.PropertyToID("_Darken");

    SimpleSwordAttack _melee;
    WeaponBloodProfile _prof;
    float _coat;
    Color _color = BloodVfxProfile.DefaultBloodColor;
    float _seed;

    Renderer _src;
    GameObject _overlayGo;
    MeshRenderer _overlay;
    MaterialPropertyBlock _mpb;
    Transform _tipT, _baseT;

    // 血振り
    int _lastStage = -1;
    float _lastN = -1f;
    WeaponBloodProfile.FlingWindow _activeWindow;
    readonly System.Collections.Generic.HashSet<WeaponBloodProfile.FlingWindow> _doneWindows =
        new System.Collections.Generic.HashSet<WeaponBloodProfile.FlingWindow>();
    float _flingInitial, _flingBudget, _dropAcc;
    bool _havePrev;
    Vector3 _prevTipL, _prevTipW, _prevBaseW;

    ParticleSystem _drops;
    BloodParticleCollision _dropDecals;
    float _dripAcc;

    /// <summary>今の血の量（0〜1）。</summary>
    public float Coat => _coat;

    void Awake()
    {
        _melee = GetComponent<SimpleSwordAttack>();
        _mpb = new MaterialPropertyBlock();
        _seed = Random.value * 37f;
    }

    void OnDisable()
    {
        if (_overlay != null)
            _overlay.enabled = false;
    }

    void OnDestroy()
    {
        DestroyOverlay();
        if (_drops != null)
            Destroy(_drops.gameObject);
    }

    WeaponBloodProfile CurrentProfile()
    {
        ItemData data = _melee != null ? _melee.EquippedWeaponData : null;
        return data != null ? data.bloodProfile : null;
    }

    /// <summary>近接攻撃が当たったとき（SimpleSwordAttack から）。血を出さない敵では何もしない。</summary>
    public void NotifyHit(Transform victim, int comboStage)
    {
        WeaponBloodProfile prof = CurrentProfile();
        if (prof == null)
            return;
        if (!EnemyBloodProfile.TryResolveBlood(victim, out Color c))
            return;
        float add = comboStage >= 2 ? prof.coatPerHeavyHit : prof.coatPerHit;
        if (_coat <= 0.01f)
            _color = c;
        else
            _color = Color.Lerp(_color, c, Mathf.Clamp01(prof.colorMix * add / (_coat + add) * 2f));
        _coat = Mathf.Min(1f, _coat + add);
    }

    /// <summary>血を全部落とす（武器の持ち替え・休憩など）。</summary>
    public void ClearCoat() => _coat = 0f;

    void LateUpdate()
    {
        if (_melee == null)
            return;
        WeaponBloodProfile prof = CurrentProfile();
        Renderer src = ResolveWeaponRenderer();
        if (prof != _prof || src != _src)
        {
            // 武器を持ち替えたら血は落とす（別の武器に前の血が付いて見えないように）
            _prof = prof;
            _coat = 0f;
            _activeWindow = null;
            _doneWindows.Clear();
            _havePrev = false;
            RebuildOverlay(src);
        }
        if (_prof == null)
            return;

        float dt = Time.deltaTime;
        if (_prof.decayPerSecond > 0f && _coat > 0f)
            _coat = Mathf.Max(0f, _coat - _prof.decayPerSecond * dt);

        bool hasPts = TryGetBladePoints(out Vector3 tipW, out Vector3 baseW);
        if (hasPts)
        {
            TickFling(dt, tipW, baseW);
            TickDrips(dt, tipW, baseW);
            _prevTipW = tipW;
            _prevBaseW = baseW;
            _prevTipL = transform.InverseTransformPoint(tipW);
            _havePrev = true;
        }
        else
            _havePrev = false;

        UpdateOverlay();
    }

    // ================================================================ 血振り

    void TickFling(float dt, Vector3 tipW, Vector3 baseW)
    {
        bool swinging = _melee.TryGetSwingPhase(out int stage, out float n);
        if (!swinging)
            stage = -1;
        // 終わり際（0.85 以降）から 0 へ戻るのは再生位置の折り返し。振り直しにしない（同じ区間でもう一度飛ばさないように）
        bool restarted = stage != _lastStage || (swinging && n + 0.2f < _lastN && _lastN < 0.85f);
        if (restarted)
        {
            _doneWindows.Clear();
            _activeWindow = null;
        }
        _lastStage = stage;
        _lastN = swinging ? n : -1f;

        WeaponBloodProfile.FlingWindow w = swinging ? _prof.FindFling(stage, n) : null;
        if (w != _activeWindow)
        {
            if (_activeWindow != null)
                _doneWindows.Add(_activeWindow);
            _activeWindow = w != null && !_doneWindows.Contains(w) ? w : null;
            if (_activeWindow != null)
            {
                _flingInitial = _coat * _activeWindow.clearAmount;
                _flingBudget = _flingInitial;
                _dropAcc = 0f;
            }
        }
        if (_activeWindow == null || !_havePrev || dt <= 0f || _flingBudget <= 0.0001f)
            return;

        Vector3 tipL = transform.InverseTransformPoint(tipW);
        float speed = (tipL - _prevTipL).magnitude / dt;
        if (speed < _activeWindow.minTipSpeed)
            return;
        float amount = Mathf.Min(_flingBudget, _flingInitial * speed * dt / _prof.flingPathMeters);
        _flingBudget -= amount;
        _coat = Mathf.Max(0f, _coat - amount);
        _dropAcc += amount * _prof.dropletsAtFullCoat;
        int count = Mathf.FloorToInt(_dropAcc);
        if (count <= 0)
            return;
        _dropAcc -= count;
        EmitAlongBlade(count, tipW, baseW, dt, 0.35f);
    }

    void TickDrips(float dt, Vector3 tipW, Vector3 baseW)
    {
        if (_prof.dripsPerSecondAtFull <= 0f || _coat < 0.05f)
            return;
        _dripAcc += _prof.dripsPerSecondAtFull * _coat * dt;
        if (_dripAcc < 1f)
            return;
        _dripAcc -= 1f;
        ParticleSystem ps = EnsureDrops();
        if (ps == null)
            return;
        float t = Random.Range(0.75f, 1f);
        var ep = new ParticleSystem.EmitParams
        {
            position = Vector3.Lerp(baseW, tipW, t),
            velocity = new Vector3(Random.Range(-0.1f, 0.1f), -0.4f, Random.Range(-0.1f, 0.1f)),
            startSize = Random.Range(_prof.dropletSize.x, _prof.dropletSize.y) * 0.8f,
            startLifetime = 1.2f,
            startColor = DropletColor(),
        };
        ConfigureDecals();
        ps.Emit(ep, 1);
    }

    void EmitAlongBlade(int count, Vector3 tipW, Vector3 baseW, float dt, float minT)
    {
        ParticleSystem ps = EnsureDrops();
        if (ps == null)
            return;
        ConfigureDecals();
        Color col = DropletColor();
        for (int i = 0; i < count; i++)
        {
            // 切っ先側ほど速く遠くへ飛ぶ。刃の外側に少し寄せて出す
            float t = Mathf.Lerp(minT, 1f, Mathf.Sqrt(Random.value));
            Vector3 p = Vector3.Lerp(baseW, tipW, t);
            Vector3 pPrev = Vector3.Lerp(_prevBaseW, _prevTipW, t);
            Vector3 v = (p - pPrev) / Mathf.Max(1e-4f, dt) * _prof.dropletSpeedScale;
            v += Random.insideUnitSphere * _prof.dropletSpread + Vector3.up * 0.6f;
            var ep = new ParticleSystem.EmitParams
            {
                position = p,
                velocity = v,
                startSize = Random.Range(_prof.dropletSize.x, _prof.dropletSize.y),
                startLifetime = Random.Range(_prof.dropletLifetime.x, _prof.dropletLifetime.y),
                startColor = col,
            };
            ps.Emit(ep, 1);
        }
    }

    Color DropletColor()
    {
        Color c = _color * Mathf.Lerp(1f, 0.75f, _prof.coatDarken);
        c.a = 1f;
        return c;
    }

    void ConfigureDecals()
    {
        if (_dropDecals == null)
            return;
        var p = new BloodVfxProfile(1f, 1f, 1f, 1f, true, _color);
        _dropDecals.Configure(_prof.decalScale, 0.6f, 1.2f, 1f, BloodSplatManager.DecalStyle.Hit, p);
    }

    ParticleSystem EnsureDrops()
    {
        if (_prof.dropletMaterial == null)
            return null;
        if (_drops == null)
        {
            var go = new GameObject("WeaponBloodDrops");
            go.hideFlags = HideFlags.DontSave;
            go.SetActive(false);
            _drops = go.AddComponent<ParticleSystem>();
            _drops.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _drops.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 400;
            main.gravityModifier = 1.4f;
            main.startSpeed = 0f;
            var em = _drops.emission;
            em.enabled = false;
            var shape = _drops.shape;
            shape.enabled = false;
            var sz = _drops.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.55f));
            var col = _drops.collision;
            col.enabled = true;
            col.type = ParticleSystemCollisionType.World;
            col.mode = ParticleSystemCollisionMode.Collision3D;
            col.dampen = 1f;
            col.bounce = 0f;
            col.lifetimeLoss = 1f;
            col.quality = ParticleSystemCollisionQuality.Medium;
            col.sendCollisionMessages = true;
            col.collidesWith = ~(1 << gameObject.layer);   // 自分（プレイヤー）には当てない
            var r = _drops.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.035f;
            r.lengthScale = 1.1f;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sharedMaterial = _prof.dropletMaterial;
            if (_prof.dropletsLeaveDecals)
                _dropDecals = go.AddComponent<BloodParticleCollision>();
            go.SetActive(true);
            _drops.Play();
        }
        var rr = _drops.GetComponent<ParticleSystemRenderer>();
        if (rr.sharedMaterial != _prof.dropletMaterial)
            rr.sharedMaterial = _prof.dropletMaterial;
        if (!_drops.isPlaying)
            _drops.Play();
        return _drops;
    }

    // ================================================================ 刃に重ねる血

    Renderer ResolveWeaponRenderer()
    {
        Collider hb = _melee.CurrentWeaponHitbox;
        if (hb == null)
            return null;
        Renderer r = hb.GetComponent<MeshRenderer>();
        if (r != null)
            return r;
        // 当たり判定が子にあるとき: 武器の付け根から一番大きいメッシュ
        Transform root = hb.transform.parent != null ? hb.transform.parent : hb.transform;
        MeshRenderer best = null;
        float bestSize = 0f;
        foreach (MeshRenderer m in root.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (m.gameObject.name == "BloodCoat")
                continue;
            float s = m.bounds.size.sqrMagnitude;
            if (s > bestSize) { bestSize = s; best = m; }
        }
        return best;
    }

    void RebuildOverlay(Renderer src)
    {
        DestroyOverlay();
        _src = src;
        _tipT = _baseT = null;
        if (_prof == null || src == null || _prof.coatMaterial == null)
            return;
        MeshFilter mf = src.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
            return;
        _overlayGo = new GameObject("BloodCoat");
        _overlayGo.hideFlags = HideFlags.DontSave;
        _overlayGo.layer = src.gameObject.layer;
        _overlayGo.transform.SetParent(src.transform, false);
        _overlayGo.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
        _overlay = _overlayGo.AddComponent<MeshRenderer>();
        var mats = new Material[Mathf.Max(1, mf.sharedMesh.subMeshCount)];
        for (int i = 0; i < mats.Length; i++)
            mats[i] = _prof.coatMaterial;
        _overlay.sharedMaterials = mats;
        _overlay.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _overlay.receiveShadows = false;
        _overlay.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        _overlay.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        _overlay.enabled = false;

        foreach (Transform t in src.GetComponentsInChildren<Transform>(true))
        {
            string nm = t.name.ToLowerInvariant();
            if (_tipT == null && nm == "bladetip") _tipT = t;
            if (_baseT == null && nm == "bladebase") _baseT = t;
        }
    }

    void DestroyOverlay()
    {
        if (_overlayGo != null)
            Destroy(_overlayGo);
        _overlayGo = null;
        _overlay = null;
    }

    bool TryGetBladePoints(out Vector3 tip, out Vector3 bas)
    {
        if (_tipT != null && _baseT != null)
        {
            tip = _tipT.position;
            bas = _baseT.position;
            return true;
        }
        // 印が無い武器: 当たり判定の箱、それも無ければ武器のメッシュの外形から（剣筋と同じ WeaponBladePoints）
        return WeaponBladePoints.TryGet(_melee != null ? _melee.CurrentWeaponHitbox : null, null, out tip, out bas);
    }

    void UpdateOverlay()
    {
        if (_overlay == null || _src == null)
            return;
        if (_mpb == null)
            _mpb = new MaterialPropertyBlock();
        bool show = _coat > 0.003f && _src.enabled && _src.gameObject.activeInHierarchy;
        if (_overlay.enabled != show)
            _overlay.enabled = show;
        if (!show || !TryGetBladePoints(out Vector3 tipW, out Vector3 baseW))
            return;
        Transform st = _src.transform;
        _overlay.GetPropertyBlock(_mpb);
        _mpb.SetFloat(CoatId, _coat);
        _mpb.SetColor(ColorId, _color);
        _mpb.SetVector(BaseId, st.InverseTransformPoint(baseW));
        _mpb.SetVector(TipId, st.InverseTransformPoint(tipW));
        _mpb.SetFloat(SeedId, _seed);
        _mpb.SetVector(RangeId, new Vector4(_prof.bladeRange.x, _prof.bladeRange.y, 0f, 0f));
        _mpb.SetFloat(TipBiasId, _prof.tipBias);
        _mpb.SetFloat(DarkenId, _prof.coatDarken);
        _overlay.SetPropertyBlock(_mpb);
    }
}
