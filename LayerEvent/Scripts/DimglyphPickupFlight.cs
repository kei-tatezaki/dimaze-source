using UnityEngine;

/// <summary>
/// 壺から出たディムグリフが、浮き上がって → 一拍止まって → プレイヤーの背中に吸い込まれるまで。
///
/// 「いつの間にか背中に付いていた」を消すための演出。
/// 所持に加えるのは**着弾した瞬間**なので、背中に増えるタイミングと画が必ず一致する。
///
/// 動きは「奪う」と同じにしてある（浮き上がる → 吸い込まれる）。
/// </summary>
[DisallowMultipleComponent]
public class DimglyphPickupFlight : MonoBehaviour
{
    enum Phase { Rise, Hold, Fly }

    const float RiseTime = 0.55f;
    const float HoldTime = 0.30f;
    const float FlyTime = 0.40f;

    const float RiseHeight = 1.15f;
    const float ShowScale = 1.0f;    // 見せるときの大きさ（素のプレハブ＝幅 0.34m）
    const float LandScale = 0.22f;   // 背中に付くときの大きさ

    DimglyphType type;
    Vector3 startPos;
    Vector3 peakPos;
    Phase phase = Phase.Rise;
    float t;
    AudioClip landClip;
    Renderer[] renderers;
    MaterialPropertyBlock block;
    bool landed;

    static readonly int RimIntensityId = Shader.PropertyToID("_RimIntensity");

    /// <summary>壺の位置から飛ばす。プレハブが無ければ演出を飛ばして即座に加算する。</summary>
    public static void Spawn(DimglyphType type, GameObject tabletPrefab, Vector3 from,
                             AudioClip riseClip, AudioClip landClip)
    {
        if (tabletPrefab == null)
        {
            DimglyphRun.TryAdd(type);
            return;
        }

        Vector3 origin = from + Vector3.up * 0.35f;
        GameObject go = Instantiate(tabletPrefab, origin, Quaternion.identity);
        go.name = "DimglyphFlight_" + type;

        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
            c.enabled = false;

        DimglyphPickupFlight flight = go.AddComponent<DimglyphPickupFlight>();
        flight.type = type;
        flight.startPos = origin;
        flight.peakPos = origin + Vector3.up * RiseHeight;
        flight.landClip = landClip;
        go.transform.localScale = Vector3.one * 0.05f;

        if (riseClip != null)
            GameSfx.PlayAtPoint(riseClip, origin, 0.95f);
    }

    void Awake()
    {
        renderers = GetComponentsInChildren<Renderer>(true);
        block = new MaterialPropertyBlock();
    }

    void Update()
    {
        float dt = Time.deltaTime;
        t += dt;

        switch (phase)
        {
            case Phase.Rise: TickRise(); break;
            case Phase.Hold: TickHold(); break;
            default: TickFly(dt); break;
        }
    }

    void TickRise()
    {
        float k = Mathf.Clamp01(t / RiseTime);
        float ease = 1f - Mathf.Pow(1f - k, 3f);          // 勢いよく出て、減速して止まる

        transform.position = Vector3.Lerp(startPos, peakPos, ease);
        transform.localScale = Vector3.one * Mathf.Lerp(0.05f, ShowScale, ease);

        // 1 周半まわして表と裏を見せ、最後はカメラ正面で止まる（紋章が読める）
        Quaternion face = FaceCamera();
        transform.rotation = Quaternion.Euler(0f, 540f * (1f - ease), 0f) * face;

        // 出てくる瞬間だけリムを強く光らせる
        SetRim(Mathf.Lerp(4.0f, 1.2f, ease));

        if (k >= 1f) { phase = Phase.Hold; t = 0f; }
    }

    void TickHold()
    {
        transform.rotation = FaceCamera();
        if (t >= HoldTime) { phase = Phase.Fly; t = 0f; }
    }

    void TickFly(float dt)
    {
        Vector3 target = ResolveTarget();
        float k = Mathf.Clamp01(t / FlyTime);
        float ease = k * k;                                // だんだん速く＝吸い込まれる

        transform.position = Vector3.Lerp(peakPos, target, ease);
        transform.localScale = Vector3.one * Mathf.Lerp(ShowScale, LandScale, ease);
        transform.rotation = Quaternion.Slerp(FaceCamera(), Quaternion.LookRotation(Vector3.forward), ease * 0.5f);
        SetRim(Mathf.Lerp(1.2f, 3.0f, ease));

        if (k >= 1f)
            Land();
    }

    void Land()
    {
        if (landed)
            return;
        landed = true;

        if (landClip != null)
            GameSfx.PlayAtPoint(landClip, transform.position, 0.9f);

        DimglyphRun.TryAdd(type);
        Destroy(gameObject);
    }

    Vector3 ResolveTarget()
    {
        DimglyphBackMount mount = DimglyphBackMount.Active;
        if (mount != null)
            return mount.ResolveFlightTarget();

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        return player != null ? player.transform.position + Vector3.up * 1.2f : peakPos;
    }

    Quaternion FaceCamera()
    {
        Camera cam = Camera.main;
        if (cam == null)
            return transform.rotation;

        Vector3 toCam = transform.position - cam.transform.position;
        toCam.y = 0f;
        if (toCam.sqrMagnitude < 0.0001f)
            return transform.rotation;

        // 石板の表は自分の -Z 側なので、+Z をカメラの逆に向ける
        return Quaternion.LookRotation(toCam.normalized, Vector3.up);
    }

    void SetRim(float value)
    {
        if (renderers == null)
            return;

        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            r.GetPropertyBlock(block);
            block.SetFloat(RimIntensityId, value);
            r.SetPropertyBlock(block);
        }
    }
}
