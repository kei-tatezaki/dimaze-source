using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 起き上がりの演出中、体が床にめり込まないように体ごと少しだけ持ち上げる（2026-10-21）。
///
/// 本人「右手が少し埋まってる」。起床クリップ（wakeUp.anim）は床の高さがゲームより約 5cm 低い前提で作られていて、
/// 倒れている間は胸が 5cm、右手の指が最大 9cm、膝をついたときの右膝が最大 10cm 床に入っていた。
/// クリップは触らず（本人「アニメーションをそのまま使ってほしい」）、見えている体の一番低い所を毎フレーム測り、
/// 立っているときと同じ沈み（baseline）より下がった分だけ、骨の根元（heroArmature）を上げる。
///
/// ・一番低い所は SkinnedMeshRenderer を焼いて測る（骨の位置だと指先や膝の肉の厚みが分からない）
/// ・持ち上げは maxLift まで。沈むときは追いつき、倒れている〜膝をついている間はほぼ下げない（足を上げた瞬間に体が上下しないように）
/// ・腰が立ち姿の高さまで上がったら、ゆっくり持ち上げを外す（終わりで段差が出ないように）
/// ・Animator が heroArmature の位置を書かない場合に備え、足した分を毎フレーム差し引いてから測り直す（累積しない）
/// ・外したら（演出の終わり）元の位置に戻す
/// </summary>
[DefaultExecutionOrder(200)] // PlayerProceduralBodyMotion(85) などが骨を書き終えた後
public sealed class WakeUpFloorContact : MonoBehaviour
{
    [Tooltip("立っているときの沈み（m、床からの高さ）。これより下がった分だけ持ち上げる。素の立ち姿でつま先が約 -0.03。")]
    public float baseline = -0.03f;

    [Tooltip("持ち上げる上限（m）。")]
    public float maxLift = 0.08f;

    [Tooltip("沈むときの追いつきの速さ。")]
    public float riseSharpness = 8f;

    [Tooltip("倒れている〜膝をついている間に戻す速さ。ごく遅くして、足を上げた瞬間などに体が上下しないようにする。")]
    public float lowPostureFallSharpness = 0.5f;

    [Tooltip("立ち上がった後に戻す速さ。")]
    public float standingFallSharpness = 3.5f;

    [Tooltip("腰（hips）が床からこの高さ（m）より上なら『立っている』とみなし、持ち上げを外していく。")]
    public float standingHipsHeight = 0.7f;

    [Tooltip("焼いた頂点を何個おきに見るか。")]
    [Min(1)] public int vertexStride = 3;

    Transform _armature;
    Transform _hips;
    Vector3 _baseLocal;
    Vector3 _lastAppliedLocal;
    bool _hasBase;
    float _lift;
    float _floorY;
    readonly List<SkinnedMeshRenderer> _renderers = new List<SkinnedMeshRenderer>();
    Mesh _baked;

    /// <summary>検証用: 今持ち上げている量（m）。</summary>
    public float CurrentLift => _lift;

    public static WakeUpFloorContact Attach(Transform playerRoot)
    {
        if (playerRoot == null) return null;
        var c = playerRoot.GetComponent<WakeUpFloorContact>();
        if (c == null) c = playerRoot.gameObject.AddComponent<WakeUpFloorContact>();
        c.Init(playerRoot);
        return c;
    }

    void Init(Transform playerRoot)
    {
        _armature = FindDeep(playerRoot, "heroArmature");
        _hips = FindDeep(playerRoot, "hips");
        _renderers.Clear();
        playerRoot.GetComponentsInChildren(false, _renderers);
        _floorY = playerRoot.position.y;
        if (Physics.Raycast(playerRoot.position + Vector3.up * 1.0f, Vector3.down, out RaycastHit hit, 3f, ~0, QueryTriggerInteraction.Ignore))
            _floorY = hit.point.y;
        _hasBase = false;
        _lift = 0f;
        if (_baked == null) _baked = new Mesh();
    }

    void LateUpdate()
    {
        if (_armature == null) return;

        // 足した分を外してから測る（Animator が位置を書いていれば、それがそのまま新しい基準）
        Vector3 cur = _armature.localPosition;
        if (_hasBase && (cur - _lastAppliedLocal).sqrMagnitude < 1e-12f) cur = _baseLocal;
        _baseLocal = cur;
        _hasBase = true;
        _armature.localPosition = _baseLocal;

        float lowest = MeasureLowest();
        float target = 0f;
        if (lowest < 9f)
            target = Mathf.Clamp(baseline - (lowest - _floorY), 0f, maxLift);

        bool standing = _hips != null && _hips.position.y - _floorY > standingHipsHeight;
        if (standing) target = 0f; // 立った後は足の上げ下げに付き合わない
        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        float sharp = target > _lift ? riseSharpness : (standing ? standingFallSharpness : lowPostureFallSharpness);
        float k = 1f - Mathf.Exp(-sharp * dt);
        _lift = Mathf.Lerp(_lift, target, k);

        Transform parent = _armature.parent;
        Vector3 localDelta = parent != null ? parent.InverseTransformVector(Vector3.up * _lift) : Vector3.up * _lift;
        _lastAppliedLocal = _baseLocal + localDelta;
        _armature.localPosition = _lastAppliedLocal;
    }

    float MeasureLowest()
    {
        float minY = 99f;
        for (int r = 0; r < _renderers.Count; r++)
        {
            SkinnedMeshRenderer smr = _renderers[r];
            // 隠している間（到着の幕など）も測る。見え始めた瞬間に体が持ち上がる動きを見せないため
            if (smr == null || !smr.enabled || !smr.gameObject.activeInHierarchy) continue;
            smr.BakeMesh(_baked, true);
            Vector3[] v = _baked.vertices;
            Matrix4x4 m = smr.transform.localToWorldMatrix;
            for (int i = 0; i < v.Length; i += vertexStride)
            {
                float y = m.MultiplyPoint3x4(v[i]).y;
                if (y < minY) minY = y;
            }
        }
        return minY;
    }

    void OnDisable() => Restore();
    void OnDestroy()
    {
        Restore();
        if (_baked != null) Destroy(_baked);
    }

    void Restore()
    {
        if (_armature != null && _hasBase)
            _armature.localPosition = _baseLocal;
        _lift = 0f;
        _hasBase = false;
    }

    static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform r = FindDeep(t.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }
}
