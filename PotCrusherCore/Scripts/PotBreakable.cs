using UnityEngine;

namespace PotCrusherCore
{
    /// <summary>
    /// Breakable pot. Call ApplyDamage from your weapon / click / trigger code.
    /// Spawns broken shard root with Rigidbodies, then notifies CoinRewardService.
    /// </summary>
    public class PotBreakable : MonoBehaviour
    {
        [Header("Break")]
        public GameObject brokenPrefab;
        public AudioSource audioSource;
        public AudioClip hitClip;
        public AudioClip breakClip;
        public float hitVolume = 0.55f;
        public float hitPitchMin = 0.82f;
        public float hitPitchMax = 1.08f;
        public PotGameBalance balance;
        public CoinRewardService rewardService;
        [Tooltip("アイテムドロップ表。未設定なら同じ GameObject から探す")]
        public PotLootDropper lootDropper;

        [Header("Shard feel (fallback)")]
        public float shardDirectionForce = 12f;
        public float shardRadialForce = 4f;
        public float shardUpForce = 3f;
        public float shardTorque = 8f;
        [Min(0.1f)] public float debrisLifetime = 8f;

        [Header("HP")]
        [Tooltip("耐久値。countHitsInsteadOfDamage が ON なら『壊れるまでの被弾回数』。")]
        public int maxHp = 3;
        [Tooltip("ON: ダメージ量を無視して1ヒット＝耐久1消費。攻撃力やコンボ倍率に左右されず"
            + "『耐久値＝殴る回数』になる。OFF: 従来どおりダメージ量を差し引く。")]
        public bool countHitsInsteadOfDamage = true;
        public bool rewardIsRare;
        public int debugCoinCount;

        [Header("Hit feel")]
        public float finisherSoundVolumeMultiplier = 1.45f;
        public float finisherImpactStrength = 1.75f;
        public float shakeDuration = 0.25f;
        public float shakePosIntensity = 0.045f;
        public float shakeRotIntensity = 5f;

        [Header("Damage visual")]
        public Color damagedTintColor = new Color(0.38f, 0.24f, 0.2f, 1f);
        public Color damagedEmissionColor = new Color(0.85f, 0.32f, 0.1f, 1f);
        [Range(0f, 1f)] public float maxDamageVisualBlend = 0.55f;

        private float hp;
        private bool isBroken;
        private Vector3 pendingImpactPoint;
        private Vector3 pendingImpactDirection;
        private float pendingImpactStrength;
        private MeshRenderer[] meshRenderers;
        private Color[] baseColors;
        private bool shakeActive;
        private float shakeStartTime;
        private Vector3 shakeBasePosition;
        private Quaternion shakeBaseRotation;
        private Vector3 shakeImpactDirection;
        private float activeShakeDuration;
        private float activeShakePosIntensity;
        private float activeShakeRotIntensity;

        private void Start()
        {
            if (maxHp < 1) maxHp = 1;
            if (balance != null)
                maxHp = rewardIsRare ? Mathf.Max(1, balance.potHpRare) : Mathf.Max(1, balance.potHpNormal);
            hp = maxHp;
            CacheRenderers();
        }

        private void Update()
        {
            TickHitShake();
        }

        public void ApplyDamage(float amount, Vector3 impactPoint)
        {
            ApplyDamage(amount, impactPoint, Vector3.zero, 1f);
        }

        public void ApplyDamage(float amount, Vector3 impactPoint, Vector3 impactDirection, float impactStrength)
        {
            if (amount < 0.001f) amount = 0.001f;
            if (isBroken) return;

            // 壺の耐久は「殴る回数」。プレイヤーの攻撃力が低い、あるいはコンボ1発目の
            // 倍率（PlayerCombatDamageVariance.firstHitPercent）でダメージが 1 未満になると、
            // ダメージ量で引く方式では耐久1でも割れない。ヒット数で数えてそれを防ぐ。
            hp -= countHitsInsteadOfDamage ? 1f : amount;
            if (hp < 0f) hp = 0f;

            pendingImpactPoint = impactPoint;
            pendingImpactDirection = NormalizeImpactDirection(impactDirection, impactPoint);
            pendingImpactStrength = Mathf.Clamp(impactStrength, 0.5f, 2f);

            UpdateDamageVisual();

            if (hp <= 0f)
            {
                if (pendingImpactStrength < finisherImpactStrength)
                    pendingImpactStrength = finisherImpactStrength;
                PlayHitSound(true);
                BreakNow();
                return;
            }

            PlayHitShake(pendingImpactDirection, 1f);
            PlayHitSound(false);
        }

        private void BreakNow()
        {
            if (isBroken) return;
            isBroken = true;
            StopHitShake();

            Vector3 breakDir = pendingImpactDirection;
            Vector3 spawnPosition = transform.position;
            Quaternion spawnRotation = transform.rotation;

            if (brokenPrefab != null)
            {
                GameObject debris = Instantiate(brokenPrefab, spawnPosition, spawnRotation);
                PlayBreakSoundOn(debris);
                IgnoreCollisionWithPlayer(debris);
                ApplyDirectionalShardForces(debris, pendingImpactPoint, breakDir, pendingImpactStrength);
                Destroy(debris, Mathf.Max(0.1f, debrisLifetime));
            }
            else
            {
                PlayBreakSoundOn(gameObject);
            }

            NotifyReward(spawnPosition);
            NotifyLootDrop();
            NotifyDimglyph();

            foreach (Collider col in GetComponentsInChildren<Collider>(true))
            {
                if (col != null) col.enabled = false;
            }

            Invoke(nameof(HideIntactMesh), 0.05f);
            Invoke(nameof(DestroySelf), 1.2f);
        }

        private void NotifyReward(Vector3 breakPosition)
        {
            CoinRewardService reward = rewardService;
            if (reward == null)
                reward = FindObjectOfType<CoinRewardService>();
            if (reward == null)
            {
                Debug.LogWarning("[PotBreakable] CoinRewardService missing — coins will not spawn.");
                return;
            }

            reward.pendingBreakPosition = breakPosition;
            reward.pendingImpactPoint = pendingImpactPoint;
            reward.pendingIsRare = rewardIsRare;
            reward.pendingImpactDirection = pendingImpactDirection;
            reward.pendingImpactStrength = pendingImpactStrength;
            reward.pendingCoinCountOverride = debugCoinCount > 0 ? debugCoinCount : 0;
            reward.OnHostPotBroken();
        }

        /// <summary>
        /// コインとは別に、アイテムのドロップ表を吐き出す。
        /// 表はプレハブごと（普通壺／レア壺）に PotLootDropper が持つ。
        /// </summary>
        /// <summary>
        /// レア壺ならディムグリフを 1 枚渡す。色＝種類なので背中に出た時点で何を引いたか分かる。
        /// </summary>
        private void NotifyDimglyph()
        {
            PotDimglyphSource source = GetComponent<PotDimglyphSource>();
            if (source == null)
                return;

            source.OnPotBroken();
        }

        private void NotifyLootDrop()
        {
            // レア壺からは素材も出る（2026-11-17）
            if (rewardIsRare)
                SanctumPartDropRules.OnRarePotBroken(transform);

            PotLootDropper dropper = lootDropper != null ? lootDropper : GetComponent<PotLootDropper>();
            if (dropper == null)
                return;

            dropper.SpawnDrops();
        }

        /// <summary>
        /// 破片がプレイヤーを押したり足元に引っかかったりしないよう、
        /// プレイヤー配下の全コライダーとの衝突を除外する。
        /// </summary>
        private static void IgnoreCollisionWithPlayer(GameObject debrisRoot)
        {
            if (debrisRoot == null) return;

            GameObject player = GameObject.FindGameObjectWithTag("Player");
            if (player == null) return;

            Collider[] playerColliders = player.GetComponentsInChildren<Collider>(true);
            if (playerColliders.Length == 0) return;

            foreach (Collider debrisCollider in debrisRoot.GetComponentsInChildren<Collider>(true))
            {
                if (debrisCollider == null || debrisCollider.isTrigger) continue;
                foreach (Collider playerCollider in playerColliders)
                {
                    if (playerCollider == null || playerCollider.isTrigger) continue;
                    Physics.IgnoreCollision(debrisCollider, playerCollider, true);
                }
            }
        }

        private Vector3 NormalizeImpactDirection(Vector3 impactDirection, Vector3 impactPoint)
        {
            if (impactDirection.sqrMagnitude > 0.0001f)
                return impactDirection.normalized;

            Vector3 flat = impactPoint - transform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.0001f)
                return flat.normalized;

            return transform.forward.sqrMagnitude > 0.0001f ? transform.forward : Vector3.forward;
        }

        private void CacheRenderers()
        {
            meshRenderers = GetComponentsInChildren<MeshRenderer>(true);
            if (meshRenderers == null) return;
            baseColors = new Color[meshRenderers.Length];
            for (int i = 0; i < meshRenderers.Length; i++)
            {
                if (meshRenderers[i] != null && meshRenderers[i].sharedMaterial != null)
                    baseColors[i] = meshRenderers[i].sharedMaterial.color;
                else
                    baseColors[i] = Color.white;
            }
        }

        private void UpdateDamageVisual()
        {
            if (meshRenderers == null || baseColors == null) return;
            float ratio = Mathf.Clamp01(hp / Mathf.Max(1, maxHp));
            float damageBlend = (1f - ratio) * maxDamageVisualBlend;

            for (int i = 0; i < meshRenderers.Length; i++)
            {
                MeshRenderer renderer = meshRenderers[i];
                if (renderer == null) continue;
                Material mat = renderer.material;
                mat.color = Color.Lerp(baseColors[i], damagedTintColor, damageBlend);
                if (damageBlend > 0.04f)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", damagedEmissionColor * (damageBlend * 1.35f));
                }
                else
                {
                    mat.DisableKeyword("_EMISSION");
                }
            }
        }

        private void PlayHitShake(Vector3 impactDirection, float intensityMultiplier)
        {
            if (isBroken) return;
            intensityMultiplier = Mathf.Max(0.5f, intensityMultiplier);
            shakeImpactDirection = impactDirection;
            shakeImpactDirection.y = 0f;
            if (shakeImpactDirection.sqrMagnitude < 0.0001f)
                shakeImpactDirection = transform.forward.sqrMagnitude > 0.0001f ? transform.forward : Vector3.forward;
            shakeImpactDirection.Normalize();

            if (!shakeActive)
            {
                shakeBasePosition = transform.position;
                shakeBaseRotation = transform.rotation;
            }

            activeShakeDuration = shakeDuration;
            activeShakePosIntensity = shakePosIntensity * intensityMultiplier;
            activeShakeRotIntensity = shakeRotIntensity * intensityMultiplier;
            shakeActive = true;
            shakeStartTime = Time.time;
        }

        private void TickHitShake()
        {
            if (!shakeActive) return;
            float duration = Mathf.Max(0.05f, activeShakeDuration);
            float elapsed = Time.time - shakeStartTime;
            if (elapsed >= duration)
            {
                transform.position = shakeBasePosition;
                transform.rotation = shakeBaseRotation;
                shakeActive = false;
                return;
            }

            float damper = 1f - (elapsed / duration);
            float phase = elapsed * 38f;
            Vector3 lateral = Vector3.Cross(Vector3.up, shakeImpactDirection);
            if (lateral.sqrMagnitude < 0.0001f) lateral = Vector3.right;
            lateral.Normalize();
            float wobble = Mathf.Sin(phase) * activeShakePosIntensity * damper;
            float twist = Mathf.Sin(phase * 1.3f) * activeShakeRotIntensity * damper;
            transform.position = shakeBasePosition + lateral * wobble;
            transform.rotation = shakeBaseRotation * Quaternion.Euler(0f, twist, 0f);
        }

        private void StopHitShake()
        {
            if (!shakeActive) return;
            transform.position = shakeBasePosition;
            transform.rotation = shakeBaseRotation;
            shakeActive = false;
        }

        private void PlayHitSound(bool finisher)
        {
            AudioClip clip = ResolveHitClip();
            if (clip == null) return;

            float vol = hitVolume < 0.01f ? 0.85f : hitVolume;
            float pitch = hitPitchMin + Random.Range(0f, Mathf.Max(0f, hitPitchMax - hitPitchMin));
            if (finisher)
            {
                vol *= Mathf.Max(1f, finisherSoundVolumeMultiplier);
                pitch = hitPitchMax;
            }

            AudioSource source = audioSource != null ? audioSource : GetComponent<AudioSource>();
            if (source != null)
            {
                GameAudioRouter.RouteAsSfxIfUnset(source);
                source.pitch = pitch;
                source.PlayOneShot(clip, vol);
                return;
            }

            GameSfx.PlayAtPoint(clip, transform.position, vol, pitch);
        }

        private AudioClip ResolveHitClip()
        {
            if (balance != null && balance.potHitClip != null)
                return balance.potHitClip;
            return hitClip;
        }

        private void PlayBreakSoundOn(GameObject host)
        {
            AudioClip clip = breakClip;
            if (clip == null && audioSource != null)
                clip = audioSource.clip;
            if (clip == null) return;

            AudioSource src = host != null ? host.GetComponent<AudioSource>() : null;
            if (src != null)
            {
                GameAudioRouter.RouteAsSfxIfUnset(src);
                src.clip = clip;
                src.Play();
                return;
            }

            GameSfx.PlayAtPoint(clip, transform.position, 1f);
        }

        private void ApplyDirectionalShardForces(GameObject debrisRoot, Vector3 impactPoint, Vector3 impactDirection, float impactStrength)
        {
            if (debrisRoot == null) return;

            float dirForce = shardDirectionForce;
            float radialForce = shardRadialForce;
            float upForce = shardUpForce;
            float torqueMag = shardTorque;
            if (balance != null)
            {
                dirForce = balance.shardDirectionForce;
                radialForce = balance.shardRadialForce;
                upForce = balance.shardUpForce;
                torqueMag = balance.shardTorque;
            }

            foreach (Rigidbody rb in debrisRoot.GetComponentsInChildren<Rigidbody>())
            {
                if (rb == null) continue;
                Vector3 shardPos = rb.worldCenterOfMass;
                Vector3 offset = shardPos - impactPoint;
                if (offset.sqrMagnitude < 0.0001f)
                    offset = Vector3.up * 0.05f;

                Vector3 offsetDir = offset.normalized;
                float hitSide = Mathf.Max(0f, Vector3.Dot(offsetDir, impactDirection));
                float sideBoost = 0.6f + 0.4f * hitSide;
                Vector3 force =
                    impactDirection * (dirForce * sideBoost)
                    + offsetDir * radialForce
                    + Vector3.up * upForce;
                force *= impactStrength;
                rb.AddForce(force, ForceMode.VelocityChange);

                Vector3 torqueAxis = Vector3.Cross(impactDirection, offset);
                if (torqueAxis.sqrMagnitude > 0.0001f)
                    rb.AddTorque(torqueAxis.normalized * (torqueMag * impactStrength), ForceMode.VelocityChange);
            }
        }

        private void HideIntactMesh()
        {
            foreach (MeshRenderer renderer in GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer != null)
                    renderer.enabled = false;
            }
        }

        private void DestroySelf()
        {
            Destroy(gameObject);
        }
    }
}
