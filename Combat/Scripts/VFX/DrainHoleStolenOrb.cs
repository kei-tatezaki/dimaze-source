using UnityEngine;

/// <summary>
/// ドレインホールが飲んだ物を、<b>渦の口から自分の手元まで引き戻す</b>光の塊。
///
/// <b>なぜ要るのか（後方カメラの問題）。</b>
/// 肩越しの後方カメラでは、手から出した物は画面の奥へ遠ざかる。
/// 渦の口は体の 3m 先にあり、そこで飲んで、そこで消えると、決着が画面の奥の小さな点で起きて読めない。
/// 後方カメラのゲームが「奪う・引く」を見せるときは、決着を<b>カメラの手前</b>へ持ってくる
/// （フォース・プル、アクシオ、ウェブで引き寄せ、斧の呼び戻し）。手前へ向かう物は画面の中で大きくなるから。
///
/// <b>動き。</b>
///   掴む（hold）: 口の位置で一瞬ふくらんで震える ―― ここで弾が口へ飲まれて、この塊に変わる
///   引く（reel）: 口から手へ、軽く弧を描いて加速しながら戻る。尾を引く
///   届く        : 手に着いた瞬間に消える。同じ瞬間に渦側の2拍目（手元の輪・揺れ・音）が鳴る
///
/// 全体の尺は渦の回収（absorbCollapseSecondsUnscaled）と同じにしてあるので、
/// 塊が手に届く瞬間と2拍目が必ず重なる。実時間で動く（飲んだ瞬間はヒットストップと吸収スローの中）。
/// </summary>
public sealed class DrainHoleStolenOrb : MonoBehaviour
{
    PlayerDrainHoleSkill skill;
    Vector3 startPos;
    Vector3 lastHand;
    float size;
    float holdSeconds;
    float totalSeconds;
    float arc;
    float startedUnscaled;

    Transform core;
    Transform halo;
    Material coreMat;
    Material haloMat;
    Material trailMat;
    TrailRenderer trail;
    Color coreColor;
    Color haloColor;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    public static DrainHoleStolenOrb Spawn(
        Material glowMaterial, Vector3 mouthWorld, PlayerDrainHoleSkill owner,
        Color coreColor, Color trailColor,
        float size, float holdSeconds, float totalSeconds, float arcMeters)
    {
        if (glowMaterial == null || owner == null)
            return null;

        var go = new GameObject("DrainHoleStolenOrb") { hideFlags = HideFlags.DontSave };
        go.transform.position = mouthWorld;

        var orb = go.AddComponent<DrainHoleStolenOrb>();
        orb.skill = owner;
        orb.startPos = mouthWorld;
        orb.lastHand = owner.HandWorldPosition;
        orb.size = Mathf.Max(0.05f, size);
        orb.totalSeconds = Mathf.Max(0.1f, totalSeconds);
        orb.holdSeconds = Mathf.Clamp(holdSeconds, 0f, orb.totalSeconds * 0.8f);
        orb.arc = arcMeters;
        orb.startedUnscaled = Time.unscaledTime;
        orb.coreColor = coreColor;
        orb.haloColor = trailColor;
        orb.Build(glowMaterial);
        orb.Tick();
        return orb;
    }

    void Build(Material glow)
    {
        // 芯（白に近い高輝度）と、外側の紫のにじみ。2枚重ねにしないと、
        // 紫の渦の上で紫の塊が溶けて見えない ―― 芯を白く抜くのが見分けの要。
        coreMat = new Material(glow) { hideFlags = HideFlags.DontSave };
        haloMat = new Material(glow) { hideFlags = HideFlags.DontSave };
        coreMat.SetColor(BaseColorId, coreColor);
        haloMat.SetColor(BaseColorId, haloColor * 0.8f);

        halo = MakeQuad("Halo", haloMat, 2);
        core = MakeQuad("Core", coreMat, 3);

        trailMat = new Material(glow) { hideFlags = HideFlags.DontSave };
        trail = gameObject.AddComponent<TrailRenderer>();
        trail.sharedMaterial = trailMat;
        trail.time = 0.24f;
        trail.minVertexDistance = 0.02f;
        trail.alignment = LineAlignment.View;
        trail.widthMultiplier = size * 0.9f;
        trail.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
        trail.numCapVertices = 2;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
        trail.colorGradient = g;
        trailMat.SetColor(BaseColorId, haloColor);
        trail.emitting = false;   // 掴んでいる間は尾を出さない（その場で震えるだけ）
    }

    Transform MakeQuad(string name, Material mat, int order)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = name;
        q.hideFlags = HideFlags.DontSave;
        var col = q.GetComponent<Collider>();
        if (col != null)
            Destroy(col);
        q.transform.SetParent(transform, false);
        var r = q.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.sortingOrder = order;
        return q.transform;
    }

    void LateUpdate() => Tick();

    void Tick()
    {
        float t = Time.unscaledTime - startedUnscaled;

        if (skill != null)
            lastHand = skill.HandWorldPosition;

        Vector3 pos;
        float scale;

        if (t < holdSeconds)
        {
            // 掴む: ふくらんで、細かく震える（まだ抵抗している）。
            float h = holdSeconds > 0f ? t / holdSeconds : 1f;
            float pop = h < 0.35f ? Mathf.Sin(h / 0.35f * Mathf.PI * 0.5f) * 1.25f
                                  : Mathf.Lerp(1.25f, 1f, (h - 0.35f) / 0.65f);
            scale = pop;
            pos = startPos + Random.insideUnitSphere * (size * 0.12f);
        }
        else
        {
            // 引く: 口から手へ、加速しながら。手前へ来るので画面の中では大きくなっていく。
            if (!trail.emitting)
            {
                trail.Clear();
                trail.emitting = true;
            }

            float span = Mathf.Max(0.01f, totalSeconds - holdSeconds);
            float u = Mathf.Clamp01((t - holdSeconds) / span);
            float k = u * u;

            // 渦そのものの中心に乗って戻る。渦は回収の間に口から手元へ縮んでいくので、
            // 塊が別の道を通ると「光と渦が別々の所へ行く」絵になる（2026-09-21 連写で確認）。
            // 最後の 25% だけ手へ吸い付けて、2拍目の輪と同じ場所で消える。
            Vector3 carrier = skill != null ? skill.VisualMouthCenter : Vector3.Lerp(startPos, lastHand, k);
            float snap = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.75f, 1f, u));
            pos = Vector3.Lerp(carrier, lastHand, snap);
            scale = Mathf.Lerp(1f, 0.65f, k);
        }

        transform.position = pos;

        Camera cam = Camera.main;
        Quaternion face = cam != null ? cam.transform.rotation : Quaternion.identity;
        if (core != null)
        {
            core.rotation = face;
            core.localScale = Vector3.one * (size * scale);
        }
        if (halo != null)
        {
            halo.rotation = face;
            halo.localScale = Vector3.one * (size * scale * 2.6f);
        }

        if (t >= totalSeconds)
            Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (coreMat != null) Destroy(coreMat);
        if (haloMat != null) Destroy(haloMat);
        if (trailMat != null) Destroy(trailMat);
    }
}
