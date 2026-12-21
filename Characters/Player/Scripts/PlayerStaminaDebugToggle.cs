using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// テスト用: デバッグキー（F7）でスタミナを無限にする。もう一度押すと解除。
///
/// 出るのはエディタと Development Build だけ（製品ビルドには出さない）。
/// TestScene に限らず、どのシーンでも効く。
///
/// <b>状態をここ（常駐する部品）に持たせる。</b>プレイヤーの <see cref="PlayerLocomotionStamina"/> 側だけに持たせると、
/// シーン遷移やリトライでプレイヤーが作り直されたときに無限が黙って切れる。
/// ここが「無限にしたい」を覚えておき、いまのプレイヤーへ付け直す。
///
/// 無限の中身（消費の各入口を止めて満タンに保つ）は <see cref="PlayerLocomotionStamina.SetInfiniteStamina"/> が持つ。
///
/// <b>使うキー F7 の理由。</b>F1/F2 はダンジョンの次へ／もう一度、F8 は環境音の切り替え、F9 はコンボ表示、
/// F6 はスキルのストック追加パネルが使っている。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerStaminaDebugToggle : MonoBehaviour
{
    bool _infinite;
    string _toast = "";
    float _toastUntilUnscaled;
    PlayerLocomotionStamina _stamina;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        // 製品ビルドでは出さない。エディタと Development Build だけ。
        if (!Debug.isDebugBuild)
            return;

        if (FindFirstObjectByType<PlayerStaminaDebugToggle>() != null)
            return;

        var go = new GameObject("PlayerStaminaDebugToggle");
        DontDestroyOnLoad(go);
        go.AddComponent<PlayerStaminaDebugToggle>();
    }

    void Update()
    {
        if (WasTogglePressed())
        {
            _infinite = !_infinite;
            _toast = _infinite ? "スタミナ無限: ON（F7 で解除）" : "スタミナ無限: OFF";
            _toastUntilUnscaled = Time.unscaledTime + 2f;
        }

        // プレイヤーが作り直されても付け直す。探すのは見つからないあいだだけ。
        if (_stamina == null)
            _stamina = PlayerLocomotionStamina.FindPlayerInstance();

        if (_stamina != null && _stamina.InfiniteStamina != _infinite)
            _stamina.SetInfiniteStamina(_infinite);
    }

    static bool WasTogglePressed()
    {
#if ENABLE_INPUT_SYSTEM
        Keyboard keyboard = Keyboard.current;
        return !DebugFunctionKeyGuard.Claimed && keyboard != null && keyboard.f7Key.wasPressedThisFrame;   // 試作の塔の巡回中は使わない（2026-11-10）
#else
        return Input.GetKeyDown(KeyCode.F7);
#endif
    }

    void OnDisable()
    {
        // 無効になるとき（アプリ終了・再コンパイル）に、プレイヤー側へ無限を残さない。
        if (_stamina != null && _stamina.InfiniteStamina)
            _stamina.SetInfiniteStamina(false);
    }

    void OnGUI()
    {
        bool toastActive = Time.unscaledTime < _toastUntilUnscaled;
        if (!_infinite && !toastActive)
            return;

        // 無限のあいだは常に出す。ゲージは常に満タンで、見た目だけでは「無限」と「たまたま満タン」が区別できない。
        string text = toastActive ? _toast : "∞ スタミナ無限（F7 で解除）";

        float scale = Mathf.Max(1f, Screen.height / 900f);
        Matrix4x4 previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        var rect = new Rect(12f, Screen.height / scale - 34f, 280f, 24f);
        Color previousColor = GUI.color;

        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);

        GUI.color = _infinite ? new Color(0.6f, 1f, 0.7f) : Color.white;
        GUI.Label(new Rect(rect.x + 8f, rect.y + 2f, rect.width - 8f, rect.height), text);

        GUI.color = previousColor;
        GUI.matrix = previousMatrix;
    }
}
