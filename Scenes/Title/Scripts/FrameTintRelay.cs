using UnityEngine;
using UnityEngine.UI;

/// <summary>代表の線に付けて、色の変化を <see cref="FrameTint"/> に伝える。</summary>
public class FrameTintRelay : MonoBehaviour
{
    public FrameTint owner;
    Image _img;
    Color _last;

    void Awake()
    {
        _img = GetComponent<Image>();
        if (_img != null) _last = _img.color;
    }

    void LateUpdate()
    {
        if (_img == null || owner == null) return;
        if (_img.color != _last)
        {
            _last = _img.color;
            owner.Sync(_last);
        }
    }
}
