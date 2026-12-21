using UnityEngine;

/// <summary>
/// 背中に増えた 1 枚だけ、着いた瞬間に小さく跳ねる。
/// 飛んできた石板が消えて背中の石板に入れ替わる継ぎ目を隠す役。
/// </summary>
[DisallowMultipleComponent]
public class DimglyphPopIn : MonoBehaviour
{
    const float Duration = 0.22f;
    const float Overshoot = 1.35f;

    Vector3 baseScale;
    float t;

    void OnEnable()
    {
        baseScale = transform.localScale;
        t = 0f;
        transform.localScale = baseScale * 0.35f;
    }

    void Update()
    {
        t += Time.deltaTime;
        float k = Mathf.Clamp01(t / Duration);

        // 0 → 行きすぎ → 1 に落ち着く
        float s = k < 0.6f
            ? Mathf.Lerp(0.35f, Overshoot, k / 0.6f)
            : Mathf.Lerp(Overshoot, 1f, (k - 0.6f) / 0.4f);

        transform.localScale = baseScale * s;

        if (k >= 1f)
        {
            transform.localScale = baseScale;
            Destroy(this);
        }
    }
}
