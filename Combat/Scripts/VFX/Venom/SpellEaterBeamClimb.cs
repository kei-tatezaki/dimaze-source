using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スペルイーターがビームに噛みついたあと、触手がビームをらせんに這い上がって照射元の魔法陣を掴む見た目（2026-11-05）。
/// <para>
/// 本人 11/04「ビームは当たった地点からぐるぐる回転しながらビームの円柱に絡みついて、最後に魔法陣を絡め取って吸収にしたい」。
/// 仕組み（照射を止める・技を奪う）は <see cref="WizardFireBoltAttack"/> 側が持ち、ここは見た目と時間だけ。
/// </para>
/// 流れ: 登る（距離に応じて 0.35〜0.8 秒）→ 魔法陣の縁へ広がって掴む（0.18 秒、ここで <c>onGrab</c>）→ 噛んだ所へ縮んで戻る（0.3 秒）。
/// </summary>
public sealed class SpellEaterBeamClimb : MonoBehaviour
{
    public const int Strands = 6;
    const float BeamRadius = 0.36f;   // 光線（半径 0.24・外のにじみ込み）の外側に巻く。内側だと足し算の光に埋もれて見えなかった
    const float GrabSeconds = 0.18f;
    const float RetractSeconds = 0.3f;

    Vector3 _bite;
    Func<Vector3> _origin;
    MagicCircleController _circle;
    Color _color;
    float _climbSeconds;
    Action _onGrab;
    float _t;
    bool _grabbed;
    GameObject _frame;

    /// <summary>今、どこかで這い上がっているか。</summary>
    public static bool AnyClimbing { get; private set; }
    /// <summary>登りきるまでの秒数（実時間）。</summary>
    public float ClimbSeconds => _climbSeconds;
    /// <summary>魔法陣を掴んだか。</summary>
    public bool Grabbed => _grabbed;

    public static SpellEaterBeamClimb Begin(Vector3 bite, Func<Vector3> origin, MagicCircleController circle, Color color, Action onGrab)
    {
        var go = new GameObject("SpellEaterBeamClimb");
        var c = go.AddComponent<SpellEaterBeamClimb>();
        c._bite = bite;
        c._origin = origin;
        c._circle = circle;
        c._color = color;
        c._onGrab = onGrab;
        float dist = Vector3.Distance(bite, origin != null ? origin() : bite);
        c._climbSeconds = Mathf.Clamp(dist / 12f, 0.35f, 0.8f);
        AnyClimbing = true;
        return c;
    }

    void LateUpdate()
    {
        _t += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (_frame != null) { _frame.SetActive(false); Destroy(_frame); }
        float total = _climbSeconds + GrabSeconds + RetractSeconds;
        if (_t >= total)
        {
            AnyClimbing = false;
            Destroy(gameObject);
            return;
        }
        if (!_grabbed && _t >= _climbSeconds + GrabSeconds * 0.6f)
        {
            _grabbed = true;
            try { _onGrab?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
        }

        Vector3 top = _origin != null ? _origin() : _bite;
        Vector3 axis = top - _bite;
        float len = axis.magnitude;
        if (len < 0.05f) return;
        Vector3 f = axis / len;
        Vector3 r = Vector3.Cross(Vector3.up, f); if (r.sqrMagnitude < 1e-4f) r = Vector3.right; r.Normalize();
        Vector3 u = Vector3.Cross(f, r);

        // 進み: 登る間 0→1、掴んでいる間 1、戻る間 1→0（先から縮む）
        float reach;
        if (_t < _climbSeconds) reach = EOut(_t / _climbSeconds);
        else if (_t < _climbSeconds + GrabSeconds) reach = 1f;
        else reach = 1f - EIn((_t - _climbSeconds - GrabSeconds) / RetractSeconds);
        float grab = _t < _climbSeconds ? 0f : Mathf.Clamp01((_t - _climbSeconds) / GrabSeconds);
        if (_t > _climbSeconds + GrabSeconds) grab = 1f - Mathf.Clamp01((_t - _climbSeconds - GrabSeconds) / (RetractSeconds * 0.5f));

        float circleR = _circle != null && _circle.IsVisible ? Mathf.Max(0.3f, _circle.RadiusWorld) : 0.45f;
        Vector3 cn = _circle != null && _circle.IsVisible ? _circle.NormalWorld : -f;
        Vector3 cc = _circle != null && _circle.IsVisible ? _circle.CenterWorld : top;

        _frame = new GameObject("BeamClimbFrame") { hideFlags = HideFlags.DontSave };
        var root = _frame.transform;
        float spin = _t * 540f;   // らせんごと回る（度/秒）
        for (int i = 0; i < Strands; i++)
        {
            float lag = i * 0.022f;
            float ri = Mathf.Clamp01(reach - lag * (_t < _climbSeconds ? 1f : 0f));
            if (ri <= 0.01f) continue;
            float ph = i * Mathf.PI * 2f / Strands + spin * Mathf.Deg2Rad;
            float turns = Mathf.Max(1.5f, len / 1.2f);
            var pts = new List<Vector3>(48);
            int n = Mathf.Clamp(Mathf.CeilToInt(len * 8f * ri), 6, 64);
            for (int k = 0; k <= n; k++)
            {
                float s = k / (float)n * ri;
                float a = ph + turns * Mathf.PI * 2f * s;
                float wob = 1f + 0.18f * Mathf.Sin(_t * 23f + i * 1.7f + s * 9f);
                float rad = BeamRadius * wob * Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(s * 6f));
                pts.Add(_bite + f * (len * s) + (r * Mathf.Cos(a) + u * Mathf.Sin(a)) * rad);
            }
            // 掴む: 先端が魔法陣の縁へ広がり、裏へ鉤のように回り込む
            if (grab > 0f && ri > 0.98f)
            {
                Vector3 last = pts[pts.Count - 1];
                Vector3 c1 = Vector3.Cross(cn, Vector3.up); if (c1.sqrMagnitude < 1e-4f) c1 = Vector3.right; c1.Normalize();
                Vector3 c2 = Vector3.Cross(cn, c1);
                float ga = i * Mathf.PI * 2f / Strands + spin * Mathf.Deg2Rad * 0.3f;
                Vector3 rim = cc + (c1 * Mathf.Cos(ga) + c2 * Mathf.Sin(ga)) * circleR * Mathf.Lerp(0.3f, 1.05f, grab);
                Vector3 hook = rim + cn * 0.12f * grab - (rim - cc).normalized * 0.1f * grab;
                for (int k = 1; k <= 6; k++)
                {
                    float s = k / 6f;
                    Vector3 p = Vector3.Lerp(last, rim, EOut(s));
                    if (k == 6) p = Vector3.Lerp(rim, hook, grab);
                    pts.Add(p);
                }
            }
            float th = 0.045f * (i % 2 == 0 ? 1.1f : 0.85f);
            int cnt = pts.Count;
            DrainMawConcept.MeshObj(root, "climb", DrainMawConcept.Tube(pts, s => Mathf.Lerp(th, th * 0.45f, s), 6), DrainMawConcept.Body);
            // 先端の光
            var tipC = new Color(1.6f, 0.55f, 3.0f, 0.9f);   // スペルイーターの紫（光線の色と混ざらないように）
            DrainMawConcept.Halo(root, pts[cnt - 1], 0.22f, tipC);
        }
        // 掴んだ魔法陣が光る
        if (grab > 0f)
        {
            var gc = _color * 2f; gc.a = 0.7f * grab;
            DrainMawConcept.Halo(root, cc, circleR * 2.2f, gc);
        }
        // 光の板はカメラへ向ける
        var cam = Camera.main;
        if (cam != null)
            foreach (Transform t in root)
                if (t.name == "halo") t.rotation = Quaternion.LookRotation(t.position - cam.transform.position, cam.transform.up);
    }

    void OnDestroy()
    {
        if (_frame != null) Destroy(_frame);
        AnyClimbing = false;
    }

    static float EOut(float x) { x = Mathf.Clamp01(x); return 1f - (1f - x) * (1f - x) * (1f - x); }
    static float EIn(float x) { x = Mathf.Clamp01(x); return x * x * x; }
}
