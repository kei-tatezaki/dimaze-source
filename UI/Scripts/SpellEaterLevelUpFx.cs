using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// スペルイーターのレベルアップ・枝を伸ばした時の演出（2026-11-13 夜・本人 17:12「レベルアップの演出」）。
///
/// <list type="bullet">
/// <item><b>輪が一周した時</b>（<see cref="SpellEaterTree.PointGained"/>）: 右下の丸から光の粒がはじけ、白い輪が広がる。チャイム。
/// HUD（<see cref="SpellEaterGrowthHud"/>）は丸を白く光らせ、「スペルイーター Lv n！」の案内を出す（前から）</item>
/// <item><b>枝を伸ばした時</b>（<see cref="PlayRaise"/>）: 節から枝の色の粒がはじけ、輪が広がる。決定の音。
/// 右の「今の姿」の首は、新しい長さへ伸びていく（<see cref="SpellEaterTreePreview"/> がゆっくり追う）</item>
/// </list>
/// 粒は UI の丸い画像。時間は止まっていても動く（メニュー中なので unscaled）。
/// </summary>
public static class SpellEaterLevelUpFx
{
    static AudioClip s_levelUp, s_raise;
    static bool s_loaded;

    static void Load()
    {
        if (s_loaded) return;
        s_loaded = true;
        s_levelUp = Resources.Load<AudioClip>("SpellEaterSfx/spelleater_levelup");
        s_raise = Resources.Load<AudioClip>("SpellEaterSfx/spelleater_raise");
    }

    /// <summary>枝を伸ばした（音だけ。粒は図鑑側が節の位置で <see cref="Burst"/> を呼ぶ）。</summary>
    public static void PlayRaise(SpellEaterTree.Branch b)
    {
        Load();
        if (s_raise != null) GameSfx.Play2D(s_raise, 0.75f, 1.05f + 0.05f * (int)b, GameSfxBus.NoDuck);
        RaiseCount++;
    }

    /// <summary>輪が一周した（音）。</summary>
    public static void PlayLevelUp()
    {
        Load();
        if (s_levelUp != null) GameSfx.Play2D(s_levelUp, 0.8f, 1f, GameSfxBus.NoDuck);
        LevelUpCount++;
    }

    /// <summary>通しチェック用: 鳴らした回数。</summary>
    public static int RaiseCount { get; private set; }
    public static int LevelUpCount { get; private set; }

    /// <summary>at の真ん中から粒をはじけさせ、輪を広げる。</summary>
    public static void Burst(RectTransform at, Color color, int count = 14, float radius = 120f, float seconds = 0.7f)
    {
        if (at == null) return;
        var parent = at.parent as RectTransform;
        if (parent == null) return;
        var go = new GameObject("SpellEaterBurst", typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = at.anchorMin; rt.anchorMax = at.anchorMax; rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = at.anchoredPosition + (new Vector2(0.5f, 0.5f) - at.pivot) * at.rect.size;
        rt.sizeDelta = Vector2.zero;
        rt.SetAsLastSibling();
        var b = go.AddComponent<BurstAnim>();
        b.Init(color, count, radius, seconds, Mathf.Max(at.rect.width, at.rect.height));
    }

    sealed class BurstAnim : MonoBehaviour
    {
        readonly List<RectTransform> _dots = new List<RectTransform>();
        readonly List<Vector2> _dirs = new List<Vector2>();
        readonly List<float> _speeds = new List<float>();
        Image _ring; RectTransform _ringRt;
        float _t0, _dur, _radius, _base;
        Color _c;

        public void Init(Color c, int count, float radius, float dur, float baseSize)
        {
            _c = c; _dur = dur; _radius = radius; _base = Mathf.Max(20f, baseSize); _t0 = Time.unscaledTime;
            var ring = SpellEaterUiKit.Img("Ring", transform, Color.white, SpellEaterUiKit.Ring);
            ring.raycastTarget = false;
            _ring = ring; _ringRt = ring.rectTransform;
            _ringRt.anchorMin = _ringRt.anchorMax = new Vector2(0.5f, 0.5f); _ringRt.sizeDelta = new Vector2(_base, _base);
            for (int i = 0; i < count; i++)
            {
                var d = SpellEaterUiKit.Img("Dot", transform, c, SpellEaterUiKit.Circle);
                d.raycastTarget = false;
                var drt = d.rectTransform; drt.anchorMin = drt.anchorMax = new Vector2(0.5f, 0.5f);
                float s = Random.Range(7f, 14f);
                drt.sizeDelta = new Vector2(s, s);
                float a = (i + Random.Range(-0.3f, 0.3f)) / count * Mathf.PI * 2f;
                _dots.Add(drt); _dirs.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a))); _speeds.Add(Random.Range(0.6f, 1f));
            }
            Tick();
        }

        void Update() => Tick();

        void Tick()
        {
            float k = (Time.unscaledTime - _t0) / _dur;
            if (k >= 1f) { Destroy(gameObject); return; }
            float e = 1f - (1f - k) * (1f - k) * (1f - k);   // ふっと出て、ゆっくり止まる
            float a = 1f - k * k;
            for (int i = 0; i < _dots.Count; i++)
            {
                _dots[i].anchoredPosition = _dirs[i] * (_base * 0.4f + _radius * _speeds[i] * e);
                var img = _dots[i].GetComponent<Image>();
                var c = Color.Lerp(Color.white, _c, Mathf.Clamp01(k * 3f)); c.a = a;
                img.color = c;
            }
            float rs = _base * (1f + 1.6f * e);
            _ringRt.sizeDelta = new Vector2(rs, rs);
            var rc = Color.Lerp(Color.white, _c, k); rc.a = 0.9f * (1f - k);
            _ring.color = rc;
        }
    }
}
