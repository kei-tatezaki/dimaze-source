using UnityEngine;

namespace PotCrusherCore
{
    /// <summary>
    /// Tunable values for pot break + coin spill. Attach to a scene object or keep as a shared reference.
    /// </summary>
    public class PotGameBalance : MonoBehaviour
    {
        [Header("Pot HP")]
        public int potHpNormal = 1;
        public int potHpRare = 1;

        [Header("Shard feel")]
        public float shardDirectionForce = 12f;
        public float shardRadialForce = 4f;
        public float shardUpForce = 3f;
        public float shardTorque = 8f;

        [Header("Coin spill")]
        public float coinHorizForce = 5f;
        public float coinUpForce = 1.5f;
        public float coinInteriorRadius = 0.11f;
        public float coinInteriorHeightMin = 0.04f;
        public float coinInteriorHeightMax = 0.22f;
        public float magnetDelay = 3f;
        public int coinNormalMin = 3;
        public int coinNormalMax = 5;
        public int coinRareMin = 15;
        public int coinRareMax = 30;
        [Min(1)] public int goldPerCoin = 1;

        [Header("Magnet")]
        public float magnetLerpSpeed = 12f;

        [Header("SFX")]
        public AudioClip potHitClip;
    }
}
