using UnityEngine;

namespace Dimaze.Look
{
    /// <summary>
    /// DIMAZE/Character シェーダーの見た目を、敵のレア度 / ボスで塗り分ける。
    ///
    /// - Common: マテリアルの既定（青白リム = ダンジョンの月明かり）のまま。
    /// - Uncommon〜Legendary: ItemRarityPalette のアクセント色を鮮やかにしてリムに乗せ、レア度が高いほど強く・太く。
    /// - ボス: 「シルエット化」。雑魚とは逆に地色を持ち上げず暗く沈め、暗赤の影＋太い赤リム。
    ///         リムは心拍のように脈動する。体の地色（マジャークの紫など）は変えない。
    ///
    /// MaterialPropertyBlock をマテリアル番号ごとに Get → Set するので、
    /// EnemyHitFlash（同じく Get → Set で _BaseColor だけ書く）とは干渉しない。
    /// DIMAZE/Character 以外のマテリアル（武器・VFX・SpiritRim 等）には触らない。
    /// </summary>
    public static class EnemyCharacterLook
    {
        const string CharacterShaderName = "DIMAZE/Character";

        static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        static readonly int RimIntensityId = Shader.PropertyToID("_RimIntensity");
        static readonly int RimWidthId = Shader.PropertyToID("_RimWidth");
        static readonly int RimSoftnessId = Shader.PropertyToID("_RimSoftness");
        static readonly int RimPulseAmountId = Shader.PropertyToID("_RimPulseAmount");
        static readonly int RimPulseSpeedId = Shader.PropertyToID("_RimPulseSpeed");
        static readonly int ShadeColorId = Shader.PropertyToID("_ShadeColor");
        static readonly int AlbedoGammaId = Shader.PropertyToID("_AlbedoGamma");
        static readonly int AlbedoFloorId = Shader.PropertyToID("_AlbedoFloor");
        static readonly int MinBrightnessId = Shader.PropertyToID("_MinBrightness");
        static readonly int LightInfluenceId = Shader.PropertyToID("_LightInfluence");

        /// <summary>見た目の上書き値。null の項目はマテリアルの値を使う。</summary>
        struct Look
        {
            public Color? rim; public float? rimIntensity; public float? rimWidth; public float? rimSoftness;
            public float? pulseAmount; public float? pulseSpeed;
            public Color? shade; public float? albedoGamma; public float? albedoFloor; public float? minBrightness; public float? lightInfluence;
        }

        // ボス: シルエット化＋心拍リム
        static readonly Look BossLook = new Look
        {
            rim = new Color(1.0f, 0.16f, 0.10f, 1f),
            rimIntensity = 2.4f,
            rimWidth = 0.5f,
            rimSoftness = 0.12f,
            pulseAmount = 0.6f,
            pulseSpeed = 1.1f,
            shade = new Color(0.35f, 0.16f, 0.22f, 1f),
            albedoGamma = 1f,
            albedoFloor = 0f,
            minBrightness = 0.32f,
            lightInfluence = 0.45f,   // 明るい部屋でも照らされきらず、影として立つ
        };

        static MaterialPropertyBlock s_block;

        /// <summary>EnemyRarity から呼ぶ。ボスならボスの見た目を優先する。</summary>
        public static void ApplyRarity(GameObject root, ItemRarity rarity)
        {
            if (root == null) return;
            if (IsBoss(root)) { ApplyBoss(root); return; }

            if (rarity <= ItemRarity.Common)
            {
                Apply(root, new Look());
                return;
            }

            int tier = Mathf.Clamp((int)rarity - (int)ItemRarity.Common, 1, 4); // 1..4
            Apply(root, new Look
            {
                rim = Vivid(ItemRarityPalette.GetAccentColor(rarity)),
                rimIntensity = 1.0f + 0.2f * tier,   // 1.2 〜 1.8
                rimWidth = 0.38f + 0.02f * tier,     // 0.40 〜 0.46
            });
        }

        /// <summary>BossScreenHealthBar から呼ぶ。</summary>
        public static void ApplyBoss(GameObject root)
        {
            if (root == null) return;
            Apply(root, BossLook);
        }

        static bool IsBoss(GameObject root) =>
            root.GetComponentInParent<BossScreenHealthBar>() != null ||
            root.GetComponentInChildren<BossScreenHealthBar>(true) != null;

        /// <summary>パレットの落ち着いた色を、暗所でも目立つ明るさ・彩度へ持ち上げる。</summary>
        static Color Vivid(Color c)
        {
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            if (max > 0.0001f) c /= max;
            float lum = c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f;
            Color grey = new Color(lum, lum, lum, 1f);
            Color v = Color.LerpUnclamped(grey, c, 1.5f);
            return new Color(Mathf.Clamp01(v.r), Mathf.Clamp01(v.g), Mathf.Clamp01(v.b), 1f);
        }

        static void Apply(GameObject root, Look look)
        {
            s_block ??= new MaterialPropertyBlock();

            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;

                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || m.shader == null || m.shader.name != CharacterShaderName) continue;

                    r.GetPropertyBlock(s_block, i);
                    s_block.SetColor(RimColorId, look.rim ?? m.GetColor(RimColorId));
                    s_block.SetFloat(RimIntensityId, look.rimIntensity ?? m.GetFloat(RimIntensityId));
                    s_block.SetFloat(RimWidthId, look.rimWidth ?? m.GetFloat(RimWidthId));
                    s_block.SetFloat(RimSoftnessId, look.rimSoftness ?? m.GetFloat(RimSoftnessId));
                    s_block.SetFloat(RimPulseAmountId, look.pulseAmount ?? m.GetFloat(RimPulseAmountId));
                    s_block.SetFloat(RimPulseSpeedId, look.pulseSpeed ?? m.GetFloat(RimPulseSpeedId));
                    s_block.SetColor(ShadeColorId, look.shade ?? m.GetColor(ShadeColorId));
                    s_block.SetFloat(AlbedoGammaId, look.albedoGamma ?? m.GetFloat(AlbedoGammaId));
                    s_block.SetFloat(AlbedoFloorId, look.albedoFloor ?? m.GetFloat(AlbedoFloorId));
                    s_block.SetFloat(MinBrightnessId, look.minBrightness ?? m.GetFloat(MinBrightnessId));
                    s_block.SetFloat(LightInfluenceId, look.lightInfluence ?? m.GetFloat(LightInfluenceId));
                    r.SetPropertyBlock(s_block, i);
                }
            }
        }
    }
}
