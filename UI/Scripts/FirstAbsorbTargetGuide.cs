using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 能力を手に入れた直後、吸う物を矢印で指す（2026-11-06）。
/// <para>
/// ・見た目は黄色の太い「く」の字に黒い縁取り。画像は Resources/FirstTargetGuide/FirstTargetArrow（下向き）<br/>
/// ・本人「妖精は全て指そう」: 手に入れたときに近くを漂っている妖精を全部覚え、1 匹ずつに矢印を付ける。吸われた妖精の矢印は消え、全部いなくなったら終わる<br/>
/// ・目標が画面の中: 目標の真上で下を指して弾む／画面の外・後ろ: 画面の端に出て、目標のある向きを指す<br/>
/// ・近くに妖精がいないときだけ: 見えている魔法陣 → 奪える魔法を持つ一番近い敵を 1 つ指し、最初に何かを吸ったら消える
/// </para>
/// </summary>
public sealed class FirstAbsorbTargetGuide : MonoBehaviour
{
    static FirstAbsorbTargetGuide s_inst;

    const float EdgeMargin = 80f;
    /// <summary>ON: 画面外の目標の矢印を、画面の真ん中を囲む楕円に出す（2026-11-16）。OFF で前の画面の端。</summary>
    public static bool EllipseOffscreen = true;
    const float ArrowWidth = 96f;
    const float FairyCaptureRadius = 18f;
    const float SearchRadius = 45f;
    const float GiveUpDistance = 40f;   // 妖精から全部これだけ離れたら（部屋を出たら）やめる

    RectTransform _canvasRect;
    Sprite _sprite;
    readonly List<RectTransform> _arrows = new List<RectTransform>();
    readonly List<DungeonGen.DrainFairy> _fairies = new List<DungeonGen.DrainFairy>();
    bool _fairyMode;
    float _bornAt;

    // 妖精がいないときの 1 つの目標
    float _nextScan;
    bool _hasTarget;
    Transform _targetTransform;
    float _targetLift;
    MagicCircleController _targetCircle;

    public static void Begin()
    {
        if (s_inst != null) return;
        var go = new GameObject("FirstAbsorbTargetGuide");
        s_inst = go.AddComponent<FirstAbsorbTargetGuide>();
    }

    public static void End()
    {
        if (s_inst != null) Destroy(s_inst.gameObject);
    }

    void Awake()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 480;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        _canvasRect = (RectTransform)transform;
        _sprite = Resources.Load<Sprite>("FirstTargetGuide/FirstTargetArrow");
        _bornAt = Time.unscaledTime;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            Vector3 p = player.transform.position;
            foreach (var f in DungeonGen.DrainFairy.All)
                if (f != null && f.IsHovering && (f.transform.position - p).sqrMagnitude <= FairyCaptureRadius * FairyCaptureRadius)
                    _fairies.Add(f);
        }
        _fairyMode = _fairies.Count > 0;

        PlayerDrainHoleSkill.AnyAbsorbed += OnAbsorbed;
        PlayerAbsorbState.OnAbsorbSuccess += OnAbsorbed;
    }

    void OnDestroy()
    {
        PlayerDrainHoleSkill.AnyAbsorbed -= OnAbsorbed;
        PlayerAbsorbState.OnAbsorbSuccess -= OnAbsorbed;
        if (s_inst == this) s_inst = null;
    }

    void OnAbsorbed()
    {
        // 妖精を指しているときは、吸われた妖精の矢印だけが消える（全部いなくなったら Update で終わる）
        if (!_fairyMode) Destroy(gameObject);
    }

    RectTransform ArrowAt(int i)
    {
        while (_arrows.Count <= i)
        {
            var a = new GameObject("Arrow", typeof(RectTransform), typeof(Image));
            a.transform.SetParent(transform, false);
            var rt = (RectTransform)a.transform;
            var img = a.GetComponent<Image>();
            img.raycastTarget = false;
            img.sprite = _sprite;
            float aspect = _sprite != null ? _sprite.rect.height / Mathf.Max(1f, _sprite.rect.width) : 0.6f;
            rt.sizeDelta = new Vector2(ArrowWidth, ArrowWidth * aspect);
            if (_sprite == null) img.color = new Color(1f, 0.85f, 0.25f);
            rt.gameObject.SetActive(false);
            _arrows.Add(rt);
        }
        return _arrows[i];
    }

    void Update()
    {
        Camera cam = Camera.main;
        bool canShow = cam != null && PlayerInputModeState.AllowsCombatInput && Time.unscaledTime - _bornAt > 0.6f;
        int used = 0;

        if (_fairyMode)
        {
            _fairies.RemoveAll(f => f == null || !f.IsHovering);
            if (_fairies.Count == 0) { Destroy(gameObject); return; }
            GameObject player = GameObject.FindGameObjectWithTag("Player");
            if (player != null)
            {
                bool anyNear = false;
                foreach (var f in _fairies)
                    if ((f.transform.position - player.transform.position).sqrMagnitude < GiveUpDistance * GiveUpDistance) { anyNear = true; break; }
                if (!anyNear) { Destroy(gameObject); return; }
            }
            if (canShow)
                for (int i = 0; i < _fairies.Count; i++)
                    Place(ArrowAt(used++), cam, _fairies[i].transform.position + Vector3.up * 0.15f, i * 0.9f);
        }
        else
        {
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 0.25f;
                FindFallbackTarget();
            }
            if (canShow && _hasTarget)
                Place(ArrowAt(used++), cam, ResolveFallbackPoint(), 0f);
        }

        for (int i = used; i < _arrows.Count; i++)
            if (_arrows[i].gameObject.activeSelf) _arrows[i].gameObject.SetActive(false);
    }

    void Place(RectTransform arrow, Camera cam, Vector3 world, float phase)
    {
        Vector3 sp = cam.WorldToScreenPoint(world);
        bool behind = sp.z < 0f;
        float w = Screen.width, h = Screen.height, k = h / 1080f;
        float m = EdgeMargin * k;
        bool inside = !behind && sp.x > m && sp.x < w - m && sp.y > m && sp.y < h - m;

        Vector2 screenPos;
        float angle;
        if (inside)
        {
            float bob = Mathf.Sin(Time.unscaledTime * 6f + phase) * 10f * k;
            screenPos = new Vector2(sp.x, sp.y + 36f * k + bob);
            angle = 0f;   // 画像は下向き
        }
        else
        {
            Vector2 c = new Vector2(w * 0.5f, h * 0.5f);
            Vector2 d = new Vector2(sp.x, sp.y) - c;
            if (behind) d = -d;
            if (d.sqrMagnitude < 1e-4f) d = Vector2.down;
            float pulse = 1f + Mathf.Sin(Time.unscaledTime * 6f + phase) * 0.04f;
            if (EllipseOffscreen)
            {
                // 画面の外の目標は、画面の真ん中を囲む楕円の上に出す（2026-11-16）。前は画面の端（80px）に出て、
                // 後ろにいる妖精の矢印が下のアイテム欄・バックパックの上に散らばり、壊れた表示に見えた。
                // 他のゲームの「画面外の目標」と同じく、HUD の無い真ん中寄りの輪に並べる
                Vector2 dn = d.normalized;
                float rx = w * 0.34f, ry = h * 0.30f;
                float r = 1f / Mathf.Sqrt((dn.x * dn.x) / (rx * rx) + (dn.y * dn.y) / (ry * ry));
                screenPos = c + dn * r * pulse;
            }
            else
            {
                float sx = (w * 0.5f - m) / Mathf.Max(1e-4f, Mathf.Abs(d.x));
                float sy = (h * 0.5f - m) / Mathf.Max(1e-4f, Mathf.Abs(d.y));
                screenPos = c + d * Mathf.Min(sx, sy) * pulse;
            }
            angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg + 90f;   // 下向き (0,-1) を d の向きへ
        }

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screenPos, null, out Vector2 local))
            return;
        arrow.anchoredPosition = local;
        arrow.localRotation = Quaternion.Euler(0f, 0f, angle);
        float pop = Mathf.Clamp01((Time.unscaledTime - _bornAt - 0.6f) / 0.18f);
        arrow.localScale = Vector3.one * Mathf.Lerp(1.4f, 1f, pop);
        if (!arrow.gameObject.activeSelf) arrow.gameObject.SetActive(true);
    }

    Vector3 ResolveFallbackPoint()
    {
        if (_targetCircle != null && _targetCircle.IsVisible)
            return _targetCircle.CenterWorld + Vector3.up * Mathf.Max(0.3f, _targetCircle.RadiusWorld);
        if (_targetTransform != null)
            return _targetTransform.position + Vector3.up * _targetLift;
        return Vector3.zero;
    }

    void FindFallbackTarget()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null) { _hasTarget = false; return; }
        Vector3 p = player.transform.position;

        MagicCircleController bestCircle = null;
        float best = SearchRadius * SearchRadius;
        foreach (var c in FindObjectsByType<MagicCircleController>(FindObjectsSortMode.None))
        {
            if (c == null || !c.IsVisible || c.IsCarried) continue;
            float d = (c.CenterWorld - p).sqrMagnitude;
            if (d < best) { best = d; bestCircle = c; }
        }
        if (bestCircle != null)
        {
            _targetCircle = bestCircle;
            _targetTransform = null;
            _hasTarget = true;
            return;
        }
        _targetCircle = null;

        Transform bestEnemy = null;
        float lift = 2f;
        best = SearchRadius * SearchRadius;
        foreach (var r in FindObjectsByType<EnemySkillRewardOnDeath>(FindObjectsSortMode.None))
        {
            if (r == null || !r.isActiveAndEnabled) continue;
            Health h = r.GetComponentInParent<Health>();
            if (h == null || h.IsDead) continue;
            float d = (r.transform.position - p).sqrMagnitude;
            if (d >= best) continue;
            best = d;
            bestEnemy = r.transform;
            Collider col = r.GetComponentInChildren<Collider>();
            lift = col != null ? Mathf.Max(0.8f, col.bounds.max.y - r.transform.position.y + 0.35f) : 2f;
        }
        _targetTransform = bestEnemy;
        _targetLift = lift;
        _hasTarget = bestEnemy != null;
    }
}
