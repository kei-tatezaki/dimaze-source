using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 拠点（ShopScene）に着いたとき、持っているディムグリフを 1 枚ずつ開封させる画面。
///
/// 1 枚につき、その色の効果が 3 つ出る。必ず 1 つ選ぶ（降りられない）。
/// 選んだ効果は <see cref="LayerRunState"/> に載り、次の層に効く。
///
/// **選択肢は長方形ではなく、実物の石板メッシュをその場でレンダリングして貼っている。**
/// 紋章・セル調・輪郭線がそのまま出るので、背中で見ているものと同じ物だと分かる。
///
/// 見た目はプレハブ（<see cref="DimglyphRevealView"/>、UI/Resources/RuntimeUi/DimglyphRevealView.prefab）。
/// 開くたびに出して、閉じたら消す。中身（効果の文言・石板の絵）は開くたびに入れる。
/// </summary>
[DefaultExecutionOrder(-40)]
public class DimglyphRevealScreen : MonoBehaviour
{
    const string HubSceneName = "ShopScene";

    static readonly Color DangerColor = new Color(0.95f, 0.26f, 0.20f);
    static readonly Color RewardColor = new Color(1.00f, 0.82f, 0.32f);

    /// <summary>石板を撮るための作業場。他の物が写り込まない高さ。</summary>
    static readonly Vector3 StagePos = new Vector3(0f, 6000f, 0f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var go = new GameObject("__DimglyphRevealScreen");
        go.AddComponent<DimglyphRevealScreen>();
        DontDestroyOnLoad(go);
    }

    GameObject rootCanvas;
    readonly List<DimglyphEffect> choices = new List<DimglyphEffect>();
    /// <summary>
    /// この拠点訪問で選び済みの効果。同じ色を 2 枚開けても同じ効果は 2 回出さない。
    /// 開封が終わって画面を閉じたら空に戻す（次の層ではまた全部出る）。
    /// </summary>
    readonly HashSet<DimglyphEffectId> takenThisVisit = new HashSet<DimglyphEffectId>();
    readonly List<RenderTexture> textures = new List<RenderTexture>();
    DimglyphType currentType;
    bool showing;
    List<Canvas> hiddenUi;
    bool pushedPanel;
    float nextHideSweep;
    readonly List<Button> cardButtons = new List<Button>();
    readonly List<TextMeshProUGUI> cardNumbers = new List<TextMeshProUGUI>();
    TextMeshProUGUI subLabel;
    bool padAffordances;

    /// <summary>
    /// 拠点に着いてから開封画面を出すまでの待ち。
    /// 暗転が明けて拠点が見えてから始めたいので、フェード明けを待ってさらにこれだけ置く。
    /// </summary>
    const float OpenDelayAfterFade = 1.1f;

    /// <summary>フェードが明けた時刻。まだ明けていないなら 0。</summary>
    float hubVisibleSince;

    void Update()
    {
        if (showing)
        {
            if (Time.unscaledTime >= nextHideSweep)
            {
                nextHideSweep = Time.unscaledTime + 0.2f;
                SweepHideGameplayUi();
                UiCursorPolicy.ApplyKeyboardMouseCursor(true);
                RefreshInputAffordances();
            }
            TickKeys();
            return;
        }

        if (DimglyphRun.Count <= 0)
            return;

        if (SceneManager.GetActiveScene().name != HubSceneName)
        {
            hubVisibleSince = 0f;
            return;
        }

        if (!IsHubVisibleLongEnough())
            return;

        ShowNext();
    }

    /// <summary>
    /// 暗転が明けて、拠点が <see cref="OpenDelayAfterFade"/> のあいだ見えていたか。
    ///
    /// シーンはロードが終わった時点でアクティブになるが、画面はまだ暗転のままのことがある。
    /// そこで開くと、ロード中に選択肢が出てきたように見えてしまう。
    /// </summary>
    bool IsHubVisibleLongEnough()
    {
        SceneTransitionScreenFade fade = SceneTransitionScreenFade.Instance;
        if (fade != null && fade.IsOpaque)
        {
            hubVisibleSince = 0f;   // まだ暗い。明けてから数え直す。
            return false;
        }

        if (hubVisibleSince <= 0f)
        {
            hubVisibleSince = Time.unscaledTime;
            return false;
        }

        return Time.unscaledTime - hubVisibleSince >= OpenDelayAfterFade;
    }

    void ShowNext()
    {
        if (DimglyphRun.Count <= 0)
        {
            Close();
            return;
        }

        currentType = DimglyphRun.Held[0];
        choices.Clear();
        choices.AddRange(DimglyphEffects.Pick(currentType, 3, takenThisVisit));
        if (choices.Count == 0)
        {
            DimglyphRun.TryRemoveAt(0);
            return;
        }

        Build();
        showing = true;

        DimglyphAudioBank bank = DimglyphAudioBank.Load();
        if (bank != null)
            DimglyphAudioBank.Play(bank.revealOpen, bank.revealVolume);

        SweepHideGameplayUi();
        nextHideSweep = Time.unscaledTime + 0.2f;
        Debug.Log("[Dimglyph] 開封画面: " + currentType + " / 残り " + DimglyphRun.Count + "枚");
    }

    void TickKeys()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null)
            return;

        if (kb.digit1Key.wasPressedThisFrame) Choose(0);
        else if (kb.digit2Key.wasPressedThisFrame) Choose(1);
        else if (kb.digit3Key.wasPressedThisFrame) Choose(2);
    }

    void Choose(int index)
    {
        if (!showing || index < 0 || index >= choices.Count)
            return;

        DimglyphAudioBank bank = DimglyphAudioBank.Load();
        if (bank != null)
            DimglyphAudioBank.Play(bank.ResolveChoose(currentType), bank.chooseVolume);

        LayerRunState.Apply(choices[index].Id);
        takenThisVisit.Add(choices[index].Id);
        DimglyphLayerDriver.MarkArmed();
        DimglyphRun.TryRemoveAt(0);

        showing = false;
        DestroyUi();

        // まだ持っていれば、次のフレームに Update が次の 1 枚を出す。
        // その間もカーソルは出したままにしておく（ちらつき防止）。
        if (DimglyphRun.Count <= 0)
            Close();
    }

    void Close()
    {
        if (showing)
        {
            DimglyphAudioBank bank = DimglyphAudioBank.Load();
            if (bank != null)
                DimglyphAudioBank.Play(bank.revealClose, bank.revealVolume);
        }

        showing = false;
        hubVisibleSince = 0f;
        takenThisVisit.Clear();
        DestroyUi();

        if (hiddenUi != null)
        {
            TgsDemoMode.RestoreGameplayUi(hiddenUi);
            hiddenUi = null;
        }

        if (pushedPanel)
        {
            pushedPanel = false;
            UiPanelStack.Pop(UiPanelStack.Layer.SkillSwap);
            UiEventSystemUtility.ClearSelected();
            UiCursorPolicy.ApplyForCurrentMode();
        }
    }

    /// <summary>画面だけ畳む。カーソル状態と HUD の伏せはそのまま。</summary>
    /// <summary>画面だけ畳む。カーソル状態と HUD の伏せはそのまま。</summary>
    void DestroyUi()
    {
        cardButtons.Clear();
        cardNumbers.Clear();
        subLabel = null;

        if (rootCanvas != null)
        {
            Destroy(rootCanvas);
            rootCanvas = null;
        }
        for (int i = 0; i < textures.Count; i++)
        {
            if (textures[i] == null) continue;
            textures[i].Release();
            Destroy(textures[i]);
        }
        textures.Clear();
    }

    /// <summary>
    /// TgsDemoMode.HideGameplayUi() は ScreenSpaceOverlay の Canvas を全部伏せるので、
    /// カーソル用の Canvas まで消えてクリックできなくなる。それだけは戻す。
    /// </summary>
    /// <summary>
    /// 開封中はゲーム中の HUD を伏せる。TgsDemoMode.HideGameplayUi() をそのまま使うと
    /// カーソル用 Canvas とこの画面自身まで消すので、除外を入れた自前版。
    /// 拠点の HUD は到着の数フレーム後に有効になるものがあるので、開封中は定期的にさらう。
    /// </summary>
    void SweepHideGameplayUi()
    {
        if (hiddenUi == null)
            hiddenUi = new List<Canvas>();

        Canvas[] all = FindObjectsByType<Canvas>(FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            Canvas c = all[i];
            if (c == null || !c.enabled || !c.isRootCanvas)
                continue;
            if (c.renderMode != RenderMode.ScreenSpaceOverlay)
                continue;
            if (c.name == "CustomUiCursorCanvas")
                continue;                       // これを消すとクリックできなくなる
            if (rootCanvas != null && c.gameObject == rootCanvas)
                continue;                       // 開封画面自身
            if (c.GetComponentInParent<SceneLoadOverlay>() != null)
                continue;
            if (c.name.Contains("SceneTransitionFadeCanvas"))
                continue;

            c.enabled = false;
            hiddenUi.Add(c);
        }
    }

    void OnDisable() => Close();

    // ==================================================================
    //  UI（見た目はプレハブ DimglyphRevealView）
    // ==================================================================
    void Build()
    {
        DestroyUi();

        // HUD を伏せるのは ShowNext / Update 側でやる。
        // 拠点の HUD は着いてから遅れて有効になるので、一度だけでは取りこぼす。

        // これを積まないとカーソルは Move モード（画面中央に固定）のままで、選択肢を触れない。
        // SkillSwap 相当＝ESC より上位の、割り込み不可レイヤーとして扱う。
        if (!pushedPanel)
        {
            pushedPanel = UiPanelStack.TryPush(UiPanelStack.Layer.SkillSwap);
            if (!pushedPanel)
                Debug.LogWarning("[Dimglyph] UiPanelStack へ積めなかった。カーソルが出ない可能性がある。");
        }
        UiCursorPolicy.ApplyKeyboardMouseCursor(true);

        padAffordances = InputDevicePreference.UsesGamepadInput();

        Color accent = currentType == DimglyphType.Danger ? DangerColor : RewardColor;
        string titleText = GameStrings.Get(currentType == DimglyphType.Danger
            ? "dimglyph.reveal.title.danger"
            : "dimglyph.reveal.title.reward");

        DimglyphRevealView view = BakedUiPrefab.Spawn<DimglyphRevealView>(null);
        if (view == null)
        {
            var go = new GameObject(nameof(DimglyphRevealView));
            view = go.AddComponent<DimglyphRevealView>();
            view.BakeLayout();
        }
        rootCanvas = view.gameObject;
        rootCanvas.name = "DimglyphRevealCanvas";

        if (EventSystem.current == null)
        {
            var es = new GameObject("__DimglyphEventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();
            es.transform.SetParent(rootCanvas.transform, false);
        }

        view.title.text = titleText;
        view.title.color = accent;

        subLabel = view.sub;
        subLabel.text = GameStrings.Get(padAffordances ? "dimglyph.reveal.sub.pad" : "dimglyph.reveal.sub");

        // 石板のスナップショットを撮る
        RenderTexture[] shots = RenderTablets(choices.Count);

        for (int i = 0; i < view.cards.Length; i++)
        {
            DimglyphRevealView.Card card = view.cards[i];
            bool used = i < choices.Count;
            card.root.SetActive(used);   // 余ったカードは隠す（横並びなので残りが中央に寄る）
            if (!used)
                continue;

            DimglyphEffect e = choices[i];
            int index = i;

            card.number.text = (i + 1).ToString();
            card.number.color = accent;
            card.number.gameObject.SetActive(!padAffordances);   // パッドに 1/2/3 は意味がない
            cardNumbers.Add(card.number);

            card.tablet.texture = shots != null && i < shots.Length ? shots[i] : null;

            card.name.text = e.DisplayName;
            card.name.color = Color.white;
            card.upside.text = e.Upside;

            bool hasDownside = !string.IsNullOrEmpty(e.Downside);
            card.downside.gameObject.SetActive(hasDownside);
            if (hasDownside)
                card.downside.text = e.Downside;

            card.button.onClick.AddListener(() => Choose(index));
            card.hover.Setup(accent);
            cardButtons.Add(card.button);
        }

        // パッドの左右移動。端まで行ったら反対側に回る
        for (int i = 0; i < cardButtons.Count; i++)
        {
            Navigation nav = new Navigation();
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnLeft = cardButtons[(i - 1 + cardButtons.Count) % cardButtons.Count];
            nav.selectOnRight = cardButtons[(i + 1) % cardButtons.Count];
            cardButtons[i].navigation = nav;
        }

        FocusFirstCardIfGamepad();
    }

    /// <summary>パッドのときは最初の選択肢にフォーカスを置く。キーマウなら選択を外す。</summary>
    void FocusFirstCardIfGamepad()
    {
        if (cardButtons.Count == 0)
            return;

        UiInputMode.FocusOrClear(null, cardButtons[0]);
    }

    /// <summary>
    /// 開封中にパッド↔キーマウを持ち替えても迷子にならないようにする。
    /// フォーカスが抹けてしまったときの拾い直しもここ。
    /// </summary>
    void RefreshInputAffordances()
    {
        if (rootCanvas == null || cardButtons.Count == 0)
            return;

        bool pad = InputDevicePreference.UsesGamepadInput();
        if (pad != padAffordances)
        {
            padAffordances = pad;

            if (subLabel != null)
                subLabel.text = GameStrings.Get(pad ? "dimglyph.reveal.sub.pad" : "dimglyph.reveal.sub");

            for (int i = 0; i < cardNumbers.Count; i++)
            {
                if (cardNumbers[i] != null)
                    cardNumbers[i].gameObject.SetActive(!pad);
            }

            FocusFirstCardIfGamepad();
            return;
        }

        if (!pad)
            return;

        EventSystem es = EventSystem.current;
        GameObject selected = es != null ? es.currentSelectedGameObject : null;
        if (selected == null || !selected.activeInHierarchy
            || !selected.transform.IsChildOf(rootCanvas.transform))
        {
            FocusFirstCardIfGamepad();
        }
    }

    /// <summary>
    /// 石板のプレハブを作業場に置いて、1 枚ずつ RenderTexture へ撮る。
    /// 透過で撮るので、UI 側には石碑の形だけが乗る。
    /// </summary>
    RenderTexture[] RenderTablets(int count)
    {
        DimglyphBackMount mount = DimglyphBackMount.Active;
        GameObject prefab = mount != null ? mount.PrefabForType(currentType) : null;
        if (prefab == null)
            return null;

        var stage = new GameObject("__DimglyphStage");
        stage.transform.position = StagePos;

        var lightGo = new GameObject("L");
        lightGo.transform.SetParent(stage.transform, false);
        Light key = lightGo.AddComponent<Light>();
        key.type = LightType.Directional;
        key.intensity = 1.2f;
        key.color = new Color(1f, 0.97f, 0.93f);
        lightGo.transform.rotation = Quaternion.Euler(28f, -24f, 0f);

        var camGo = new GameObject("C");
        camGo.transform.SetParent(stage.transform, false);
        Camera cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        cam.orthographic = true;
        cam.orthographicSize = 0.32f;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 4f;
        cam.enabled = false;
        camGo.transform.position = StagePos + new Vector3(0f, 0.26f, -1.6f);
        camGo.transform.LookAt(StagePos + new Vector3(0f, 0.26f, 0f));

        GameObject tablet = Instantiate(prefab, StagePos, Quaternion.Euler(0f, 0f, 0f), stage.transform);
        foreach (Collider c in tablet.GetComponentsInChildren<Collider>(true)) c.enabled = false;

        var result = new RenderTexture[count];
        for (int i = 0; i < count; i++)
        {
            var rt = new RenderTexture(384, 448, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            rt.Create();
            cam.targetTexture = rt;
            // 少しだけ角度を変えて、3 枚が完全に同じ絵にならないようにする
            tablet.transform.rotation = Quaternion.Euler(0f, (i - 1) * 7f, 0f);
            cam.Render();
            cam.targetTexture = null;
            result[i] = rt;
            textures.Add(rt);
        }

        DestroyImmediate(stage);
        return result;
    }

}
