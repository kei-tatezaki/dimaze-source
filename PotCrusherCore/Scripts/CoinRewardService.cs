using UnityEngine;

namespace PotCrusherCore
{
    /// <summary>
    /// Spawns coins from a broken pot and drives spill / slide / magnet handoff.
    /// </summary>
    public class CoinRewardService : MonoBehaviour
    {
        [Header("Set by pot")]
        public Vector3 pendingBreakPosition;
        public bool pendingIsRare;
        public Vector3 pendingImpactPoint;
        public Vector3 pendingImpactDirection;
        public float pendingImpactStrength;
        public int pendingCoinCountOverride;

        [Header("Refs")]
        public PotGameBalance balance;
        public CoinMagnet magnet;
        public GameObject coinPrefab;

        [Header("Spill")]
        public float gravity = 8f;
        public float groundSnap = 0.04f;
        public float groundSlideDrag = 5.5f;
        public float coinHorizForce = 5f;
        public float coinUpForce = 1.5f;
        public float coinBurstSpread = 0.35f;
        public float coinInteriorRadius = 0.11f;
        public float coinInteriorHeightMin = 0.06f;
        public float coinInteriorHeightMax = 0.28f;
        public float coinCollisionRadius = 0.07f;
        [Range(0f, 1f)] public float wallBounce = 0.45f;
        public float magnetDelay = 3f;
        [Tooltip("割れてからこの秒数は吸い込まない（飛び散る絵を見せる）。")]
        public float minFlightBeforeMagnet = 0.18f;
        [Tooltip("プレイヤーからこの水平距離に入ったコインは、止まるのを待たずに吸い込みへ移す。")]
        public float nearPlayerHandoffRadius = 1.4f;
        public int coinTrailMaxCount = 8;
        public float coinTrailTime = 0.65f;
        public float coinTrailWidth = 0.08f;
        public float coinTrailVertexSpacing = 0.055f;

        [Header("Spawn FX")]
        public bool enableSpawnPop = true;
        public float spawnPopDuration = 0.06f;
        public float spawnPopStartScale = 0.3f;
        public float spawnPopOvershoot = 1.15f;
        public float emissionFlashDuration = 0.12f;
        public Color emissionFlashColor = new Color(2.2f, 1.8f, 0.5f, 1f);
        public float coinVisualScale = 1.2f;

        private const int MaxFlight = 64;
        private const float WallProbeSkin = 0.01f;
        private readonly RaycastHit[] wallProbeBuffer = new RaycastHit[8];
        private int burstCounter;
        private int spawnCount;
        private float activeMagnetDelay;
        private float activeCoinHoriz;
        private float activeCoinUp;
        private float activeBurstSpread;
        private float activeInteriorRadius;
        private float activeInteriorHeightMin;
        private float activeInteriorHeightMax;
        private Vector3 activeImpactDirection;
        private Vector3 activeImpactPoint;
        private float activeImpactStrength;
        private float activeGroundSlideDrag;

        private Transform[] flightTransforms;
        private CoinPickup[] flightPickups;
        private float[] velX;
        private float[] velY;
        private float[] velZ;
        private float[] rotVelX;
        private float[] rotVelY;
        private float[] rotVelZ;
        private float[] spawnTimes;
        private float[] magnetAtTimes;
        private float[] slideDrags;
        private bool[] isFlying;
        private bool[] isSliding;
        private bool[] isLanded;
        private int flightCount;

        private void Start() => EnsureFlightArrays();

        private void EnsureFlightArrays()
        {
            if (flightTransforms != null && flightTransforms.Length == MaxFlight) return;
            flightTransforms = new Transform[MaxFlight];
            flightPickups = new CoinPickup[MaxFlight];
            velX = new float[MaxFlight];
            velY = new float[MaxFlight];
            velZ = new float[MaxFlight];
            rotVelX = new float[MaxFlight];
            rotVelY = new float[MaxFlight];
            rotVelZ = new float[MaxFlight];
            spawnTimes = new float[MaxFlight];
            magnetAtTimes = new float[MaxFlight];
            slideDrags = new float[MaxFlight];
            isFlying = new bool[MaxFlight];
            isSliding = new bool[MaxFlight];
            isLanded = new bool[MaxFlight];
        }

        private void Update()
        {
            if (flightCount <= 0) return;

            float dt = Time.deltaTime;
            if (dt > 0.05f) dt = 0.05f;
            float now = Time.time;

            for (int i = flightCount - 1; i >= 0; i--)
            {
                Transform t = flightTransforms[i];
                CoinPickup pickup = flightPickups[i];
                if (t == null || pickup == null || pickup.IsCollected())
                {
                    RemoveFlight(i);
                    continue;
                }

                if (pickup.IsMagnetizing())
                {
                    RemoveFlight(i);
                    continue;
                }

                if (ShouldHandToMagnet(i, t, now))
                {
                    pickup.magnet = magnet;
                    if (pickup.StartMagnet(new Vector3(velX[i], velY[i], velZ[i])))
                    {
                        RemoveFlight(i);
                        continue;
                    }
                }

                if (isFlying[i])
                {
                    velY[i] -= gravity * dt;
                    Vector3 p = t.position;
                    Vector3 delta = new Vector3(velX[i] * dt, velY[i] * dt, velZ[i] * dt);

                    if (delta.y < 0f && TrySweepLand(i, p, -delta.y))
                    {
                        isFlying[i] = false;
                        isSliding[i] = true;
                        velY[i] = 0f;
                        velX[i] *= 0.65f;
                        velZ[i] *= 0.65f;
                        continue;
                    }

                    p = MoveHorizontalWithWalls(i, p, new Vector3(delta.x, 0f, delta.z));
                    p.y += delta.y;
                    t.position = p;
                    t.Rotate(rotVelX[i] * dt, rotVelY[i] * dt, rotVelZ[i] * dt, Space.World);
                }
                else if (isSliding[i])
                {
                    Vector3 p = MoveHorizontalWithWalls(i, t.position, new Vector3(velX[i] * dt, 0f, velZ[i] * dt));
                    t.position = p;

                    float drag = 1f - slideDrags[i] * dt;
                    if (drag < 0.05f) drag = 0.05f;
                    velX[i] *= drag;
                    velZ[i] *= drag;
                    t.Rotate(rotVelX[i] * dt * 0.35f, rotVelY[i] * dt * 0.35f, rotVelZ[i] * dt * 0.35f, Space.World);

                    if (velX[i] * velX[i] + velZ[i] * velZ[i] < 0.025f)
                    {
                        isSliding[i] = false;
                        isLanded[i] = true;
                        velX[i] = 0f;
                        velZ[i] = 0f;
                        pickup.NotifyLanded();
                    }
                }
                else if (isLanded[i])
                {
                    pickup.NotifyLanded();
                }
            }
        }

        /// <summary>
        /// 吸い込みへ移すか。以前は magnetDelay まで待つだけだったので、
        /// 足元まで滑ってきたコインが止まったまましばらく残っていた。
        /// 今は「止まった」「プレイヤーの近くに来た」のどちらかで、待たずに勢いごと渡す。
        /// </summary>
        private bool ShouldHandToMagnet(int i, Transform coin, float now)
        {
            if (now >= magnetAtTimes[i]) return true;
            if (now - spawnTimes[i] < minFlightBeforeMagnet) return false;

            // 止まったコインは待たせない。
            if (isLanded[i]) return true;

            if (magnet == null) return false;
            Transform player = magnet.ResolvePickupTarget();
            if (player == null) return false;

            Vector3 d = coin.position - player.position;
            d.y = 0f;
            return d.sqrMagnitude <= nearPlayerHandoffRadius * nearPlayerHandoffRadius;
        }

        private bool TrySweepLand(int i, Vector3 pos, float fallDist)
        {
            Transform t = flightTransforms[i];
            if (t == null || fallDist < 0.001f) return false;

            Vector3 origin = pos + Vector3.up * 0.02f;
            float remain = fallDist + groundSnap + 0.05f;

            for (int step = 0; step < 4; step++)
            {
                if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, remain, ~0, QueryTriggerInteraction.Ignore))
                    return false;

                bool dynamic = hit.rigidbody != null && !hit.rigidbody.isKinematic;
                bool badNormal = hit.normal.y < 0.55f;
                if (dynamic || badNormal || IsGameplayObject(hit.collider.gameObject))
                {
                    origin = hit.point + Vector3.down * 0.02f;
                    remain -= hit.distance + 0.02f;
                    if (remain <= 0.01f) return false;
                    continue;
                }

                if (hit.distance > fallDist + groundSnap + 0.02f)
                    return false;

                Vector3 p = t.position;
                p.x = pos.x;
                p.z = pos.z;
                p.y = hit.point.y + groundSnap;
                t.position = p;
                return true;
            }

            return false;
        }

        private bool IsGameplayObject(GameObject go)
        {
            if (go == null) return true;
            if (go.GetComponentInParent<PotBreakable>() != null) return true;
            if (go.GetComponentInParent<CoinPickup>() != null) return true;
            if (go.GetComponentInParent<CharacterController>() != null) return true;
            if (go.GetComponentInParent<Health>() != null) return true;
            return false;
        }

        /// <summary>
        /// 水平移動を球スイープで判定し、壁を貫通しないよう接触面の手前で止めて速度を反射させる。
        /// 床・天井は着地処理の担当なので除外する。
        /// </summary>
        private Vector3 MoveHorizontalWithWalls(int index, Vector3 position, Vector3 horizontalDelta)
        {
            float distance = horizontalDelta.magnitude;
            if (distance < 0.0001f)
                return position;

            float radius = Mathf.Max(0.01f, coinCollisionRadius);
            Vector3 direction = horizontalDelta / distance;
            Vector3 origin = position + Vector3.up * (radius + 0.03f);

            if (!TryFindWallHit(origin, radius, direction, distance + WallProbeSkin, out RaycastHit hit))
                return position + horizontalDelta;

            Vector3 normal = hit.normal;
            normal.y = 0f;
            if (hit.distance <= WallProbeSkin || normal.sqrMagnitude < 0.0001f)
            {
                velX[index] = 0f;
                velZ[index] = 0f;
                return position;
            }

            Vector3 bounced = Vector3.Reflect(new Vector3(velX[index], 0f, velZ[index]), normal.normalized) * wallBounce;
            velX[index] = bounced.x;
            velZ[index] = bounced.z;
            return position + direction * (hit.distance - WallProbeSkin);
        }

        /// <summary>スイープ結果から、壁とみなせる最も近い静的コライダーを返す。</summary>
        private bool TryFindWallHit(Vector3 origin, float radius, Vector3 direction, float distance, out RaycastHit result)
        {
            result = default;

            int count = Physics.SphereCastNonAlloc(
                origin, radius, direction, wallProbeBuffer, distance, ~0, QueryTriggerInteraction.Ignore);

            float nearest = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = wallProbeBuffer[i];
                if (hit.collider == null) continue;
                if (Mathf.Abs(hit.normal.y) > 0.5f) continue;
                if (hit.rigidbody != null && !hit.rigidbody.isKinematic) continue;
                if (IsGameplayObject(hit.collider.gameObject)) continue;
                if (hit.distance >= nearest) continue;

                nearest = hit.distance;
                result = hit;
                found = true;
            }

            return found;
        }

        public void OnHostPotBroken()
        {
            if (coinPrefab == null)
            {
                Debug.LogWarning("[CoinRewardService] coinPrefab is null");
                return;
            }

            EnsureFlightArrays();
            CacheBreakTuning();

            burstCounter++;
            activeImpactPoint = pendingImpactPoint;
            if (activeImpactPoint.sqrMagnitude < 0.0001f)
                activeImpactPoint = pendingBreakPosition + Vector3.up * 0.2f;

            activeImpactDirection = pendingImpactDirection;
            if (activeImpactDirection.sqrMagnitude < 0.0001f)
                activeImpactDirection = Vector3.forward;
            else
                activeImpactDirection = activeImpactDirection.normalized;

            activeImpactStrength = Mathf.Clamp(pendingImpactStrength, 0.5f, 2f);

            if (pendingCoinCountOverride > 0)
            {
                spawnCount = Mathf.Min(pendingCoinCountOverride, MaxFlight - flightCount);
            }
            else
            {
                int min = balance != null ? balance.coinNormalMin : 3;
                int max = balance != null ? balance.coinNormalMax : 5;
                if (pendingIsRare)
                {
                    min = balance != null ? balance.coinRareMin : 15;
                    max = balance != null ? balance.coinRareMax : 30;
                }

                min = Mathf.Clamp(min, 1, MaxFlight);
                max = Mathf.Clamp(max, min, MaxFlight);
                spawnCount = Mathf.Min(Random.Range(min, max + 1), MaxFlight - flightCount);
            }

            for (int i = 0; i < spawnCount; i++)
                SpawnOne(i);
        }

        private void CacheBreakTuning()
        {
            activeMagnetDelay = magnetDelay;
            activeCoinHoriz = coinHorizForce;
            activeCoinUp = coinUpForce;
            activeBurstSpread = coinBurstSpread;
            activeInteriorRadius = coinInteriorRadius;
            activeInteriorHeightMin = coinInteriorHeightMin;
            activeInteriorHeightMax = coinInteriorHeightMax;
            activeGroundSlideDrag = groundSlideDrag;

            if (balance != null)
            {
                if (balance.magnetDelay > 0.01f)
                    activeMagnetDelay = balance.magnetDelay;
                activeCoinHoriz = balance.coinHorizForce;
                activeCoinUp = balance.coinUpForce;
                activeInteriorRadius = balance.coinInteriorRadius;
                activeInteriorHeightMin = balance.coinInteriorHeightMin;
                activeInteriorHeightMax = balance.coinInteriorHeightMax;
            }

            if (activeBurstSpread < 0.05f) activeBurstSpread = 0.35f;
        }

        private float Hash01(int seed)
        {
            float x = Mathf.Sin(seed * 12.9898f + burstCounter * 78.233f) * 43758.5453f;
            return x - Mathf.Floor(x);
        }

        private Vector3 FlatDir(Vector3 v)
        {
            v.y = 0f;
            if (v.sqrMagnitude < 0.0001f) return Vector3.forward;
            return v.normalized;
        }

        private Vector3 RotateFlat(Vector3 dir, float radians)
        {
            float cos = Mathf.Cos(radians);
            float sin = Mathf.Sin(radians);
            return new Vector3(dir.x * cos - dir.z * sin, 0f, dir.x * sin + dir.z * cos);
        }

        private void SpawnOne(int index)
        {
            if (flightCount >= MaxFlight) return;

            int seedBase = index * 17 + burstCounter * 131;
            Vector3 impactDir = FlatDir(activeImpactDirection);
            Vector3 impactRight = Vector3.Cross(Vector3.up, impactDir);
            impactRight = impactRight.sqrMagnitude < 0.0001f ? Vector3.right : impactRight.normalized;

            Vector3 potCenter = pendingBreakPosition + Vector3.up * 0.12f;
            float alongHit = Hash01(seedBase + 1) * activeInteriorRadius * 0.85f;
            float alongSide = (Hash01(seedBase + 2) - 0.5f) * activeInteriorRadius * 0.9f;
            float heightT = Hash01(seedBase + 3);
            Vector3 pos = potCenter + impactDir * alongHit + impactRight * alongSide;
            pos.y = pendingBreakPosition.y + activeInteriorHeightMin
                + (activeInteriorHeightMax - activeInteriorHeightMin) * heightT;

            Vector3 fromCenter = pos - potCenter;
            fromCenter.y = 0f;
            float hitSide = fromCenter.sqrMagnitude > 0.0001f
                ? Mathf.Max(0f, Vector3.Dot(fromCenter.normalized, impactDir))
                : 0.5f;

            float coneT = (Hash01(seedBase + 8) - 0.5f) * 2f * 0.75f;
            Vector3 spillDir = RotateFlat(impactDir, coneT);
            if (spillDir.sqrMagnitude < 0.0001f) spillDir = impactDir;

            float speedT = 0.75f + Hash01(seedBase + 4) * 0.55f;
            float sideBoost = 0.55f + 0.45f * hitSide;
            float horiz = activeCoinHoriz * sideBoost * speedT * activeImpactStrength;
            float vy = activeCoinUp * (0.35f + Hash01(seedBase + 5) * 0.65f) * (0.55f + 0.45f * hitSide);
            vy = (vy + activeCoinUp * 0.2f * hitSide) * activeImpactStrength;
            if (horiz < 2.8f) horiz = 2.8f + Hash01(seedBase + 11) * 2.2f;
            if (vy < 0.55f) vy = 0.55f + Hash01(seedBase + 12) * 1.1f;

            float kick = activeBurstSpread * (Hash01(seedBase + 10) - 0.5f);
            float sideKick = activeBurstSpread * (Hash01(seedBase + 13) - 0.5f);

            GameObject coin = Instantiate(coinPrefab);
            if (coin == null) return;

            coin.transform.position = pos;
            coin.transform.rotation = Quaternion.Euler(
                90f + (Hash01(seedBase + 14) - 0.5f) * 40f,
                Hash01(seedBase + 13) * 360f,
                (Hash01(seedBase + 15) - 0.5f) * 50f);
            ApplyCoinVisualScale(coin.transform);

            foreach (Collider col in coin.GetComponentsInChildren<Collider>(true))
            {
                if (col == null) continue;
                col.isTrigger = true;
                col.enabled = true;
            }

            foreach (Rigidbody body in coin.GetComponentsInChildren<Rigidbody>(true))
            {
                if (body == null) continue;
                body.detectCollisions = false;
                body.useGravity = false;
                body.isKinematic = true;
                Destroy(body);
            }

            CoinPickup pickup = coin.GetComponent<CoinPickup>();
            if (pickup == null)
                pickup = coin.GetComponentInChildren<CoinPickup>();
            if (pickup == null)
            {
                Destroy(coin);
                return;
            }

            pickup.magnet = magnet;
            pickup.value = balance != null ? Mathf.Max(1, balance.goldPerCoin) : 1;
            pickup.DisableTrail();
            if (coinTrailMaxCount > 0 && index < coinTrailMaxCount)
                pickup.BeginFlightTrail(coinTrailTime, coinTrailWidth, coinTrailVertexSpacing);
            if (enableSpawnPop)
                pickup.PlaySpawnPop(spawnPopDuration, spawnPopStartScale, spawnPopOvershoot,
                    emissionFlashDuration, emissionFlashColor);

            int slot = flightCount;
            flightTransforms[slot] = coin.transform;
            flightPickups[slot] = pickup;
            velX[slot] = spillDir.x * horiz + kick;
            velY[slot] = vy;
            velZ[slot] = spillDir.z * horiz + sideKick;
            rotVelX[slot] = 180f + Hash01(seedBase + 16) * 320f;
            rotVelY[slot] = 120f + Hash01(seedBase + 17) * 280f;
            rotVelZ[slot] = 240f + Hash01(seedBase + 18) * 420f;
            spawnTimes[slot] = Time.time;
            magnetAtTimes[slot] = Time.time + activeMagnetDelay;
            slideDrags[slot] = activeGroundSlideDrag;
            isFlying[slot] = true;
            isSliding[slot] = false;
            isLanded[slot] = false;
            flightCount++;
        }

        private void ApplyCoinVisualScale(Transform coinRoot)
        {
            if (coinRoot == null) return;
            float scale = coinVisualScale < 0.01f ? 2.4f : coinVisualScale;
            Transform visual = coinRoot.Find("coin_model");
            if (visual == null)
            {
                foreach (Transform child in coinRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (child != null && child.name == "coin_model")
                    {
                        visual = child;
                        break;
                    }
                }
            }
            if (visual != null)
                visual.localScale = visual.localScale * scale;
        }

        private void RemoveFlight(int index)
        {
            flightCount--;
            flightTransforms[index] = flightTransforms[flightCount];
            flightPickups[index] = flightPickups[flightCount];
            velX[index] = velX[flightCount];
            velY[index] = velY[flightCount];
            velZ[index] = velZ[flightCount];
            rotVelX[index] = rotVelX[flightCount];
            rotVelY[index] = rotVelY[flightCount];
            rotVelZ[index] = rotVelZ[flightCount];
            spawnTimes[index] = spawnTimes[flightCount];
            magnetAtTimes[index] = magnetAtTimes[flightCount];
            slideDrags[index] = slideDrags[flightCount];
            isFlying[index] = isFlying[flightCount];
            isSliding[index] = isSliding[flightCount];
            isLanded[index] = isLanded[flightCount];
            flightTransforms[flightCount] = null;
            flightPickups[flightCount] = null;
        }
    }
}
