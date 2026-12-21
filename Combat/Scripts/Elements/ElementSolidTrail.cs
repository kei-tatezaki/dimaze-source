using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 属性の剣筋の「形のある帯」（2026-10-11 太郎「もっと固体に。剣筋はそのままで」「炎も毒も」）。
/// <para>
/// 刀身が通った帯（つか側〜切っ先）を、厚みのある 1 枚の板にしてその場（ワールド）に残す。
/// 刀が進むたびに骨（つか側の点・切っ先側の点）を 1 本ずつ足し、足した骨は一瞬でつか側から切っ先へ伸びる。
/// 切っ先側の縁には、ところどころとげ（氷の結晶・炎の舌・垂れる毒）が出る。
/// </para>
/// <para>
/// 骨ができてから <see cref="Style.Hold"/> 秒たつと終わり始める（刀が先に通った所から順に）。
/// ・<see cref="EndMode.Shatter"/>（氷）: その区間がその場で消え、呼び元が塊を落とす<br/>
/// ・<see cref="EndMode.Melt"/>（炎・毒）: <see cref="Style.EndTime"/> 秒かけて薄く細くなりながら <see cref="Style.EndDrift"/> へ流れて消える（炎は上へ燃え尽き、毒は下へ垂れ落ちる）
/// </para>
/// 色は頂点の色（つか側 = Inner、切っ先側 = Outer）。頂点の色を使う材質（粒の Unlit）なら効く。
/// </summary>
public sealed class ElementSolidTrail : MonoBehaviour
{
    public enum EndMode { Shatter, Melt }

    [System.Serializable]
    public struct Style
    {
        public float Hold;
        public EndMode End;
        public float EndTime;
        public Vector3 EndDrift;
        public float Thickness;       // つか側の厚み（m）
        public float OuterRatio;      // 切っ先側の厚み = Thickness × これ
        public float GrowTime;        // 骨が伸びきるまで
        public float SpikeChance;
        public Vector2 SpikeLength;
        public Vector3 SpikeDir;      // ゼロなら外向き（切っ先の方向）
        public float BoilFps;         // とげの長さを描き直す速さ（炎の舌のゆらぎ）。0 で固定
        public Color Inner, Outer, SpikeTip;
        public float AlphaScale;      // 濃さの倍率（0 は 1 扱い）
    }

    struct Rib
    {
        public Vector3 Inner, Outer, Normal;
        public float Born, Spike, SpikeBase;
        public bool Ended;
    }

    public Style S;
    /// <summary>区間が終わり始めたとき（つか側の 2 点・切っ先側の 2 点・面の法線）。</summary>
    public System.Action<Vector3, Vector3, Vector3, Vector3, Vector3> Broke;
    /// <summary>剣筋が終わった（これ以上骨が増えない）。全部消えたら自分も消える。</summary>
    public bool Sealed;

    readonly List<Rib> _ribs = new List<Rib>();
    readonly List<Vector3> _v = new List<Vector3>(2048);
    readonly List<int> _t = new List<int>(2048);
    readonly List<Color> _c = new List<Color>(2048);
    Mesh _mesh;
    float _nextBoil;

    public static ElementSolidTrail Create(string name, Material mat, Style style)
    {
        var go = new GameObject(name);
        var trail = go.AddComponent<ElementSolidTrail>();
        trail.S = style;
        trail._mesh = new Mesh { name = name };
        trail._mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = trail._mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return trail;
    }

    public void AddRib(Vector3 inner, Vector3 outer, Vector3 normal)
    {
        float spike = Random.value < S.SpikeChance ? Random.Range(S.SpikeLength.x, S.SpikeLength.y) : 0f;
        _ribs.Add(new Rib
        {
            Inner = inner,
            Outer = outer,
            Normal = normal.sqrMagnitude > 0.0001f ? normal.normalized : Vector3.up,
            Born = Time.time,
            Spike = spike,
            SpikeBase = spike,
        });
    }

    void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
    }

    float EndK(in Rib r, float now) =>
        S.End == EndMode.Melt ? Mathf.Clamp01((now - r.Born - S.Hold) / Mathf.Max(0.01f, S.EndTime)) : 0f;

    void LateUpdate()
    {
        float now = Time.time;

        // 炎の舌: とげの長さをコマ打ちで描き直す
        if (S.BoilFps > 0f && now >= _nextBoil)
        {
            _nextBoil = now + 1f / S.BoilFps;
            for (int i = 0; i < _ribs.Count; i++)
            {
                Rib r = _ribs[i];
                if (r.SpikeBase > 0f) { r.Spike = r.SpikeBase * Random.Range(0.55f, 1.25f); _ribs[i] = r; }
            }
        }

        int alive = 0;
        for (int i = 0; i + 1 < _ribs.Count; i++)
        {
            Rib a = _ribs[i], b = _ribs[i + 1];
            if (!a.Ended && now - b.Born >= S.Hold)
            {
                a.Ended = true;
                _ribs[i] = a;
                Broke?.Invoke(a.Inner, b.Inner, a.Outer, b.Outer, a.Normal);
            }
            bool dead = S.End == EndMode.Shatter ? _ribs[i].Ended : (EndK(a, now) >= 1f && EndK(b, now) >= 1f);
            if (!dead) alive++;
        }
        if (Sealed && alive == 0 && _ribs.Count > 1)
        {
            Destroy(gameObject);
            return;
        }
        Rebuild(now);
    }

    void Rebuild(float now)
    {
        _v.Clear(); _t.Clear(); _c.Clear();
        for (int i = 0; i + 1 < _ribs.Count; i++)
        {
            Rib a = _ribs[i], b = _ribs[i + 1];
            if (S.End == EndMode.Shatter && a.Ended) continue;
            float ka = EndK(a, now), kb = EndK(b, now);
            if (ka >= 1f && kb >= 1f) continue;

            Pose(a, now, ka, out Vector3 ai, out Vector3 ao, out float tha);
            Pose(b, now, kb, out Vector3 bi, out Vector3 bo, out float thb);
            Vector3 na = a.Normal, nb = b.Normal;
            Color cia = Fade(S.Inner, ka), cib = Fade(S.Inner, kb), coa = Fade(S.Outer, ka), cob = Fade(S.Outer, kb);

            // 上下の面と 2 つの縁で、厚みのある板にする（面ごとに頂点を分けて、角を立てる）
            Vector3 ai0 = ai + na * tha, ai1 = ai - na * tha;
            Vector3 bi0 = bi + nb * thb, bi1 = bi - nb * thb;
            Vector3 ao0 = ao + na * tha * S.OuterRatio, ao1 = ao - na * tha * S.OuterRatio;
            Vector3 bo0 = bo + nb * thb * S.OuterRatio, bo1 = bo - nb * thb * S.OuterRatio;
            Quad(ai0, bi0, bo0, ao0, cia, cib, cob, coa, 1f);       // 上
            Quad(ai1, ao1, bo1, bi1, cia, coa, cob, cib, 0.85f);    // 下
            Quad(ao0, bo0, bo1, ao1, coa, cob, cob, coa, 1.15f);    // 切っ先側の縁（明るく）
            Quad(ai0, ai1, bi1, bi0, cia, cia, cib, cib, 0.8f);     // つか側の縁

            // とげ（氷の結晶・炎の舌・垂れる毒）
            if (a.Spike > 0f)
            {
                float grow = Mathf.Clamp01((now - a.Born) / Mathf.Max(0.01f, S.GrowTime * 2f)) * (1f - ka);
                Vector3 baseMid = (ao + bo) * 0.5f;
                Vector3 outDir = (ao - ai).sqrMagnitude > 0.0001f ? (ao - ai).normalized : Vector3.up;
                Vector3 dir = S.SpikeDir.sqrMagnitude > 0.001f ? (S.SpikeDir.normalized * 0.75f + outDir * 0.25f).normalized : outDir;
                Vector3 tip = baseMid + dir * a.Spike * grow + (bo - ao) * 0.3f;
                Color ct = Fade(S.SpikeTip, ka);
                Tri(ao0, bo0, tip, coa, cob, ct, 1.2f);
                Tri(bo1, ao1, tip, cob, coa, ct, 0.9f);
                Tri(ao1, ao0, tip, coa, coa, ct, 1f);
                Tri(bo0, bo1, tip, cob, cob, ct, 1f);
            }
        }
        _mesh.Clear();
        _mesh.SetVertices(_v);
        _mesh.SetColors(_c);
        _mesh.SetTriangles(_t, 0);
        _mesh.RecalculateNormals();
        _mesh.RecalculateBounds();
    }

    /// <summary>骨の今の形: 伸びる → 止まる → （溶ける）細く薄くなって流れる。</summary>
    void Pose(in Rib r, float now, float k, out Vector3 inner, out Vector3 outer, out float th)
    {
        float g = Mathf.Clamp01((now - r.Born) / Mathf.Max(0.01f, S.GrowTime));
        g = 1f - (1f - g) * (1f - g);
        Vector3 drift = S.EndDrift * (k * k);
        inner = r.Inner + drift;
        outer = Vector3.Lerp(r.Inner, r.Outer, g * (1f - k * 0.5f)) + drift * 1.2f;
        th = S.Thickness * (1f - k);
    }

    static Color Fade(Color c, float k) { c.a *= 1f - k; return c; }

    /// <summary>見やすさ A・D: プレイヤーの手前で体に重なる頂点は薄く、全体も倍率で。</summary>
    Color Occlude(Color c, Vector3 worldPos)
    {
        float scale = S.AlphaScale > 0f ? S.AlphaScale : 1f;
        c.a *= ElementOcclusion.Fade(worldPos) * scale;
        return c;
    }

    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ca, Color cb, Color cc, Color cd, float shade)
    {
        Tri(a, b, c, ca, cb, cc, shade);
        Tri(a, c, d, ca, cc, cd, shade);
    }

    void Tri(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc, float shade)
    {
        // 表裏どちらから見ても見えるように両面（裏は頂点を分けて、法線が打ち消し合わないように）
        ca = Occlude(Shade(ca, shade), a); cb = Occlude(Shade(cb, shade), b); cc = Occlude(Shade(cc, shade), c);
        int i = _v.Count;
        _v.Add(a); _v.Add(b); _v.Add(c);
        _v.Add(a); _v.Add(c); _v.Add(b);
        _c.Add(ca); _c.Add(cb); _c.Add(cc);
        _c.Add(ca); _c.Add(cc); _c.Add(cb);
        for (int k = 0; k < 6; k++) _t.Add(i + k);
    }

    static Color Shade(Color c, float s) => new Color(Mathf.Clamp01(c.r * s), Mathf.Clamp01(c.g * s), Mathf.Clamp01(c.b * s), c.a);
}
