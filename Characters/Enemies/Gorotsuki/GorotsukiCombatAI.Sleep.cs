using UnityEngine;

/// <summary>
/// ゴロツキの「眠っている」状態（2026-11-13）。最初の部屋の閉じ込め（FirstRoomLockdown）で使う。
///
/// <para>
/// 本人 09:06「戦闘中に急に壁で塞がれたりいろいろバグりそう」→ 09:07 「部屋の真ん中で眠っている → 入ると格子が閉まる → 起きて襲ってくる」。
/// 眠っている間は動かず、プレイヤーにも気づかない（姿勢を中立にする）。歩き回って部屋から出ることもない。
/// 起こすと敵対になって、そのまま追いかけてくる。眠っている間に殴られたら、その場で起きる（下の Tick で）。
/// </para>
/// </summary>
public partial class GorotsukiCombatAI
{
    bool _sleeping;
    float _sleepHp;

    public bool IsSleeping => _sleeping && (health == null || !health.IsDead);   // 眠ったまま倒されたら眠っていない扱い

    /// <summary>眠らせる。roamCenter は起きた後に歩き回る中心（部屋の真ん中）。</summary>
    public void BeginSleep(Vector3 roamCenter)
    {
        _sleeping = true;
        _fixedRoamCenterXZ = new Vector3(roamCenter.x, 0f, roamCenter.z);
        _state = State.Roam;
        _engaged = false;
        _sleepHp = health != null ? health.CurrentHealth : 0f;
        EndWalkBack(true);
        StopAgent();
        var stance = EnemyStance.ResolveIn(this);
        if (stance != null) stance.ForceNeutral();
        GorotsukiSleepPose.Attach(this);   // 目を閉じる・伏せる・寝息・鼻ちょうちん・Z
    }

    /// <summary>眠っている間に体力を外から変えた（最初の檻の間で残り 1 割にする時）。殴られたと見なして起きないよう、今の体力を覚え直す。</summary>
    public void RebaseSleepHealth() { if (health != null) _sleepHp = health.CurrentHealth; }

    /// <summary>起こして、player に向かわせる。</summary>
    public void WakeUp(Transform player)
    {
        if (!_sleeping) return;
        _sleeping = false;
        var pose = GetComponent<GorotsukiSleepPose>();
        if (pose != null) pose.EndAndPop();
        if (player == null) player = FindPlayer();
        var stance = EnemyStance.ResolveIn(this);
        if (stance != null) stance.MakeHostile(player, propagate: false);
        _engaged = true;
        _lastSeenPlayerTime = Time.time;
        _state = State.Chase;
        if (agent != null && agent.isActiveAndEnabled) agent.isStopped = false;
    }

    /// <summary>死んだ時（眠ったまま倒された）: 起こさずに見た目だけ戻す。</summary>
    void EndSleepOnDeath()
    {
        if (!_sleeping) return;
        _sleeping = false;
        var pose = GetComponent<GorotsukiSleepPose>();
        if (pose != null) pose.EndAndPop();
    }

    /// <summary>毎フレーム（Update の頭）。眠っている間は true を返し、ほかの処理をしない。</summary>
    bool TickSleep()
    {
        if (!_sleeping) return false;
        // 眠っている間に殴られた・吸われた → 起きる
        if (health != null && health.CurrentHealth < _sleepHp - 0.01f)
        {
            WakeUp(FindPlayer());
            return false;
        }
        StopAgent();
        DriveLocomotionAnimator(0f, false, false);
        return true;
    }
}

/// <summary>
/// 眠っているゴロツキの見た目（2026-11-13 本人 09:30「寝てる演出作りたいな」→「目を閉じる・体を伏せる、と ZZZ と泡とかね」）。
/// <list type="bullet">
/// <item>目を閉じる: 光る目（皮の材質の発光）を消す</item>
/// <item>体を伏せる＋寝息: 体を低く平たくして、ゆっくり膨らんでしぼむ（約 3 秒で 1 回）。待機の動きもゆっくりに</item>
/// <item>頭の上に 💤 と 🫧: 「Z」と小さな泡が 1 つずつ頭の上から浮かんで、Z は大きくなりながら消え、泡はふわふわ揺れて弾ける</item>
/// （10:30 本人「🫧こっちの泡だよ？それ口から出てるやつだよね。ほとんどのゲームは 💤 と 🫧 を頭の上ぐらいに出す」→ 鼻ちょうちんはやめた）
/// </list>
/// 起きたら（<see cref="EndAndPop"/>）全部元に戻す。
/// </summary>
public sealed class GorotsukiSleepPose : MonoBehaviour
{
    const float BreathPeriod = 3.0f;
    Animator _animator;
    float _animSpeed = 1f;
    Vector3 _baseScale;
    Renderer[] _renderers;
    readonly System.Collections.Generic.List<(Renderer r, int i)> _eyeSlots = new System.Collections.Generic.List<(Renderer, int)>();
    MaterialPropertyBlock _mpb;
    Material _bubbleMat;
    float _nextBubble;
    float _height = 1f, _front = 0.5f;
    float _nextZ;
    float _phase;
    bool _ending;

    static Font s_font;

    public static GorotsukiSleepPose Attach(Component owner)
    {
        var pose = owner.GetComponent<GorotsukiSleepPose>();
        if (pose == null) pose = owner.gameObject.AddComponent<GorotsukiSleepPose>();
        return pose;
    }

    bool _inited;
    Health _health;

    void OnEnable()
    {
        // 層の切り替えで無効→有効になり直しても、潰れた大きさ・遅いアニメを「元の値」と取り違えない（2026-11-13 見回り）
        if (_inited)
        {
            _nextZ = Time.time + 0.4f;
            _nextBubble = Time.time + 0.15f;
            return;
        }
        _inited = true;
        _health = GetComponentInParent<Health>();
        _baseScale = transform.localScale;
        _phase = Random.value * BreathPeriod;
        _animator = GetComponent<Animator>();
        if (_animator != null) { _animSpeed = _animator.speed; _animator.speed = 0.35f; }
        _mpb = new MaterialPropertyBlock();

        // 大きさ（頭の高さ・顔の前）を当たりから測る
        Bounds b = new Bounds(transform.position, Vector3.one);
        bool any = false;
        foreach (var c in GetComponentsInChildren<Collider>())
        {
            if (c.isTrigger) continue;
            if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
        }
        _height = Mathf.Clamp(b.max.y - transform.position.y, 0.5f, 3f);
        _front = Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z), 0.25f, 1.5f);

        // 目＝発光の模様が付いた材質
        _renderers = GetComponentsInChildren<Renderer>(true);
        foreach (var r in _renderers)
        {
            if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null || !m.HasProperty("_EmissionColor")) continue;
                bool glows = m.GetColor("_EmissionColor").maxColorComponent > 0.05f;
                if (!glows) continue;
                _eyeSlots.Add((r, i));
            }
        }
        SetEyes(false);
        MeasureLieDown();
        BuildBubbleMaterial();
        _nextZ = Time.time + 0.4f;
        _nextBubble = Time.time + 0.15f;
    }

    // ── 伏せる（2026-11-16 本人「寝てる時なんか浮いてる感じだから、体をちゃんと地面につける」）──
    // 待機の姿勢のまま眠ると、短い脚で立っているので殻の下が床から 10〜15cm 浮いて見えた。
    // 眠っている間だけ骨組み（Armature）ごと下げて、殻の下を床に付ける（脚は殻の下に隠れる）。
    Transform _armature;
    Vector3 _armatureBase;
    float _dropLocal;

    void MeasureLieDown()
    {
        _armature = transform.Find("Armature");
        if (_armature == null) return;
        _armatureBase = _armature.localPosition;
        SkinnedMeshRenderer body = null;
        foreach (var r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (r.sharedMesh != null && (body == null || r.sharedMesh.vertexCount > body.sharedMesh.vertexCount)) body = r;
        if (body == null) return;
        float groundY = transform.position.y;
        if (Physics.Raycast(transform.position + Vector3.up * 0.8f, Vector3.down, out RaycastHit hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            groundY = hit.point.y;
        var m = new Mesh();
        body.BakeMesh(m, true);
        Vector3[] vs = m.vertices;
        Destroy(m);
        if (vs.Length < 20) return;
        var ys = new float[vs.Length];
        Matrix4x4 w = body.transform.localToWorldMatrix;
        for (int i = 0; i < vs.Length; i++) ys[i] = w.MultiplyPoint3x4(vs[i]).y;
        System.Array.Sort(ys);
        // 下から 4% の高さ＝殻の下のふち（脚の先は数が少ないので外れる）。そこを床から 2cm に
        float drop = Mathf.Clamp(ys[(int)(ys.Length * 0.04f)] - groundY - 0.02f, 0f, 0.3f);
        _dropLocal = drop / Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.y));
    }

    void ApplyLieDown(bool on)
    {
        if (_armature == null) return;
        _armature.localPosition = on ? _armatureBase - Vector3.up * _dropLocal : _armatureBase;
    }

    void SetEyes(bool open)
    {
        foreach (var (r, i) in _eyeSlots)
        {
            if (r == null) continue;
            if (open) { _mpb.Clear(); r.SetPropertyBlock(_mpb, i); }
            else
            {
                r.GetPropertyBlock(_mpb, i);
                _mpb.SetColor("_EmissionColor", Color.black);
                r.SetPropertyBlock(_mpb, i);
            }
        }
    }

    void BuildBubbleMaterial()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        _bubbleMat = new Material(sh != null ? sh : Shader.Find("Unlit/Color")) { name = "M_SleepBubble (Runtime)" };
        if (_bubbleMat.HasProperty("_BaseColor")) _bubbleMat.SetColor("_BaseColor", new Color(0.7f, 0.9f, 1f, 0.45f));
        if (_bubbleMat.HasProperty("_Surface"))
        {
            _bubbleMat.SetFloat("_Surface", 1f);
            _bubbleMat.SetFloat("_Blend", 0f);
            _bubbleMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _bubbleMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _bubbleMat.SetFloat("_ZWrite", 0f);
            _bubbleMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _bubbleMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
    }

    Vector3 HeadTop => transform.position + Vector3.up * (_height * 0.6f);   // 伏せた殻のすぐ上

    void SpawnBubble()
    {
        var cam = Camera.main;
        Vector3 right = cam != null ? cam.transform.right : transform.right;
        // Z と反対側（カメラから見て左）から、少しずつ位置をずらして出す
        Vector3 start = HeadTop - right * Random.Range(0.1f, 0.3f) + Vector3.up * Random.Range(0f, 0.1f);
        SleepBubble.Spawn(start, Random.Range(0.07f, 0.15f) * Mathf.Clamp(_height, 0.7f, 1.4f), _bubbleMat);
    }

    void LateUpdate()
    {
        if (_ending) return;
        if (_health != null && _health.IsDead) { EndAndPop(); return; }   // 眠ったまま倒された（AI の Update が止まっていても消す）
        float t = (Time.time + _phase) / BreathPeriod * Mathf.PI * 2f;
        float breath = Mathf.Sin(t) * 0.5f + 0.5f;   // 0 = 吐ききる, 1 = 吸いきる

        // 寝息で少し膨らむ。大きさは元のまま（2026-11-16 本人「寝てる時体少し小さいから元の大きさにして」。前は 0.8 倍に潰していた）
        float sy = Mathf.Lerp(0.98f, 1.03f, breath);
        float sxz = Mathf.Lerp(1.01f, 1f, breath);
        transform.localScale = new Vector3(_baseScale.x * sxz, _baseScale.y * sy, _baseScale.z * sxz);
        ApplyLieDown(true);

        // 泡（🫧）をときどき出す
        if (Time.time >= _nextBubble)
        {
            _nextBubble = Time.time + Random.Range(0.45f, 0.8f);
            SpawnBubble();
        }

        // Z を 1 つずつ浮かべる
        if (Time.time >= _nextZ)
        {
            _nextZ = Time.time + 0.9f;
            SpawnZ();
        }
    }

    void SpawnZ()
    {
        if (s_font == null) s_font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var go = new GameObject("SleepZ");
        var tm = go.AddComponent<TextMesh>();
        tm.text = "Z";
        tm.font = s_font;
        tm.fontSize = 64;
        tm.characterSize = 0.05f;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.fontStyle = FontStyle.Bold;
        tm.color = new Color(0.85f, 0.92f, 1f, 1f);
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = s_font.material;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var z = go.AddComponent<SleepZLetter>();
        var camZ = Camera.main;
        Vector3 rightZ = camZ != null ? camZ.transform.right : transform.right;
        z.Init(HeadTop + rightZ * 0.15f, tm);   // 頭の上（カメラから見て右寄り）
    }

    /// <summary>起きた: 泡を弾けさせて、見た目を元に戻す。</summary>
    public void EndAndPop()
    {
        if (_ending) return;
        _ending = true;
        if (isActiveAndEnabled) StartCoroutine(CoPop());
        else { RestoreLook(); Destroy(this); }   // 無効の時はコルーチンが回らないので、その場で戻す
    }

    void RestoreLook()
    {
        ApplyLieDown(false);
        transform.localScale = _baseScale;
        if (_animator != null) _animator.speed = _animSpeed;
        SetEyes(true);
    }

    System.Collections.IEnumerator CoPop()
    {
        if (_animator != null) _animator.speed = _animSpeed;
        SetEyes(true);
        // 起き上がり（2026-11-16）: 伏せた体が一瞬で 10〜30cm 跳ね上がって見えたので、0.22 秒で飛び起きる（少し伸びて戻る）
        const float dur = 0.22f;
        float t = 0f;
        while (t < dur && _armature != null && this != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);
            float ease = 1f - (1f - k) * (1f - k);
            float hop = Mathf.Sin(k * Mathf.PI);
            _armature.localPosition = _armatureBase - Vector3.up * (_dropLocal * (1f - ease)) + Vector3.up * (_dropLocal * 0.3f * hop);
            float st = 1f + 0.08f * hop;
            float sq = 1f / Mathf.Sqrt(st);
            transform.localScale = new Vector3(_baseScale.x * sq, _baseScale.y * st, _baseScale.z * sq);
            yield return null;
        }
        ApplyLieDown(false);
        transform.localScale = _baseScale;
        Destroy(this);
    }

    void OnDestroy()
    {
        if (!_ending)
        {
            ApplyLieDown(false);
            transform.localScale = _baseScale;
            if (_animator != null) _animator.speed = _animSpeed;
            SetEyes(true);
        }
        // 材質は浮かんでいる泡がまだ使っているので、泡が消えた後で消す
        if (_bubbleMat != null) Destroy(_bubbleMat, 3f);
    }
}

/// <summary>寝ている時の「Z」1 文字。斜め上へ浮かびながら大きくなって消える。</summary>
public sealed class SleepZLetter : MonoBehaviour
{
    Vector3 _start;
    TextMesh _text;
    float _born;
    float _sway;
    const float Life = 2.2f;

    public void Init(Vector3 start, TextMesh text)
    {
        _start = start;
        _text = text;
        _born = Time.time;
        _sway = Random.Range(0f, Mathf.PI * 2f);
        transform.position = start;
    }

    void LateUpdate()
    {
        float k = (Time.time - _born) / Life;
        if (k >= 1f) { Destroy(gameObject); return; }
        var cam = Camera.main;
        Vector3 right = cam != null ? cam.transform.right : Vector3.right;
        transform.position = _start + Vector3.up * (k * 0.9f) + right * (k * 0.35f + Mathf.Sin(_sway + k * 5f) * 0.06f);
        transform.localScale = Vector3.one * Mathf.Lerp(0.6f, 1.5f, k);
        if (cam != null) transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position, Vector3.up);
        if (_text != null)
        {
            float a = k < 0.15f ? k / 0.15f : 1f - Mathf.InverseLerp(0.55f, 1f, k);
            _text.color = new Color(0.85f, 0.92f, 1f, a);
        }
    }
}

/// <summary>寝ている時の泡（🫧）1 つ。ふわふわ揺れながら上がって、最後に少し膨らんで弾ける。</summary>
public sealed class SleepBubble : MonoBehaviour
{
    Vector3 _start;
    float _size;
    float _born;
    float _life;
    float _sway;
    Renderer _r;
    MaterialPropertyBlock _mpb;

    public static void Spawn(Vector3 start, float size, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "SleepBubble";
        var col = go.GetComponent<Collider>(); if (col != null) Destroy(col);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        // 光の点（泡らしく見せる）
        var hi = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        hi.name = "Highlight";
        var hc = hi.GetComponent<Collider>(); if (hc != null) Destroy(hc);
        hi.transform.SetParent(go.transform, false);
        hi.transform.localPosition = new Vector3(-0.22f, 0.22f, -0.3f);
        hi.transform.localScale = Vector3.one * 0.22f;
        var hr = hi.GetComponent<MeshRenderer>();
        hr.sharedMaterial = mat;
        hr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var b = go.AddComponent<SleepBubble>();
        b._start = start; b._size = size; b._born = Time.time; b._life = Random.Range(1.4f, 2.0f);
        b._sway = Random.Range(0f, Mathf.PI * 2f);
        b._r = r; b._mpb = new MaterialPropertyBlock();
        var hmpb = new MaterialPropertyBlock(); hmpb.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.85f)); hr.SetPropertyBlock(hmpb);
        go.transform.position = start;
        go.transform.localScale = Vector3.one * size * 0.3f;
    }

    void LateUpdate()
    {
        float k = (Time.time - _born) / _life;
        if (k >= 1f) { Destroy(gameObject); return; }
        var cam = Camera.main;
        Vector3 right = cam != null ? cam.transform.right : Vector3.right;
        transform.position = _start + Vector3.up * (k * 0.7f) + right * (Mathf.Sin(_sway + k * 7f) * 0.07f - k * 0.12f);
        if (cam != null) transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position, Vector3.up);
        // 出てくる → ふわふわ → 最後の 12% で膨らんで弾ける
        float grow = k < 0.15f ? Mathf.SmoothStep(0.3f, 1f, k / 0.15f) : 1f;
        float pop = k > 0.88f ? Mathf.Lerp(1f, 1.7f, (k - 0.88f) / 0.12f) : 1f;
        transform.localScale = Vector3.one * _size * grow * pop;
        float a = k > 0.88f ? Mathf.Lerp(0.45f, 0f, (k - 0.88f) / 0.12f) : 0.45f;
        _mpb.SetColor("_BaseColor", new Color(0.7f, 0.9f, 1f, a));
        _r.SetPropertyBlock(_mpb);
    }
}
