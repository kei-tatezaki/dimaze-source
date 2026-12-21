#if UNITY_EDITOR
using System.Collections;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Claude の作業用（エディタ専用）。再生中、フレームの最後に画面を GPU から非同期で読み出し、
/// 小さな JPG で連番保存する（演出の確認動画用）。本編のビルドには入らない。
/// </summary>
public sealed class ClaudeCineRecorder : MonoBehaviour
{
    string folder;
    float interval, duration, start, next;
    int index;
    RenderTexture full, small;
    ClaudeAudioTap tap;

    /// <summary>保存する幅（既定 960）。ショート動画用に 1920 にして撮ることがある。</summary>
    public static int SmallWidth = 960;

    public static ClaudeCineRecorder Begin(string folder, float interval, float duration)
    {
        var go = new GameObject("[ClaudeCineRecorder]");
        DontDestroyOnLoad(go);
        var r = go.AddComponent<ClaudeCineRecorder>();
        r.folder = folder;
        System.IO.Directory.CreateDirectory(folder);
        r.interval = Mathf.Max(0.005f, interval);
        r.duration = duration;
        r.start = Time.realtimeSinceStartup;
        r.next = r.start;
        // 音も録る（AudioListener の出力をそのまま WAV へ）。2026-10-17
        var listener = Object.FindAnyObjectByType<AudioListener>();
        if (listener != null)
        {
            var tap = listener.gameObject.AddComponent<ClaudeAudioTap>();
            tap.path = System.IO.Path.Combine(folder, "audio.wav");
            r.tap = tap;
        }
        r.StartCoroutine(r.Run());
        return r;
    }

    IEnumerator Run()
    {
        var eof = new WaitForEndOfFrame();
        while (Time.realtimeSinceStartup - start < duration)
        {
            yield return eof;
            float now = Time.realtimeSinceStartup;
            if (now < next)
                continue;
            next = now + interval;
            Grab(now - start);
        }
        if (tap != null)
        {
            tap.Save();
            Destroy(tap);
        }
        Destroy(gameObject, 1f);
    }

    void Grab(float t)
    {
        int w = Screen.width, h = Screen.height;
        if (w < 16 || h < 16) return;
        if (full == null || full.width != w || full.height != h)
        {
            if (full != null) full.Release();
            full = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
        }
        int sw = SmallWidth, sh = Mathf.RoundToInt((float)SmallWidth * h / w);
        if (small == null || small.width != sw || small.height != sh)
        {
            if (small != null) small.Release();
            small = new RenderTexture(sw, sh, 0, RenderTextureFormat.ARGB32);
        }
        ScreenCapture.CaptureScreenshotIntoRenderTexture(full);
        bool flip = SystemInfo.graphicsUVStartsAtTop;
        if (flip)
            Graphics.Blit(full, small, new Vector2(1f, -1f), new Vector2(0f, 1f));
        else
            Graphics.Blit(full, small);
        string path = System.IO.Path.Combine(folder, "f" + index.ToString("0000") + "_" + t.ToString("00.000") + ".jpg");
        index++;
        int cw = sw, ch = sh;
        AsyncGPUReadback.Request(small, 0, TextureFormat.RGBA32, req =>
        {
            if (req.hasError) return;
            NativeArray<byte> data = req.GetData<byte>();
            byte[] jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)cw, (uint)ch, 0, 85).ToArray();
            System.IO.File.WriteAllBytes(path, jpg);
        });
    }

    /// <summary>
    /// 再生開始前に「起床演出が始まったら録る」を予約しておく（EditorPrefs）。
    /// 値は "フォルダ|秒数|間隔"。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Armed()
    {
        string arm = UnityEditor.EditorPrefs.GetString("ClaudeRecArmWakeUp", "");
        if (string.IsNullOrEmpty(arm))
            return;
        UnityEditor.EditorPrefs.DeleteKey("ClaudeRecArmWakeUp");
        var go = new GameObject("[ClaudeCineRecorderWatch]");
        DontDestroyOnLoad(go);
        go.AddComponent<Watch>().arm = arm;
    }

    sealed class Watch : MonoBehaviour
    {
        public string arm;
        void Update()
        {
            if (!DungeonWakeUpSequence.IsPlaying)
                return;
            string[] p = arm.Split('|');
            Begin(p[0], p.Length > 2 ? float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture) : 0.033f,
                p.Length > 1 ? float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) : 20f);
            Destroy(gameObject);
        }
    }

    void OnDestroy()
    {
        if (full != null) full.Release();
        if (small != null) small.Release();
    }
}

/// <summary>AudioListener に付けて、出てくる音をそのまま貯めて WAV に書く（作業用）。</summary>
public sealed class ClaudeAudioTap : MonoBehaviour
{
    public string path;
    readonly System.Collections.Generic.List<float> data = new System.Collections.Generic.List<float>(48000 * 2 * 30);
    int channels = 2;
    int rate;
    bool saved;

    void Awake() { rate = AudioSettings.outputSampleRate; }

    void OnAudioFilterRead(float[] buf, int ch)
    {
        channels = ch;
        lock (data) data.AddRange(buf);
    }

    public void Save()
    {
        if (saved) return;
        saved = true;
        float[] arr;
        lock (data) arr = data.ToArray();
        using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Create))
        using (var w = new System.IO.BinaryWriter(fs))
        {
            int bytes = arr.Length * 2;
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)channels);
            w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(bytes);
            for (int i = 0; i < arr.Length; i++)
                w.Write((short)(Mathf.Clamp(arr[i], -1f, 1f) * 32767f));
        }
    }

    void OnDestroy() { Save(); }
}
#endif
