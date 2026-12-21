using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 属性鉱石の頭上の耐久バー（2026-10-12 太郎「鉱石に HP バー。1 メモリ = 1。色は赤以外」）。
/// <para>
/// 耐久の数だけ区切った升目を横に並べ、残りの升だけ塗る（耐久 6 なら 6 升。剣で叩くと 2 升、拳なら 1 升減る）。
/// 色は敵の HP（赤）と見分けられるように、白に近い水晶色。減った升は一瞬白く光ってから消える。
/// </para>
/// <para>
/// 近く（<see cref="ShowDistance"/> 以内）にプレイヤーが来たとき、または叩かれた後しばらく見える。壊れたら消える。
/// 鉱石が自分で作る（<see cref="ElementalOre"/> の Start）。プレハブには置かない。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class ElementalOreHpBar : MonoBehaviour
{
    const float ShowDistance = 7f;
    const float ShowAfterHitSeconds = 4f;
    const float CellWidth = 26f, CellHeight = 12f, Gap = 4f, Pad = 4f;
    const float WorldScale = 0.01f;

    static readonly Color FillColor = new Color(0.86f, 0.95f, 1f, 1f);        // 水晶の白
    static readonly Color EmptyColor = new Color(0.08f, 0.1f, 0.14f, 0.75f);
    static readonly Color FrameColor = new Color(0f, 0f, 0f, 0.55f);
    static readonly Color LostFlashColor = new Color(1f, 1f, 1f, 1f);

    IOreHittable _ore;
    Object _oreObject;
    Image[] _cells;
    float[] _lostAt;
    CanvasGroup _group;
    int _shown = -1;
    float _lastHitAt = -999f;
    static Transform s_player;

    public static ElementalOreHpBar Create(IOreHittable ore, float height)
    {
        var go = new GameObject("OreHpBar", typeof(RectTransform));
        go.transform.SetParent(ore.transform, false);
        go.transform.localPosition = new Vector3(0f, height, 0f);
        var bar = go.AddComponent<ElementalOreHpBar>();
        bar._ore = ore;
        bar._oreObject = ore as Object;
        bar.Build();
        return bar;
    }

    void Build()
    {
        int n = Mathf.Max(1, _ore.MaxDurability);
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 50;
        _group = gameObject.AddComponent<CanvasGroup>();
        _group.alpha = 0f;
        _group.interactable = false;
        _group.blocksRaycasts = false;

        var rt = (RectTransform)transform;
        float w = n * CellWidth + (n - 1) * Gap + Pad * 2f;
        float h = CellHeight + Pad * 2f;
        rt.sizeDelta = new Vector2(w, h);
        rt.localScale = Vector3.one * WorldScale;

        Image frame = NewImage("Frame", transform, FrameColor);
        Stretch(frame.rectTransform);

        _cells = new Image[n];
        _lostAt = new float[n];
        for (int i = 0; i < n; i++)
        {
            Image cell = NewImage("Cell" + i, transform, FillColor);
            RectTransform c = cell.rectTransform;
            c.anchorMin = c.anchorMax = new Vector2(0f, 0.5f);
            c.pivot = new Vector2(0f, 0.5f);
            c.sizeDelta = new Vector2(CellWidth, CellHeight);
            c.anchoredPosition = new Vector2(Pad + i * (CellWidth + Gap), 0f);
            _cells[i] = cell;
            _lostAt[i] = -999f;
        }
    }

    static Image NewImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
    }

    void LateUpdate()
    {
        if (_oreObject == null || _ore.IsBroken)
        {
            gameObject.SetActive(false);
            return;
        }

        float now = Time.time;
        int hp = _ore.Remaining;
        if (_shown < 0)
            _shown = hp;
        if (hp < _shown)
        {
            for (int i = hp; i < _shown && i < _cells.Length; i++)
                _lostAt[i] = now;
            _lastHitAt = now;
        }
        _shown = hp;

        for (int i = 0; i < _cells.Length; i++)
        {
            if (i < hp)
            {
                _cells[i].color = FillColor;
                continue;
            }
            // 減った升: 白く光って、0.25 秒で空の色へ
            float k = Mathf.Clamp01((now - _lostAt[i]) / 0.25f);
            _cells[i].color = Color.Lerp(LostFlashColor, EmptyColor, k);
        }

        // 見える条件: 近い、または叩かれた直後
        if (s_player == null)
        {
            GameObject p = GameObject.FindWithTag("Player");
            s_player = p != null ? p.transform : null;
        }
        bool near = s_player != null && (s_player.position - _ore.transform.position).sqrMagnitude <= ShowDistance * ShowDistance;
        bool target = near || now - _lastHitAt <= ShowAfterHitSeconds;
        _group.alpha = Mathf.MoveTowards(_group.alpha, target ? 1f : 0f, Time.deltaTime * 5f);

        // カメラへ向ける（親の拡大縮小＝生えてくる演出には付いていく）
        Camera cam = Camera.main;
        if (cam != null)
            transform.rotation = cam.transform.rotation;
    }
}
