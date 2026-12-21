using UnityEngine;

/// <summary>
/// スペルイーターの届く範囲を、足もとの輪で見せる（2026-11-19）。
/// 本人「範囲内なら右クリックで食べに行く。範囲がはっきり見えてほしい」。
/// 内側の実線 = 口が届く距離。外側の点線 = 妖精・魂が吸い込まれる距離。
/// 食べられる物が近いと浮かび上がり、範囲内にあると脈打つ。クールダウン中は灰色で薄い（今は撃てない）。
/// スキルが <see cref="Ensure"/> で作る。プレハブ・アセットは使わない（コードで線を組む）。
/// </summary>
[DisallowMultipleComponent]
public sealed class SpellEaterRangeRing : MonoBehaviour
{
    /// <summary>OFF で輪を出さない。</summary>
    public static bool Enabled = true;

    const int Segments = 72;      // 実線の輪の分割
    const int Dashes = 36;        // 点線の数
    const int DashPoints = 4;     // 点線 1 本の点の数
    const float LineWidth = 0.11f;
    const float FadeSeconds = 0.15f;
    const float NearExtraMeters = 6f;   // 範囲の外でも、これだけ近くに食べられる物があれば薄く見せる
    const float AlphaNear = 0.35f;
    const float AlphaInside = 0.9f;
    const float CooldownFactor = 0.4f;

    // スペルイーターの紫（PlayerDrainHoleSkill.Stomach.cs の巨大化の光と同じ色）
    static readonly Color Violet = new Color(0.85f, 0.55f, 1f);
    static readonly Color Grey = new Color(0.6f, 0.6f, 0.66f);

    static SpellEaterRangeRing s_instance;

    PlayerDrainHoleSkill _hole;
    LineRenderer _inner;
    LineRenderer[] _dashes;
    Material _mat;
    float _alpha;
    float _grey;
    float _builtInner = -1f, _builtOuter = -1f, _builtCone = -1f;
    const int EdgeDashes = 7;   // 扇の両端の線も点線（片側の本数）
    LineRenderer[] _edges;

    /// <summary>まだ無ければ作る。毎フレーム呼んでよい（あれば参照を渡し直すだけ）。</summary>
    public static void Ensure(PlayerDrainHoleSkill hole)
    {
        if (!Enabled || hole == null)
            return;
        if (s_instance != null)
        {
            s_instance._hole = hole;
            return;
        }
        // DontSave は付けない: 付けると Play を止めても消えず、前の Play の輪がエディタに残り続けた（2026-11-19）
        var go = new GameObject("SpellEaterRangeRing");
        var ring = go.AddComponent<SpellEaterRangeRing>();
        ring._hole = hole;
        ring.Build();
        s_instance = ring;
    }

    void Build()
    {
        // 線の材質は MagicStake / MagicStakeGrapple と同じ Sprites/Default（頂点色の透明が効く）
        _mat = new Material(Shader.Find("Sprites/Default")) { name = "SpellEaterRangeRing", hideFlags = HideFlags.DontSave };

        _inner = NewLine("Inner", Segments, false);
        _edges = new LineRenderer[EdgeDashes * 2];
        for (int i = 0; i < _edges.Length; i++)
            _edges[i] = NewLine("Edge" + i, 2, false);
        _dashes = new LineRenderer[Dashes];
        for (int i = 0; i < Dashes; i++)
            _dashes[i] = NewLine("Dash" + i, DashPoints, false);
        SetAlpha(0f);
    }

    LineRenderer NewLine(string lineName, int points, bool loop)
    {
        var go = new GameObject(lineName);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = _mat;
        lr.useWorldSpace = false;
        lr.loop = loop;
        lr.positionCount = points;
        lr.widthMultiplier = LineWidth;
        lr.numCapVertices = 0;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.enabled = false;
        return lr;
    }

    void OnDestroy()
    {
        if (s_instance == this) s_instance = null;
        if (_mat != null) Destroy(_mat);
    }

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;
        PlayerDrainHoleSkill h = _hole;
        bool wanted = Enabled && h != null && h.isActiveAndEnabled && h.AutoAimEnabled && h.IsUsable
            && !h.AutoAimOwnerDead && !h.IsCharging && !h.IsNetActive
            && UiCursorPolicy.IsMoveMode && !PlayerInputModeState.IsCinematicBlockActive && !ItemBoxUI.IsInventoryOpen;

        float target = 0f;
        bool cooling = false;
        if (wanted)
        {
            if (h.AutoAimTargetInRange)
                target = AlphaInside * (0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 3f));   // ゆっくり脈打つ
            else if (h.AutoAimNearestEatableDistance <= h.AutoAimSuctionRadius + NearExtraMeters)
                target = AlphaNear;
            cooling = h.CooldownRemainingSeconds > 0.001f;
            if (cooling)
                target *= CooldownFactor;
        }

        _alpha = Mathf.MoveTowards(_alpha, target, dt / FadeSeconds);
        _grey = Mathf.MoveTowards(_grey, cooling ? 1f : 0f, dt / FadeSeconds);

        if (_alpha <= 0.002f)
        {
            SetVisible(false);
            return;
        }

        // 足もとに平らに置く。扇の真ん中はカメラの前（2026-11-19 前方の扇にした）
        transform.SetPositionAndRotation(h.transform.position + Vector3.up * 0.05f, Quaternion.LookRotation(h.AutoAimForward, Vector3.up));
        Rebuild(h.AutoAimBiteRadius, h.AutoAimSuctionRadius, h.AutoAimConeDegrees);
        SetVisible(true);
        SetAlpha(_alpha);
    }

    void SetVisible(bool on)
    {
        if (_inner == null) return;
        if (_inner.enabled == on) return;
        _inner.enabled = on;
        for (int i = 0; i < _edges.Length; i++)
            _edges[i].enabled = on;
        for (int i = 0; i < _dashes.Length; i++)
            _dashes[i].enabled = on;
    }

    void SetAlpha(float a)
    {
        if (_inner == null) return;
        Color c = Color.Lerp(Violet, Grey, _grey);
        Color inner = new Color(c.r, c.g, c.b, a);
        Color outer = new Color(c.r, c.g, c.b, a * 0.8f);
        _inner.startColor = _inner.endColor = inner;
        for (int i = 0; i < _edges.Length; i++)
            _edges[i].startColor = _edges[i].endColor = outer;
        for (int i = 0; i < _dashes.Length; i++)
            _dashes[i].startColor = _dashes[i].endColor = outer;
    }

    /// <summary>半径が変わった時だけ点を組み直す（枝を上げると届く距離が変わる）。</summary>
    void Rebuild(float innerRadius, float outerRadius, float coneDegrees)
    {
        if (Mathf.Abs(innerRadius - _builtInner) <= 0.01f && Mathf.Abs(outerRadius - _builtOuter) <= 0.01f
            && Mathf.Abs(coneDegrees - _builtCone) <= 0.1f)
            return;
        _builtInner = innerRadius; _builtOuter = outerRadius; _builtCone = coneDegrees;

        // 扇: 前（+Z）を真ん中に、左右へ半分ずつ。角度は +Z から測る
        float half = Mathf.Clamp(coneDegrees, 10f, 360f) * 0.5f * Mathf.Deg2Rad;
        for (int i = 0; i < Segments; i++)
        {
            float a = Mathf.Lerp(-half, half, i / (float)(Segments - 1));
            _inner.SetPosition(i, new Vector3(Mathf.Sin(a) * innerRadius, 0f, Mathf.Cos(a) * innerRadius));
        }
        // 外の弧は点線。扇が狭いと 1 本が短くなりすぎるので、本数を幅に合わせる
        int used = Mathf.Clamp(Mathf.RoundToInt(Dashes * coneDegrees / 360f), 5, Dashes);
        float step = half * 2f / used;
        for (int d = 0; d < Dashes; d++)
        {
            for (int k = 0; k < DashPoints; k++)
            {
                // 1 区間の真ん中の 6 割だけ描く（残りは空き）。使わない分は 1 点に畳む
                float a = d < used ? -half + d * step + step * (0.2f + 0.6f * (k / (float)(DashPoints - 1))) : -half;
                _dashes[d].SetPosition(k, new Vector3(Mathf.Sin(a) * outerRadius, 0f, Mathf.Cos(a) * outerRadius));
            }
        }
        // 扇の両端の線（足元の少し先から外の弧まで）。周り全部のときは出さない
        float from = Mathf.Min(0.45f, outerRadius * 0.5f);
        bool full = coneDegrees >= 359f;
        for (int side = 0; side < 2; side++)
        {
            float a = side == 0 ? -half : half;
            Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            float seg = (outerRadius - from) / EdgeDashes;
            for (int i = 0; i < EdgeDashes; i++)
            {
                // 1 区間の 6 割だけ描く（外の弧の点線と同じ割合）
                float r0 = from + seg * (i + 0.2f), r1 = full ? r0 : from + seg * (i + 0.8f);
                LineRenderer lr = _edges[side * EdgeDashes + i];
                lr.SetPosition(0, dir * r0);
                lr.SetPosition(1, dir * r1);
            }
        }
    }
}
