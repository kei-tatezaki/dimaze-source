using UnityEngine;



namespace DungeonGen

{

    public enum EnemyDangerCategory

    {

        /// <summary>雑魚・数（コスト1）。代表: スライムキノコ。</summary>

        A = 1,

        /// <summary>牽制・中距離（コスト2）。代表: 孢キノコ。</summary>

        B = 2,

        /// <summary>近接脅威（コスト3）。代表: AngryMushroom_Wanderer。</summary>

        C = 3,

    }



    /// <summary>敵プレハブに任意で付与。未設定時はスポーン時にカタログから補完される。</summary>

    [DisallowMultipleComponent]

    public sealed class EnemyDangerMetadata : MonoBehaviour

    {

        [SerializeField] EnemyDangerCategory category = EnemyDangerCategory.A;

        [SerializeField] EnemySpawnRole role = EnemySpawnRole.Trash;

        [SerializeField] float staminaReward = -1f;



        public EnemyDangerCategory Category => category;

        public EnemySpawnRole Role => role;

        public int DangerCost => GetDangerCost(category);



        public float StaminaReward =>

            staminaReward >= 0f ? staminaReward : GetDefaultStaminaReward(category);



        public void Configure(EnemyDangerCategory value) =>

            Configure(value, EnemySpawnRole.Trash, -1f);



        public void Configure(EnemySpawnEntry entry)

        {

            if (entry == null)

                return;



            Configure(entry.trashTier, entry.role, entry.staminaReward);

        }



        public void Configure(EnemyDangerCategory value, EnemySpawnRole spawnRole, float stamina)

        {

            category = value;

            role = spawnRole;

            staminaReward = stamina;

        }



        public static int GetDangerCost(EnemyDangerCategory value) => (int)value;



        public static float GetDefaultStaminaReward(EnemyDangerCategory value) =>

            value switch

            {

                EnemyDangerCategory.A => 5f,

                EnemyDangerCategory.B => 10f,

                EnemyDangerCategory.C => 20f,

                _ => 5f,

            };



        /// <summary>倒した敵からスタミナ回復量を解決する。</summary>

        public static float ResolveStaminaReward(Health victim)

        {

            if (victim == null)

                return 0f;



            EnemyDangerMetadata meta = victim.GetComponentOrNull<EnemyDangerMetadata>()

                ?? victim.GetComponentInParent<EnemyDangerMetadata>();

            if (meta == null)

                return 5f;



            return meta.StaminaReward;

        }

    }

}


