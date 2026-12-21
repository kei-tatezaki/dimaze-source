using UnityEngine;

/// <summary>
/// 撃破した「瞬間」の一撃。
///
/// 灰化ディゾルブ（<see cref="EnemyAshDissolveEffect"/>）は 0.12秒の遅延のあと
/// 1.7秒かけてじわっと消える演出で、これ自体はよくできている。
/// ただし「死んだ瞬間」に相当する短い破裂が無いため、敵が急に薄くなり始めるだけに見える。
/// ここでその 0.3〜0.4秒を埋める。
///
/// 灰化の色と揃えるので、敵ごとに破裂の色が変わる。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Health))]
public sealed class EnemyDeathBurst : MonoBehaviour
{
    [Header("VFX")]
    [Tooltip("撃破の瞬間に出すエフェクト。灰化とは別の、短くて明るいもの。")]
    [SerializeField] GameObject burstVfxPrefab;

    [Tooltip("スケール倍率。敵の大きさに合わせる。")]
    [SerializeField, Min(0.01f)] float burstScale = 1f;

    [Tooltip("破棄するまでの秒数。")]
    [SerializeField, Min(0.05f)] float burstLifetimeSeconds = 1.2f;

    [Tooltip("発生位置の高さ（足元からの m）。0 で自動（バウンズ中心）。")]
    [SerializeField, Min(0f)] float spawnHeight;

    [Header("色")]
    [Tooltip("パーティクルの色に掛ける。灰化ディゾルブの ashColor と揃えると繋がって見える。")]
    [SerializeField] Color tintColor = Color.white;

    [Tooltip("色を掛ける。OFF ならプレハブ既定の色のまま。")]
    [SerializeField] bool applyTint = true;

    [Header("カメラ")]
    [Tooltip("カメラを敵の方向へ突き飛ばす距離（m）。0 で無効。")]
    [SerializeField, Min(0f)] float cameraKickDistance = 0.18f;

    [Tooltip("フィニッシャー（3段目）で倒したときの距離（m）。")]
    [SerializeField, Min(0f)] float cameraKickDistanceFinisher = 0.26f;

    [Tooltip("突き飛ばしから戻るまでの秒数。")]
    [SerializeField, Min(0.01f)] float cameraKickSeconds = 0.24f;

    [Tooltip("あわせて鳴らすノイズ揺れの振幅（m）。0 で無効。")]
    [SerializeField, Min(0f)] float cameraShakeAmplitude = 0.10f;

    [Tooltip("ノイズ揺れの秒数。")]
    [SerializeField, Min(0f)] float cameraShakeSeconds = 0.18f;

    [Tooltip("ノイズ揺れの回転量（度）。")]
    [SerializeField, Min(0f)] float cameraShakeRotationDegrees = 0.6f;

    [Header("SE")]
    [Tooltip("撃破音。肉を打つ音ではなく『消える』音を入れる。")]
    [SerializeField] AudioClip[] deathClips;

    [SerializeField, Range(0f, 1f)] float deathVolume = 0.8f;
    [SerializeField, Range(0.5f, 1.5f)] float pitchMin = 0.94f;
    [SerializeField, Range(0.5f, 1.5f)] float pitchMax = 1.06f;

    [Header("デバッグ")]
    [SerializeField] bool masterEnable = true;

    Health _health;
    Vector3 _lastHitPoint;
    Transform _lastDamageSource;
    int _lastComboStage = -1;
    bool _fired;

    void Awake()
    {
        _health = GetComponent<Health>();
    }

    void OnEnable()
    {
        if (_health == null)
        {
            return;
        }

        _health.DamageApplied += OnDamageApplied;
        _health.OnDeath.AddListener(OnDied);
    }

    void OnDisable()
    {
        if (_health == null)
        {
            return;
        }

        _health.DamageApplied -= OnDamageApplied;
        _health.OnDeath.RemoveListener(OnDied);
    }

    void OnDamageApplied(float actualDamage, DamageHitContext context)
    {
        // 撃破の向きと段数は「最後に入ったダメージ」から拾う。
        if (context.WorldHitPoint.HasValue)
        {
            _lastHitPoint = context.WorldHitPoint.Value;
        }

        if (context.DamageSource != null)
        {
            _lastDamageSource = context.DamageSource;
        }

        _lastComboStage = context.ComboStageIndex;
    }

    void OnDied()
    {
        if (!masterEnable || _fired)
        {
            return;
        }

        _fired = true;

        Vector3 pos = ResolveSpawnPoint();
        // 突進で倒したときだけ、破裂を大きく・カメラを強く・専用の当たり絵を出す（2026-11-19）
        bool rush = RushKillTuning.Enabled && PlayerSpinChargeSkill.RushHitInProgress;
        // 倍率 0 以下なら出さない: 突進は倒した場所を突き抜けるので、残った光の玉にカメラが突っ込んで画面をふさぐ
        // 飛ばない敵（重い敵・ボス）は突き抜けないので、今まで通り出す
        EnemyCombatVitality vit = GetComponent<EnemyCombatVitality>();
        bool launched = rush && vit != null && vit.WillRushLaunch;
        if (!launched || RushKillTuning.DeathBurstScaleMultiplier > 0f)
            SpawnBurst(pos, launched ? RushKillTuning.DeathBurstScaleMultiplier : 1f);
        PlayCamera(pos, rush);
        PlaySound(pos);
        if (rush)
            RushKillFx.PlayHit(pos, PlayerSpinChargeSkill.RushHitDirection, PlayerSpinChargeSkill.RushHitTint);
    }

    Vector3 ResolveSpawnPoint()
    {
        if (spawnHeight > 0f)
        {
            return transform.position + Vector3.up * spawnHeight;
        }

        // バウンズ中心。Renderer が無ければ最後のヒット点、それも無ければ足元 +1m。
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        bool has = false;
        Bounds bounds = new Bounds(transform.position, Vector3.zero);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null || renderers[i] is ParticleSystemRenderer)
            {
                continue;
            }

            if (!has)
            {
                bounds = renderers[i].bounds;
                has = true;
            }
            else
            {
                bounds.Encapsulate(renderers[i].bounds);
            }
        }

        if (has)
        {
            return bounds.center;
        }

        return _lastHitPoint != Vector3.zero ? _lastHitPoint : transform.position + Vector3.up;
    }

    void SpawnBurst(Vector3 pos, float scaleMultiplier = 1f)
    {
        if (burstVfxPrefab == null)
        {
            return;
        }

        GameObject vfx = VfxPrefabUtility.Instantiate(burstVfxPrefab, pos, Quaternion.identity);
        if (vfx == null)
        {
            return;
        }

        if (burstScale > 0f && !Mathf.Approximately(burstScale, 1f))
        {
            vfx.transform.localScale *= burstScale;
        }

        if (!Mathf.Approximately(scaleMultiplier, 1f) && scaleMultiplier > 0f)
        {
            vfx.transform.localScale *= scaleMultiplier;
        }

        if (applyTint)
        {
            ParticleSystem[] systems = vfx.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                ParticleSystem.MainModule main = systems[i].main;
                Color c = main.startColor.color;
                main.startColor = new Color(
                    c.r * tintColor.r,
                    c.g * tintColor.g,
                    c.b * tintColor.b,
                    c.a * tintColor.a);
            }
        }

        Destroy(vfx, burstLifetimeSeconds);
    }

    void PlayCamera(Vector3 pos, bool rush = false)
    {
        bool finisher = _lastComboStage >= 2;

        float kick = finisher ? cameraKickDistanceFinisher : cameraKickDistance;
        if (rush)
            kick = Mathf.Max(kick, RushKillTuning.DeathKick);
        if (kick > 0f && cameraKickSeconds > 0f)
        {
            Vector3 from = _lastDamageSource != null ? _lastDamageSource.position : pos - Vector3.forward;
            Vector3 dir = pos - from;
            dir.y = 0f;
            if (rush && PlayerSpinChargeSkill.RushHitDirection.sqrMagnitude > 1e-6f)
                dir = PlayerSpinChargeSkill.RushHitDirection;
            if (dir.sqrMagnitude > 1e-6f)
            {
                GameplayCameraShake.Kick(dir.normalized, kick, cameraKickSeconds);
            }
        }

        float shakeAmp = cameraShakeAmplitude * (finisher ? 1.3f : 1f);
        if (rush)
            shakeAmp = Mathf.Max(shakeAmp, RushKillTuning.DeathShake);
        if (shakeAmp > 0f && cameraShakeSeconds > 0f)
        {
            GameplayCameraShake.Impulse(
                shakeAmp,
                cameraShakeSeconds,
                20f,
                cameraShakeRotationDegrees);
        }
    }

    void PlaySound(Vector3 pos)
    {
        if (deathClips == null || deathClips.Length == 0)
        {
            return;
        }

        AudioClip clip = deathClips[Random.Range(0, deathClips.Length)];
        if (clip == null)
        {
            return;
        }

        CombatOneShotAudio.PlayAtPoint(clip, pos, deathVolume, pitchMin, pitchMax);
    }
}
