using UnityEngine;

/// <summary>
/// 長押しでストックを注ぎ込む間（PlayerSkillDefinition.holdToChargeStacks）、魔法陣の前に浮かべる「これから撃つ魔法の実物」を出せる効果。
/// 実弾と同じプレハブ・同じ大きさ・同じ撃つ位置を返す。違うものを浮かべると、離した瞬間に別の物が飛んで見える。
/// </summary>
public interface IPlayerSkillChargeVisualSource
{
    /// <summary>浮かべる弾のプレハブ（実弾と同じ）。</summary>
    GameObject ChargeVisualPrefab { get; }

    /// <summary>実弾の大きさ（visualScale）。段階の倍率はこれに掛ける。</summary>
    float ChargeVisualBaseScale { get; }

    /// <summary>段階 1 のときの大きさ（実弾の何倍か）。上限の段階で 1（実弾と同じ）になるよう、段階に合わせて伸ばす。</summary>
    float ChargeVisualStartFraction { get; }

    /// <summary>手のひらからどれだけ離して浮かべるか（大きさ 1 あたりの m）。大きい火球ほど手から離す。</summary>
    float ChargeVisualOutwardPerScale { get; }

    /// <summary>何本並べるか（三連なら 3）。</summary>
    int ChargeVisualCount { get; }

    /// <summary>
    /// 手元では飛び散る粒（火の粉・炎の尾・煙）を止め、代わりに光の粒が周りから吸い込まれる見た目にするか。
    /// 火球は飛ぶ姿のための粒が多く、手元でそのまま出すと火が飛び散って見える（2026-10-14 自分「溜めてる時に火が飛び散り過ぎ」）。
    /// </summary>
    bool ChargeVisualConverge { get; }

    /// <summary>撃つ位置と向き（実弾と同じ解き方）。</summary>
    bool TryResolveChargeVisualPose(in PlayerAimPreviewContext context, out Vector3 muzzle, out Vector3 direction);
}

/// <summary>
/// 溜めている間に魔法陣の前へ浮かべる、魔法の実物（2026-10-14 自分「魔法陣だけじゃなく、アイススピアやファイアボールの見た目を
/// 魔法陣の前に出して、ストックが消費されるごとにファンッファンッて大きくなるように」）。
///
/// 実弾のプレハブを複製して、当たり・動き・音を止めた見た目だけの物にする。
/// 段階が上がるたびに一度大きく膨らんでから落ち着く（ファンッ）。
/// </summary>
public sealed class PlayerSkillChargeVisual
{
    const float PunchSeconds = 0.28f;
    const float PunchAmount = 0.5f;
    const float BaseOutward = 0.1f;
    float _outwardPerScale = 0.2f;
    const float LateralSpacing = 0.32f;

    GameObject _root;
    ParticleSystem _converge;
    Transform[] _pieces;
    Vector3[] _pieceBaseScales;
    float _baseScale = 1f;
    float _size = 1f;
    float _sizeShown = 1f;
    float _punchAge = 99f;

    public bool IsAlive => _root != null;

    public static PlayerSkillChargeVisual Create(IPlayerSkillChargeVisualSource source)
    {
        if (source == null || source.ChargeVisualPrefab == null)
            return null;

        var visual = new PlayerSkillChargeVisual();
        visual._baseScale = Mathf.Max(0.01f, source.ChargeVisualBaseScale);
        visual._sizeShown = 0f;
        visual._outwardPerScale = Mathf.Max(0f, source.ChargeVisualOutwardPerScale);

        // 非アクティブの親の下で複製し、動く部品を止めてから表に出す（実弾として動き出さないように）。
        visual._root = new GameObject("ChargeVisual");
        visual._root.SetActive(false);

        int count = Mathf.Max(1, source.ChargeVisualCount);
        visual._pieces = new Transform[count];
        visual._pieceBaseScales = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            GameObject piece = Object.Instantiate(source.ChargeVisualPrefab, visual._root.transform);
            piece.name = "Piece" + i;
            Strip(piece);
            if (source.ChargeVisualConverge)
            {
                Material borrowed = Calm(piece, out Gradient borrowedColor);
                if (i == 0)
                    visual._converge = CreateConverge(piece.transform, borrowed, borrowedColor);
            }
            visual._pieces[i] = piece.transform;
            visual._pieceBaseScales[i] = source.ChargeVisualPrefab.transform.localScale;
            piece.transform.localScale = Vector3.zero;
        }

        visual._root.SetActive(true);
        return visual;
    }

    /// <summary>見た目だけにする: スクリプト・当たり・物理・音・尾を止める。</summary>
    static void Strip(GameObject piece)
    {
        foreach (MonoBehaviour behaviour in piece.GetComponentsInChildren<MonoBehaviour>(true))
            behaviour.enabled = false;
        foreach (Collider collider in piece.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        foreach (Rigidbody body in piece.GetComponentsInChildren<Rigidbody>(true))
        {
            body.isKinematic = true;
            body.detectCollisions = false;
        }
        foreach (AudioSource audio in piece.GetComponentsInChildren<AudioSource>(true))
            audio.enabled = false;
        // 手と一緒に動くので、尾を引かせると線が残る。
        foreach (TrailRenderer trail in piece.GetComponentsInChildren<TrailRenderer>(true))
            trail.emitting = false;
        // 粒もワールドに置いていくと、腕を上げた軌跡に黒い煙の帯が残る（2026-10-14 自分「黒い煙だけ出る」）。
        // 煙は手元では出さない。火の粉・炎の尾は手に付いてくるようにする（ローカル）。
        foreach (ParticleSystem ps in piece.GetComponentsInChildren<ParticleSystem>(true))
        {
            var psRenderer = ps.GetComponent<ParticleSystemRenderer>();
            string matName = psRenderer != null && psRenderer.sharedMaterial != null ? psRenderer.sharedMaterial.name.ToLowerInvariant() : string.Empty;
            if (matName.Contains("smoke") || ps.name.ToLowerInvariant().Contains("smoke"))
            {
                var emission = ps.emission;
                emission.enabled = false;
                ps.Clear(false);
                if (psRenderer != null)
                    psRenderer.enabled = false;
                continue;
            }
            var main = ps.main;
            if (main.simulationSpace == ParticleSystemSimulationSpace.World)
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
        }
    }

    /// <summary>
    /// 手元で飛び散る粒を止める（外へ速く飛ぶ粒・ワールドに残る粒）。芯の光と炎の塊だけ残す。
    /// 止めた粒の材質と色は、吸い込まれる光の粒に使い回す（同じ火の色になる）。
    /// </summary>
    static Material Calm(GameObject piece, out Gradient color)
    {
        Material borrowed = null;
        color = null;
        foreach (ParticleSystem ps in piece.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            bool scatters = ps.name.ToLowerInvariant().Contains("ember")
                || ps.name.ToLowerInvariant().Contains("tail")
                || main.startSpeed.constantMax > 1.5f;
            if (!scatters)
            {
                // 残す炎の塊も、外へ飛ぶ速さを絞って玉の形に留める。
                // 火球を大きく溜めるほど（階層の大きさで）速さも掛かり、炎が画面いっぱいに飛び散っていた。
                if (main.startSpeed.constantMax > 0.3f)
                {
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.1f);
                    main.startLifetime = new ParticleSystem.MinMaxCurve(main.startLifetime.constantMin * 0.55f, main.startLifetime.constantMax * 0.55f);
                    main.startSizeMultiplier *= 0.75f;
                }
                continue;
            }
            var psRenderer = ps.GetComponent<ParticleSystemRenderer>();
            if (borrowed == null && psRenderer != null && psRenderer.sharedMaterial != null && ps.name.ToLowerInvariant().Contains("ember"))
            {
                borrowed = psRenderer.sharedMaterial;
                color = new Gradient();
                Color c = main.startColor.mode == ParticleSystemGradientMode.Color ? main.startColor.color : main.startColor.colorMax;
                color.SetKeys(new[] { new GradientColorKey(c, 0f), new GradientColorKey(Color.Lerp(c, Color.white, 0.5f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.35f), new GradientAlphaKey(0.9f, 0.8f), new GradientAlphaKey(0f, 1f) });
            }
            var emission = ps.emission;
            emission.enabled = false;
            ps.Clear(false);
            if (psRenderer != null)
                psRenderer.enabled = false;
        }
        return borrowed;
    }

    /// <summary>
    /// 周りから芯へ吸い込まれる光の粒（溜めの「収束」）。外へ散らすより、内へ集めるほうが「力が溜まっている」と読める。
    /// 粒は火球に付いてくる（ローカル）。火球が大きくなれば、吸い込む輪も一緒に大きくなる。
    /// </summary>
    static ParticleSystem CreateConverge(Transform parent, Material material, Gradient color)
    {
        if (material == null)
            return null;
        var go = new GameObject("ChargeConverge");
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = 0.42f;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.05f);
        main.maxParticles = 90;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.playOnAwake = true;
        var emission = ps.emission;
        emission.rateOverTime = ConvergeBaseRate;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = ConvergeRadius;
        shape.radiusThickness = 0f;
        var velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;
        // 寿命のうちに芯まで届く速さで、内へ（終わりほど速く＝吸い込まれる）。
        velocity.radial = new ParticleSystem.MinMaxCurve(-ConvergeRadius / 0.42f * 1.15f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 1.5f));
        var col = ps.colorOverLifetime;
        col.enabled = true;
        if (color != null)
            col.color = new ParticleSystem.MinMaxGradient(color);
        var sizeOverLife = ps.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.35f));
        var psRenderer = go.GetComponent<ParticleSystemRenderer>();
        psRenderer.sharedMaterial = material;
        // 内へ向かう細い筋に見せる（向きが分かると「集まっている」と一目で読める）。
        psRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        psRenderer.velocityScale = 0.06f;
        psRenderer.lengthScale = 1.6f;
        psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psRenderer.receiveShadows = false;
        ps.Play();
        return ps;
    }

    const float ConvergeRadius = 0.55f;
    const float ConvergeBaseRate = 22f;

    /// <summary>段階の大きさを渡す。punch なら一度大きく膨らませる（ファンッ）。</summary>
    public void SetSize(float size, bool punch)
    {
        _size = Mathf.Max(0.1f, size);
        if (punch)
            _punchAge = 0f;
        if (_converge != null)
        {
            // 溜まるほど、吸い込む粒が増える。段階が上がった瞬間は一度にまとめて吸い込む。
            var emission = _converge.emission;
            emission.rateOverTime = ConvergeBaseRate * Mathf.Clamp(_size, 1f, 3f);
            if (punch)
                _converge.Emit(14);
        }
    }

    /// <summary>毎フレーム、撃つ位置の少し前へ置き直す。</summary>
    public void Tick(Vector3 muzzle, Vector3 direction, float unscaledDeltaTime) =>
        Tick(muzzle, direction, direction, unscaledDeltaTime);

    /// <summary>
    /// 手のひら（anchor）から outward の向きへ離して浮かべる。向き（facing）は狙う向き。
    /// 腕を前へ出していれば手の前、頭上へ掲げていれば頭の上に来る。
    /// </summary>
    public Vector3 LastCenter { get; private set; }

    public void Tick(Vector3 anchor, Vector3 facing, Vector3 outward, float unscaledDeltaTime)
    {
        Vector3 direction = facing;
        if (_root == null)
            return;
        if (direction.sqrMagnitude < 1e-6f)
            direction = Vector3.forward;
        direction.Normalize();

        // 出た瞬間は 0 から育つ。段階が上がると、目標の大きさへ素早く寄りつつ、膨らんで戻る。
        _sizeShown = Mathf.Lerp(_sizeShown, _size, 1f - Mathf.Exp(-18f * unscaledDeltaTime));
        _punchAge += unscaledDeltaTime;
        float punch = 1f;
        if (_punchAge < PunchSeconds)
        {
            float u = _punchAge / PunchSeconds;
            punch += PunchAmount * Mathf.Sin(u * Mathf.PI) * (1f - u);
        }

        float scale = _baseScale * _sizeShown * punch;
        Quaternion rotation = Quaternion.LookRotation(direction, Vector3.up);
        Vector3 right = rotation * Vector3.right;
        if (outward.sqrMagnitude < 1e-6f)
            outward = direction;
        outward.Normalize();
        Vector3 center = anchor + outward * (BaseOutward + _outwardPerScale * scale);
        LastCenter = center;
        int count = _pieces.Length;
        for (int i = 0; i < count; i++)
        {
            Transform piece = _pieces[i];
            if (piece == null)
                continue;
            float lateral = count > 1 ? (i - (count - 1) * 0.5f) * LateralSpacing * _sizeShown : 0f;
            piece.SetPositionAndRotation(center + right * lateral, rotation);
            piece.localScale = Vector3.Scale(_pieceBaseScales[i], Vector3.one * scale);
        }
    }

    /// <summary>撃った（または中断した）。残りを片付ける。</summary>
    public void Dispose()
    {
        if (_root != null)
            Object.Destroy(_root);
        _root = null;
    }
}
