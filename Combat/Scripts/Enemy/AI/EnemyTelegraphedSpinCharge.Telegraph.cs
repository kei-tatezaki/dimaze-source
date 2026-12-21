using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>突進（EnemyTelegraphedSpinCharge）の「予兆の見た目」部分: 体の色・地面の危険マーカー・突進の道筋（レーン）。フィールドと Unity のイベントは EnemyTelegraphedSpinCharge.cs。</summary>
public partial class EnemyTelegraphedSpinCharge
{
    void CacheTintRenderers()
    {
        _tintRenderers.Clear();
        _tintBaseColors.Clear();
        _tintBaseEmissions.Clear();
        _tintHadEmissionKeyword.Clear();
        Renderer[] rends = GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < rends.Length; i++)
        {
            Renderer r = rends[i];
            if (r == null || r is ParticleSystemRenderer)
                continue;
            if (r.GetComponentInParent<Canvas>() != null)
                continue;
            Material mat = r.material;
            if (mat == null)
                continue;
            _tintRenderers.Add(r);
            Color baseCol = Color.white;
            if (mat.HasProperty(BaseColorId))
                baseCol = mat.GetColor(BaseColorId);
            else if (mat.HasProperty(ColorId))
                baseCol = mat.GetColor(ColorId);
            _tintBaseColors.Add(baseCol);

            Color baseEmission = Color.black;
            bool hadEmission = false;
            if (mat.HasProperty(EmissionColorId))
            {
                baseEmission = mat.GetColor(EmissionColorId);
                hadEmission = mat.IsKeywordEnabled("_EMISSION");
            }

            _tintBaseEmissions.Add(baseEmission);
            _tintHadEmissionKeyword.Add(hadEmission);
        }
    }

    void ApplyTelegraphVisual(bool active, float intensity01)
    {
        // 属性の鎧をまとっている間は体の色を予兆色に寄せない（鎧の色が抜けて桃色に見えた。予兆は床の通り道で出ている）2026-10-22
        if (active)
        {
            if (_armor == null) _armor = GetComponent<EnemyElementArmor>();
            if (_armor != null && _armor.IsArmored)
                active = false;
        }
        // 風の突進は、風の巻き（WindRushHeroFx）と床の通り道が予兆になる。体を桃色に寄せると安っぽく見えた（2026-10-28）
        if (active && windRush && WindRushHeroFx.Enabled)
            active = false;
        intensity01 = Mathf.Clamp01(intensity01);
        for (int i = 0; i < _tintRenderers.Count; i++)
        {
            Renderer r = _tintRenderers[i];
            if (r == null)
                continue;
            Material mat = r.material;
            Color baseCol = _tintBaseColors[i];
            // 本体色は薄く寄せるだけ（地面マーカーが主予兆）。
            Color mixed = active
                ? Color.Lerp(baseCol, telegraphColor, 0.18f + 0.22f * intensity01)
                : baseCol;
            if (mat.HasProperty(BaseColorId))
                mat.SetColor(BaseColorId, mixed);
            if (mat.HasProperty(ColorId))
                mat.SetColor(ColorId, mixed);

            if (!mat.HasProperty(EmissionColorId))
                continue;

            Color baseEmission = _tintBaseEmissions[i];
            if (active)
            {
                // 既存発光を潰さず、予兆色を少し足すだけ。
                float add = 0.25f + 0.45f * intensity01;
                Color pulsed = baseEmission + telegraphColor * add;
                mat.EnableKeyword("_EMISSION");
                mat.SetColor(EmissionColorId, pulsed);
            }
            else
            {
                mat.SetColor(EmissionColorId, baseEmission);
                if (_tintHadEmissionKeyword[i])
                    mat.EnableKeyword("_EMISSION");
                else
                    mat.DisableKeyword("_EMISSION");
            }
        }
    }

    void EnsureGroundMarker(Vector3 world)
    {
        if (_groundMarker != null)
            return;

        _groundMarker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        _groundMarker.name = "SpinChargeAimMarker";
        Collider col = _groundMarker.GetComponent<Collider>();
        if (col != null)
            Destroy(col);

        _groundMarker.transform.position = new Vector3(world.x, transform.position.y + 0.04f, world.z);
        _groundMarker.transform.localScale = new Vector3(groundMarkerRadius * 2f, 0.04f, groundMarkerRadius * 2f);

        Renderer renderer = _groundMarker.GetComponent<Renderer>();
        if (renderer != null)
        {
            _groundMarkerMat = CreateDangerMarkerMaterial(0.78f);
            renderer.sharedMaterial = _groundMarkerMat;
        }
    }

    void EnsurePathMarker(Vector3 from, Vector3 to)
    {
        if (useExpandingLaneTelegraph)
        {
            EnsureLaneTelegraph(from, to);
            return;
        }

        if (_pathMarker != null)
            return;

        _pathMarker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        _pathMarker.name = "SpinChargePathMarker";
        Collider col = _pathMarker.GetComponent<Collider>();
        if (col != null)
            Destroy(col);

        Renderer renderer = _pathMarker.GetComponent<Renderer>();
        if (renderer != null)
        {
            _pathMarkerMat = CreateDangerMarkerMaterial(0.55f);
            renderer.sharedMaterial = _pathMarkerMat;
        }

        UpdatePathMarker(from, to);
    }

    /// <summary>
    /// 近接と同じ「輪郭＋塗りが満ちる」レーン。長さは突進の到達距離で固定なので、
    /// 溜め中に更新するのは位置と向きだけ。塗りは <see cref="SetLaneTelegraphFill01"/>。
    /// </summary>
    void EnsureLaneTelegraph(Vector3 from, Vector3 to)
    {
        if (_laneTelegraph != null)
        {
            UpdateLaneTelegraph(from, to);
            return;
        }

        Vector3 delta = to - from;
        delta.y = 0f;
        float len = delta.magnitude;
        if (len < 0.05f)
            return;

        _laneTelegraph = EnemyExpandingRangeTelegraph.SpawnRectangle(
            new Vector3(from.x, transform.position.y, from.z),
            delta / len,
            len,
            DashHitWidth(),
            laneTelegraphOutlineColor,
            laneTelegraphFillColor);
        _laneTelegraph.SetFill01(0f);
    }

    void UpdateLaneTelegraph(Vector3 from, Vector3 to)
    {
        if (_laneTelegraph == null)
            return;

        Vector3 delta = to - from;
        delta.y = 0f;
        if (delta.sqrMagnitude < 1e-4f)
            return;

        _laneTelegraph.SetWorldPose(
            new Vector3(from.x, transform.position.y, from.z),
            delta.normalized);
    }

    /// <summary>溜めの進行をそのまま塗りにする。1.0 になった瞬間が発進。</summary>
    void SetLaneTelegraphFill01(float fill01)
    {
        if (_laneTelegraph != null)
            _laneTelegraph.SetFill01(fill01);
    }

    void DisposeLaneTelegraph()
    {
        if (_laneTelegraph == null)
            return;

        _laneTelegraph.Dispose();
        _laneTelegraph = null;
    }

    /// <summary>
    /// 突進開始後もレーンを少し残す。所有権をこのコルーチンへ移すので、
    /// 次の溜めが作る新しいレーンと取り合わない。
    /// </summary>
    IEnumerator CoDisposeLaneTelegraphAfter(float seconds)
    {
        EnemyExpandingRangeTelegraph lane = _laneTelegraph;
        _laneTelegraph = null;
        if (lane == null)
            yield break;

        float end = Time.time + Mathf.Max(0.02f, seconds);
        while (Time.time < end && lane != null)
            yield return null;

        if (lane != null)
            lane.Dispose();
    }

    void UpdatePathMarker(Vector3 from, Vector3 to)
    {
        if (useExpandingLaneTelegraph)
        {
            UpdateLaneTelegraph(from, to);
            return;
        }

        if (_pathMarker == null)
            return;

        Vector3 a = from;
        Vector3 b = to;
        a.y = transform.position.y + 0.035f;
        b.y = a.y;
        Vector3 delta = b - a;
        delta.y = 0f;
        float len = delta.magnitude;
        if (len < 0.05f)
        {
            DestroyPathMarker();
            return;
        }

        _pathMarker.SetActive(true);
        _pathMarker.transform.position = a + delta * 0.5f;
        _pathMarker.transform.rotation = Quaternion.LookRotation(delta / len, Vector3.up);
        _pathMarker.transform.localScale = new Vector3(DashHitWidth(), 0.03f, len);
    }

    Material CreateDangerMarkerMaterial(float alpha)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null || shader.name == "Hidden/InternalErrorShader")
            shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null || shader.name == "Hidden/InternalErrorShader")
            shader = Shader.Find("Standard");

        Material mat = new Material(shader);
        Color c = telegraphColor;
        c.a = Mathf.Clamp01(alpha);
        if (mat.HasProperty(BaseColorId))
            mat.SetColor(BaseColorId, c);
        if (mat.HasProperty(ColorId))
            mat.SetColor(ColorId, c);
        if (mat.HasProperty(EmissionColorId))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor(EmissionColorId, telegraphColor * 1.6f);
        }

        return mat;
    }

    void DestroyGroundMarker()
    {
        if (_groundMarker != null)
        {
            Destroy(_groundMarker);
            _groundMarker = null;
        }

        if (_groundMarkerMat != null)
        {
            Destroy(_groundMarkerMat);
            _groundMarkerMat = null;
        }
    }

    /// <summary>
    /// 突進中もレーンを床に残し、フェードして消す。
    /// 呼んだ時点で _pathMarker / _pathMarkerMat の所有権をこのコルーチンへ移すため、
    /// 以降の DestroyPathMarker や次の溜めと取り合わない。
    /// </summary>
    IEnumerator CoFadeOutPathMarker()
    {
        GameObject marker = _pathMarker;
        Material mat = _pathMarkerMat;
        _pathMarker = null;
        _pathMarkerMat = null;

        if (marker == null || mat == null)
        {
            if (marker != null)
                Destroy(marker);
            if (mat != null)
                Destroy(mat);
            yield break;
        }

        float startAlpha = GetMarkerAlpha(mat);
        float duration = Mathf.Max(0.05f, pathMarkerDashFadeSeconds);
        float elapsed = 0f;

        while (elapsed < duration && marker != null && mat != null)
        {
            elapsed += Time.deltaTime;
            SetMarkerAlpha(mat, Mathf.Lerp(startAlpha, 0f, elapsed / duration));
            yield return null;
        }

        if (marker != null)
            Destroy(marker);
        if (mat != null)
            Destroy(mat);
    }

    static float GetMarkerAlpha(Material mat)
    {
        if (mat == null)
            return 0f;

        if (mat.HasProperty(BaseColorId))
            return mat.GetColor(BaseColorId).a;
        if (mat.HasProperty(ColorId))
            return mat.GetColor(ColorId).a;

        return 0.55f;
    }

    static void SetMarkerAlpha(Material mat, float alpha)
    {
        if (mat == null)
            return;

        alpha = Mathf.Clamp01(alpha);

        if (mat.HasProperty(BaseColorId))
        {
            Color c = mat.GetColor(BaseColorId);
            c.a = alpha;
            mat.SetColor(BaseColorId, c);
        }

        if (mat.HasProperty(ColorId))
        {
            Color c = mat.GetColor(ColorId);
            c.a = alpha;
            mat.SetColor(ColorId, c);
        }
    }

    void DestroyPathMarker()
    {
        DisposeLaneTelegraph();

        if (_pathMarker != null)
        {
            Destroy(_pathMarker);
            _pathMarker = null;
        }

        if (_pathMarkerMat != null)
        {
            Destroy(_pathMarkerMat);
            _pathMarkerMat = null;
        }
    }
}
