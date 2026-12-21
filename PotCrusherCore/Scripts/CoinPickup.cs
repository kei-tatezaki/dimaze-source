using UnityEngine;

namespace PotCrusherCore
{
    /// <summary>
    /// Coin visual FX + collect after landing. Flight motion is owned by CoinRewardService.
    /// </summary>
    public class CoinPickup : MonoBehaviour
    {
        public CoinMagnet magnet;
        public int value = 1;
        public float pickupRadius = 0.85f;
        public MeshRenderer[] outlineRenderers;

        private TrailRenderer trail;
        private Transform visualTransform;
        private Vector3 visualBaseScale;
        private MeshRenderer emissionRenderer;
        private Material emissionMaterial;
        private bool visualCached;
        private bool popActive;
        private float popStartTime;
        private float popDuration;
        private float popStartScale;
        private float popOvershoot;
        private bool emissionActive;
        private bool baseEmissionCached;
        private Color baseEmissionColor;
        private bool baseEmissionEnabled;
        private float emissionStartTime;
        private float emissionDuration;
        private Color emissionFlashColor;
        private bool landed;
        private bool collected;
        private bool magnetizing;
        private bool outlineVisible;

        private void Start()
        {
            CacheTrail();
            DisableTrail();
            MakeTriggerOnly();
            ResolveOutlineRenderers();
            SetOutlineVisible(false);
        }

        public void PlaySpawnPop(float duration, float startScale, float overshoot, float flashDuration, Color flashColor)
        {
            CacheVisual();
            if (visualTransform == null) return;

            popDuration = duration < 0.02f ? 0.06f : duration;
            popStartScale = startScale < 0.05f ? 0.3f : startScale;
            popOvershoot = overshoot < 0.5f ? 1.15f : overshoot;
            popStartTime = Time.time;
            popActive = true;
            visualTransform.localScale = visualBaseScale * popStartScale;

            emissionDuration = flashDuration < 0.02f ? 0.12f : flashDuration;
            emissionFlashColor = flashColor;
            emissionStartTime = Time.time;
            emissionActive = true;
            ApplyEmissionFlash(0f);
        }

        public void BeginFlightTrail(float trailTime = 0.65f, float trailWidth = 0.08f, float vertexSpacing = 0.055f)
        {
            CacheTrail();
            if (trail == null) return;
            trail.enabled = true;
            trail.time = trailTime < 0.1f ? 0.65f : trailTime;
            trail.minVertexDistance = vertexSpacing < 0.01f ? 0.055f : vertexSpacing;
            trail.widthMultiplier = trailWidth < 0.01f ? 0.08f : trailWidth;
            trail.emitting = true;
            trail.Clear();
        }

        public void DisableTrail()
        {
            CacheTrail();
            if (trail == null) return;
            trail.emitting = false;
            trail.enabled = false;
            trail.Clear();
        }

        private void CacheTrail()
        {
            if (trail != null) return;
            trail = GetComponent<TrailRenderer>();
            if (trail == null)
                trail = GetComponentInChildren<TrailRenderer>();
        }

        private void Update()
        {
            TickSpawnFx();

            if (collected || magnetizing) return;
            if (landed)
                TryTouchCollect();
        }

        private void TickSpawnFx()
        {
            if (popActive)
            {
                float t = (Time.time - popStartTime) / popDuration;
                if (t >= 1f)
                {
                    if (visualTransform != null)
                        visualTransform.localScale = visualBaseScale;
                    popActive = false;
                }
                else if (visualTransform != null)
                {
                    float scaleMul;
                    if (t < 0.5f)
                    {
                        float u = t / 0.5f;
                        scaleMul = popStartScale + (popOvershoot - popStartScale) * u;
                    }
                    else
                    {
                        float u = (t - 0.5f) / 0.5f;
                        scaleMul = popOvershoot + (1f - popOvershoot) * u;
                    }
                    visualTransform.localScale = visualBaseScale * scaleMul;
                }
            }

            if (emissionActive)
            {
                float t = (Time.time - emissionStartTime) / emissionDuration;
                if (t >= 1f)
                {
                    ClearEmissionFlash();
                    emissionActive = false;
                }
                else
                {
                    ApplyEmissionFlash(t);
                }
            }
        }

        private void CacheVisual()
        {
            if (visualCached) return;
            visualCached = true;

            Transform[] children = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] != null && children[i].name == "coin_model")
                {
                    visualTransform = children[i];
                    break;
                }
            }

            if (visualTransform == null)
                visualTransform = transform;

            visualBaseScale = visualTransform.localScale;

            MeshRenderer[] renderers = visualTransform.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                emissionRenderer = renderers[i];
                break;
            }
        }

        private void ApplyEmissionFlash(float fadeT)
        {
            if (emissionRenderer == null) return;
            if (emissionMaterial == null)
                emissionMaterial = emissionRenderer.material;
            if (emissionMaterial == null) return;

            CacheBaseEmission();
            emissionMaterial.EnableKeyword("_EMISSION");
            // フラッシュは素材本来の発光に「上乗せ」する。差し替えると素の明るさが消える。
            emissionMaterial.SetColor("_EmissionColor", baseEmissionColor + emissionFlashColor * (1f - fadeT));
        }

        /// <summary>マテリアル本来の発光色を一度だけ覚えておく（フラッシュ後の復帰先）。</summary>
        private void CacheBaseEmission()
        {
            if (baseEmissionCached || emissionMaterial == null) return;
            baseEmissionCached = true;
            baseEmissionEnabled = emissionMaterial.IsKeywordEnabled("_EMISSION");
            baseEmissionColor = emissionMaterial.HasProperty("_EmissionColor") && baseEmissionEnabled
                ? emissionMaterial.GetColor("_EmissionColor")
                : Color.black;
        }

        private void ClearEmissionFlash()
        {
            if (emissionMaterial == null) return;
            CacheBaseEmission();
            emissionMaterial.SetColor("_EmissionColor", baseEmissionColor);
            if (baseEmissionEnabled)
                emissionMaterial.EnableKeyword("_EMISSION");
            else
                emissionMaterial.DisableKeyword("_EMISSION");
        }

        public void NotifyLanded()
        {
            if (collected || magnetizing) return;
            landed = true;
            SetOutlineVisible(true);
            if (trail != null)
                trail.emitting = false;
            MakeTriggerOnly();
        }

        public bool StartMagnet() => StartMagnet(Vector3.zero);

        /// <param name="initialVelocity">飛び散っていた速度。吸い込みがこの勢いを引き継ぐ。</param>
        public bool StartMagnet(Vector3 initialVelocity)
        {
            if (collected || magnetizing) return false;
            if (magnet == null || !magnet.RegisterCoin(transform, value, 0f, initialVelocity))
                return false;

            magnetizing = true;
            landed = true;
            SetOutlineVisible(true);
            if (trail != null)
                trail.emitting = false;
            MakeTriggerOnly();
            return true;
        }

        public bool IsCollected() => collected;
        public bool IsMagnetizing() => magnetizing;

        public void PrepareForMagnet()
        {
            MakeTriggerOnly();
        }

        private void MakeTriggerOnly()
        {
            Collider[] cols = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] == null) continue;
                cols[i].isTrigger = true;
                cols[i].enabled = true;
            }

            Rigidbody[] bodies = GetComponentsInChildren<Rigidbody>(true);
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i] == null) continue;
                bodies[i].detectCollisions = false;
                bodies[i].useGravity = false;
                bodies[i].isKinematic = true;
                bodies[i].linearVelocity = Vector3.zero;
                bodies[i].angularVelocity = Vector3.zero;
                Destroy(bodies[i]);
            }
        }

        /// <summary>
        /// 足元のコインを踏んだら拾う。
        ///
        /// <para>
        /// 以前は拾い先が見つからないと <c>Camera.main</c> にフォールバックしていた。
        /// 三人称なのでカメラはプレイヤーの数 m 後ろにあり、
        /// **足元にコインがあるのに何度も踏まないと拾えない**原因になっていた。
        /// カメラは使わない。プレイヤーが見つからないときは何もしない。
        /// </para>
        ///
        /// <para>
        /// 判定は球ではなく<b>縦に長い円柱</b>。コインは床（y≈0.05）、判定の基準はプレイヤーの
        /// 腰あたりなので、球だと真上から踏んだときに縦の差だけで外れることがあった。
        /// </para>
        /// </summary>
        private void TryTouchCollect()
        {
            Transform target = magnet != null ? magnet.ResolvePickupTarget() : ResolvePlayerFallback();
            if (target == null) return;

            Vector3 d = transform.position - target.position;
            float horizontalSq = d.x * d.x + d.z * d.z;
            if (horizontalSq <= pickupRadius * pickupRadius && Mathf.Abs(d.y) <= VerticalReach)
                CollectNow();
        }

        const float VerticalReach = 1.8f;

        static Transform ResolvePlayerFallback()
        {
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            return player != null ? player.transform : null;
        }

        private void OnTriggerEnter(Collider other) => TryCollectFrom(other);

        /// <summary>
        /// 立ち止まっているところへコインが落ちてきた場合、<c>OnTriggerEnter</c> は
        /// 既に重なっているので発火しない。滞在でも拾えるようにする。
        /// </summary>
        private void OnTriggerStay(Collider other) => TryCollectFrom(other);

        private void TryCollectFrom(Collider other)
        {
            if (collected || !landed || magnetizing) return;
            if (other == null) return;
            if (other.CompareTag("Player")
                || other.GetComponentInParent<CharacterController>() != null
                || other.transform.root.CompareTag("Player"))
                CollectNow();
        }

        public void CollectNow()
        {
            if (collected) return;

            if (magnet != null && !magnet.CollectCoinImmediate(transform, value))
                return;

            collected = true;
            SetOutlineVisible(false);

            if (trail != null)
            {
                trail.emitting = false;
                trail.Clear();
            }

            if (magnet == null)
                Destroy(gameObject);
        }

        private void ResolveOutlineRenderers()
        {
            if (HasValidOutlineRenderers())
                return;

            outlineRenderers = null;
            Transform outlineRoot = transform.Find("AimOutline");
            if (outlineRoot == null)
            {
                Transform visual = transform.Find("coin_model");
                if (visual != null)
                    outlineRoot = visual.Find("AimOutline");
            }

            if (outlineRoot == null)
                return;

            outlineRenderers = outlineRoot.GetComponentsInChildren<MeshRenderer>(true);
        }

        private bool HasValidOutlineRenderers()
        {
            if (outlineRenderers == null || outlineRenderers.Length == 0)
                return false;
            for (int i = 0; i < outlineRenderers.Length; i++)
            {
                if (outlineRenderers[i] != null)
                    return true;
            }
            return false;
        }

        private void SetOutlineVisible(bool on)
        {
            if (!HasValidOutlineRenderers())
                ResolveOutlineRenderers();
            if (!HasValidOutlineRenderers())
                return;
            if (on == outlineVisible)
                return;

            outlineVisible = on;
            for (int i = 0; i < outlineRenderers.Length; i++)
            {
                if (outlineRenderers[i] != null)
                    outlineRenderers[i].enabled = on;
            }
        }
    }
}
