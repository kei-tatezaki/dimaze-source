using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;

/// <summary>
/// 奪取スキル発動時、対応する敵の見た目残像をプレイヤーに重ねて追従・アニメ再生する。
/// 見た目専用（当たり判定・AI・ダメージなし）。
/// </summary>
public static class PlayerStolenSkillCompanionVisual
{
    public static void TrySpawnForSkill(Transform playerRoot, PlayerSkillDefinition skill)
    {
        if (playerRoot == null || skill == null || !skill.HasCompanionVisual)
            return;

        PlayerStolenSkillCompanionHost.Ensure(playerRoot).Play(skill);
    }
}

/// <summary>プレイヤー上で残像インスタンスを1体管理する。</summary>
[DisallowMultipleComponent]
public sealed class PlayerStolenSkillCompanionHost : MonoBehaviour
{
    StolenSkillCompanionGhost _active;

    public static PlayerStolenSkillCompanionHost Ensure(Transform playerRoot)
    {
        var host = playerRoot.GetComponent<PlayerStolenSkillCompanionHost>();
        if (host == null)
            host = playerRoot.gameObject.AddComponent<PlayerStolenSkillCompanionHost>();
        return host;
    }

    public void Play(PlayerSkillDefinition skill)
    {
        if (_active != null)
        {
            _active.ForceDespawn();
            _active = null;
        }

        if (skill == null || skill.companionVisualPrefab == null)
            return;

        GameObject instance = Instantiate(skill.companionVisualPrefab);
        instance.name = skill.companionVisualPrefab.name + "_StolenCompanion";

        var ghost = instance.GetComponent<StolenSkillCompanionGhost>();
        if (ghost == null)
            ghost = instance.AddComponent<StolenSkillCompanionGhost>();

        ghost.Begin(transform, skill, () =>
        {
            if (_active == ghost)
                _active = null;
        });
        _active = ghost;
    }

    void OnDisable()
    {
        if (_active == null)
            return;

        _active.ForceDespawn();
        _active = null;
    }
}

/// <summary>残像本体。追従・半透明・クリップ再生・フェード破棄。</summary>
[DisallowMultipleComponent]
public sealed class StolenSkillCompanionGhost : MonoBehaviour
{
    Transform _follow;
    Vector3 _localOffset;
    float _peakOpacity = 0.35f;
    float _fadeOutSeconds = 0.22f;
    System.Action _onDespawned;

    readonly List<Material> _ownedMaterials = new();
    readonly List<Color> _baseColors = new();
    readonly List<int> _colorPropertyIds = new();

    PlayableGraph _graph;
    Coroutine _lifetimeRoutine;
    bool _despawned;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static Shader s_ghostShader;

    public void Begin(Transform follow, PlayerSkillDefinition skill, System.Action onDespawned)
    {
        _follow = follow;
        _onDespawned = onDespawned;
        _localOffset = skill.companionLocalOffset;
        _peakOpacity = Mathf.Clamp(skill.companionOpacity, 0.05f, 1f);
        _fadeOutSeconds = Mathf.Max(0f, skill.companionFadeOutSeconds);

        StripToVisualOnly();
        ApplyGhostMaterials(_peakOpacity);
        SyncTransform();

        float playbackSpeed = skill.companionPlaybackSpeed > 0f ? skill.companionPlaybackSpeed : 1f;
        float animSeconds = PlayAttackClip(skill.companionAttackClip, playbackSpeed);
        if (animSeconds <= 0f && skill.castAnimation != null && skill.castAnimation.clip != null)
        {
            float castSpeed = skill.castAnimation.playbackSpeed > 0f
                ? skill.castAnimation.playbackSpeed
                : 1f;
            animSeconds = skill.castAnimation.clip.length / castSpeed;
        }

        if (animSeconds <= 0f)
            animSeconds = 1f;

        _lifetimeRoutine = StartCoroutine(CoLifetime(animSeconds));
    }

    public void ForceDespawn()
    {
        if (_despawned)
            return;

        _despawned = true;
        if (_lifetimeRoutine != null)
        {
            StopCoroutine(_lifetimeRoutine);
            _lifetimeRoutine = null;
        }

        DestroyGraph();
        DestroyOwnedMaterials();
        _onDespawned?.Invoke();
        _onDespawned = null;
        Destroy(gameObject);
    }

    void LateUpdate()
    {
        if (_despawned)
            return;

        SyncTransform();
    }

    void OnDestroy()
    {
        DestroyGraph();
        DestroyOwnedMaterials();
    }

    void SyncTransform()
    {
        if (_follow == null)
            return;

        Vector3 pos = _follow.position + _follow.rotation * _localOffset;
        transform.SetPositionAndRotation(pos, _follow.rotation);
    }

    float PlayAttackClip(AnimationClip clip, float playbackSpeed)
    {
        if (clip == null)
            return 0f;

        Animator animator = GetComponentInChildren<Animator>(true);
        if (animator == null)
            return clip.length / Mathf.Max(0.01f, playbackSpeed);

        // コントローラ干渉を避けるため Playable でクリップのみ再生。
        if (animator.runtimeAnimatorController != null)
            animator.runtimeAnimatorController = null;

        DestroyGraph();
        _graph = PlayableGraph.Create($"{name}_CompanionSkill");
        _graph.SetTimeUpdateMode(DirectorUpdateMode.UnscaledGameTime);

        AnimationPlayableOutput output = AnimationPlayableOutput.Create(_graph, "CompanionOutput", animator);
        AnimationClipPlayable clipPlayable = AnimationClipPlayable.Create(_graph, clip);
        clipPlayable.SetSpeed(Mathf.Max(0.01f, playbackSpeed));
        output.SetSourcePlayable(clipPlayable);
        _graph.Play();

        return clip.length / Mathf.Max(0.01f, playbackSpeed);
    }

    IEnumerator CoLifetime(float holdSeconds)
    {
        float hold = Mathf.Max(0.05f, holdSeconds);
        float elapsed = 0f;
        while (elapsed < hold)
        {
            elapsed += GameplayWorldPause.DeltaTime;
            yield return null;
        }

        float fade = Mathf.Max(0f, _fadeOutSeconds);
        if (fade > 0.001f)
        {
            elapsed = 0f;
            while (elapsed < fade)
            {
                elapsed += GameplayWorldPause.DeltaTime;
                float t = Mathf.Clamp01(elapsed / fade);
                ApplyOpacity(_peakOpacity * (1f - t));
                yield return null;
            }
        }

        _lifetimeRoutine = null;
        ForceDespawn();
    }

    void StripToVisualOnly()
    {
        // Awake 済みでも同フレーム内で無効化すれば Update 前に止められる。
        Behaviour[] behaviours = GetComponentsInChildren<Behaviour>(true);
        for (int i = 0; i < behaviours.Length; i++)
        {
            Behaviour behaviour = behaviours[i];
            if (behaviour == null || behaviour == this)
                continue;

            if (behaviour is Animator)
                continue;

            behaviour.enabled = false;
        }

        Collider[] colliders = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] != null)
                Destroy(colliders[i]);
        }

        Rigidbody[] bodies = GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i] != null)
                Destroy(bodies[i]);
        }

        CharacterController[] ccs = GetComponentsInChildren<CharacterController>(true);
        for (int i = 0; i < ccs.Length; i++)
        {
            if (ccs[i] != null)
                Destroy(ccs[i]);
        }

        Canvas[] canvases = GetComponentsInChildren<Canvas>(true);
        for (int i = 0; i < canvases.Length; i++)
        {
            if (canvases[i] != null)
                canvases[i].gameObject.SetActive(false);
        }

        AudioSource[] audioSources = GetComponentsInChildren<AudioSource>(true);
        for (int i = 0; i < audioSources.Length; i++)
        {
            if (audioSources[i] != null)
                audioSources[i].enabled = false;
        }

        ParticleSystem[] particles = GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < particles.Length; i++)
        {
            if (particles[i] != null)
                particles[i].gameObject.SetActive(false);
        }

        // NavMeshAgent 等は型名で無効化（アセンブリ依存を避ける）。
        MonoBehaviour[] monos = GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < monos.Length; i++)
        {
            MonoBehaviour mb = monos[i];
            if (mb == null || mb == this)
                continue;

            string typeName = mb.GetType().Name;
            if (typeName.Contains("NavMesh") || typeName.Contains("Agent"))
                mb.enabled = false;
        }
    }

    void ApplyGhostMaterials(float opacity)
    {
        _ownedMaterials.Clear();
        _baseColors.Clear();
        _colorPropertyIds.Clear();

        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null)
                continue;

            if (renderer.GetComponentInParent<Canvas>(true) != null)
                continue;

            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            Material[] shared = renderer.sharedMaterials;
            if (shared == null || shared.Length == 0)
                continue;

            var instances = new Material[shared.Length];
            for (int m = 0; m < shared.Length; m++)
            {
                Material source = shared[m];
                if (source == null)
                {
                    instances[m] = null;
                    continue;
                }

                // 2026-10-25: 幻影の専用材質（DIMAZE/VFX/SpectralGhost）があればそれを使う。
                // 元の材質（DIMAZE/Character）は不透明専用でアルファが効かず、生の蜘蛛がそのまま重なっていた。
                Material instance;
                if (s_ghostShader == null)
                    s_ghostShader = Shader.Find("DIMAZE/VFX/SpectralGhost");
                if (s_ghostShader != null)
                {
                    instance = new Material(s_ghostShader) { name = source.name + " (ghost)" };
                }
                else
                {
                    instance = new Material(source);
                    ConfigureTransparent(instance);
                }
                Color baseColor = ReadColor(instance, out int propId);
                baseColor.a = Mathf.Clamp01(opacity);
                WriteColor(instance, propId, baseColor);

                instances[m] = instance;
                _ownedMaterials.Add(instance);
                _baseColors.Add(baseColor);
                _colorPropertyIds.Add(propId);
            }

            renderer.materials = instances;
        }
    }

    void ApplyOpacity(float opacity)
    {
        float a = Mathf.Clamp01(opacity);
        for (int i = 0; i < _ownedMaterials.Count; i++)
        {
            Material material = _ownedMaterials[i];
            if (material == null)
                continue;

            Color color = _baseColors[i];
            color.a = a;
            WriteColor(material, _colorPropertyIds[i], color);
        }
    }

    static Color ReadColor(Material material, out int propId)
    {
        if (material.HasProperty(BaseColorId))
        {
            propId = BaseColorId;
            return material.GetColor(BaseColorId);
        }

        if (material.HasProperty(ColorId))
        {
            propId = ColorId;
            return material.GetColor(ColorId);
        }

        propId = 0;
        return Color.white;
    }

    static void WriteColor(Material material, int propId, Color color)
    {
        if (propId != 0 && material.HasProperty(propId))
        {
            material.SetColor(propId, color);
            return;
        }

        if (material.HasProperty(BaseColorId))
            material.SetColor(BaseColorId, color);
        else if (material.HasProperty(ColorId))
            material.SetColor(ColorId, color);
    }

    static void ConfigureTransparent(Material material)
    {
        if (material.HasProperty("_Surface"))
            material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_Blend"))
            material.SetFloat("_Blend", 0f);
        if (material.HasProperty("_SrcBlend"))
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (material.HasProperty("_DstBlend"))
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (material.HasProperty("_ZWrite"))
            material.SetFloat("_ZWrite", 0f);
        if (material.HasProperty("_AlphaClip"))
            material.SetFloat("_AlphaClip", 0f);
        if (material.HasProperty("_Cull"))
            material.SetFloat("_Cull", (float)CullMode.Off);

        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = (int)RenderQueue.Transparent;
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
    }

    void DestroyGraph()
    {
        if (_graph.IsValid())
            _graph.Destroy();
    }

    void DestroyOwnedMaterials()
    {
        for (int i = 0; i < _ownedMaterials.Count; i++)
        {
            if (_ownedMaterials[i] != null)
                Destroy(_ownedMaterials[i]);
        }

        _ownedMaterials.Clear();
        _baseColors.Clear();
        _colorPropertyIds.Clear();
    }
}
