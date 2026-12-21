using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 画面ごと止める（2026-11-10 本人「吸った瞬間止めてなくない？？」）。
///
/// ヒットストップは Time.timeScale を下げるが、スペルイーター・吸い込みの粒・主人公の Animator（吸収スロー中）・カメラなど
/// 実時間で動く物が多く、世界が止まっても画面は動き続けて「止まって見えない」。
/// そこで、その瞬間の画面をそのまま写し取って一番上に貼り、決まった秒数（実時間）だけ見せる。
/// 下では世界の止め（timeScale）が続いているので、貼り絵を外したときの飛びは小さい。
/// </summary>
public sealed class FreezeFrameOverlay : MonoBehaviour
{
    static FreezeFrameOverlay s_instance;
    RenderTexture _rt;
    RawImage _image;
    Canvas _canvas;
    Coroutine _routine;

    /// <summary>このフレームの終わりの画面を写し、seconds 秒（実時間・コマ撮り中はコマで数える）貼っておく。</summary>
    public static void Play(float seconds)
    {
        if (seconds <= 0f || !Application.isPlaying)
            return;
        if (s_instance == null)
        {
            var go = new GameObject("[FreezeFrameOverlay]");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<FreezeFrameOverlay>();
            s_instance.Build();
        }
        if (s_instance._routine != null)
            s_instance.StopCoroutine(s_instance._routine);
        s_instance._routine = s_instance.StartCoroutine(s_instance.Co(seconds));
    }

    void Build()
    {
        _canvas = gameObject.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 32760;
        var imgGo = new GameObject("Frame");
        imgGo.transform.SetParent(transform, false);
        _image = imgGo.AddComponent<RawImage>();
        _image.raycastTarget = false;
        var rt = _image.rectTransform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        _canvas.enabled = false;
    }

    IEnumerator Co(float seconds)
    {
        yield return new WaitForEndOfFrame();
        int w = Screen.width, h = Screen.height;
        if (_rt == null || _rt.width != w || _rt.height != h)
        {
            if (_rt != null) _rt.Release();
            _rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
        }
        // 自分の貼り絵が写り込まないように、写す間は消しておく
        _canvas.enabled = false;
        ScreenCapture.CaptureScreenshotIntoRenderTexture(_rt);
        _image.texture = _rt;
        // 写し取った絵は上下が逆になる環境がある（D3D など）
        _image.uvRect = SystemInfo.graphicsUVStartsAtTop ? new Rect(0f, 1f, 1f, -1f) : new Rect(0f, 0f, 1f, 1f);
        _canvas.enabled = true;
        yield return HitStopClock.Wait(seconds);
        _canvas.enabled = false;
        _routine = null;
    }

    void OnDestroy()
    {
        if (_rt != null) _rt.Release();
    }
}
