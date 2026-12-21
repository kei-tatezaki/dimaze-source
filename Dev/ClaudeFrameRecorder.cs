#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 一時的な録画用（2026-10-11、ポートフォリオの GIF を撮るため）。エディタの Play 中だけ使う。
/// 画面を GPU 上で縮小し、非同期で読み戻してメモリに貯め、終わってからまとめて JPG に書く。
/// 各フレームの時刻（実時間）を times.txt に残す。上下が逆のことがあるので後処理で直す。
/// 使い終わったら消してよい。
/// </summary>
public sealed class ClaudeFrameRecorder : MonoBehaviour
{
    public static bool IsRecording { get; private set; }

    string _dir;
    float _seconds;
    int _width;
    float _triggerAt = -1f;
    System.Action _trigger;

    sealed class Frame
    {
        public float time;
        public byte[] rgb;
    }

    /// <summary>録画開始から triggerAt 秒後に trigger を呼ぶ（MCP の呼び出しで止まる 1 秒を避けるため）。</summary>
    public static void Begin(string dir, float seconds, int width, float triggerAt, System.Action trigger)
    {
        Begin(dir, seconds, width);
        var r = FindFirstObjectByType<ClaudeFrameRecorder>();
        r._triggerAt = triggerAt;
        r._trigger = trigger;
    }

    public static void Begin(string dir, float seconds, int width)
    {
        var go = new GameObject("ClaudeFrameRecorder");
        DontDestroyOnLoad(go);
        var r = go.AddComponent<ClaudeFrameRecorder>();
        r._dir = dir;
        r._seconds = seconds;
        r._width = width;
        IsRecording = true;
        r.StartCoroutine(r.Run());
    }

    IEnumerator Run()
    {
        Directory.CreateDirectory(_dir);
        int w = _width;
        int h = Mathf.RoundToInt(Screen.height * (w / (float)Screen.width));
        var full = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
        var small = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
        var frames = new List<Frame>();
        int pending = 0;
        var wait = new WaitForEndOfFrame();
        float start = Time.unscaledTime;

        while (Time.unscaledTime - start < _seconds)
        {
            yield return wait;
            if (_trigger != null && Time.unscaledTime - start >= _triggerAt)
            {
                System.Action t = _trigger;
                _trigger = null;
                t();
            }

            ScreenCapture.CaptureScreenshotIntoRenderTexture(full);
            Graphics.Blit(full, small);
            var frame = new Frame { time = Time.unscaledTime - start };
            frames.Add(frame);
            pending++;
            AsyncGPUReadback.Request(small, 0, TextureFormat.RGB24, req =>
            {
                if (!req.hasError)
                    frame.rgb = req.GetData<byte>().ToArray();
                pending--;
            });
        }

        while (pending > 0)
            yield return null;

        var times = new StringBuilder();
        int index = 0;
        foreach (Frame f in frames)
        {
            if (f.rgb == null)
                continue;
            byte[] jpg = ImageConversion.EncodeArrayToJPG(f.rgb, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8_SRGB, (uint)w, (uint)h, 0, 92);
            File.WriteAllBytes(Path.Combine(_dir, $"f_{index:00000}.jpg"), jpg);
            times.AppendLine(f.time.ToString("F4"));
            index++;
        }

        File.WriteAllText(Path.Combine(_dir, "times.txt"), times.ToString());
        full.Release();
        small.Release();
        IsRecording = false;
        Destroy(gameObject);
    }
}
#endif
