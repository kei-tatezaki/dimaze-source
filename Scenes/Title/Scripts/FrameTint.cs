using UnityEngine;
using UnityEngine.UI;

/// <summary>枠の 4 本の線の色をそろえる。代表（上の線）の色が変わったら <see cref="FrameTintRelay"/> が残りに写す。</summary>
public class FrameTint : MonoBehaviour
{
    public Image[] lines;

    public void Sync(Color c)
    {
        if (lines == null) return;
        for (int i = 1; i < lines.Length; i++)
            if (lines[i] != null) lines[i].color = c;
    }
}
