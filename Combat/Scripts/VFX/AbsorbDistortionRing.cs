using UnityEngine;

/// <summary>
/// 空気が歪む輪（2026-10-19）。口から外へ広がって消える。実時間で動く（スロー・ヒットストップ中も進む）。
/// 吸収の「大きい魔法」「ギリギリ吸い」で PlayerDrainHoleSkill が出す（AbsorbFeelSettings の distortionRing）。
/// </summary>
public sealed class AbsorbDistortionRing : MonoBehaviour
{
    static Material s_mat;
    static readonly int ProgressId = Shader.PropertyToID("_Progress");
    static readonly int StrengthId = Shader.PropertyToID("_Strength");

    float _t, _life, _strength, _radius;
    MeshRenderer _mr;
    MaterialPropertyBlock _mpb;

    public static void Spawn(Vector3 at, float radius, float seconds, float strength)
    {
        if (s_mat == null)
        {
            Shader sh = Shader.Find("DIMAZE/ShockwaveDistort");
            if (sh == null) return;
            s_mat = new Material(sh) { name = "AbsorbDistortionRing" };
        }
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "AbsorbDistortionRing";
        Object.Destroy(go.GetComponent<Collider>());
        var fx = go.AddComponent<AbsorbDistortionRing>();
        fx._life = Mathf.Max(0.1f, seconds);
        fx._strength = strength;
        fx._radius = Mathf.Max(0.1f, radius);
        fx._mr = go.GetComponent<MeshRenderer>();
        fx._mr.sharedMaterial = s_mat;
        fx._mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        fx._mr.receiveShadows = false;
        fx._mpb = new MaterialPropertyBlock();
        go.transform.position = at;
        go.transform.localScale = Vector3.one * fx._radius * 2f;
        fx.Face();
        fx.Apply(0f);
    }

    void Face()
    {
        Camera cam = Camera.main;
        if (cam != null) transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position, cam.transform.up);
    }

    void Apply(float k)
    {
        // 立ち上がりは速く、広がりは減速（1 - (1-k)^2）
        float e = 1f - (1f - k) * (1f - k);
        _mpb.SetFloat(ProgressId, Mathf.Lerp(0.05f, 0.95f, e));
        _mpb.SetFloat(StrengthId, _strength * (1f - k * 0.6f));
        _mr.SetPropertyBlock(_mpb);
    }

    void LateUpdate()
    {
        _t += Time.unscaledDeltaTime;
        float k = Mathf.Clamp01(_t / _life);
        Face();
        Apply(k);
        if (k >= 1f) Destroy(gameObject);
    }
}
