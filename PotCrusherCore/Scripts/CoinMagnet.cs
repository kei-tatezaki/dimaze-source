using UnityEngine;

namespace PotCrusherCore
{
    /// <summary>
    /// 登録されたコインをプレイヤーへ吸引し、本編の所持金へ加算する。
    /// </summary>
    public class CoinMagnet : MonoBehaviour
    {
        public PotGameBalance balance;
        public CoinWallet wallet;
        public Transform pullTarget;

        [Tooltip("使わない。残しているのは旧プレハブの参照を壊さないため。"
                 + "刺さっていても GameSfx 経由の再生を優先する。")]
        public AudioSource collectAudio;

        public AudioClip collectClip;
        [Range(0f, 1f)] public float collectVolume = 0.55f;

        [Header("連続取得")]
        [Tooltip("続けて拾うほど音階が上がる。1枚ずつが気持ちよくなる（ItemPickupSfx と同じ流儀）。")]
        [Range(1f, 2f)] public float streakMaxPitch = 1.55f;

        [Tooltip("この段数で最高音に達する。")]
        [Min(1)] public int streakSteps = 12;

        [Tooltip("この時間だけ間が空いたら音階が最初に戻る。")]
        [Min(0.05f)] public float streakResetSeconds = 0.7f;

        private int streakCount;
        private float streakLastTime = -99f;

        [Header("吸い込み")]
        [Tooltip("吸い込み開始直後の最高速（m/s）。飛んでいた勢いはそのまま引き継ぎ、ここへ向けて曲げていく。")]
        [Min(0.5f)] public float pullStartSpeed = 7f;

        [Tooltip("吸い込み中に毎秒増える最高速（m/s²）。時間が経つほど速くなるので、走って逃げても必ず追いつく。")]
        [Min(0f)] public float pullSpeedGain = 28f;

        [Tooltip("向きを変える強さ（m/s²）。低いと大きく弧を描き、高いとすぐ一直線になる。時間とともに強まる。")]
        [Min(1f)] public float pullSteer = 34f;

        [Tooltip("吸い込み先の高さ（プレイヤーの足元から, m）。低いと足元に溜まって見える。")]
        public float pullTargetHeight = 0.85f;

        [Tooltip("吸い込み先からこの距離まで来たら取得する。")]
        [Min(0.05f)] public float collectDistance = 0.45f;

        [Tooltip("吸い込み開始からこの秒数が経ったら、届いていなくても取得する（取り残し防止の保険）。")]
        [Min(0.1f)] public float forceCollectSeconds = 1.2f;

        private const int MaxCoins = 64;
        private Transform[] activeCoins;
        private int[] coinValues;
        private float[] magnetEnableAt;
        private Vector3[] coinVelocities;
        private int activeCount;
        private float nextTargetResolveTime;
        private bool warnedMissingWallet;

        private void Start()
        {
            EnsureArrays();
            ResolvePullTarget();
        }

        private void EnsureArrays()
        {
            if (activeCoins == null || activeCoins.Length != MaxCoins)
                activeCoins = new Transform[MaxCoins];
            if (coinValues == null || coinValues.Length != MaxCoins)
                coinValues = new int[MaxCoins];
            if (magnetEnableAt == null || magnetEnableAt.Length != MaxCoins)
                magnetEnableAt = new float[MaxCoins];
            if (coinVelocities == null || coinVelocities.Length != MaxCoins)
                coinVelocities = new Vector3[MaxCoins];
        }

        private void Update()
        {
            // **早期 return より先に解決する。**
            // 以前は activeCount == 0 のときここで抜けていたので、
            // 「磁石が効き始めるまで pullTarget が null」→「その間 CoinPickup は
            // Camera.main を拾い先だと思い込む」という詰みが起きていた。
            // コインが 1 枚も登録されていない時間帯こそ、近接回収がプレイヤー座標を必要とする。
            ResolvePullTarget();

            if (activeCoins == null || activeCount <= 0) return;
            if (pullTarget == null) return;

            // 以前は「毎フレーム目標へ Lerp」だったので、飛んでいた勢いが吸い込みの瞬間に消え、
            // 足元でいったん止まってから吸われて見えた。今は速度を持たせて、
            // 勢いのまま弧を描いてプレイヤーへ曲がる。最高速も曲がる強さも時間とともに上がるので
            // 必ず追いつき、それでも届かなければ forceCollectSeconds で回収する。
            float dt = Time.deltaTime;
            float now = Time.time;
            Vector3 target = pullTarget.position + Vector3.up * pullTargetHeight;

            for (int i = activeCount - 1; i >= 0; i--)
            {
                Transform coin = activeCoins[i];
                if (coin == null)
                {
                    RemoveAt(i);
                    continue;
                }

                if (now < magnetEnableAt[i]) continue;

                float age = now - magnetEnableAt[i];
                Vector3 pos = coin.position;
                Vector3 toTarget = target - pos;
                float distance = toTarget.magnitude;
                bool reached = distance <= collectDistance || age >= forceCollectSeconds;

                if (!reached)
                {
                    float maxSpeed = pullStartSpeed + pullSpeedGain * age;
                    Vector3 desired = toTarget / Mathf.Max(0.0001f, distance) * maxSpeed;
                    float steer = pullSteer * (1f + age * 2.5f);
                    Vector3 velocity = Vector3.MoveTowards(coinVelocities[i], desired, steer * dt);
                    Vector3 step = velocity * dt;

                    // 1 フレームで目標を通り越すなら、届いたことにする（すり抜けて往復しない）。
                    if (step.sqrMagnitude >= distance * distance)
                    {
                        reached = true;
                    }
                    else
                    {
                        coin.position = pos + step;
                        coinVelocities[i] = velocity;
                    }
                }

                if (reached && CreditAndDestroy(coin.gameObject, coinValues[i]))
                    RemoveAt(i);
            }
        }

        /// <summary>
        /// 吸い先＝プレイヤー。階層移動でプレイヤーが作り直されると null になるので、
        /// 一度解決したあとも失われたら探し直す。
        /// </summary>
        private void ResolvePullTarget()
        {
            if (pullTarget != null || Time.unscaledTime < nextTargetResolveTime)
                return;

            nextTargetResolveTime = Time.unscaledTime + 0.25f;
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            if (player != null)
                pullTarget = player.transform;
        }

        /// <summary>
        /// 近接回収（<see cref="CoinPickup"/>）が使う拾い先。
        /// **カメラを代わりに使わせない。** 三人称なのでカメラはプレイヤーから数 m 離れており、
        /// 足元のコインが「体に当たっているのに拾えない」原因になっていた。
        /// </summary>
        public Transform ResolvePickupTarget()
        {
            ResolvePullTarget();
            return pullTarget;
        }

        public bool RegisterCoin(Transform coin, int value, float delay) =>
            RegisterCoin(coin, value, delay, Vector3.zero);

        /// <param name="initialVelocity">吸い込み開始時の速度。飛び散っていた勢いを引き継ぐ。</param>
        public bool RegisterCoin(Transform coin, int value, float delay, Vector3 initialVelocity)
        {
            if (coin == null) return false;
            EnsureArrays();
            if (activeCount >= MaxCoins)
                return CollectCoinImmediate(coin, value);

            for (int i = 0; i < activeCount; i++)
            {
                if (activeCoins[i] == coin)
                    return true;
            }

            CoinPickup pickup = coin.GetComponent<CoinPickup>();
            if (pickup == null)
                pickup = coin.GetComponentInChildren<CoinPickup>();
            if (pickup != null)
                pickup.PrepareForMagnet();

            activeCoins[activeCount] = coin;
            coinValues[activeCount] = value < 1 ? 1 : value;
            magnetEnableAt[activeCount] = Time.time + delay;
            coinVelocities[activeCount] = initialVelocity;
            activeCount++;
            return true;
        }

        public bool CollectCoinImmediate(Transform coin, int value)
        {
            if (coin == null) return false;

            if (!CreditAndDestroy(coin.gameObject, value))
                return false;

            for (int i = activeCount - 1; i >= 0; i--)
            {
                if (activeCoins[i] == coin)
                    RemoveAt(i);
            }
            return true;
        }

        private bool CreditAndDestroy(GameObject coinObject, int value)
        {
            if (value < 1) value = 1;
            value = RunBoons.ApplyGold(value);   // 恵み「金の匂い」: 拾った時だけ（売却・取引・デバッグは通らない）
            if (wallet == null)
                wallet = GetComponent<CoinWallet>();
            if (wallet == null)
                wallet = FindFirstObjectByType<CoinWallet>();

            // 拾った場所を渡す。「+N」チップがそこから出る。
            Vector3 at = coinObject != null ? coinObject.transform.position : transform.position;
            if (wallet == null || !wallet.AddCoins(value, at))
            {
                if (!warnedMissingWallet)
                {
                    warnedMissingWallet = true;
                    Debug.LogWarning("[CoinMagnet] Gの加算先がないため、コインを保持します。", this);
                }
                return false;
            }

            warnedMissingWallet = false;
            PlayCollectSound(coinObject != null ? coinObject.transform.position : transform.position);

            if (coinObject != null)
                Destroy(coinObject);
            return true;
        }

        /// <summary>
        /// 取得音。**必ず <see cref="GameSfx"/> を通す。**
        ///
        /// <para>
        /// 以前は <c>collectAudio.PlayOneShot</c> を優先していたが、その AudioSource は
        /// <c>OutputAudioMixerGroup</c> が未設定で、<b>音量設定にもダッキングにも従わない音</b>
        /// になっていた（<see cref="GameSfx"/> の説明が名指しで禁じている状態）。
        /// しかも PotCrusherServices は原点に常駐するサービスなので、
        /// コインの位置と無関係な場所で鳴っていた。
        /// </para>
        ///
        /// <para>連続して拾うほど音階が上がる。1 枚 1 枚の取得に伸びが出る。</para>
        /// </summary>
        private void PlayCollectSound(Vector3 worldPosition)
        {
            if (collectClip == null) return;

            float now = Time.unscaledTime;
            if (now - streakLastTime > streakResetSeconds)
                streakCount = 0;
            streakLastTime = now;

            float t = streakSteps <= 1 ? 1f : Mathf.Clamp01(streakCount / (float)(streakSteps - 1));
            float pitch = Mathf.Lerp(1f, streakMaxPitch, t);
            streakCount++;

            GameSfx.PlayAtPoint(collectClip, worldPosition, collectVolume, pitch);
        }

        private void RemoveAt(int index)
        {
            activeCount--;
            activeCoins[index] = activeCoins[activeCount];
            coinValues[index] = coinValues[activeCount];
            magnetEnableAt[index] = magnetEnableAt[activeCount];
            coinVelocities[index] = coinVelocities[activeCount];
            activeCoins[activeCount] = null;
            coinValues[activeCount] = 0;
            magnetEnableAt[activeCount] = 0f;
            coinVelocities[activeCount] = Vector3.zero;
        }
    }
}
