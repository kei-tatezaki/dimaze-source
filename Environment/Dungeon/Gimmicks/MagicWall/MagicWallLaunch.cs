using System;
using UnityEngine;

/// <summary>
/// 魔法壁を手のひらから置き場所へ押し出す見た目（2026-11-04）。
/// 手のひらの前の小さな壁が、正面へ飛びながら本物の大きさまで広がり、着いた所で本物の壁を立てる。
/// 当たり判定は無い（見た目だけ）。着いたときに <c>onArrive</c> を呼ぶ。
/// </summary>
public sealed class MagicWallLaunch : MonoBehaviour
{
    static readonly int TilingId = Shader.PropertyToID("_Tiling");
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int PulseId = Shader.PropertyToID("_Pulse");
    static readonly int PullId = Shader.PropertyToID("_Pull");

    Vector3 _fromPos, _toPos, _fromScale, _toScale;
    Quaternion _fromRot, _toRot;
    float _seconds, _t, _alpha;
    Action _onArrive;
    MeshRenderer _renderer;
    MaterialPropertyBlock _block;

    /// <summary>板（中心が原点の 1×1 の四角）を from から to へ動かす。scale は (幅, 高さ, 1)。</summary>
    public static MagicWallLaunch Begin(Material material, Vector3 fromCenter, Quaternion fromRot, Vector2 fromSize,
        Vector3 toCenter, Quaternion toRot, Vector2 toSize, float seconds, float alpha, Action onArrive)
    {
        if (material == null || seconds <= 0f)
        {
            onArrive?.Invoke();
            return null;
        }

        var go = new GameObject("MagicWallLaunch");
        var filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        var launch = go.AddComponent<MagicWallLaunch>();
        launch._renderer = renderer;
        launch._block = new MaterialPropertyBlock();
        launch._fromPos = fromCenter;
        launch._toPos = toCenter;
        launch._fromRot = fromRot;
        launch._toRot = toRot;
        launch._fromScale = new Vector3(fromSize.x, fromSize.y, 1f);
        launch._toScale = new Vector3(toSize.x, toSize.y, 1f);
        launch._seconds = seconds;
        launch._alpha = alpha;
        launch._onArrive = onArrive;
        launch.Apply(0f);
        return launch;
    }

    void Update()
    {
        _t += GameplayWorldPause.DeltaTime;
        float k = Mathf.Clamp01(_t / _seconds);
        Apply(k);
        if (k < 1f)
            return;

        Action arrive = _onArrive;
        _onArrive = null;
        Destroy(gameObject);
        arrive?.Invoke();
    }

    void Apply(float k)
    {
        // 押し出した瞬間が一番速く、着く手前でゆるむ（勢いよく飛んで、ぴたっと止まる）。
        float e = 1f - (1f - k) * (1f - k) * (1f - k);
        transform.SetPositionAndRotation(Vector3.LerpUnclamped(_fromPos, _toPos, e), Quaternion.Slerp(_fromRot, _toRot, e));
        Vector3 scale = Vector3.LerpUnclamped(_fromScale, _toScale, e);
        transform.localScale = scale;

        _renderer.GetPropertyBlock(_block);
        _block.SetVector(TilingId, new Vector4(scale.x, scale.y, 0f, 0f));
        _block.SetFloat(AlphaId, _alpha);
        _block.SetFloat(PulseId, 2f);
        _block.SetFloat(PullId, 0f);
        _renderer.SetPropertyBlock(_block);
    }

    void OnDestroy()
    {
        // 途中で消されても（シーンの切り替えなど）壁は立てない。
        _onArrive = null;
    }
}
