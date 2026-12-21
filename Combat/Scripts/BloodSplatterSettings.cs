using UnityEngine;

/// <summary>
/// 血痕 VFX／デカール設定。Project 上の 1 アセットに Prefab をまとめる（シーン跨ぎ不要）。
/// </summary>
[CreateAssetMenu(menuName = "RogueAI/Blood Splatter Settings", fileName = "BloodSplatterSettings")]
public sealed class BloodSplatterSettings : ScriptableObject
{
    const string DefaultAssetPath = "Assets/_Project/RogueAI/spratBlood/Resources/BloodSplatterSettings.asset";

    [Header("Decal")]
    [Tooltip("死亡・スプラット用。未設定時は hit と同じ。")]
    public Material decalMaterial;
    [Tooltip("攻撃ヒット・切創用。")]
    public Material hitDecalMaterial;
    [Tooltip("ヒット時デカールでランダムに使う切創テクスチャ。空なら hitDecalMaterial の BloodSplat のみ。")]
    public Texture2D[] hitSlashTextures;
    [Tooltip("死亡時の足元デカール用。空なら Decal Material を使用。")]
    public Material deathDecalMaterial;

    [Header("Prefabs")]
    [Tooltip("通常ヒット用。ParticleSystem ルートに BloodParticleCollision。")]
    public GameObject hitBurstPrefab;
    public GameObject hitHeavyBurstPrefab;
    public GameObject deathBurstPrefab;

    [Header("Hit burst")]
    public Vector3 hitBurstEulerOffset;

    [Tooltip("血の粒の自己発光の強さ。素材 M_BloodParticle_NeonPink は _EmissionColor に HDR 2.5 が入っていて"
        + " 血が光りながら飛び散る。0 で完全に発光を切る。0.2〜0.3 でうっすら濡れて見える程度。")]
    [Min(0f)] public float bloodEmissionMultiplier = 0.25f;

    [Min(0f)] public float hitBurstScale = 1f;
    [Min(0f)] public float hitBurstLifetimeSeconds = 4f;
    [Min(0f)] public float hitBurstSpawnOffset = 0.04f;

    [Tooltip("ヒット時に床・壁へ残る血痕デカールの大きさ倍率。1 で従来どおり。大きいほど飛沫の後の血痕が広がる。")]
    [Min(0.05f)] public float hitDecalScaleMultiplier = 1f;

    [Tooltip("ヒット時に、当たった位置の周りの床へ直接置く血痕の数。0 で無効（粒が床に当たった分だけ）。")]
    [Min(0)] public int hitGroundDecalCount = 0;
    [Tooltip("ヒット時の床血痕を置く範囲（斬撃方向を中心にした半径 m）。")]
    [Min(0.1f)] public float hitGroundDecalRadius = 0.8f;



    [Header("Death burst")]
    public Vector3 deathBurstEulerOffset;
    [Min(0f)] public float deathBurstHeightOffset = 0.85f;
    [Min(0f)] public float deathBurstScale = 1.25f;
    [Min(0f)] public float deathBurstLifetimeSeconds = 6f;
    [Min(0f)] public float deathBurstSpawnOffset = 0f;
    [Min(0.05f)] public float deathParticleMinScale = 0.5f;
    [Min(0.05f)] public float deathParticleMaxScale = 1.15f;
    [Min(0)] public int deathFallbackDecalCount = 8;
    [Min(0f)] public float deathFallbackRadius = 0.9f;
    [Min(0.05f)] public float deathDecalScaleMultiplier = 1.5f;

    public static BloodSplatterSettings LoadDefault()
    {
        BloodSplatterSettings settings = Resources.Load<BloodSplatterSettings>("BloodSplatterSettings");
#if UNITY_EDITOR
        if (settings == null)
        {
            settings = UnityEditor.AssetDatabase.LoadAssetAtPath<BloodSplatterSettings>(DefaultAssetPath);
        }
#endif
        return settings;
    }
}
