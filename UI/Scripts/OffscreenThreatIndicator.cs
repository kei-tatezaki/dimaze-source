using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 画面の外で始まった攻撃の向きを、画面の真ん中を囲む輪の上に赤い矢印で知らせる（2026-11-16）。
///
/// <para>
/// 3D アクションでは背後や横からの攻撃に気づけないと理不尽に感じる。多くのゲームは
/// 画面の外の敵が攻撃を始めた時だけ、その向きに赤い印を出す。
/// 拾うのは「食べられる攻撃の予兆」（<see cref="AbsorbableThreatSignal"/> に名乗り出ている物）＝
/// ゴロツキの魔法陣・ウィザードの詠唱・飛んで来る弾と、近く（10m）で攻撃を始めた敵（噛みつきなど）。
/// 画面の中に見えている物には出さない。
/// </para>
///
/// <para>妖精の黄色い矢印（<see cref="FirstAbsorbTargetGuide"/>）より一回り外の輪に出す。</para>
/// </summary>
public sealed class OffscreenThreatIndicator : MonoBehaviour
{
    /// <summary>false で出さない（前の動き）。</summary>
    public static bool Enabled = true;

    const float MaxDistance = 16f;
    const float ArrowWidth = 100f;
    static readonly Color ThreatColor = new Color(1f, 0.28f, 0.18f, 1f);

    static OffscreenThreatIndicator s_inst;

    RectTransform _canvasRect;
    Sprite _sprite;
    readonly List<RectTransform> _arrows = new List<RectTransform>();
    readonly List<Image> _images = new List<Image>();
    readonly List<Object> _sources = new List<Object>();
    readonly Dictionary<int, float> _bornAt = new Dictionary<int, float>();
    Transform _player;
    float _nextPlayerScan;
    EnemySkillRewardOnDeath[] _attackers = new EnemySkillRewardOnDeath[0];
    float _nextAttackerScan;
    const float MeleeDistance = 10f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_inst != null) return;
        var go = new GameObject("OffscreenThreatIndicator");
        DontDestroyOnLoad(go);
        s_inst = go.AddComponent<OffscreenThreatIndicator>();
    }

    void Awake()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // HUD（0）の下。メニューや一時停止の上に出ないように。
        canvas.sortingOrder = -4;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        _canvasRect = (RectTransform)transform;
        _sprite = Resources.Load<Sprite>("FirstTargetGuide/FirstTargetArrow");
    }

    void OnDestroy()
    {
        if (s_inst == this) s_inst = null;
    }

    RectTransform ArrowAt(int i)
    {
        while (_arrows.Count <= i)
        {
            var a = new GameObject("ThreatArrow", typeof(RectTransform), typeof(Image));
            a.transform.SetParent(transform, false);
            var rt = (RectTransform)a.transform;
            var img = a.GetComponent<Image>();
            img.raycastTarget = false;
            img.sprite = _sprite;
            img.color = ThreatColor;
            float aspect = _sprite != null ? _sprite.rect.height / Mathf.Max(1f, _sprite.rect.width) : 0.6f;
            rt.sizeDelta = new Vector2(ArrowWidth, ArrowWidth * aspect);
            rt.gameObject.SetActive(false);
            _arrows.Add(rt);
            _images.Add(img);
        }
        return _arrows[i];
    }

    bool CanShow(out Camera cam)
    {
        cam = null;
        if (!Enabled || Time.timeScale <= 0.01f)
            return false;
        if (!PlayerInputModeState.AllowsCombatInput || KeyRevealShot.IsPlaying || DungeonWakeUpSequence.IsPlaying)
            return false;
        if (_player == null && Time.unscaledTime >= _nextPlayerScan)
        {
            _nextPlayerScan = Time.unscaledTime + 1f;
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) _player = p.transform;
        }
        if (_player == null)
            return false;
        cam = Camera.main;
        return cam != null;
    }

    void Update()
    {
        int used = 0;
        if (CanShow(out Camera cam))
        {
            _sources.Clear();
            if (AbsorbableThreatSignal.IsActive)
                AbsorbableThreatSignal.CopySources(_sources);
            Vector3 pp = _player.position;

            // 噛みつき・突進など魔力の無い攻撃も、近く（10m）で始まったら出す。
            // 攻撃中の敵は EnemySkillRewardOnDeath.ActiveAttackId を持っている（攻撃の終わり・中断で消える）。
            if (Time.unscaledTime >= _nextAttackerScan)
            {
                _nextAttackerScan = Time.unscaledTime + 0.5f;
                _attackers = FindObjectsByType<EnemySkillRewardOnDeath>(FindObjectsSortMode.None);
            }
            for (int i = 0; i < _attackers.Length; i++)
            {
                var a = _attackers[i];
                if (a == null || string.IsNullOrEmpty(a.ActiveAttackId) || _sources.Contains(a))
                    continue;
                if ((a.transform.position - pp).sqrMagnitude <= MeleeDistance * MeleeDistance)
                    _sources.Add(a);
            }
            for (int i = 0; i < _sources.Count && used < 6; i++)
            {
                var c = _sources[i] as Component;
                if (c == null || !c.gameObject.activeInHierarchy)
                    continue;
                bool projectile = c is EnemyRangedProjectile;
                Vector3 world = c.transform.position + (projectile ? Vector3.zero : Vector3.up * 1.1f);
                if ((world - pp).sqrMagnitude > MaxDistance * MaxDistance)
                    continue;
                if (TryPlace(ArrowAt(used), _images[used], cam, world, c.GetInstanceID()))
                    used++;
            }
        }

        for (int i = used; i < _arrows.Count; i++)
            if (_arrows[i].gameObject.activeSelf) _arrows[i].gameObject.SetActive(false);
    }

    bool TryPlace(RectTransform arrow, Image img, Camera cam, Vector3 world, int id)
    {
        Vector3 sp = cam.WorldToScreenPoint(world);
        bool behind = sp.z < 0f;
        float w = Screen.width, h = Screen.height;
        float m = 0.04f * h;
        bool inside = !behind && sp.x > m && sp.x < w - m && sp.y > m && sp.y < h - m;
        if (inside)
        {
            _bornAt.Remove(id);
            return false;
        }

        if (!_bornAt.TryGetValue(id, out float born))
        {
            born = Time.unscaledTime;
            _bornAt[id] = born;
            if (_bornAt.Count > 64) _bornAt.Clear();
        }

        Vector2 c = new Vector2(w * 0.5f, h * 0.5f);
        Vector2 d = new Vector2(sp.x, sp.y) - c;
        if (behind) d = -d;
        if (d.sqrMagnitude < 1e-4f) d = Vector2.down;
        Vector2 dn = d.normalized;
        float rx = w * 0.37f, ry = h * 0.32f;
        float r = 1f / Mathf.Sqrt((dn.x * dn.x) / (rx * rx) + (dn.y * dn.y) / (ry * ry));
        Vector2 screenPos = c + dn * r;

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screenPos, null, out Vector2 local))
            return false;

        float age = Time.unscaledTime - born;
        float pop = Mathf.Clamp01(age / 0.15f);
        float beat = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 14f);
        arrow.anchoredPosition = local;
        arrow.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg + 90f);   // 画像は下向き
        arrow.localScale = Vector3.one * (Mathf.Lerp(1.5f, 1f, pop) * (1f + 0.08f * beat));
        Color col = ThreatColor;
        col.a = Mathf.Lerp(0.65f, 1f, beat) * pop;
        img.color = col;
        if (!arrow.gameObject.activeSelf) arrow.gameObject.SetActive(true);
        return true;
    }
}
