using UnityEngine;

/// <summary>
/// セーブに失敗したことを画面の上のバナーで知らせる（2026-11-18）。
/// 30 秒以内の連続報告は無視し、5 秒（実時間）で消す。
/// </summary>
public static class SaveFailureNotice
{
    public const float CooldownSeconds = 30f;
    public const float ShowSeconds = 5f;

    static float s_lastShown = float.NegativeInfinity;
    static NoticeRunner s_runner;

    /// <summary>前回の表示から <see cref="CooldownSeconds"/> 以上たっていれば出してよい。</summary>
    public static bool ShouldShow(float now, float lastShown)
    {
        return now - lastShown >= CooldownSeconds;
    }

    public static void Report()
    {
        if (!Application.isPlaying)
            return;

        float now = Time.realtimeSinceStartup;
        if (!ShouldShow(now, s_lastShown))
            return;

        s_lastShown = now;
        ItemUseCastBannerUI.Show(GameStrings.Get("save.failed"));

        if (s_runner == null)
        {
            var go = new GameObject("SaveFailureNoticeRunner");
            go.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(go);
            s_runner = go.AddComponent<NoticeRunner>();
        }
        s_runner.Arm(now + ShowSeconds);
    }

    /// <summary>消す時刻を持つだけの隠し部品。最新の報告から 5 秒後にバナーを消す（バナー側に今の文言を返す口が無いので、他の文言が出ていても消える）。</summary>
    sealed class NoticeRunner : MonoBehaviour
    {
        float _hideAt = -1f;

        public void Arm(float hideAt)
        {
            _hideAt = hideAt;
        }

        void Update()
        {
            if (_hideAt < 0f || Time.realtimeSinceStartup < _hideAt)
                return;

            _hideAt = -1f;
            ItemUseCastBannerUI.Hide();
        }
    }
}
