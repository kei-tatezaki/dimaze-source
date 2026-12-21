using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ゲームオーバーの演出中は、敵や鉱石の頭上の HP バー（ワールド空間のキャンバス）を隠す（2026-10-16）。
///
/// 死亡画面のパネルは半透明なので、すぐそばの敵の赤いバーが文字の上に重なって見えていた。
/// バー側は自分の表示を SetActive で切り替えているので、こちらは Canvas.enabled だけを触る（互いに上書きしない）。
/// 演出が終わったら、こちらで消したものだけ元に戻す。
/// </summary>
public sealed class GameOverWorldBarHider : MonoBehaviour
{
    static GameOverWorldBarHider s_instance;

    readonly List<Canvas> _hidden = new List<Canvas>();
    bool _wasPlaying;
    float _nextScan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null)
            return;
        var go = new GameObject("[GameOverWorldBarHider]");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<GameOverWorldBarHider>();
    }

    void LateUpdate()
    {
        bool playing = GameOverSequenceController.IsPlaying;
        if (playing)
        {
            // 演出中に新しく出たバーも拾う（0.25 秒おき）
            if (!_wasPlaying || Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 0.25f;
                HideAll();
            }
        }
        else if (_wasPlaying)
        {
            RestoreAll();
        }
        _wasPlaying = playing;
    }

    void HideAll()
    {
        Canvas[] all = FindObjectsByType<Canvas>(FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            Canvas c = all[i];
            if (c == null || !c.enabled || !c.isRootCanvas || c.renderMode != RenderMode.WorldSpace)
                continue;
            if (!IsWorldBar(c))
                continue;
            c.enabled = false;
            _hidden.Add(c);
        }
    }

    static bool IsWorldBar(Canvas c)
    {
        if (c.GetComponent<EnemyHpBarUiRefs>() != null)
            return true;
        string n = c.name;
        return n.Contains("HPBar") || n.Contains("HpBar") || n.Contains("DownGauge");
    }

    void RestoreAll()
    {
        for (int i = 0; i < _hidden.Count; i++)
            if (_hidden[i] != null)
                _hidden[i].enabled = true;
        _hidden.Clear();
    }
}
