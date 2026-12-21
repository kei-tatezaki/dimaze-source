using UnityEngine;

/// <summary>
/// 溜め中の照準線（ゼルダのガーディアン風）。2026-10-05。
///
/// 「なぜやられたか」を読めるようにする:
/// 1. 溜め中    ―― 目から標的へ細い赤い線を引き、標的の位置に輪が縮みながら追いかける（まだ追尾中）
/// 2. 固定の瞬間 ―― 輪がカチッと締まり、線が白く光って点滅を始める（もう動かしても当たる＝避けるなら今）
/// 3. 発射まで   ―― 点滅が速くなる（ガーディアンのピピピピ…）
/// 発射したら呼び出し側が消し、同じ線の上に太いビーム（LaserBeamVisual）が走る。
/// 線の太さは画面の高さ基準で下限を持つ。遠くても、真正面から見ても細くならない。
/// </summary>
public sealed class LaserSightTelegraph : MonoBehaviour
{
    const int RingSegments = 48;
    const float WarnScreenWidth = 0.0045f;
    const float LockScreenWidth = 0.0095f;

    static MaterialPropertyBlock s_block;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    LineRenderer _line, _ringOuter, _ringInner;
    Transform _dot;
    Renderer _dotRenderer;
    float _lockedAtTime = -1f;

    static readonly Color WarnColor = new Color(1f, 0.32f, 0.12f, 1f);
    static readonly Color LockColor = new Color(1f, 0.93f, 0.88f, 1f);
    static readonly Color LockRimColor = new Color(1f, 0.12f, 0.06f, 1f);

    public static LaserSightTelegraph Create(Material lineMaterial, Material flareMaterial)
    {
        var go = new GameObject("LaserSight");
        var sight = go.AddComponent<LaserSightTelegraph>();
        sight.Build(lineMaterial, flareMaterial);
        return sight;
    }

    void Build(Material lineMaterial, Material flareMaterial)
    {
        _line = CreateLine("Line", lineMaterial, 2);
        _ringOuter = CreateLine("RingOuter", lineMaterial, RingSegments + 1);
        _ringInner = CreateLine("RingInner", lineMaterial, RingSegments + 1);

        if (flareMaterial != null)
        {
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Dot";
            Collider col = quad.GetComponent<Collider>();
            if (col != null)
            {
                // 物理コールバック中は DestroyImmediate が禁止なので、無効化してから遅延 Destroy（無効化した時点で弾は当たらない）。
                col.enabled = false;
                Destroy(col);
            }
            quad.transform.SetParent(transform, false);
            _dotRenderer = quad.GetComponent<Renderer>();
            _dotRenderer.sharedMaterial = flareMaterial;
            _dotRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _dotRenderer.receiveShadows = false;
            _dot = quad.transform;
        }
    }

    /// <param name="muzzle">線の始点（目）。</param>
    /// <param name="aim">線の終点（狙っている点）。</param>
    /// <param name="progress01">溜めの進み。</param>
    /// <param name="locked">狙いが固定されたか。</param>
    /// <param name="sinceLock01">固定から発射までの進み（0..1）。点滅の速さに使う。</param>
    public void Tick(Vector3 muzzle, Vector3 aim, float progress01, float lockProgress01, bool locked, float sinceLock01)
    {
        if (locked && _lockedAtTime < 0f)
            _lockedAtTime = Time.time;

        Camera cam = Camera.main;
        float t = Time.time;

        Color lineColor;
        float alpha;
        float screenWidth;
        if (!locked)
        {
            lineColor = WarnColor;
            alpha = 0.55f + 0.15f * Mathf.Sin(t * 9f);
            screenWidth = WarnScreenWidth;
        }
        else
        {
            // ガーディアンの「ピピピピ」: 発射が近づくほど点滅が速い。
            float hz = Mathf.Lerp(6f, 26f, sinceLock01);
            bool on = Mathf.Repeat(t * hz, 1f) < 0.62f;
            lineColor = LockColor;
            alpha = on ? 1f : 0.22f;
            screenWidth = LockScreenWidth;
        }

        // 線: 目の少し先から標的まで。
        Vector3 toAim = aim - muzzle;
        float dist = toAim.magnitude;
        Vector3 start = dist > 0.01f ? muzzle + toAim / dist * 0.3f : muzzle;
        _line.SetPosition(0, start);
        _line.SetPosition(1, aim);
        _line.startWidth = WorldWidth(cam, start, screenWidth, 0.03f);
        _line.endWidth = WorldWidth(cam, aim, screenWidth, 0.02f);
        SetLineColor(_line, lineColor, alpha);

        // 輪: 固定までは縮みながら標的に寄る。固定の瞬間に一度膨らんでから締まる。
        float radius;
        if (!locked)
            radius = Mathf.Lerp(1.5f, 0.6f, Mathf.Clamp01(lockProgress01));
        else
        {
            float since = Time.time - _lockedAtTime;
            radius = 0.6f * (1f + 0.55f * Mathf.Exp(-since * 14f));
        }

        Vector3 facing = cam != null ? -cam.transform.forward : Vector3.up;
        UpdateRing(_ringOuter, aim, facing, radius, WorldWidth(cam, aim, locked ? 0.0085f : 0.0055f, 0.04f));
        UpdateRing(_ringInner, aim, facing, radius * 0.42f, WorldWidth(cam, aim, 0.0038f, 0.03f));
        Color ringColor = locked ? Color.Lerp(LockRimColor, LockColor, 0.4f) : WarnColor;
        SetLineColor(_ringOuter, ringColor, locked ? alpha : 0.6f);
        SetLineColor(_ringInner, ringColor, locked ? alpha : 0.35f);

        if (_dot != null)
        {
            _dot.position = aim;
            if (cam != null)
                _dot.rotation = Quaternion.LookRotation(_dot.position - cam.transform.position, cam.transform.up);
            _dot.localScale = Vector3.one * (locked ? 0.55f : 0.35f);
            SetQuadColor(_dotRenderer, locked ? LockColor : WarnColor, locked ? alpha : 0.7f);
        }
    }

    static float WorldWidth(Camera cam, Vector3 point, float screenFraction, float minWorld)
    {
        if (cam == null)
            return minWorld;
        float d = Mathf.Max(0.3f, Vector3.Dot(point - cam.transform.position, cam.transform.forward));
        return Mathf.Max(minWorld, 2f * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * screenFraction);
    }

    static void UpdateRing(LineRenderer ring, Vector3 center, Vector3 facing, float radius, float width)
    {
        Vector3 side = Vector3.Cross(facing, Mathf.Abs(Vector3.Dot(facing, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up).normalized;
        Vector3 up = Vector3.Cross(side, facing);
        for (int i = 0; i <= RingSegments; i++)
        {
            float a = i / (float)RingSegments * Mathf.PI * 2f;
            ring.SetPosition(i, center + (side * Mathf.Cos(a) + up * Mathf.Sin(a)) * radius);
        }

        ring.startWidth = width;
        ring.endWidth = width;
    }

    static void SetLineColor(LineRenderer line, Color color, float alpha)
    {
        color.a = Mathf.Clamp01(alpha);
        line.startColor = color;
        line.endColor = color;
    }

    static void SetQuadColor(Renderer r, Color color, float alpha)
    {
        if (r == null)
            return;
        s_block ??= new MaterialPropertyBlock();
        color *= 2.5f;
        color.a = alpha;
        r.GetPropertyBlock(s_block);
        s_block.SetColor(BaseColorId, color);
        r.SetPropertyBlock(s_block);
    }

    LineRenderer CreateLine(string name, Material material, int points)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = points;
        line.sharedMaterial = material;
        line.textureMode = LineTextureMode.Stretch;
        line.alignment = LineAlignment.View;
        line.numCapVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        return line;
    }
}
