using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.TextCore;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class TitleSceneController : MonoBehaviour
{
	private const string BootstrapSceneName = "PersistentBootstrap";

	[Header("本編")]
	[SerializeField]
	private Button playButton;

	[SerializeField]
	private GameObject saveSlotPanel;

	[SerializeField]
	private TitleSaveSlotPanelUI saveSlotPanelUi;

	[Header("ボタン")]
	[SerializeField]
	private Button settingsButton;

	[Tooltip("ゲームを終了する。未設定なら何もしない。")]
	[SerializeField]
	private Button quitButton;

	[Tooltip("アスレのテスト空間へ（テスター用）。TitleScene に置いた本物のボタン。未設定なら出さない。")]
	[SerializeField]
	private Button athleticTestButton;

	[Header("設定")]
	[SerializeField]
	private TitleSettingsPanelUI settingsPanelUi;

	[Header("UI クリック SE")]
	[SerializeField]
	private AudioClip uiClickClip;

	[SerializeField]
	[Range(0f, 1f)]
	private float uiClickVolume = 0.75f;

	[Header("BGM")]
	[SerializeField]
	private AudioClip titleBgmClip;

	[SerializeField]
	[Range(0f, 1f)]
	private float titleBgmVolume = 0.45f;

	[Header("ロード画面")]
	[SerializeField]
	private SceneLoadOverlay loadOverlay;

	[Header("背景演出")]
	[Tooltip("未設定なら演出なしで従来どおり動作する。")]
	[SerializeField]
	private TitleCameraRig cameraRig;

	[Tooltip("Dive 開始時に BGM をフェードアウトさせる秒数。")]
	[SerializeField]
	private float bgmFadeOutSeconds = 0.3f;

	[Header("TGSデモ")]
	[Tooltip("ON: タイトルに戻るたび（起動直後も含む）にセーブデータ（全スロット・メタ進行・習得スキル・ガイド視聴記録）を全部消し、ガイドを ON に戻す。ブースで来場者が入れ替わるたびに最初から遊ばせるため。TGS ビルド（DIMAZE_TGS）でだけ効く。製品版・通常の体験版では ON でも何もしない。")]
	[FormerlySerializedAs("resetGuideOnTitle")]
	[SerializeField]
	private bool resetBoothStateOnTitle = true;

	private AudioSource titleBgmSource;

	private bool _loading;

	private Button _wishlistButton;

	[SerializeField]
	private TitleNewsPanel newsPanel;

	private TitleNewsPanel _newsPanel;

	private TitleDifficultyPanelUI _difficultyPanel;

	private int _pendingNewGameSlot = -1;

	private void OnEnable()
	{
		UiCursorPolicy.ApplyMenuCursor();
		SceneManager.sceneLoaded += OnSceneLoaded;
		GameSettings.InteractionInputDeviceChanged += OnInteractionInputDeviceChanged;
	}

	private void OnDisable()
	{
		SceneManager.sceneLoaded -= OnSceneLoaded;
		GameSettings.InteractionInputDeviceChanged -= OnInteractionInputDeviceChanged;
		UiInputMode.ApplyForCurrentContext();
	}

	private void OnInteractionInputDeviceChanged(GameSettings.InteractionInputDevice _)
	{
		UiCursorPolicy.ApplyMenuCursor();
		RefreshTitleFocus();
	}

	private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		if (scene.name == "TitleScene")
		{
			UiCursorPolicy.ApplyMenuCursor();
			RefreshTitleFocus();
		}
	}

	private void Awake()
	{
		ResolveSettingsPanelUi();
		ValidateReferences();
		GameplayGuideDirector.ResetPlaybackForTitle();
		WorldSimulationPause.ForceResetForTitle();
		PlayerInputModeState.ForceClearAllBlocks();
		PersistentSceneLoadFlow.DestroyPersistentPlayerIfAny();
		// TGS: タイトルに来るたび（起動直後も含む）に、次の来場者向けにセーブとガイド記録を全部消す。
		// 2026-10-21: SSD 復旧で戻したこのファイルから呼び出しが抜けていて、TGS 版でもリセットされなくなっていた（本人の指摘）。
		if (resetBoothStateOnTitle && LocalFileSaveBackend.IsTgsBuild)
		{
			ResetBoothStateForNextVisitor();
		}
		SetSaveSlotPanelVisible(visible: false);
		SetSettingsPanelVisible(visible: false);
		EnsureTitleBgmPlaying();
		GameSettings.MasterVolumeChanged += OnMasterVolumeChanged;
		WireButton(playButton, OnPlayButtonClicked);
		WireButton(settingsButton, OnSettingsButtonClicked);
		WireButton(quitButton, OnQuitButtonClicked);
		WireButton(athleticTestButton, OnAthleticTestButtonClicked);
		// アスレは最小版で消した（2026-11-12 決定）。タイトルのボタンだけ残っていた（2026-11-14 体験版の点検）
		if (athleticTestButton != null && SpellEaterMinimalRules.Enabled)
		{
			athleticTestButton.gameObject.SetActive(false);
		}
		EnsureWishlistButton();
		EnsureTitleNews();
		if (saveSlotPanelUi != null)
		{
			saveSlotPanelUi.SlotActionRequested += OnSaveSlotActionRequested;
			saveSlotPanelUi.SlotDeleteRequested += OnSaveSlotDeleteRequested;
			saveSlotPanelUi.PanelCloseRequested += OnSaveSlotPanelCloseClicked;
		}
		if (cameraRig != null)
		{
			cameraRig.DiveStarted += OnDiveStarted;
		}
	}

	private static void ResetBoothStateForNextVisitor()
	{
		GameSessionState session = GameSessionState.Instance;
		for (int slot = 0; slot < GameSlotSaveData.SlotCount; slot++)
		{
			if (session != null)
			{
				session.DeleteSlotFile(slot);
			}
			else
			{
				GameSlotSaveReader.TryDeleteSlot(slot);
			}
		}
		GameplayGuideDirector.ResetSeenBeatsForAllSlots();
		if (!GameSettings.GameplayGuideEnabled)
		{
			GameSettings.SetGameplayGuideEnabled(enabled: true);
		}
		Debug.Log("[TitleSceneController] TGS: 次の来場者向けにセーブとガイド記録を全消去しました。");
	}

	private void OnDiveStarted()
	{
		if (_newsPanel != null)
		{
			_newsPanel.FadeOutAndHide(0.25f);
		}
		if (_difficultyPanel != null && _difficultyPanel.IsOpen)
		{
			StartCoroutine(_difficultyPanel.CoFadeOutAndClose(0.2f));
		}
		if (!(titleBgmSource == null) && titleBgmSource.isPlaying)
		{
			StartCoroutine(FadeOutTitleBgm(bgmFadeOutSeconds));
		}
	}

	private IEnumerator FadeOutTitleBgm(float seconds)
	{
		AudioSource src = titleBgmSource;
		if (!(src == null))
		{
			float from = src.volume;
			float t = 0f;
			while (t < seconds && src != null)
			{
				t += Time.unscaledDeltaTime;
				src.volume = Mathf.Lerp(from, 0f, (seconds > 0.001f) ? (t / seconds) : 1f);
				yield return null;
			}
			if (src != null)
			{
				src.volume = 0f;
				src.Stop();
			}
		}
	}

	private void ResolveSettingsPanelUi()
	{
		if (settingsPanelUi != null)
		{
			return;
		}
		settingsPanelUi = UnityEngine.Object.FindAnyObjectByType<TitleSettingsPanelUI>(FindObjectsInactive.Include);
		if (!(settingsPanelUi != null))
		{
			GameObject panel = FindSettingsPanelObject();
			if (!(panel == null))
			{
				settingsPanelUi = panel.GetComponentOrNull<TitleSettingsPanelUI>() ?? panel.AddComponent<TitleSettingsPanelUI>();
				settingsPanelUi.Configure(panel);
			}
		}
	}

	private static GameObject FindSettingsPanelObject()
	{
		Canvas[] canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
		for (int i = 0; i < canvases.Length; i++)
		{
			Transform found = FindByNameRecursive(canvases[i].transform, "SettingsPanel");
			if (found != null)
			{
				return found.gameObject;
			}
		}
		return null;
	}

	private static Transform FindByNameRecursive(Transform parent, string objectName)
	{
		if (parent == null || string.IsNullOrEmpty(objectName))
		{
			return null;
		}
		if (parent.name == objectName)
		{
			return parent;
		}
		for (int i = 0; i < parent.childCount; i++)
		{
			Transform found = FindByNameRecursive(parent.GetChild(i), objectName);
			if (found != null)
			{
				return found;
			}
		}
		return null;
	}

	private void ValidateReferences()
	{
		if (playButton == null)
		{
			Debug.LogError("[TitleSceneController] Play Button が未設定です。", this);
		}
		if (saveSlotPanel == null)
		{
			Debug.LogError("[TitleSceneController] Save Slot Panel が未設定です。", this);
		}
		if (saveSlotPanelUi == null)
		{
			Debug.LogError("[TitleSceneController] Save Slot Panel UI が未設定です。", this);
		}
		if (settingsButton == null)
		{
			Debug.LogError("[TitleSceneController] Settings Button が未設定です。", this);
		}
		if (settingsPanelUi == null)
		{
			Debug.LogError("[TitleSceneController] Settings Panel UI が未設定です。Canvas 配下の SettingsPanel に TitleSettingsPanelUI を付け、ここへ割り当ててください。", this);
		}
		if (loadOverlay == null)
		{
			Debug.LogError("[TitleSceneController] Load Overlay が未設定です。TitleSceneServices 配下の SceneLoadOverlayCanvas Prefab を割り当ててください。", this);
		}
	}

	private void OnDestroy()
	{
		GameSettings.MasterVolumeChanged -= OnMasterVolumeChanged;
		if (cameraRig != null)
		{
			cameraRig.DiveStarted -= OnDiveStarted;
		}
		StopTitleBgm();
		if (saveSlotPanelUi != null)
		{
			saveSlotPanelUi.SlotActionRequested -= OnSaveSlotActionRequested;
			saveSlotPanelUi.SlotDeleteRequested -= OnSaveSlotDeleteRequested;
			saveSlotPanelUi.PanelCloseRequested -= OnSaveSlotPanelCloseClicked;
		}
		if (_difficultyPanel != null)
		{
			_difficultyPanel.DifficultyChosen -= OnDifficultyChosen;
			_difficultyPanel.Cancelled -= OnDifficultyCancelled;
		}
	}

	private void EnsureTitleBgmPlaying()
	{
		if (!(titleBgmClip == null))
		{
			titleBgmSource = GetComponent<AudioSource>();
			if (titleBgmSource == null)
			{
				titleBgmSource = gameObject.AddComponent<AudioSource>();
			}
			GameAudioRouter.RouteAsBgmIfUnset(titleBgmSource);
			titleBgmSource.playOnAwake = false;
			titleBgmSource.loop = true;
			titleBgmSource.spatialBlend = 0f;
			titleBgmSource.clip = titleBgmClip;
			ApplyTitleBgmVolume();
			if (!titleBgmSource.isPlaying)
			{
				titleBgmSource.Play();
			}
		}
	}

	private void OnMasterVolumeChanged(float _)
	{
		ApplyTitleBgmVolume();
	}

	private void ApplyTitleBgmVolume()
	{
		if (!(titleBgmSource == null))
		{
			titleBgmSource.volume = titleBgmVolume;
		}
	}

	private void StopTitleBgm()
	{
		if (!(titleBgmSource == null))
		{
			titleBgmSource.Stop();
			titleBgmSource.clip = null;
		}
	}

	private void WireButton(Button button, UnityAction handler)
	{
		if (!(button == null))
		{
			button.onClick.AddListener(handler);
		}
	}

	// ── アスレのテスト空間へ（2026-11-10 テスター用ビルド）──
	// 2026-11-11: 前は設定ボタンを実行時に写して作っていた（翻訳・選択時の飾りまで写って「設定」に戻る不具合）。
	// 今は TitleScene に本物のボタン（athleticTestButton・文字は title.athletic_test_button）を置いている。

	private void OnAthleticTestButtonClicked()
	{
		if (_loading)
		{
			return;
		}
		_loading = true;
		StartCoroutine(StartAthleticTest());
	}

	private IEnumerator StartAthleticTest()
	{
		Debug.Log("[Title] アスレのテスト空間へ → PersistentBootstrap + AthleticTest", this);
		loadOverlay?.Show();
		yield return null;
		GameFlowBootIntent.Clear();
		PersistentSceneLoadFlow.NextSceneOverride = "AthleticTest";
		PersistentSceneLoadFlow.TearDownAllGameplayHosts();
		AsyncOperation op = SceneManager.LoadSceneAsync("PersistentBootstrap", LoadSceneMode.Single);
		if (op == null)
		{
			loadOverlay?.Hide();
			_loading = false;
			yield break;
		}
		while (!op.isDone)
		{
			yield return null;
		}
	}

	private void EnsureWishlistButton()
	{
		if (!WishlistPrompt.IsAvailable || _wishlistButton != null || settingsButton == null)
		{
			return;
		}
		RectTransform settingsRect = (RectTransform)settingsButton.transform;
		float step = 64f;
		if (quitButton != null)
		{
			float measured = settingsRect.anchoredPosition.y - ((RectTransform)quitButton.transform).anchoredPosition.y;
			if (measured > 1f)
			{
				step = measured;
			}
		}
		GameObject clone = UnityEngine.Object.Instantiate(settingsButton.gameObject, settingsRect.parent, worldPositionStays: false);
		clone.name = "Wishlist Button";
		clone.transform.SetSiblingIndex(settingsRect.GetSiblingIndex() + 1);
		RectTransform rect = (RectTransform)clone.transform;
		rect.anchoredPosition = settingsRect.anchoredPosition - new Vector2(0f, step);
		if (quitButton != null)
		{
			((RectTransform)quitButton.transform).anchoredPosition -= new Vector2(0f, step);
		}
		if (athleticTestButton != null)
		{
			((RectTransform)athleticTestButton.transform).anchoredPosition -= new Vector2(0f, step);   // 設定の下に入るので、その下のアスレも 1 段下げる
		}
		// 行の間をそろえる（2026-11-14: 「設定」と「ウィッシュリスト」の間が 1 行ぶん空いていた。step を「設定〜やめる」で測っていたため）。
		// 遊ぶ・設定 ／ ウィッシュリスト・（アスレ）・やめる の 2 組にして、組の間だけ半行あける
		if (playButton != null)
		{
			float row = ((RectTransform)playButton.transform).anchoredPosition.y - settingsRect.anchoredPosition.y;
			if (row > 1f)
			{
				rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, settingsRect.anchoredPosition.y - row * 1.5f);
				float y = rect.anchoredPosition.y - row;
				if (athleticTestButton != null && athleticTestButton.gameObject.activeSelf)
				{
					RectTransform ar = (RectTransform)athleticTestButton.transform;
					ar.anchoredPosition = new Vector2(ar.anchoredPosition.x, y);
					y -= row;
				}
				if (quitButton != null)
				{
					RectTransform qr = (RectTransform)quitButton.transform;
					qr.anchoredPosition = new Vector2(qr.anchoredPosition.x, y);
				}
			}
		}
		_wishlistButton = clone.GetComponent<Button>();
		_wishlistButton.onClick = new Button.ButtonClickedEvent();
		_wishlistButton.onClick.AddListener(OnWishlistButtonClicked);
		TMP_Text label = clone.GetComponentInChildren<TMP_Text>(includeInactive: true);
		if (label != null)
		{
			label.textWrappingMode = TextWrappingModes.NoWrap;
			label.overflowMode = TextOverflowModes.Overflow;
		}
		LocalizedText localized = clone.GetComponentInChildren<LocalizedText>(includeInactive: true);
		if (localized != null)
		{
			localized.SetKey("wishlist.button");
		}
		else if (label != null)
		{
			label.text = WishlistPrompt.ButtonLabel;
		}
		if (!(label != null))
		{
			return;
		}
		List<OTL_FeatureTag> features = ((label.fontFeatures != null) ? new List<OTL_FeatureTag>(label.fontFeatures) : new List<OTL_FeatureTag>());
		features.Remove(OTL_FeatureTag.kern);
		label.fontFeatures = features;
		float baseWidth = rect.sizeDelta.x;
		Action fit = () =>
		{
			if (!(label == null) && !(rect == null))
			{
				string text = (label.text.StartsWith("> ") ? label.text.Substring(2) : label.text);
				float b = label.GetPreferredValues("> " + text).x + 8f;
				rect.sizeDelta = new Vector2(Mathf.Max(baseWidth, b), rect.sizeDelta.y);
			}
		};
		fit();
		if (localized != null)
		{
			localized.TextRefreshed += (LocalizedText _) =>
			{
				fit();
			};
		}
	}

	private void OnWishlistButtonClicked()
	{
		if (!_loading)
		{
			WishlistPrompt.Open("title");
		}
	}

	private void EnsureTitleNews()
	{
		if (_newsPanel == null)
		{
			_newsPanel = ((newsPanel != null) ? newsPanel : UnityEngine.Object.FindFirstObjectByType<TitleNewsPanel>(FindObjectsInactive.Include));
		}
		if (_newsPanel == null)
		{
			return;
		}
		if (!CommunityLinks.IsAvailable)
		{
			_newsPanel.gameObject.SetActive(value: false);
			_newsPanel = null;
			return;
		}
		_newsPanel.Init(OnWishlistButtonClicked, () => _loading);
		List<Selectable> menu = new List<Selectable>();
		if (playButton != null)
		{
			menu.Add(playButton);
		}
		if (settingsButton != null)
		{
			menu.Add(settingsButton);
		}
		if (_wishlistButton != null)
		{
			menu.Add(_wishlistButton);
		}
		if (athleticTestButton != null && athleticTestButton.gameObject.activeSelf)
		{
			menu.Add(athleticTestButton);
		}
		if (quitButton != null)
		{
			menu.Add(quitButton);
		}
		_newsPanel.WireNavigation(menu);
	}

	private void UpdateTitleNewsVisibility()
	{
		if (!(_newsPanel == null))
		{
			bool show = (!(_difficultyPanel != null) || !_difficultyPanel.IsOpen) && (!(settingsPanelUi != null) || !settingsPanelUi.IsOpen) && (!(saveSlotPanel != null) || !saveSlotPanel.activeSelf) && !_loading;
			if (_newsPanel.gameObject.activeSelf != show)
			{
				_newsPanel.gameObject.SetActive(show);
			}
		}
	}

	private void Start()
	{
		ApplyUiButtonFeedback();
		if (!TryConsumeAutoNewGame() && !TryConsumeAutoContinue())
		{
			if (_wishlistButton != null)
			{
				WishlistPrompt.NotifyShown("title");
			}
			UiCursorPolicy.ApplyMenuCursor();
			UiEventSystemUtility.EnsureSingleEventSystem();
			StartCoroutine(DeferredRefreshTitleFocus());
		}
	}

	private bool TryConsumeAutoNewGame()
	{
		int slotIndex = TitleSceneIntent.ConsumeAutoNewGameSlot();
		if (slotIndex < 0 || _loading)
		{
			return false;
		}
		if (loadOverlay == null)
		{
			Debug.LogWarning("[Title] loadOverlay が未設定のため自動 New Game を中止し、通常のタイトルを表示します。", this);
			return false;
		}
		Debug.Log("[Title] ゲームオーバーからの自動 New Game slot=" + slotIndex, this);
		cameraRig?.SkipToBlack();
		StopTitleBgm();
		SetSaveSlotPanelVisible(visible: false);
		GameFlowBootIntent.SetNewGame(slotIndex, TitleSceneIntent.PendingAutoNewGameDifficulty);
		TitleSceneIntent.Clear();
		_loading = true;
		StartCoroutine(StartMainGame(slotIndex, isNewGame: true));
		return true;
	}

	private bool TryConsumeAutoContinue()
	{
		int slotIndex = TitleSceneIntent.ConsumeAutoContinueSlot();
		if (slotIndex < 0 || _loading)
		{
			return false;
		}
		if (loadOverlay == null)
		{
			Debug.LogWarning("[Title] loadOverlay が未設定のため自動 Continue を中止し、通常のタイトルを表示します。", this);
			return false;
		}
		GameSlotSummary summary = GameSlotSaveReader.GetSummary(slotIndex);
		if (summary.IsEmpty || summary.HasLoadProblem)
		{
			Debug.LogWarning("[Title] 自動 Continue のセーブが読めないため、通常のタイトルを表示します。 slot=" + slotIndex, this);
			return false;
		}
		Debug.Log("[Title] 死亡画面からの自動 Continue slot=" + slotIndex, this);
		cameraRig?.SkipToBlack();
		StopTitleBgm();
		SetSaveSlotPanelVisible(visible: false);
		GameFlowBootIntent.SetContinue(slotIndex);
		TitleSceneIntent.Clear();
		_loading = true;
		StartCoroutine(StartMainGame(slotIndex, isNewGame: false));
		return true;
	}

	private IEnumerator DeferredRefreshTitleFocus()
	{
		yield return null;
		UiInputMode.ApplyForCurrentContext();
		RefreshTitleFocus();
	}

	private void Update()
	{
		if (!_loading && WasCancelPressedThisFrame())
		{
			if (_difficultyPanel != null && _difficultyPanel.IsOpen)
			{
				_difficultyPanel.HandleCancel();
				RefreshTitleFocus();
			}
			else if (settingsPanelUi != null && settingsPanelUi.IsOpen)
			{
				SetSettingsPanelVisible(visible: false);
			}
			else if (saveSlotPanel != null && saveSlotPanel.activeSelf)
			{
				SetSaveSlotPanelVisible(visible: false);
			}
		}
	}

	private static bool WasCancelPressedThisFrame()
	{
		if (InputDevicePreference.UsesGamepadInput())
		{
			InputAction cancel = ProjectInputActions.UiCancel;
			if (cancel != null && cancel.WasPerformedThisFrame())
			{
				return true;
			}
		}
		return Keyboard.current?.escapeKey.wasPressedThisFrame ?? false;
	}

	private void LateUpdate()
	{
		if (!_loading && InputDevicePreference.UsesGamepadInput() && UiCursorPolicy.ShouldUseMenuCursor())
		{
			EventSystem es = EventSystem.current;
			if (!(es != null) || !(es.currentSelectedGameObject != null))
			{
				RefreshTitleFocus();
			}
		}
	}

	private void RefreshTitleFocus()
	{
		UpdateTitleNewsVisibility();
		if (_difficultyPanel != null && _difficultyPanel.IsOpen)
		{
			UiInputMode.FocusOrClear(null, _difficultyPanel.GetDefaultFocusSelectable());
		}
		else if (settingsPanelUi != null && settingsPanelUi.IsOpen)
		{
			UiInputMode.FocusOrClear(null, settingsPanelUi.GetDefaultFocusSelectable());
		}
		else if (saveSlotPanel != null && saveSlotPanel.activeSelf)
		{
			Selectable slotFocus = ((saveSlotPanelUi != null) ? saveSlotPanelUi.GetDefaultFocusSelectable() : null);
			UiInputMode.FocusOrClear(saveSlotPanel, slotFocus);
		}
		else
		{
			UiInputMode.FocusOrClear(null, playButton);
		}
	}

	private void ApplyUiButtonFeedback()
	{
		UiButtonFeedbackInstaller installer = UnityEngine.Object.FindAnyObjectByType<UiButtonFeedbackInstaller>(FindObjectsInactive.Include);
		if (!(installer == null))
		{
			if (uiClickClip != null)
			{
				installer.Configure(uiClickClip, null, uiClickVolume, uiClickVolume * 0.45f);
			}
			installer.ApplyToChildren();
		}
	}

	private void OnQuitButtonClicked()
	{
		if (!_loading)
		{
			Debug.Log("[Title] ゲームを終了します。", this);
			Application.Quit();
		}
	}

	private void OnSettingsButtonClicked()
	{
		if (!_loading)
		{
			if (settingsPanelUi == null)
			{
				Debug.LogError("[TitleSceneController] Settings Panel UI が未設定です。", this);
				return;
			}
			SetSaveSlotPanelVisible(visible: false);
			SetSettingsPanelVisible(visible: true);
		}
	}

	private void SetSettingsPanelVisible(bool visible)
	{
		if (!(settingsPanelUi == null))
		{
			if (visible)
			{
				settingsPanelUi.OpenPanel();
				UiCursorPolicy.ApplyMenuCursor();
			}
			else
			{
				settingsPanelUi.ClosePanel();
				UiCursorPolicy.ApplyMenuCursor();
			}
			RefreshTitleFocus();
		}
	}

	/// <summary>
	/// 再生ボタン → セーブ選択画面（各セーブの通算の記録つき）。そこで選んだらすぐ始まる。
	/// 難易度の選択は出さない（2026-10-14 に HARD 一本化）。
	/// </summary>
	private void OnPlayButtonClicked()
	{
		if (_loading)
		{
			return;
		}
		saveSlotPanelUi?.RefreshRows();
		if (cameraRig != null)
		{
			cameraRig.EnterApproach(() =>
			{
				SetSaveSlotPanelVisible(visible: true);
			});
		}
		else
		{
			SetSaveSlotPanelVisible(visible: true);
		}
	}

	private void OnSaveSlotPanelCloseClicked()
	{
		SetSaveSlotPanelVisible(visible: false);
		cameraRig?.CancelApproach();
	}

	private void OnSaveSlotDeleteRequested(int slotIndex)
	{
		if (!_loading)
		{
			if (!GameSlotSaveReader.TryDeleteSlot(slotIndex))
			{
				Debug.LogWarning("[Title] セーブ削除に失敗しました slot=" + slotIndex, this);
				return;
			}
			saveSlotPanelUi?.RefreshRows();
			RefreshTitleFocus();
		}
	}

	private void OnSaveSlotActionRequested(int slotIndex, bool isNewGame)
	{
		if (!_loading)
		{
			if (isNewGame)
			{
				// 難易度は HARD 一本（2026-10-14）。選択画面は出さない。
				GameFlowBootIntent.SetNewGame(slotIndex, RunDifficulty.Hard);
				BeginMainGameTransition(slotIndex, isNewGame: true);
				return;
			}
			GameFlowBootIntent.SetContinue(slotIndex);
			BeginMainGameTransition(slotIndex, isNewGame: false);
		}
	}

	private void OpenDifficultyPanelForNewGame(int slotIndex)
	{
		_pendingNewGameSlot = slotIndex;
		EnsureDifficultyPanel();
		SetSaveSlotPanelVisible(visible: false);
		_difficultyPanel.OpenPanel();
		RefreshTitleFocus();
	}

	private void EnsureDifficultyPanel()
	{
		if (!(_difficultyPanel != null))
		{
			_difficultyPanel = TitleDifficultyPanelUI.EnsureExists(transform);
			_difficultyPanel.DifficultyChosen += OnDifficultyChosen;
			_difficultyPanel.Cancelled += OnDifficultyCancelled;
		}
	}

	private void OnDifficultyChosen(RunDifficulty difficulty)
	{
		if (!_loading && _pendingNewGameSlot >= 0)
		{
			int slotIndex = _pendingNewGameSlot;
			_pendingNewGameSlot = -1;
			Debug.Log("[Title] New game slot=" + slotIndex + " difficulty=" + difficulty, this);
			GameFlowBootIntent.SetNewGame(slotIndex, difficulty);
			BeginMainGameTransition(slotIndex, isNewGame: true);
		}
	}

	private void OnDifficultyCancelled()
	{
		if (!_loading)
		{
			_pendingNewGameSlot = -1;
			_difficultyPanel?.ClosePanel();
			SetSaveSlotPanelVisible(visible: true);
		}
	}

	private void BeginMainGameTransition(int slotIndex, bool isNewGame)
	{
		TitleSceneIntent.Clear();
		_loading = true;
		if (cameraRig != null)
		{
			cameraRig.PlayDive(() =>
			{
				HideAllTitlePanels();
				StartCoroutine(StartMainGame(slotIndex, isNewGame));
			});
		}
		else
		{
			HideAllTitlePanels();
			StartCoroutine(StartMainGame(slotIndex, isNewGame));
		}
	}

	private void HideAllTitlePanels()
	{
		_difficultyPanel?.ClosePanel();
		SetSaveSlotPanelVisible(visible: false);
	}

	private CanvasGroup _titleMenuGroup;

	/// <summary>
	/// セーブ選択画面を開いている間は、タイトルのメニュー（プレイ・設定…）とロゴを隠す（2026-10-14）。
	/// 暗幕越しにカードの横から覗いて読みにくかった。押せないようにもしておく（パッドの移動先に入らないように）。
	/// </summary>
	private void SetTitleMenuHidden(bool hidden)
	{
		if (playButton == null)
		{
			return;
		}
		if (_titleMenuGroup == null)
		{
			Transform menu = playButton.transform.parent;
			_titleMenuGroup = menu.GetComponent<CanvasGroup>();
			if (_titleMenuGroup == null)
			{
				_titleMenuGroup = menu.gameObject.AddComponent<CanvasGroup>();
			}
		}
		_titleMenuGroup.alpha = hidden ? 0f : 1f;
		_titleMenuGroup.interactable = !hidden;
		_titleMenuGroup.blocksRaycasts = !hidden;
	}

	private void SetSaveSlotPanelVisible(bool visible)
	{
		if (saveSlotPanel != null)
		{
			saveSlotPanel.SetActive(visible);
		}
		SetTitleMenuHidden(visible);
		if (visible)
		{
			saveSlotPanelUi?.RefreshRows();
		}
		UiCursorPolicy.ApplyMenuCursor();
		RefreshTitleFocus();
	}

	private IEnumerator StartMainGame(int slotIndex, bool isNewGame)
	{
		Debug.Log("[Title] Main game slot=" + slotIndex + " new=" + isNewGame + " → PersistentBootstrap", this);
		SceneLoadOverlay overlay = loadOverlay;
		if (overlay == null)
		{
			_loading = false;
			yield break;
		}
		overlay?.Show();
		overlay?.SetStats(isNewGame ? SceneLoadStatsFormatter.FormatForNewGame(slotIndex) : SceneLoadStatsFormatter.FormatFromSlot(slotIndex));
		yield return null;
		PersistentSceneLoadFlow.TearDownAllGameplayHosts();
		AsyncOperation op = SceneManager.LoadSceneAsync("PersistentBootstrap", LoadSceneMode.Single);
		if (op == null)
		{
			Debug.LogError("[Title] Bootstrap シーンを読み込めません: PersistentBootstrap", this);
			overlay?.Hide();
			_loading = false;
			yield break;
		}
		op.allowSceneActivation = false;
		while (op.progress < 0.9f)
		{
			overlay?.SetProgress(Mathf.Clamp01(op.progress / 0.9f));
			yield return null;
		}
		overlay?.SetStatus("読み込み中…");
		op.allowSceneActivation = true;
		while (!op.isDone)
		{
			yield return null;
		}
	}
}
