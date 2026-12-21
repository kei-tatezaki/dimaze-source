using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Canvas 配下の Button にクリック SE / ホバー SE / クリック縮みを一括で付与する。
/// Main Canvas や Title の Canvas ルートに手置きする。
/// </summary>
[DisallowMultipleComponent]
public sealed class UiButtonFeedbackInstaller : MonoBehaviour
{
    [Header("SE")]
    [SerializeField] AudioClip clickClip;
    [SerializeField] AudioClip hoverClip;
    [SerializeField, Range(0f, 1f)] float clickVolume = 0.75f;
    [SerializeField, Range(0f, 1f)] float hoverVolume = 0.35f;

    [Header("演出")]
    [SerializeField] bool enableClickSound = true;
    [SerializeField] bool enableHoverSound = true;
    [SerializeField] bool enableClickPunch = true;
    [SerializeField, Range(0.5f, 1f)] float clickPunchScale = 0.92f;
    [SerializeField, Min(0.01f)] float clickPunchDurationSeconds = 0.08f;
    [SerializeField] bool includeInactive = true;

    static UiButtonFeedbackInstaller s_active;

    /// <summary>
    /// 実行時に生成した Button から使う窓口。
    /// <see cref="ApplyToChildren"/> は Awake 時点の Button しか見ないので、
    /// あとから <c>Instantiate</c> したボタン（強化パネルのタブ・購入ボタン、リスト行など）は
    /// **押しても何の反応も無い**ままになる。生成側から <see cref="ApplyToRuntimeButton"/> を呼ぶこと。
    /// </summary>
    public static UiButtonFeedbackInstaller Active
    {
        get
        {
            if (s_active == null)
            {
                s_active = FindFirstObjectByType<UiButtonFeedbackInstaller>(FindObjectsInactive.Include);
            }

            return s_active;
        }
    }

    /// <summary>
    /// 実行時生成のボタンに反応を付ける。
    /// <paramref name="includeSound"/> を false にすると<b>縮みとホバーだけ</b>付く。
    /// 自前の SE を鳴らすボタン（拠点のタブや購入ボタンは HubAudio を鳴らす）で
    /// 汎用クリック音と二重に鳴るのを避けるため。
    /// </summary>
    public static void ApplyToRuntimeButton(Button button, bool includeSound = true)
        => Active?.ApplyToButton(button, includeSound);

    void Awake()
    {
        if (s_active == null)
            s_active = this;

        ApplyToChildren();
    }

    void OnDestroy()
    {
        if (s_active == this)
            s_active = null;
    }

    public void Configure(AudioClip click, AudioClip hover, float clickVol, float hoverVol)
    {
        if (click != null)
            clickClip = click;

        if (hover != null)
            hoverClip = hover;

        clickVolume = Mathf.Clamp01(clickVol);
        hoverVolume = Mathf.Clamp01(hoverVol);
    }

    public void ApplyToChildren()
    {
        Button[] buttons = GetComponentsInChildren<Button>(includeInactive);
        for (int i = 0; i < buttons.Length; i++)
            ApplyToButton(buttons[i]);
    }

    public void ApplyToButton(Button button) => ApplyToButton(button, includeSound: true);

    public void ApplyToButton(Button button, bool includeSound)
    {
        if (button == null)
            return;

        if (!includeSound)
        {
            ApplyClickPunch(button);
            return;
        }

        if (enableClickSound && clickClip != null)
        {
            UiButtonClickSound clickSound = button.GetComponent<UiButtonClickSound>();
            if (clickSound == null)
                clickSound = button.gameObject.AddComponent<UiButtonClickSound>();
            clickSound.Configure(clickClip, clickVolume);
        }

        if (enableHoverSound)
        {
            AudioClip clip = hoverClip != null ? hoverClip : clickClip;
            if (clip != null)
            {
                UiButtonHoverSound hoverSound = button.GetComponent<UiButtonHoverSound>();
                if (hoverSound == null)
                    hoverSound = button.gameObject.AddComponent<UiButtonHoverSound>();
                hoverSound.Configure(clip, hoverVolume);
            }
        }

        ApplyClickPunch(button);
    }

    void ApplyClickPunch(Button button)
    {
        if (!enableClickPunch)
            return;

        UiButtonClickPunch punch = button.GetComponent<UiButtonClickPunch>();
        if (punch == null)
            punch = button.gameObject.AddComponent<UiButtonClickPunch>();
        punch.Configure(clickPunchScale, clickPunchDurationSeconds);
    }
}
