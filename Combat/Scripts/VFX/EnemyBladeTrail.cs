using UnityEngine;

/// <summary>
/// 敵の剣の刃先に TrailRenderer を張る。振りの間だけ AI から <see cref="SetEmitting"/> で出す。
/// プレイヤーの PlayerWeaponBladeTrail と同じ考え方（刃の軌道＝どこを斬ったかを見せる）。
/// 刃先は、刃のメッシュの長手（ローカル +Y）の手から遠い端。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyBladeTrail : MonoBehaviour
{
    [Tooltip("刃のメッシュ（MeshFilter 付き）。空なら名前で探す。")]
    [SerializeField] Transform blade;
    [SerializeField] string bladeName = "banja_blade";
    [SerializeField] Material trailMaterial;
    [SerializeField] Color startColor = new Color(1f, 0.35f, 0.25f, 0.9f);
    [SerializeField] Color endColor = new Color(1f, 0.1f, 0.05f, 0f);
    [SerializeField, Min(0.01f)] float time = 0.16f;
    [SerializeField, Min(0.001f)] float startWidth = 0.35f;
    [Tooltip("刃の根元寄りにもう 1 本張る（刃の面で見せる）。0 で無し。")]
    [SerializeField, Range(0f, 1f)] float innerAnchor01 = 0.45f;
    [Tooltip("止めてから描き終えるまでの余韻（秒）。")]
    [SerializeField, Min(0f)] float linger = 0.05f;

    TrailRenderer _tip, _inner;
    float _stopAt = -1f;

    void Awake()
    {
        if (blade == null)
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t.name == bladeName) { blade = t; break; }
        if (blade == null) return;
        MeshFilter mf = blade.GetComponent<MeshFilter>();
        Bounds b = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(Vector3.up * 0.5f, Vector3.one);
        Vector3 tip = b.center + Vector3.up * b.extents.y;
        Vector3 root = b.center - Vector3.up * b.extents.y;
        _tip = Make("BladeTrail_Tip", tip, startWidth);
        if (innerAnchor01 > 0f)
            _inner = Make("BladeTrail_Inner", Vector3.Lerp(root, tip, innerAnchor01), startWidth * 0.8f);
    }

    TrailRenderer Make(string n, Vector3 local, float width)
    {
        var go = new GameObject(n);
        go.transform.SetParent(blade, false);
        go.transform.localPosition = local;
        var tr = go.AddComponent<TrailRenderer>();
        tr.time = time;
        tr.minVertexDistance = 0.02f;
        tr.startWidth = width;
        tr.endWidth = 0f;
        tr.startColor = startColor;
        tr.endColor = endColor;
        tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        tr.receiveShadows = false;
        if (trailMaterial != null) tr.sharedMaterial = trailMaterial;
        tr.emitting = false;
        return tr;
    }

    public void SetEmitting(bool on)
    {
        if (_tip == null) return;
        if (on)
        {
            _stopAt = -1f;
            if (!_tip.emitting) { _tip.Clear(); if (_inner != null) _inner.Clear(); }
            _tip.emitting = true;
            if (_inner != null) _inner.emitting = true;
        }
        else if (_tip.emitting && _stopAt < 0f)
        {
            _stopAt = Time.time + linger;
        }
    }

    void Update()
    {
        if (_stopAt >= 0f && Time.time >= _stopAt)
        {
            _stopAt = -1f;
            if (_tip != null) _tip.emitting = false;
            if (_inner != null) _inner.emitting = false;
        }
    }
}
