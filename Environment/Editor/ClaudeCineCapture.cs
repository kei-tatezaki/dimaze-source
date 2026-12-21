#if UNITY_EDITOR
using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Claude の作業用。再生中に一定間隔で Game ビューを撮る（演出の確認用）。本編には影響しない（エディタ専用）。
/// fast = true のときは GPU から非同期で読み出して小さな JPG で書く（動画用、重くならない）。
/// </summary>
public static class ClaudeCineCapture
{
    static string s_folder;
    static float s_interval;
    static float s_duration;
    static double s_start;
    static int s_index;
    static double s_next;
    static bool s_running;
    static bool s_fast;
    static RenderTexture s_full, s_small;
    public static readonly List<string> Log = new List<string>();

    public static bool Running => s_running;

    public static void Begin(string folder, float interval, float duration)
    {
        BeginEx(folder, interval, duration, false);
    }

    public static void BeginEx(string folder, float interval, float duration, bool fast)
    {
        s_folder = folder;
        System.IO.Directory.CreateDirectory(folder);
        s_interval = Mathf.Max(0.01f, interval);
        s_duration = duration;
        s_start = EditorApplication.timeSinceStartup;
        s_next = s_start;
        s_index = 0;
        s_fast = fast;
        Log.Clear();
        if (!s_running)
            EditorApplication.update += Tick;
        s_running = true;
    }

    public static void Stop()
    {
        if (s_running)
            EditorApplication.update -= Tick;
        s_running = false;
    }

    public static void Note(string text)
    {
        double t = EditorApplication.timeSinceStartup - s_start;
        Log.Add(t.ToString("F2") + " " + text);
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            Stop();
            return;
        }
        double now = EditorApplication.timeSinceStartup;
        double t = now - s_start;
        if (t > s_duration)
        {
            Stop();
            return;
        }
        if (now < s_next)
            return;
        s_next = now + s_interval;
        string stamp = "f" + s_index.ToString("0000") + "_" + t.ToString("00.000");
        s_index++;
        if (!s_fast)
        {
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(s_folder, stamp + ".png"));
            return;
        }
        int w = Screen.width, h = Screen.height;
        if (w < 16 || h < 16)
            return;
        if (s_full == null || s_full.width != w || s_full.height != h)
        {
            if (s_full != null) s_full.Release();
            s_full = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
        }
        int sw = 960, sh = Mathf.RoundToInt(960f * h / w);
        if (s_small == null || s_small.width != sw || s_small.height != sh)
        {
            if (s_small != null) s_small.Release();
            s_small = new RenderTexture(sw, sh, 0, RenderTextureFormat.ARGB32);
        }
        ScreenCapture.CaptureScreenshotIntoRenderTexture(s_full);
        Graphics.Blit(s_full, s_small, new Vector2(1f, -1f), new Vector2(0f, 1f));
        string path = System.IO.Path.Combine(s_folder, stamp + ".jpg");
        int cw = sw, ch = sh;
        AsyncGPUReadback.Request(s_small, 0, TextureFormat.RGBA32, req =>
        {
            if (req.hasError) return;
            NativeArray<byte> data = req.GetData<byte>();
            byte[] jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)cw, (uint)ch, 0, 85).ToArray();
            System.IO.File.WriteAllBytes(path, jpg);
        });
    }
}
#endif
