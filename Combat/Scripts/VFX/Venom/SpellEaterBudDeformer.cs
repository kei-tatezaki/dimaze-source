using UnityEngine;

/// <summary>
/// スペルイーターのつぼみ（Tripo の 1 枚のメッシュ）を、花びらごとに震わせたり開いたりする（2026-11-05）。
/// <para>
/// つぼみは花びらが分かれていない 1 つの殻なので、頂点ごとに「どの花びらか」と「付け根からの高さ」を求めて、
/// 付け根の輪のまわりに外へ倒す。合わせ目（溝）ほど倒れにくくして、花びらの形が出るようにする。
/// 合わせ目は伸びて膜のようになる（化け物のつぼみなのでそのままにしてある）。
/// </para>
/// 使い方: つぼみのインスタンスに付けて、<see cref="Open"/>（0＝閉じる、1＝大きく開く、負＝すぼめる）と
/// <see cref="Shiver"/>（0〜1、震え）を毎コマ入れる。メッシュは読み取り可にしておくこと。
/// </summary>
[DefaultExecutionOrder(32300)]
public sealed class SpellEaterBudDeformer : MonoBehaviour
{
    [Tooltip("0＝閉じたまま、1＝大きく開く。負ならすぼめる。")]
    public float Open;
    [Tooltip("0〜1。花びらが小刻みに震える。")]
    public float Shiver;
    [Tooltip("1 で花びらが約 60° 外へ倒れる。")]
    public float maxOpenDegrees = 62f;

    // つぼみの模型の座標（読み取ったメッシュ、y が上・高さ約 0.98）での値
    // 上から見た花びらの合わせ目の向き（度、atan2(z, x)）。r=0.15 の高さの谷から求めた
    static readonly float[] Seams = { 35f, 100f, 155f, 215f, 270f, 335f };
    const float HingeY = 0.42f;      // 付け根の輪の高さ（いちばん膨らんだ所の少し下）
    const float HingeR = 0.43f;
    const float BlendY = 0.22f;      // 付け根からこの高さまでで、倒れる量が 0→1 になる

    Mesh _mesh;
    Vector3[] _base, _baseN, _pos, _nrm;
    float[] _w;          // 花びらの真ん中ほど 1、合わせ目で 0
    float[] _s;          // 付け根より上ほど 1
    byte[] _sector;
    Vector3[] _rd;       // 外向き（水平）
    float _sign = 1f;
    float _lastOpen = float.NaN, _lastShiver = float.NaN;
    bool _ok;
    readonly float[] _shake = new float[Seams.Length];

    void Awake() => Init();

    void Init()
    {
        if (_ok) return;
        var mf = GetComponentInChildren<MeshFilter>(true);
        if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable)
            return;
        _mesh = Instantiate(mf.sharedMesh);
        _mesh.name = mf.sharedMesh.name + "_Deform";
        _mesh.MarkDynamic();
        mf.sharedMesh = _mesh;
        _base = _mesh.vertices;
        _baseN = _mesh.normals;
        int n = _base.Length;
        _pos = new Vector3[n];
        _nrm = new Vector3[n];
        _w = new float[n];
        _s = new float[n];
        _sector = new byte[n];
        _rd = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 p = _base[i];
            Vector2 xz = new Vector2(p.x, p.z);
            float r = xz.magnitude;
            _rd[i] = r > 1e-4f ? new Vector3(p.x / r, 0f, p.z / r) : Vector3.zero;
            float a = Mathf.Atan2(p.z, p.x) * Mathf.Rad2Deg;
            if (a < 0f) a += 360f;
            float dMin = 999f; int sec = 0;
            for (int k = 0; k < Seams.Length; k++)
            {
                float d = Mathf.Abs(Mathf.DeltaAngle(a, Seams[k]));
                if (d < dMin) dMin = d;
            }
            // どの花びらか（合わせ目と合わせ目の間）
            for (int k = 0; k < Seams.Length; k++)
            {
                float a0 = Seams[k], a1 = Seams[(k + 1) % Seams.Length];
                float span = Mathf.Repeat(a1 - a0, 360f);
                if (Mathf.Repeat(a - a0, 360f) < span) { sec = k; break; }
            }
            _sector[i] = (byte)sec;
            float w = Mathf.Clamp01(dMin / 20f);
            _w[i] = Mathf.Lerp(0.25f, 1f, w * w * (3f - 2f * w));   // 合わせ目も少しは倒す（裂けて見えないように）
            float s = Mathf.Clamp01((p.y - HingeY) / BlendY);
            // 真上の合わせ目の集まる所（中心の近く）は倒しすぎない。全部倒すと殻の天井が平たい膜に伸びる
            float rc = Mathf.Clamp01(r / 0.32f);
            _s[i] = s * s * (3f - 2f * s) * Mathf.Lerp(0.35f, 1f, rc * rc * (3f - 2f * rc));
        }
        // 正の角度で上の点が外へ倒れる向きを決める
        Vector3 t0 = Vector3.Cross(Vector3.up, Vector3.right);
        _sign = Vector3.Dot(Quaternion.AngleAxis(10f, t0) * Vector3.up, Vector3.right) > 0f ? 1f : -1f;
        var b = _mesh.bounds; b.Expand(1.2f); _mesh.bounds = b;   // 開いても欠けないように
        _ok = true;
    }

    void LateUpdate()
    {
        if (!_ok) return;
        float open = Open, shiver = Mathf.Clamp01(Shiver);
        if (Mathf.Abs(open) < 1e-4f && shiver < 1e-4f)
        {
            if (!(Mathf.Abs(_lastOpen) < 1e-4f && _lastShiver < 1e-4f))
            {
                _mesh.vertices = _base;
                _mesh.normals = _baseN;
            }
            _lastOpen = 0f; _lastShiver = 0f;
            return;
        }
        _lastOpen = open; _lastShiver = shiver;
        float time = Time.unscaledTime;
        // 花びらごとの震え（それぞれ違う速さ・向き）
        var shake = _shake;
        for (int k = 0; k < Seams.Length; k++)
            shake[k] = shiver * 7f * (Mathf.Sin(time * (41f + k * 5.3f) + k * 1.9f) * 0.7f + Mathf.Sin(time * (67f + k * 3.1f) + k) * 0.3f);
        Vector3 up = Vector3.up;
        for (int i = 0; i < _base.Length; i++)
        {
            float s = _s[i];
            if (s <= 0f || _rd[i] == Vector3.zero)
            {
                _pos[i] = _base[i];
                _nrm[i] = _baseN[i];
                continue;
            }
            float deg = (open * maxOpenDegrees * _w[i] + shake[_sector[i]]) * s * _sign;
            Vector3 rd = _rd[i];
            Vector3 axis = new Vector3(rd.z, 0f, -rd.x);   // 輪の接線
            Vector3 hinge = new Vector3(rd.x * HingeR, HingeY, rd.z * HingeR);
            Quaternion q = Quaternion.AngleAxis(deg, axis);
            _pos[i] = hinge + q * (_base[i] - hinge);
            _nrm[i] = q * _baseN[i];
        }
        _mesh.vertices = _pos;
        _mesh.normals = _nrm;
    }

    void OnDestroy()
    {
        if (_mesh != null) Destroy(_mesh);
    }
}
