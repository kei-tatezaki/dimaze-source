using UnityEngine;

/// <summary>
/// 実行時に作るパーティクル用の「ふわっと丸い光」の材質。
///
/// <b>テクスチャの無いパーティクルは、四角い板のまま描かれる。</b>しかも <c>new Material(shader)</c> の既定は不透明なので、
/// 縁のくっきりした長方形になり、引き伸ばし描画（Stretch）では細長い棒になる ―― これが安っぽく見える原因。
/// ここで中心から外へ柔らかく消える丸い絵を作って貼り、加算で重ねる。引き伸ばすと柔らかい光の筋になる。
///
/// 絵は画像ファイルを持たずにコードで作る（どのスクリプトからも参照なしで使える）。
/// 色は粒ごとの色（startColor・色の変化）で付けるので、材質は 1 つを使い回す。
/// </summary>
public static class VfxSoftParticle
{
    const int TextureSize = 64;

    static Texture2D s_texture;
    static Material s_sharedAdditive;

    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_texture = null;
        s_sharedAdditive = null;
    }

    /// <summary>中心が明るく、縁へ向かって柔らかく消える丸。</summary>
    public static Texture2D Texture
    {
        get
        {
            if (s_texture != null)
                return s_texture;

            s_texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, true)
            {
                name = "VfxSoftDot (runtime)",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };

            var pixels = new Color32[TextureSize * TextureSize];
            float half = (TextureSize - 1) * 0.5f;
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);

                    // 芯は明るく、外側はなだらかに 0 へ。縁（r = 1）で必ず 0 になるので、板の四角が出ない。
                    float falloff = Mathf.Clamp01(1f - r);
                    float a = falloff * falloff * (3f - 2f * falloff);
                    a = Mathf.Pow(a, 1.6f);

                    byte b = (byte)Mathf.RoundToInt(a * 255f);
                    pixels[y * TextureSize + x] = new Color32(255, 255, 255, b);
                }
            }

            s_texture.SetPixels32(pixels);
            s_texture.Apply(true, true);
            return s_texture;
        }
    }

    /// <summary>加算で重ねる共有の材質。氷の粒・冷気・光の粉など、光るものに使う。</summary>
    public static Material SharedAdditive
    {
        get
        {
            if (s_sharedAdditive != null)
                return s_sharedAdditive;

            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Sprites/Default");
            s_sharedAdditive = new Material(shader) { name = "VfxSoftParticle_Add (runtime)" };
            Configure(s_sharedAdditive);
            return s_sharedAdditive;
        }
    }

    /// <summary>
    /// 既にある材質へ、丸い絵と加算の半透明を設定する（URP の Particles/Unlit 前提。ほかのシェーダーでは絵だけ貼る）。
    /// 深度の扱いなど、材質ごとの独自設定はこの後で上書きしてよい。
    /// </summary>
    public static void Configure(Material material)
    {
        if (material == null)
            return;

        if (material.HasProperty(BaseMapId))
            material.SetTexture(BaseMapId, Texture);
        if (material.HasProperty(MainTexId))
            material.SetTexture(MainTexId, Texture);
        if (material.HasProperty(BaseColorId))
            material.SetColor(BaseColorId, Color.white);

        // URP Particles/Unlit を「半透明・加算・両面・深度書き込み無し」に（既存の加算の輪 M_HealRing_Add と同じ設定）。
        if (material.HasProperty("_Surface"))
        {
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 2f);
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            material.SetFloat("_ZWrite", 0f);
            if (material.HasProperty("_Cull"))
                material.SetFloat("_Cull", 0f);

            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.DisableKeyword("_ALPHAMODULATE_ON");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
    }
}
