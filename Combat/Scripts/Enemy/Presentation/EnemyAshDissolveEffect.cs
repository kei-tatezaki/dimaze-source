using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 死亡後に溶解シェーダーで灰化 → ノイズ Dissolve → Destroy する。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyAshDissolveEffect : MonoBehaviour
{
    const string DefaultShaderName = "RogueAI/Combat/EnemyAshDissolve";

    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int AshColorId = Shader.PropertyToID("_AshColor");
    static readonly int AshBlendId = Shader.PropertyToID("_AshBlend");
    static readonly int DissolveAmountId = Shader.PropertyToID("_DissolveAmount");
    static readonly int DissolveEdgeWidthId = Shader.PropertyToID("_DissolveEdgeWidth");
    static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
    static readonly int EdgeIntensityId = Shader.PropertyToID("_EdgeIntensity");
    static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
    static readonly int DissolveOriginYId = Shader.PropertyToID("_DissolveOriginY");
    static readonly int DissolveHeightId = Shader.PropertyToID("_DissolveHeight");
    static readonly int UpwardDissolveStrengthId = Shader.PropertyToID("_UpwardDissolveStrength");

    [SerializeField] bool playOnDeath = true;
    [Tooltip("灰白くなるまでの時間（秒・実時間）。")]
    [SerializeField, Min(0.05f)] float ashColorDurationSeconds = 0.7f;
    [Tooltip("溶解が完了するまでの時間（秒・実時間）。")]
    [SerializeField, Min(0.1f)] float dissolveDurationSeconds = 2f;
    [Tooltip("死亡演出開始から、溶解が始まるまでの待ち（秒・実時間）。")]
    [SerializeField, Min(0f)] float dissolveStartDelaySeconds = 0.2f;
    [Tooltip("体が完全溶解した後、粉だけ残す時間（秒・実時間）。")]
    [SerializeField, Min(0f)] float ashParticleTailSeconds = 0.4f;
    [SerializeField] Color ashColor = new(0.82f, 0.82f, 0.82f, 1f);
    [SerializeField] Color edgeColor = Color.white;
    [SerializeField, Range(0.001f, 0.25f)] float dissolveEdgeWidth = 0.045f;
    [SerializeField, Min(0f)] float edgeIntensity = 1.5f;
    [SerializeField, Min(0.01f)] float noiseScale = 10f;
    [SerializeField, Range(0f, 0.35f)] float upwardDissolveStrength = 0.15f;
    [SerializeField] bool sinkWhileDissolving = true;
    [Tooltip("0 なら体の高さから自動。正の値ならそのメートル数だけ沈む。")]
    [SerializeField, Min(0f)] float sinkDepthMeters = 0f;
    [SerializeField] Shader dissolveShader;
    [SerializeField] Material ashParticleMaterial;
    [SerializeField, Min(0f)] float ashParticleRate = 200f;
    [SerializeField] Vector2 ashParticleLifetime = new(0.45f, 1.3f);
    [SerializeField, Range(100, 2000)] int ashParticleMaxCount = 900;
    [SerializeField, Range(0.005f, 0.2f)] float ashParticleSizeMin = 0.018f;
    [SerializeField, Range(0.01f, 0.35f)] float ashParticleSizeMax = 0.065f;
    [SerializeField] Vector2 ashParticleUpwardSpeed = new(0.35f, 1.2f);
    [Tooltip("ON: 灰パーティクルをプレイヤーへ吸い込む。")]
    [SerializeField] bool ashParticlesFlyToPlayer = true;
    [Tooltip("体から出てからプレイヤー方向へ曲がるまでの時間（秒・実時間）。")]
    [SerializeField, Min(0f)] float ashParticleOutwardSeconds = 0.18f;
    [SerializeField, Min(0.05f)] float ashParticleAttractStrength = 10f;
    [SerializeField, Min(0.05f)] float ashParticleAbsorbDistance = 0.35f;

    /// <summary>この 1 回の再生だけ、灰化・溶解・粉の尾の時間に掛ける倍率（2026-11-19・突進で倒したときの早い溶解）。保存はしない。</summary>
    float _runScale = 1f;

    /// <summary>灰化の色（突進で倒したときの破裂・欠片の色合わせ用）。</summary>
    public Color AshColor => ashColor;

    float ResolveBodyEffectSeconds()
    {
        return (dissolveStartDelaySeconds + dissolveDurationSeconds) * _runScale;
    }

    float ResolveAshTimelineSeconds()
    {
        return ResolveBodyEffectSeconds() + ashParticleTailSeconds * _runScale;
    }

    readonly List<RendererMaterialState> materialStates = new();
    readonly List<Mesh> bakedMeshes = new();
    readonly List<GameObject> ashPowderEmitters = new();

    Transform sinkRoot;
    Vector3 sinkStartPosition;
    float sinkStartOriginY;
    float resolvedSinkDepth;

    static Material fallbackAshParticleMaterial;

    struct RendererMaterialState
    {
        public Material[] runtimeMaterials;
    }

    /// <summary>死亡シーケンスの末尾で実行。完了時に root を Destroy する。</summary>
    public static IEnumerator CoPlayAndDestroy(GameObject root, float durationScale = 1f)
    {
        if (root == null)
            yield break;

        EnemyAshDissolveEffect effect = root.GetComponent<EnemyAshDissolveEffect>();
        if (effect != null && effect.playOnDeath)
            yield return effect.CoPlayInternal(durationScale);
        else
            yield return CoPlayDefault(root, durationScale);

        if (root != null)
            Destroy(root);
    }

    static IEnumerator CoPlayDefault(GameObject root, float durationScale = 1f)
    {
        EnemyAshDissolveEffect fallback = root.GetComponent<EnemyAshDissolveEffect>();
        if (fallback == null)
        {
            Debug.LogWarning("[EnemyAshDissolveEffect] コンポーネントが未設定の敵です。", root);
            yield return new WaitForSecondsRealtime(0.3f);
            yield break;
        }

        yield return fallback.CoPlayInternal(durationScale);
    }

    IEnumerator CoPlayInternal(float durationScale = 1f)
    {
        _runScale = Mathf.Clamp(durationScale, 0.05f, 1f);
        Transform root = transform;
        FreezeMotionAndUi(root);

        if (!TryPrepareDissolveMaterials(root, out Bounds ashBounds))
        {
            Debug.LogWarning("[EnemyAshDissolveEffect] 溶解シェーダーを適用できません。", this);
            ReleaseAshPowderEmitters();
            yield return new WaitForSecondsRealtime(0.3f);
            yield break;
        }

        BeginSink(root, ashBounds);
        SpawnAshPowderForBounds(root, ashBounds);
        ApplyDissolveProgress(0f);
        float totalSeconds = ResolveAshTimelineSeconds();
        float elapsed = 0f;
        while (elapsed < totalSeconds)
        {
            elapsed += GameplayWorldPause.DeltaTime;
            ApplyDissolveProgress(elapsed);
            yield return null;
        }

        ApplyDissolveProgress(totalSeconds);
        ReleaseAshPowderEmitters();
    }

    bool TryPrepareDissolveMaterials(Transform root, out Bounds combinedBounds)
    {
        materialStates.Clear();
        combinedBounds = default;
        bool hasBounds = false;

        Shader shader = ResolveDissolveShader();
        if (shader == null)
        {
            Debug.LogError("[EnemyAshDissolveEffect] RogueAI/Combat/EnemyAshDissolve シェーダーが見つかりません。", this);
            return false;
        }

        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || !IsBodyRenderer(renderer))
                continue;

            if (renderer is MeshRenderer meshRenderer
                && meshRenderer.TryGetComponent(out SkinnedMeshRenderer skinnedOwner)
                && !skinnedOwner.enabled)
                continue;

            Material[] sourceMaterials;
            Renderer targetRenderer = renderer;

            if (renderer is SkinnedMeshRenderer skinned)
            {
                sourceMaterials = skinned.sharedMaterials;
                targetRenderer = BakeSkinnedRenderer(skinned);
            }
            else
            {
                sourceMaterials = renderer.sharedMaterials;
            }

            if (!TryAssignDissolveMaterials(shader, targetRenderer, sourceMaterials, out Material[] runtime, targetRenderer.bounds))
                continue;

            materialStates.Add(new RendererMaterialState { runtimeMaterials = runtime });

            if (!hasBounds)
            {
                combinedBounds = targetRenderer.bounds;
                hasBounds = true;
            }
            else
            {
                combinedBounds.Encapsulate(targetRenderer.bounds);
            }
        }

        return materialStates.Count > 0 && hasBounds;
    }

    bool TryAssignDissolveMaterials(
        Shader shader,
        Renderer targetRenderer,
        Material[] sourceMaterials,
        out Material[] runtimeMaterials,
        Bounds dissolveBounds)
    {
        runtimeMaterials = null;
        if (targetRenderer == null || sourceMaterials == null || sourceMaterials.Length == 0)
            return false;

        Material[] runtime = new Material[sourceMaterials.Length];
        bool anyValid = false;

        for (int i = 0; i < sourceMaterials.Length; i++)
        {
            Material source = sourceMaterials[i];
            if (source == null)
                continue;

            // 常時 VFX 用に足した追加スロット（リム発光など）は体ではない。
            // 溶解マテリアルへ差し替えると、同じメッシュがもう一度素の色で描かれてしまう。
            if (source.shader != null
                && source.shader.name.StartsWith("RogueAI/Combat/Spirit", System.StringComparison.Ordinal))
                continue;

            Material dissolveMat = new Material(shader);
            CopySurfaceProperties(source, dissolveMat);
            ApplyStaticDissolveProperties(dissolveMat, dissolveBounds);
            runtime[i] = dissolveMat;
            anyValid = true;
        }

        if (!anyValid)
            return false;

        targetRenderer.materials = runtime;
        runtimeMaterials = runtime;
        return true;
    }

    MeshRenderer BakeSkinnedRenderer(SkinnedMeshRenderer skinned)
    {
        Mesh baked = new Mesh { name = skinned.sharedMesh.name + "_AshBake" };
        skinned.BakeMesh(baked, true);
        bakedMeshes.Add(baked);

        skinned.enabled = false;

        MeshFilter meshFilter = skinned.GetComponent<MeshFilter>();
        if (meshFilter == null)
            meshFilter = skinned.gameObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = baked;

        MeshRenderer meshRenderer = skinned.GetComponent<MeshRenderer>();
        if (meshRenderer == null)
            meshRenderer = skinned.gameObject.AddComponent<MeshRenderer>();
        meshRenderer.enabled = true;

        return meshRenderer;
    }

    void BeginSink(Transform root, Bounds worldBounds)
    {
        sinkRoot = root;
        sinkStartPosition = root.position;
        sinkStartOriginY = worldBounds.min.y;
        resolvedSinkDepth = sinkDepthMeters > 0f
            ? sinkDepthMeters
            : Mathf.Clamp(worldBounds.size.y * 0.42f, 0.3f, 1.1f);
    }

    void ApplySink(float dissolveAmount)
    {
        if (!sinkWhileDissolving || sinkRoot == null || resolvedSinkDepth <= 0f)
            return;

        float sinkT = dissolveAmount * dissolveAmount * (3f - 2f * dissolveAmount);
        float sinkOffset = resolvedSinkDepth * sinkT;
        sinkRoot.position = sinkStartPosition + Vector3.down * sinkOffset;

        float originY = sinkStartOriginY - sinkOffset;
        for (int r = 0; r < materialStates.Count; r++)
        {
            Material[] mats = materialStates[r].runtimeMaterials;
            if (mats == null)
                continue;

            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] != null)
                    mats[i].SetFloat(DissolveOriginYId, originY);
            }
        }
    }

    void SpawnAshPowderForBounds(Transform root, Bounds worldBounds)
    {
        if (ashParticleRate <= 0f)
            return;

        Vector3 size = worldBounds.size;
        float sizeReference = Mathf.Max(size.y, size.magnitude * 0.45f, 0.75f);
        float minSize = sizeReference * ashParticleSizeMin;
        float maxSize = sizeReference * ashParticleSizeMax;

        // 死体ルートに付けない: 溶解で沈むと灰が自分に吸い込まれるように見える
        var emitterObject = new GameObject("AshPowderEmitter");
        emitterObject.transform.SetPositionAndRotation(worldBounds.center, Quaternion.identity);

        ParticleSystem ps = emitterObject.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.loop = true;
        main.duration = ResolveAshTimelineSeconds() + ashParticleLifetime.y;
        main.startLifetime = new ParticleSystem.MinMaxCurve(ashParticleLifetime.x, ashParticleLifetime.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.35f);
        main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.92f, 0.92f, 0.9f, 0.9f),
            new Color(0.72f, 0.72f, 0.7f, 0.45f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = ashParticleMaxCount;
        main.useUnscaledTime = true;
        main.gravityModifier = -0.06f;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = ashParticleRate;

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(
            Mathf.Max(size.x * 1.05f, 0.35f),
            Mathf.Max(size.y * 1.05f, 0.5f),
            Mathf.Max(size.z * 1.05f, 0.35f));
        shape.randomDirectionAmount = 0.35f;
        shape.sphericalDirectionAmount = 0.25f;

        ParticleSystem.VelocityOverLifetimeModule velocity = ps.velocityOverLifetime;
        velocity.enabled = !ashParticlesFlyToPlayer;
        if (!ashParticlesFlyToPlayer)
        {
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
            velocity.y = new ParticleSystem.MinMaxCurve(ashParticleUpwardSpeed.x, ashParticleUpwardSpeed.y);
            velocity.z = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
        }

        if (ashParticlesFlyToPlayer)
        {
            var attractor = emitterObject.AddComponent<AshPowderPlayerAttractor>();
            attractor.Configure(
                ashParticleOutwardSeconds,
                ashParticleAttractStrength,
                ashParticleAbsorbDistance);
        }

        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.92f, 0.92f, 0.9f), 0f),
                new GradientColorKey(new Color(0.78f, 0.78f, 0.76f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0.95f, 0f),
                new GradientAlphaKey(0f, 1f),
            });
        colorOverLifetime.color = gradient;

        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        AnimationCurve sizeCurve = AnimationCurve.EaseInOut(0f, 1f, 1f, 0.25f);
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

        ParticleSystemRenderer particleRenderer = emitterObject.GetComponent<ParticleSystemRenderer>();
        particleRenderer.renderMode = ParticleSystemRenderMode.Billboard;
        particleRenderer.velocityScale = 0f;
        particleRenderer.lengthScale = 1f;
        particleRenderer.sharedMaterial = ResolveAshParticleMaterial();

        ps.Play(true);
        ashPowderEmitters.Add(emitterObject);
    }

    Material ResolveAshParticleMaterial()
    {
        if (ashParticleMaterial != null)
            return ashParticleMaterial;

        if (fallbackAshParticleMaterial != null)
            return fallbackAshParticleMaterial;

        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
            shader = Shader.Find("Particles/Standard Unlit");

        fallbackAshParticleMaterial = new Material(shader);
        fallbackAshParticleMaterial.SetColor("_BaseColor", new Color(0.88f, 0.88f, 0.86f, 0.85f));
        return fallbackAshParticleMaterial;
    }

    void ReleaseAshPowderEmitters()
    {
        for (int i = 0; i < ashPowderEmitters.Count; i++)
        {
            GameObject emitterObject = ashPowderEmitters[i];
            if (emitterObject == null)
                continue;

            if (emitterObject.transform.parent != null)
                emitterObject.transform.SetParent(null, true);

            if (!emitterObject.TryGetComponent(out ParticleSystem ps))
            {
                Destroy(emitterObject);
                continue;
            }

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);

            float releaseLifetime = ashParticleLifetime.y + 0.5f;
            Destroy(emitterObject, releaseLifetime);
        }

        ashPowderEmitters.Clear();
    }

    void OnDestroy()
    {
        for (int i = 0; i < bakedMeshes.Count; i++)
        {
            if (bakedMeshes[i] != null)
                Destroy(bakedMeshes[i]);
        }
    }

    void ApplyDissolveProgress(float elapsedSeconds)
    {
        float ashSeconds = ashColorDurationSeconds * _runScale;
        float dissolveSeconds = dissolveDurationSeconds * _runScale;
        float ashBlend = ashSeconds <= 0f
            ? 1f
            : Mathf.Clamp01(elapsedSeconds / ashSeconds);

        float dissolve = dissolveSeconds <= 0f
            ? 1f
            : Mathf.Clamp01((elapsedSeconds - dissolveStartDelaySeconds * _runScale) / dissolveSeconds);

        for (int r = 0; r < materialStates.Count; r++)
        {
            Material[] mats = materialStates[r].runtimeMaterials;
            if (mats == null)
                continue;

            for (int i = 0; i < mats.Length; i++)
            {
                Material mat = mats[i];
                if (mat == null)
                    continue;

                mat.SetFloat(AshBlendId, ashBlend);
                mat.SetFloat(DissolveAmountId, dissolve);
            }
        }

        ApplySink(dissolve);
        UpdateAshParticleEmission(elapsedSeconds, ashBlend, dissolve);
    }

    void UpdateAshParticleEmission(float elapsedSeconds, float ashBlend, float dissolve)
    {
        float bodyEffectSeconds = ResolveBodyEffectSeconds();
        float emissionStrength;
        if (elapsedSeconds <= bodyEffectSeconds)
        {
            emissionStrength = Mathf.Lerp(0.75f, 1.1f, ashBlend) * Mathf.Clamp01(1f - dissolve * 0.75f);
        }
        else
        {
            float tailDuration = ashParticleTailSeconds * _runScale;
            float tailT = tailDuration > 0f
                ? Mathf.Clamp01((elapsedSeconds - bodyEffectSeconds) / tailDuration)
                : 1f;
            emissionStrength = Mathf.Lerp(0.9f, 0f, tailT);
        }

        float rate = ashParticleRate * emissionStrength;

        for (int i = 0; i < ashPowderEmitters.Count; i++)
        {
            GameObject emitterObject = ashPowderEmitters[i];
            if (emitterObject == null || !emitterObject.TryGetComponent(out ParticleSystem ps))
                continue;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = rate;
        }
    }

    void ApplyStaticDissolveProperties(Material mat, Bounds dissolveBounds)
    {
        mat.SetColor(AshColorId, ashColor);
        mat.SetColor(EdgeColorId, edgeColor);
        mat.SetFloat(DissolveEdgeWidthId, dissolveEdgeWidth);
        mat.SetFloat(EdgeIntensityId, edgeIntensity);
        mat.SetFloat(NoiseScaleId, noiseScale);
        mat.SetFloat(UpwardDissolveStrengthId, upwardDissolveStrength);
        mat.SetFloat(DissolveOriginYId, dissolveBounds.min.y);
        mat.SetFloat(DissolveHeightId, Mathf.Max(dissolveBounds.size.y, 0.01f));
        mat.SetFloat(AshBlendId, 0f);
        mat.SetFloat(DissolveAmountId, 0f);
    }

    static void CopySurfaceProperties(Material source, Material destination)
    {
        if (source.HasProperty(BaseMapId))
            destination.SetTexture(BaseMapId, source.GetTexture(BaseMapId));
        else if (source.HasProperty("_MainTex"))
            destination.SetTexture(BaseMapId, source.GetTexture("_MainTex"));

        if (source.HasProperty(BaseColorId))
            destination.SetColor(BaseColorId, source.GetColor(BaseColorId));
        else if (source.HasProperty("_Color"))
            destination.SetColor(BaseColorId, source.GetColor("_Color"));
    }

    Shader ResolveDissolveShader()
    {
        if (dissolveShader != null)
            return dissolveShader;

        return Shader.Find(DefaultShaderName);
    }

    static bool IsBodyRenderer(Renderer renderer)
    {
        if (renderer is ParticleSystemRenderer or TrailRenderer or LineRenderer)
            return false;

        if (renderer.GetComponentInParent<Canvas>(true) != null)
            return false;

        return !IsExcludedDissolveRenderer(renderer.transform);
    }

    static bool IsExcludedDissolveRenderer(Transform node)
    {
        while (node != null)
        {
            string objectName = node.name;

            // 自前の常時 VFX（妖気の目・接地リングなど）は体ではない。
            // 溶解シェーダーへ差し替えると、加算スプライトが板のまま宙に残って見える。
            if (objectName.IndexOf("Vfx", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (objectName.IndexOf("WeaponPosition", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            if (objectName.StartsWith("Hit_", System.StringComparison.Ordinal))
                return true;

            if (objectName.EndsWith("_Equipped", System.StringComparison.Ordinal))
                return true;

            if (objectName.IndexOf("PT_Bow", System.StringComparison.OrdinalIgnoreCase) >= 0
                || objectName.IndexOf("PT_Sword", System.StringComparison.OrdinalIgnoreCase) >= 0
                || objectName.IndexOf("PT_Axe", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            node = node.parent;
        }

        return false;
    }

    static void FreezeMotionAndUi(Transform root)
    {
        foreach (Animator animator in root.GetComponentsInChildren<Animator>(true))
        {
            if (animator != null)
                animator.enabled = false;
        }

        foreach (NavMeshAgent agent in root.GetComponentsInChildren<NavMeshAgent>(true))
        {
            if (agent != null && agent.enabled)
                agent.enabled = false;
        }

        foreach (CharacterController controller in root.GetComponentsInChildren<CharacterController>(true))
        {
            if (controller != null && controller.enabled)
                controller.enabled = false;
        }

        foreach (Rigidbody body in root.GetComponentsInChildren<Rigidbody>(true))
        {
            if (body == null)
                continue;

            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.isKinematic = true;
            }
        }

        foreach (Canvas canvas in root.GetComponentsInChildren<Canvas>(true))
        {
            if (canvas != null)
                canvas.enabled = false;
        }
    }
}

/// <summary>
/// 敵死亡灰パーティクルをプレイヤーへ誘導する。エミッター解除後も残存粒子を追従させる。
/// </summary>
sealed class AshPowderPlayerAttractor : MonoBehaviour
{
    ParticleSystem powderSystem;
    ParticleSystem.Particle[] particleBuffer;
    Transform playerTarget;
    float outwardSeconds;
    float attractStrength;
    float absorbDistance;

    public void Configure(float outwardPhaseSeconds, float attractStrengthValue, float absorbDistanceMeters)
    {
        outwardSeconds = outwardPhaseSeconds;
        attractStrength = attractStrengthValue;
        absorbDistance = absorbDistanceMeters;
        powderSystem = GetComponent<ParticleSystem>();
        if (powderSystem == null)
            return;

        int maxParticles = powderSystem.main.maxParticles;
        particleBuffer = new ParticleSystem.Particle[Mathf.Max(16, maxParticles)];
        playerTarget = ResolvePlayerTransform();
    }

    void Update()
    {
        if (powderSystem == null || particleBuffer == null)
            return;

        if (playerTarget == null)
            playerTarget = ResolvePlayerTransform();

        // プレイヤーが取れないときは吸い込みを止める（死体自身へ戻るのを防ぐ）
        if (playerTarget == null)
            return;

        int count = powderSystem.GetParticles(particleBuffer);
        if (count <= 0)
            return;

        Vector3 absorbPoint = ResolveAbsorbPoint();
        float dt = GameplayWorldPause.DeltaTime;

        for (int i = 0; i < count; i++)
        {
            ParticleSystem.Particle particle = particleBuffer[i];
            float age = particle.startLifetime - particle.remainingLifetime;
            if (age < outwardSeconds)
                continue;

            Vector3 toPlayer = absorbPoint - particle.position;
            float distance = toPlayer.magnitude;
            if (distance <= absorbDistance)
            {
                particle.remainingLifetime = 0f;
                particleBuffer[i] = particle;
                continue;
            }

            float pull = Mathf.Lerp(2.5f, 12f, 1f - Mathf.Clamp01(distance / 8f));
            Vector3 desiredVelocity = toPlayer.normalized * pull;
            particle.velocity = Vector3.Lerp(particle.velocity, desiredVelocity, dt * attractStrength);
            particleBuffer[i] = particle;
        }

        powderSystem.SetParticles(particleBuffer, count);
    }

    static Transform ResolvePlayerTransform()
    {
        GameObject[] tagged = GameObject.FindGameObjectsWithTag("Player");
        for (int i = 0; i < tagged.Length; i++)
        {
            GameObject go = tagged[i];
            if (go == null || !go.activeInHierarchy)
                continue;
            // 敵ルートに誤って Player タグが付いている場合を除外
            if (go.CompareTag("Enemy") || go.GetComponentInParent<EnemyCombatVitality>() != null)
                continue;
            return go.transform;
        }

        return null;
    }

    Vector3 ResolveAbsorbPoint()
    {
        if (playerTarget == null)
            return transform.position + Vector3.up * 1.1f;

        Renderer[] renderers = playerTarget.GetComponentsInChildren<Renderer>(true);
        if (renderers == null || renderers.Length == 0)
            return playerTarget.position + Vector3.up * 1.1f;

        Bounds bounds = default;
        bool hasBounds = false;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || renderer is ParticleSystemRenderer)
                continue;
            if (renderer.GetComponentInParent<Canvas>(true) != null)
                continue;

            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return hasBounds ? bounds.center : playerTarget.position + Vector3.up * 1.1f;
    }
}
