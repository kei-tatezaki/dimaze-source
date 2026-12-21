using UnityEngine;

/// <summary>属性の一発ものの演出（会心の稲妻・発火・毒のしぶき・属性ごとの破裂）。</summary>
public static class ElementHitVfx
{
    /// <summary>属性ごとの「ぱっ」と弾ける演出。鉱石が砕けたとき・光の粒が体に届いたときに使う。</summary>
    public static void SpawnElementBurst(ElementKind kind, Vector3 at, float scale)
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(kind);
        switch (kind)
        {
            case ElementKind.Thunder:
                ElementLightning.SpawnRadial(at, 0.9f * scale, 0.04f, 0.2f, 3, 2);
                ElementLightning.SpawnSparks(at, Mathf.RoundToInt(16 * scale), false, 0.6f);
                break;
            case ElementKind.Fire:
            {
                ElementFx.Recipe r = ElementFx.Defaults;
                r.life = new Vector2(0.3f, 0.6f);
                r.speed = new Vector2(1f, 3f * scale);
                r.size = new Vector2(0.2f * scale, 0.4f * scale);
                r.colorA = ElementFx.WithAlpha(e.color, 0.7f);
                r.colorB = ElementFx.WithAlpha(e.accentColor, 0.7f);
                r.drift = new Vector3(0f, 1.2f, 0f);
                r.sizeEnd = 0.2f;
                r.fadeIn = 0.02f;
                ElementFx.Burst("FireBurst", at, Quaternion.identity, r, 12);
                // 2026-10-22: 水と同じ縦の面に、衝撃の輪と噴き上がる炎の王冠
                Camera fcam = Camera.main;
                WaterDropImpactFx.PlayFire(at, fcam != null ? (at - fcam.transform.position).normalized : Vector3.forward, 0.75f * scale);
                SpawnSparks(at, e, 20, scale);
                break;
            }
            case ElementKind.Poison:
            {
                ElementFx.Recipe r = ElementFx.Defaults;
                r.life = new Vector2(0.5f, 0.9f);
                r.speed = new Vector2(1.5f, 3.5f * scale);
                r.size = new Vector2(0.05f * scale, 0.11f * scale);
                r.colorA = ElementFx.WithAlpha(e.accentColor, 0.9f);
                r.colorB = ElementFx.WithAlpha(e.color, 0.9f);
                r.gravity = 1.4f;
                r.alphaBlend = true;
                r.fadeIn = 0.02f;
                ElementFx.Burst("PoisonBurst", at, Quaternion.identity, r, 10);
                // 水（2026-10-22 毒→水）: 水面に雫が落ちたときの波紋・王冠・跳ね返り
                Camera cam = Camera.main;
                WaterDropImpactFx.Play(at, cam != null ? (at - cam.transform.position).normalized : Vector3.forward, 0.75f * scale);

                ElementFx.Recipe cloud = ElementFx.Defaults;
                cloud.life = new Vector2(0.8f, 1.2f);
                cloud.speed = new Vector2(0.3f, 0.9f);
                cloud.size = new Vector2(0.5f * scale, 0.8f * scale);
                cloud.colorA = ElementFx.WithAlpha(e.color, 0.25f);
                cloud.colorB = ElementFx.WithAlpha(e.accentColor * 0.7f, 0.2f);
                cloud.alphaBlend = true;
                cloud.sizeEnd = 1.8f;
                ElementFx.Burst("PoisonCloud", at, Quaternion.identity, cloud, 6);
                break;
            }
            case ElementKind.Grass:
            {
                // 草（2026-11-16）: 緑の葉が舞って散る
                ElementFx.Recipe leaf = ElementFx.Defaults;
                leaf.life = new Vector2(0.7f, 1.2f);
                leaf.speed = new Vector2(1.5f, 3.5f * scale);
                leaf.size = new Vector2(0.06f * scale, 0.12f * scale);
                leaf.colorA = e.accentColor;
                leaf.colorB = e.color;
                leaf.gravity = 0.3f;
                leaf.noise = 0.7f;
                leaf.randomRotation = true;
                leaf.alphaBlend = true;
                leaf.fadeIn = 0.02f;
                ElementFx.Burst("GrassLeaves", at, Quaternion.identity, leaf, Mathf.RoundToInt(22 * Mathf.Max(0.5f, scale)));
                ElementFx.Recipe mote = ElementFx.Defaults;
                mote.life = new Vector2(0.4f, 0.7f);
                mote.speed = new Vector2(0.8f, 2f * scale);
                mote.size = new Vector2(0.03f * scale, 0.06f * scale);
                mote.colorA = new Color(0.9f, 1f, 0.7f, 1f);
                mote.colorB = e.glowColor;
                mote.drift = new Vector3(0f, 0.8f, 0f);
                ElementFx.Burst("GrassMotes", at, Quaternion.identity, mote, 14);
                break;
            }
            default:
            {
                ElementFx.Recipe r = ElementFx.Defaults;
                r.life = new Vector2(0.4f, 0.8f);
                r.speed = new Vector2(1.5f, 3.5f * scale);
                r.size = new Vector2(0.04f * scale, 0.08f * scale);
                r.colorA = Color.white;
                r.colorB = e.color;
                r.gravity = 0.4f;
                r.fadeIn = 0.02f;
                r.randomRotation = true;
                ElementFx.Burst("IceBurst", at, Quaternion.identity, r, 26);

                ElementFx.Recipe mist = ElementFx.Defaults;
                mist.life = new Vector2(0.7f, 1.1f);
                mist.speed = new Vector2(0.4f, 1.2f);
                mist.size = new Vector2(0.4f * scale, 0.7f * scale);
                mist.colorA = new Color(0.9f, 0.97f, 1f, 0.3f);
                mist.colorB = ElementFx.WithAlpha(e.color, 0.22f);
                mist.alphaBlend = true;
                mist.sizeEnd = 1.8f;
                ElementFx.Burst("IceMist", at, Quaternion.identity, mist, 6);
                break;
            }
        }
    }

    // ── 武器の当たり（2026-10-12 太郎「ヒットエフェクトも変えるようにしよう」） ──────

    /// <summary>
    /// 属性が乗った武器の一撃: 武器のヒットエフェクト（<paramref name="impact"/>）を属性の色に染め、属性の当たりの演出を足す。
    /// 2 つ以上乗っていたら、染める色は剣筋と同じ順番で切り替わる属性、演出は乗っている全部（小さめ）。
    /// </summary>
    public static void DressWeaponHit(GameObject impact, ElementMask mask, Vector3 at, Vector3 slashDir, bool strong)
    {
        if (mask == ElementMask.None)
            return;
        ElementKind primary = ElementSlashFx.PrimaryKind(mask);
        if (impact != null)
            TintImpact(impact, primary);

        int count = 0;
        foreach (ElementKind k in ElementKinds.All)
            if (mask.Has(k)) count++;
        float scale = (strong ? 1.35f : 1f) * (count > 1 ? 0.75f : 1f);
        foreach (ElementKind k in ElementKinds.All)
        {
            if (!mask.Has(k)) continue;
            if (ElementSlashFx.Instance != null)
                ElementSlashFx.Instance.EmitWeaponHit(k, at, slashDir, scale);
        }
    }

    /// <summary>ヒットエフェクトの粒の色を、明るさを保ったまま属性の色（2 色の間）に置き換える。</summary>
    static void TintImpact(GameObject impact, ElementKind kind)
    {
        ImpactPalette(kind, out Color a, out Color b);
        foreach (ParticleSystem ps in impact.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            ParticleSystem.MinMaxGradient g = main.startColor;
            Color src = g.mode == ParticleSystemGradientMode.Color ? g.color
                : g.mode == ParticleSystemGradientMode.TwoColors ? Color.Lerp(g.colorMin, g.colorMax, 0.5f)
                : g.gradient != null ? g.gradient.Evaluate(0.5f) : Color.white;
            float lum = Mathf.Clamp01(src.r * 0.3f + src.g * 0.59f + src.b * 0.11f);
            float k = Mathf.Lerp(0.75f, 1.1f, lum);   // 明るい粒は明るく、暗い粒は暗く
            Color ca = a * k, cb = b * k;
            ca.a = src.a; cb.a = src.a;
            main.startColor = new ParticleSystem.MinMaxGradient(ca, cb);
            // 時間で白→色に変わる設定は、白の部分を残して色だけ消える（染めた色が負けないように切る）
            var col = ps.colorOverLifetime;
            if (col.enabled && col.color.mode == ParticleSystemGradientMode.Gradient && col.color.gradient != null)
            {
                Gradient gr = col.color.gradient;
                GradientAlphaKey[] alpha = gr.alphaKeys;
                var keep = new Gradient();
                keep.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, alpha);
                col.color = keep;
            }
        }
    }

    /// <summary>ヒットエフェクトを染める 2 色（剣筋と同じ、自然の色の並び）。</summary>
    static void ImpactPalette(ElementKind kind, out Color a, out Color b)
    {
        switch (kind)
        {
            case ElementKind.Fire: a = new Color(1f, 0.84f, 0.32f); b = new Color(0.95f, 0.26f, 0.05f); break;
            case ElementKind.Thunder: a = new Color(1f, 0.85f, 0.3f); b = new Color(0.62f, 0.75f, 1f); break;
            case ElementKind.Poison: a = new Color(0.78f, 0.95f, 1f); b = new Color(0.2f, 0.5f, 1f); break;   // 2026-10-22 毒→水
            case ElementKind.Grass: a = new Color(0.85f, 1f, 0.5f); b = new Color(0.2f, 0.65f, 0.15f); break;   // 草（2026-11-16）
            default: a = Color.white; b = new Color(0.4f, 0.7f, 1f); break;
        }
    }

    /// <summary>雷の会心。当たった所から稲妻が散る。</summary>
    public static void SpawnCritZap(Vector3 at)
    {
        // 電光石火の当たりと同じ組み立て: 十字の閃光 → 放射状の金と黒の雷 → 伸びる火花
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Thunder);
        // 2026-10-12 写実寄り: 金と黒の雷をやめ、白い芯＋青紫の光の稲妻が短く散る
        ElementLightning.SpawnFlash(at, 5f, 4f, 0.08f);
        for (int i = 0; i < 4; i++)
        {
            Vector3 dir = Random.onUnitSphere; dir.y = Mathf.Abs(dir.y) * 0.6f;
            Vector3 end = at + dir.normalized * Random.Range(0.7f, 1.3f);
            ElementLightning.SpawnBoltTinted(at, end, 0.04f, 0.14f, 0.12f,
                Color.Lerp(new Color(0.5f, 0.6f, 1f, 0.95f), new Color(0.62f, 0.45f, 1f, 0.9f), Random.value), new Color(0.97f, 0.98f, 1f, 1f), 1);
        }
        ElementLightning.SpawnSparks(at, 14, false, 0.7f, new Color(0.7f, 0.82f, 1f));
        PlayProc(e, at);
    }

    /// <summary>燃え移った瞬間。</summary>
    public static void SpawnIgnite(Vector3 at)
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Fire);
        ElementFx.Recipe r = ElementFx.Defaults;
        r.life = new Vector2(0.25f, 0.45f);
        r.speed = new Vector2(0.8f, 2.2f);
        r.size = new Vector2(0.12f, 0.25f);
        r.colorA = ElementFx.WithAlpha(e.color, 0.8f);
        r.colorB = ElementFx.WithAlpha(e.accentColor, 0.8f);
        r.drift = new Vector3(0f, 1.5f, 0f);
        r.sizeEnd = 0.2f;
        r.fadeIn = 0.02f;
        ElementFx.Burst("Ignite", at, Quaternion.identity, r, 12);
        SpawnFireExplosion(at, 0.45f);
        PlayProc(e, at);
    }

    /// <summary>毒が回った瞬間。</summary>
    public static void SpawnPoisonSplash(Vector3 at)
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Poison);
        ElementFx.Recipe r = ElementFx.Defaults;
        r.life = new Vector2(0.4f, 0.7f);
        r.speed = new Vector2(1f, 2.4f);
        r.size = new Vector2(0.04f, 0.08f);
        r.colorA = ElementFx.WithAlpha(e.accentColor, 0.9f);
        r.colorB = ElementFx.WithAlpha(e.color, 0.9f);
        r.gravity = 1.4f;
        r.alphaBlend = true;
        r.fadeIn = 0.02f;
        ElementFx.Burst("PoisonSplash", at, Quaternion.identity, r, 10);
        PlayProc(e, at);
    }

    static void PlayProc(ElementCatalog.Entry e, Vector3 at)
    {
        if (e.procClip != null)
            CombatOneShotAudio.PlayAtPoint(e.procClip, at, e.procVolume, 0.92f, 1.08f);
    }

    static void SpawnSparks(Vector3 at, ElementCatalog.Entry e, int count, float scale)
    {
        ElementFx.Recipe r = ElementFx.Defaults;
        r.life = new Vector2(0.1f, 0.3f);
        r.speed = new Vector2(2f, 6f * scale);
        r.size = new Vector2(0.025f, 0.05f);
        r.colorA = e.accentColor;
        r.colorB = e.color;
        r.stretch = true;
        r.stretchScale = 0.04f;
        r.fadeIn = 0.01f;
        ElementFx.Burst("ElemSparks", at, Quaternion.identity, r, count);
    }

    static void SpawnBolts(Vector3 at, Color color, int count, float reach, float seconds)
    {
        var go = new GameObject("ElemBolts");
        go.transform.position = at;
        var bolts = go.AddComponent<ElementBoltFlicker>();
        bolts.color = new Color(color.r, color.g, color.b, 1f);
        bolts.maxLines = count;
        bolts.flashSeconds = seconds;
        bolts.width = 0.035f;
        bolts.jitter = 0.2f;
        bolts.interval = new Vector2(99f, 99f);
        for (int i = 0; i < count; i++)
            bolts.Fire(at, at + Random.onUnitSphere * reach * Random.Range(0.6f, 1f));
        Object.Destroy(go, seconds + 0.05f);
    }

    static void SpawnFlashLight(Vector3 at, Color color, float intensity, float range, float seconds)
    {
        var go = new GameObject("ElemFlash");
        go.transform.position = at;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = intensity;
        light.range = range;
        light.shadows = LightShadows.None;
        Object.Destroy(go, seconds);
    }

    /// <summary>氷の冷えが付いた瞬間（小さな霜の粉）。</summary>
    public static void SpawnFrostProc(Vector3 at)
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Ice);
        ElementFx.Recipe r = ElementFx.Defaults;
        r.life = new Vector2(0.3f, 0.6f);
        r.speed = new Vector2(0.8f, 2f);
        r.size = new Vector2(0.03f, 0.06f);
        r.colorA = Color.white;
        r.colorB = e.color;
        r.gravity = 0.3f;
        r.fadeIn = 0.02f;
        ElementFx.Burst("FrostProc", at, Quaternion.identity, r, 12);
    }

    /// <summary>
    /// 鉱石が割れた瞬間の大きな演出。属性ごとに中身が違う（雷=四方に走る稲妻と空への一本 / 炎=火の玉と火の粉の雨 /
    /// 毒=しぶきと残る毒の雲 / 氷=粉雪と冷気）。共通で、床を走る光の輪・光の明滅・画面の揺れ。
    /// </summary>
    public static void SpawnOreBreak(ElementKind kind, Vector3 center, Vector3 floor)
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(kind);

        ElementShockRing.Spawn(floor + Vector3.up * 0.04f, e.glowColor, 2.8f, 0.45f);
        ElementShockRing.Spawn(floor + Vector3.up * 0.05f, e.accentColor, 1.6f, 0.3f);
        SpawnFadingLight(center, e.glowColor, 6f, 7f, kind == ElementKind.Thunder ? 0.15f : 0.4f);
        GameplayCameraShake.Impulse(0.09f, 0.22f, 28f, 0.6f);

        switch (kind)
        {
            case ElementKind.Thunder:
            {
                // 電光石火の落雷: 空から太い主の雷 → 放射状の雷 → 地面を走る雷の輪 → 火花と黒い火花
                Vector3 sky = floor + Vector3.up * 7f + Random.insideUnitSphere * 0.8f;
                ElementLightning.SpawnBolt(sky, floor, 0.32f, 0.45f, 0.35f, ElementLightning.Style.Main, 3);
                ElementLightning.SpawnBolt(sky + Random.insideUnitSphere * 0.6f, floor, 0.12f, 0.35f, 0.4f, ElementLightning.Style.Black);
                ElementLightning.SpawnRadial(center, 2.4f, 0.09f, 0.35f, 6, 4);
                ElementLightning.SpawnRing(floor, 2.8f, 0.12f, 0.45f);
                ElementLightning.SpawnFlash(center, 7f, 8f, 0.18f);
                ElementLightning.SpawnSparks(center, 40);
                ElementLightning.SpawnSparks(center, 14, true);
                break;
            }
            case ElementKind.Fire:
            {
                SpawnFireExplosion(center, 1f);
                ElementFx.Recipe ball = ElementFx.Defaults;
                ball.life = new Vector2(0.35f, 0.7f);
                ball.speed = new Vector2(1.5f, 4.5f);
                ball.size = new Vector2(0.35f, 0.7f);
                ball.colorA = ElementFx.WithAlpha(e.color, 0.75f);
                ball.colorB = ElementFx.WithAlpha(e.accentColor, 0.75f);
                ball.drift = new Vector3(0f, 1.6f, 0f);
                ball.sizeEnd = 0.25f;
                ball.radius = 0.3f;
                ball.fadeIn = 0.02f;
                ElementFx.Burst("FireBall", center, Quaternion.identity, ball, 34);

                ElementFx.Recipe embers = ElementFx.Defaults;
                embers.life = new Vector2(1.2f, 2f);
                embers.speed = new Vector2(2f, 5f);
                embers.size = new Vector2(0.03f, 0.07f);
                embers.colorA = e.color;
                embers.colorB = e.accentColor;
                embers.gravity = 0.45f;
                embers.noise = 0.4f;
                embers.fadeIn = 0.01f;
                ElementFx.Burst("FireRain", center, Quaternion.identity, embers, 70, 3f);

                ElementFx.Recipe smoke = ElementFx.Defaults;
                smoke.life = new Vector2(1.2f, 1.8f);
                smoke.speed = new Vector2(0.4f, 1.2f);
                smoke.size = new Vector2(0.6f, 1f);
                smoke.colorA = new Color(0.12f, 0.1f, 0.09f, 0.45f);
                smoke.colorB = new Color(0.2f, 0.15f, 0.12f, 0.35f);
                smoke.alphaBlend = true;
                smoke.drift = new Vector3(0f, 0.8f, 0f);
                smoke.sizeEnd = 2.2f;
                smoke.radius = 0.4f;
                ElementFx.Burst("FireSmoke", center, Quaternion.identity, smoke, 10, 3f);
                break;
            }
            case ElementKind.Poison:
            {
                ElementFx.Recipe splash = ElementFx.Defaults;
                splash.life = new Vector2(0.7f, 1.1f);
                splash.speed = new Vector2(3f, 6f);
                splash.size = new Vector2(0.06f, 0.14f);
                splash.colorA = ElementFx.WithAlpha(e.accentColor, 0.95f);
                splash.colorB = ElementFx.WithAlpha(e.color, 0.95f);
                splash.gravity = 1.8f;
                splash.alphaBlend = true;
                splash.fadeIn = 0.01f;
                splash.radius = 0.3f;
                ElementFx.Burst("PoisonSplashBig", center, Quaternion.identity, splash, 60, 2f);

                ElementFx.Recipe cloud = ElementFx.Defaults;
                cloud.life = new Vector2(2.5f, 3.5f);
                cloud.speed = new Vector2(0.3f, 1.1f);
                cloud.size = new Vector2(0.9f, 1.5f);
                cloud.colorA = ElementFx.WithAlpha(e.color, 0.28f);
                cloud.colorB = ElementFx.WithAlpha(e.accentColor * 0.7f, 0.2f);
                cloud.alphaBlend = true;
                cloud.sizeEnd = 2f;
                cloud.radius = 0.5f;
                cloud.drift = new Vector3(0f, 0.15f, 0f);
                ElementFx.Burst("PoisonCloudBig", center, Quaternion.identity, cloud, 12, 4.5f);

                ElementFx.Recipe bubbles = ElementFx.Defaults;
                bubbles.life = new Vector2(0.6f, 1.2f);
                bubbles.speed = new Vector2(0.5f, 1.8f);
                bubbles.size = new Vector2(0.06f, 0.14f);
                bubbles.colorA = ElementFx.WithAlpha(e.accentColor, 0.8f);
                bubbles.colorB = ElementFx.WithAlpha(e.color, 0.8f);
                bubbles.drift = new Vector3(0f, 0.6f, 0f);
                bubbles.sizeEnd = 1.5f;
                ElementFx.Burst("PoisonBubbles", center, Quaternion.identity, bubbles, 25, 2f);
                break;
            }
            case ElementKind.Grass:
            {
                float scale = 1.6f;
                Vector3 at = center;
                // 草（2026-11-16）: 緑の葉が舞って散る
                ElementFx.Recipe leaf = ElementFx.Defaults;
                leaf.life = new Vector2(0.7f, 1.2f);
                leaf.speed = new Vector2(1.5f, 3.5f * scale);
                leaf.size = new Vector2(0.06f * scale, 0.12f * scale);
                leaf.colorA = e.accentColor;
                leaf.colorB = e.color;
                leaf.gravity = 0.3f;
                leaf.noise = 0.7f;
                leaf.randomRotation = true;
                leaf.alphaBlend = true;
                leaf.fadeIn = 0.02f;
                ElementFx.Burst("GrassLeaves", at, Quaternion.identity, leaf, Mathf.RoundToInt(22 * Mathf.Max(0.5f, scale)));
                ElementFx.Recipe mote = ElementFx.Defaults;
                mote.life = new Vector2(0.4f, 0.7f);
                mote.speed = new Vector2(0.8f, 2f * scale);
                mote.size = new Vector2(0.03f * scale, 0.06f * scale);
                mote.colorA = new Color(0.9f, 1f, 0.7f, 1f);
                mote.colorB = e.glowColor;
                mote.drift = new Vector3(0f, 0.8f, 0f);
                ElementFx.Burst("GrassMotes", at, Quaternion.identity, mote, 14);
                break;
            }
            default:
            {
                ElementFx.Recipe snow = ElementFx.Defaults;
                snow.life = new Vector2(1f, 1.8f);
                snow.speed = new Vector2(1.5f, 4f);
                snow.size = new Vector2(0.03f, 0.07f);
                snow.colorA = Color.white;
                snow.colorB = e.color;
                snow.gravity = 0.25f;
                snow.noise = 0.3f;
                snow.fadeIn = 0.01f;
                ElementFx.Burst("IceSnow", center, Quaternion.identity, snow, 80, 2.5f);

                ElementFx.Recipe mist = ElementFx.Defaults;
                mist.life = new Vector2(1.2f, 2f);
                mist.speed = new Vector2(0.8f, 2f);
                mist.size = new Vector2(0.7f, 1.2f);
                mist.colorA = new Color(0.9f, 0.97f, 1f, 0.32f);
                mist.colorB = ElementFx.WithAlpha(e.color, 0.24f);
                mist.alphaBlend = true;
                mist.sizeEnd = 2f;
                mist.radius = 0.4f;
                mist.drift = new Vector3(0f, -0.1f, 0f);
                ElementFx.Burst("IceMistBig", center, Quaternion.identity, mist, 12, 3f);
                SpawnSparks(center, e, 30, 1.2f);
                break;
            }
        }
    }

    static void SpawnFadingLight(Vector3 at, Color color, float intensity, float range, float seconds)
    {
        var go = new GameObject("ElemFadeLight");
        go.transform.position = at;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = intensity;
        light.range = range;
        light.shadows = LightShadows.None;
        var fade = go.AddComponent<ElementLightFade>();
        fade.Begin(intensity, seconds);
    }

    /// <summary>ファイアボールの着弾の爆発（VFX_ZZZ_FireExplosion）を大きさを変えて出す。</summary>
    public static void SpawnFireExplosion(Vector3 at, float scale)
    {
        GameObject prefab = ElementCatalog.Instance.fireExplosionPrefab;
        if (prefab == null)
            return;
        GameObject go = Object.Instantiate(prefab, at, Quaternion.identity);
        go.transform.localScale = prefab.transform.localScale * scale;
        foreach (ParticleSystem ps in go.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        }
        // 爆発の光も大きさに合わせて弱める（小さい爆発で部屋じゅうが明るくなるのを防ぐ）
        foreach (Light l in go.GetComponentsInChildren<Light>(true))
        {
            l.intensity *= scale * scale;
            l.range *= scale;
        }
        // 着弾の爆発は音を持っていることがある。属性の音と重なるので、ここでは鳴らさない
        foreach (AudioSource a in go.GetComponentsInChildren<AudioSource>(true))
            a.enabled = false;
        Object.Destroy(go, 4f);
    }
}
