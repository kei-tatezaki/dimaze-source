using UnityEngine;

/// <summary>
/// 刀の鞘（左の腰）。2026-10-09 自分「左腰＋自動でよける」。
/// ・普段は腰の骨（hips）の子として左腰に差す（刃が上、柄は体の前へ）。左手は使わない（スキルで使うため）
/// ・腕や脚が鞘・柄に近づいたら、鯉口を中心に少し回す・外へずらして逃げる（毎フレーム小さな総当たり＋ばねでなめらかに）
/// ・攻撃アニメ（構え・抜刀・納刀）の間は Avoid を止め、アニメ側が鞘を動かす
/// 置き方は Blender で 13 本の既存アニメに当てて決めた（claude/katana_anim_process_log.md 工程 2・WORKLOG 06:05）。
/// 鞘のメッシュ（Katana_Saya.mesh）は刀のメッシュから x に 0.181 ずれて作られているので、子でずらして合わせる。
/// このオブジェクト自身の座標＝鞘に納まった刀の座標（刀のメッシュを単位行列で置けば鞘にぴったり入る）。
/// </summary>
[DefaultExecutionOrder(500)]
public class KatanaSaya : MonoBehaviour
{
    [SerializeField] Mesh sayaMesh;
    [SerializeField] Material sayaMaterial;
    [Tooltip("鞘のメッシュを刀に合わせるずらし（刀のローカル）。")]
    [SerializeField] Vector3 sayaMeshOffset = new Vector3(0.209f, 0f, 0f);   // 2026-10-10 0.181 → 0.209: 納めたとき刃が鞘の中心から刃の側へ 1.4cm ずれて 0.7cm はみ出ていた（自分「横にちょっとはみ出てる」）
    [Tooltip("腰の骨（hips）から見た置き方。2026-10-10: 打刀の差し方（刃を上・鯉口は帯の高さで腹の左前・鞘は腰に沿って後ろ斜め下へ・左腕と体の間を通す）に合わせ、hero_idle/walk/run の胴と脚にめり込まないように体のメッシュに当てて求めた。")]
    [SerializeField] Vector3 hipLocalPosition = new Vector3(-0.001141f, -0.000541f, -0.001941f);
    [SerializeField] Quaternion hipLocalRotation = new Quaternion(0.309192f, 0.556491f, 0.520958f, 0.568613f);
    [Tooltip("刀・鞘の大きさ（ワールド）。刀の装備と同じ 0.5。")]
    [SerializeField] float worldScale = 0.5f;

    [Header("自動でよける")]
    [Tooltip("OFF（2026-10-09）: 総当たりでよけると鞘が飛ぶので止めた。鞘の動きはアニメ（hips/SayaSocket）が持つ。")]
    [SerializeField] bool avoid = false;
    [Tooltip("よける向きの候補（度）。鞘の刃の軸まわり＝横へ振る、鞘の平の軸まわり＝上下へ振る。")]
    [SerializeField] float[] swingSide = { -30f, -15f, 0f, 15f, 30f, 45f };
    [SerializeField] float[] swingUpDown = { -20f, -10f, 0f, 10f, 20f, 30f, 40f };
    [Tooltip("外へずらす量（m）の候補。")]
    [SerializeField] float[] slideOut = { 0f, 0.04f, 0.08f };
    [SerializeField] float[] slideUp = { 0f, 0.05f };
    [Tooltip("体と鞘の間に空ける隙間（m）。")]
    [SerializeField] float margin = 0.03f;
    [Tooltip("ばねの速さ（Hz）。")]
    [SerializeField] float followHz = 6f;

    static readonly (string a, string b, float r)[] Segs =
    {
        ("thigh.L", "shin.L", 0.105f), ("thigh.R", "shin.R", 0.105f), ("shin.L", "foot.L", 0.07f), ("shin.R", "foot.R", 0.07f),
        ("hips", "chest", 0.16f),
        ("upper_arm.L", "forearm.L", 0.06f), ("forearm.L", "hand.L", 0.05f), ("hand.L", "MF.L", 0.05f),
        ("upper_arm.R", "forearm.R", 0.06f), ("forearm.R", "hand.R", 0.05f), ("hand.R", "MF.R", 0.05f),
    };

    public const string SocketName = "SayaSocket";
    Transform hips;
    Transform[] segA, segB;
    Vector3[] centerline;
    Transform meshTf;
    Vector4 cur, curVel;   // (横, 上下, 外, 上) のいまの値
    public bool Avoid { get => avoid; set => avoid = value; }
    public Transform SheathFrame => transform;

    public static KatanaSaya Spawn(Transform ownerRoot, Mesh mesh, Material mat)
    {
        var hips = FindDeep(ownerRoot, "hips");
        if (hips == null) return null;
        // 名前は Blender の書き出しと同じ "SayaSocket"（hips の子）。刀のアニメが鞘の位置を毎コマ持っているので、
        // 同じ道（.../hips/SayaSocket）に置けばアニメがそのまま鞘を動かす。刀以外のアニメでは Animator が初期値（下の置き方）に戻す。
        // 前の鞘（装備し直したとき、Destroy はフレームの最後なのでまだ残っている）がいると、
        // Rebind が同じ名前の古い方に結び付き、古い方が消えたあと鞘がアニメで動かなくなった（2026-10-10）。先に名前を変えて外す
        for (int i = hips.childCount - 1; i >= 0; i--)
        {
            var old = hips.GetChild(i);
            if (old.name != SocketName) continue;
            old.name = SocketName + "_old";
            old.SetParent(null, true);
            Object.Destroy(old.gameObject);
        }
        var go = new GameObject(SocketName);
        var s = go.AddComponent<KatanaSaya>();
        s.sayaMesh = mesh; s.sayaMaterial = mat;
        s.Init(ownerRoot, hips);
        var anim = ownerRoot.GetComponentInChildren<Animator>();
        if (anim != null) anim.Rebind();   // 新しく作った SayaSocket をアニメに結び付ける（初期値＝いまの置き方）
        return s;
    }

    public void Init(Transform ownerRoot, Transform hipsBone)
    {
        hips = hipsBone;
        transform.SetParent(hips, false);
        transform.localPosition = hipLocalPosition;
        transform.localRotation = hipLocalRotation;
        transform.localScale = Vector3.one * (worldScale / Mathf.Max(1e-5f, hips.lossyScale.x));

        var m = new GameObject("SayaMesh");
        meshTf = m.transform;
        meshTf.SetParent(transform, false);
        meshTf.localPosition = sayaMeshOffset;
        m.AddComponent<MeshFilter>().sharedMesh = sayaMesh;
        m.AddComponent<MeshRenderer>().sharedMaterial = sayaMaterial;

        segA = new Transform[Segs.Length]; segB = new Transform[Segs.Length];
        for (int i = 0; i < Segs.Length; i++)
        {
            segA[i] = FindDeep(ownerRoot, Segs[i].a);
            segB[i] = FindDeep(ownerRoot, Segs[i].b);
        }
        // 鞘と柄の中心線（刀のローカル）
        var list = new System.Collections.Generic.List<Vector3>();
        for (int i = 0; i < 17; i++) { float y = 0.05f + 0.1f * i; list.Add(new Vector3(-(0.039f - 0.039f * y / 1.7f), y, 0f)); }
        foreach (float y in new[] { -0.08f, -0.2f, -0.32f, -0.44f, -0.54f }) list.Add(new Vector3(-0.015f, y, 0f));
        centerline = list.ToArray();
    }

    void LateUpdate()
    {
        if (hips == null) return;
        // 位置と向きはアニメ（または Animator が戻す初期値）のまま。大きさだけはアニメの値（0.5）を世界の大きさに直す
        transform.localScale = Vector3.one * (worldScale / Mathf.Max(1e-5f, hips.lossyScale.x));
        if (!avoid) return;
        Vector4 target = Vector4.zero;
        if (avoid)
            target = Solve();
        // ばね（臨界減衰）でなめらかに
        float dt = Mathf.Max(1e-4f, Time.deltaTime);
        float w = 2f * Mathf.PI * followHz;
        Vector4 acc = w * w * (target - cur) - 2f * w * curVel;
        curVel += acc * dt;
        cur += curVel * dt;
        Apply(cur);
    }

    void Apply(Vector4 p)
    {
        if (p.sqrMagnitude < 1e-8f && cur.sqrMagnitude < 1e-8f) return;   // よけていないときはアニメの置き方を残す
        transform.localPosition = hipLocalPosition;
        transform.localRotation = hipLocalRotation;
        if (p.sqrMagnitude < 1e-8f) return;
        // 鞘の座標: x = 刃の向き（-x が刃）、y = 切っ先、z = 平の法線
        Quaternion q = transform.rotation;
        Quaternion swing = Quaternion.AngleAxis(p.y, q * Vector3.forward) * Quaternion.AngleAxis(p.x, q * Vector3.right);
        Vector3 pos = transform.position + (q * Vector3.forward) * (-p.z) + (q * Vector3.left) * p.w;
        transform.SetPositionAndRotation(pos, swing * q);
    }

    Vector4 Solve()
    {
        // まず今の置き方で当たっていなければ何もしない
        Apply(Vector4.zero);
        float basePen = Penetration();
        if (basePen <= 0f) return Vector4.zero;
        Vector4 best = Vector4.zero; float bestCost = float.MaxValue;
        foreach (float sx in swingSide)
        foreach (float ud in swingUpDown)
        foreach (float so in slideOut)
        foreach (float su in slideUp)
        {
            var c = new Vector4(sx, ud, so, su);
            Apply(c);
            float pen = Penetration();
            float dev = Mathf.Sqrt(sx * sx + ud * ud) + 300f * (so + su);
            // 前のフレームの答えに近いものを少しだけ優先（ばたつかないように）
            float stick = 0.2f * Vector4.Distance(c, cur);
            float cost = pen * 1000f + dev + stick;
            if (cost < bestCost) { bestCost = cost; best = c; }
        }
        return best;
    }

    float Penetration()
    {
        float tot = 0f;
        Matrix4x4 m = transform.localToWorldMatrix;
        for (int k = 0; k < centerline.Length; k++)
        {
            Vector3 p = m.MultiplyPoint3x4(centerline[k]);
            for (int i = 0; i < Segs.Length; i++)
            {
                if (segA[i] == null || segB[i] == null) continue;
                Vector3 a = segA[i].position, b = segB[i].position, ab = b - a;
                float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-8f, ab.sqrMagnitude));
                float d = Vector3.Distance(p, a + ab * t);
                float ex = Segs[i].r + margin - d;
                if (ex > 0f) tot += ex;
            }
        }
        return tot;
    }

    static Transform FindDeep(Transform root, string n)
    {
        if (root.name == n) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var r = FindDeep(root.GetChild(i), n);
            if (r != null) return r;
        }
        return null;
    }
}
