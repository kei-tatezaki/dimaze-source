using System.Collections;
using Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-420)]
public sealed class DungeonPortalArrivalSequence : MonoBehaviour
{
	[Header("有効化")]
	[Tooltip("OFF で演出を丸ごと無効化する（デバッグ用）。")]
	[SerializeField]
	private bool enableSequence = true;

	[Tooltip("この深度以上に降り立ったときだけ再生する。0 が1層。既定の 1 は「1層は起床演出、2層目以降はポータル」という住み分け。")]
	[SerializeField]
	[Min(0f)]
	private int minDepth = 1;

	[Header("ポータル")]
	[Tooltip("出現させるゲート Prefab。空なら DungeonBossRoomDirector の上りゲート、それも無ければ Resources/Dungeon/FloorAscendGate を使う。")]
	[SerializeField]
	private GameObject portalPrefab;

	[Tooltip("到着地点から見て、ポータルを何メートル後ろへ引くか。そのまま主人公が歩いて出てくる距離になる。")]
	[SerializeField]
	[Min(0.6f)]
	private float portalBackDistance = 2.8f;

	[Tooltip("後ろが壁でこれ以下しか下がれないときは演出を諦める（壁の中に門が生える事故を防ぐ）。")]
	[SerializeField]
	[Min(0.4f)]
	private float minPortalBackDistance = 1.3f;

	[Tooltip("後方の空き判定に使う半径。門の幅の半分くらいが目安。")]
	[SerializeField]
	[Min(0.1f)]
	private float portalClearanceRadius = 0.9f;

	[Tooltip("空き判定と地面判定で見る層。既定は全部。")]
	[SerializeField]
	private LayerMask environmentMask = -1;

	[Tooltip("ポータルの見た目の大きさ倍率。Prefab の原寸に掛ける。")]
	[SerializeField]
	[Min(0.2f)]
	private float portalScaleMultiplier = 1f;

	[Tooltip("床からの高さ調整（m）。門が埋まる／浮くときにここで合わせる。")]
	[SerializeField]
	private float portalGroundOffset;

	[Header("尺")]
	[Tooltip("門が無から開き切るまで。")]
	[SerializeField]
	[Min(0.1f)]
	private float portalOpenSeconds = 0.95f;

	[Tooltip("開き切ってから主人公が踏み出すまでの溜め。")]
	[SerializeField]
	[Min(0f)]
	private float holdAfterOpenSeconds = 0.22f;

	[Tooltip("歩いて出てくる速度（m/s）。歩きモーションに合う値にする。")]
	[SerializeField]
	[Min(0.2f)]
	private float emergeWalkSpeed = 1.45f;

	[Tooltip("歩き切れなかったときの打ち切り時間。")]
	[SerializeField]
	[Min(0.5f)]
	private float maxWalkSeconds = 6f;

	[Tooltip("歩行のこの割合まで進んだら門を閉じ始める。")]
	[SerializeField]
	[Range(0f, 1f)]
	private float portalCloseStartProgress = 0.5f;

	[Tooltip("門が閉じ切るまで。")]
	[SerializeField]
	[Min(0.1f)]
	private float portalCloseSeconds = 0.7f;

	[Tooltip("歩き終わってからカメラを返すまでの余韻。")]
	[SerializeField]
	[Min(0f)]
	private float arrivalHoldSeconds = 0.45f;

	[Header("開閉のカーブ")]
	[Tooltip("時間 0..1 に対する門の大きさ 0..1。末尾で 1 を超えると「ぐっと開いて落ち着く」。")]
	[SerializeField]
	private AnimationCurve openCurve = new AnimationCurve(new Keyframe(0f, 0f, 0f, 1.6f), new Keyframe(0.68f, 1.08f, 0.4f, 0.4f), new Keyframe(1f, 1f, 0f, 0f));

	[Tooltip("閉じるときの大きさ。1 → 0。")]
	[SerializeField]
	private AnimationCurve closeCurve = new AnimationCurve(new Keyframe(0f, 1f, 0f, -0.4f), new Keyframe(0.35f, 0.92f, -0.4f, -1.2f), new Keyframe(1f, 0f, -2.2f, 0f));

	[Header("カメラ（斜め横）")]
	[Tooltip("進行方向から何度ずらして構えるか。90 が真横、0 が真正面。")]
	[SerializeField]
	[Range(20f, 110f)]
	private float cameraSideAngleDegrees = 68f;

	[Tooltip("被写体（門と到着地点の中間）からの距離。")]
	[SerializeField]
	[Min(1.5f)]
	private float cameraDistance = 5.2f;

	[Tooltip("カメラの高さ（被写体の足元基準）。")]
	[SerializeField]
	private float cameraHeight = 1.9f;

	[Tooltip("注視点の高さ（被写体の足元基準）。胸～肩あたり。")]
	[SerializeField]
	private float cameraLookHeight = 1.15f;

	[SerializeField]
	[Range(20f, 90f)]
	private float fieldOfView = 46f;

	[Tooltip("演出のあいだに寄っていく量（開始時はこの倍だけ遠い）。0 で寄せない。")]
	[SerializeField]
	[Range(0f, 0.5f)]
	private float cameraPushIn = 0.14f;

	[Tooltip("演出のあいだに回り込む角度。0 で固定カメラ。")]
	[SerializeField]
	[Range(-30f, 30f)]
	private float cameraOrbitDegrees = 7f;

	[Tooltip("カメラの手前に壁があれば、その手前まで引き寄せる。")]
	[SerializeField]
	private bool avoidCameraWallClip = true;

	[Header("カメラの返し方")]
	[Tooltip("ON: 最後にゲームプレイカメラの背面位置へ滑らかに寄せてから返す。斜めの絵からいきなり背面へ切り替わる段差が消える。\nOFF: 暗転を一枚挟んで切り替える（従来の起床演出と同じ返し方）。")]
	[SerializeField]
	private bool smoothHandoffToGameplayCamera = true;

	[Tooltip("滑らかに返すときの尺。")]
	[SerializeField]
	[Min(0.05f)]
	private float handoffSeconds = 0.9f; // 2026-10-21: 0.5 だと横から背後へ 110° を一気に回って速すぎた

	[Tooltip("暗転で返すときの落とし／明けの尺。")]
	[SerializeField]
	[Min(0.01f)]
	private float fadeOutSeconds = 0.14f;

	[SerializeField]
	[Min(0.01f)]
	private float fadeInSeconds = 0.24f;

	[Header("音")]
	[Tooltip("門が開く瞬間。空なら Resources の音バンクから拾う。")]
	[SerializeField]
	private AudioClip portalOpenClip;

	[Tooltip("門が閉じる瞬間。空なら Resources の音バンクから拾う。")]
	[SerializeField]
	private AudioClip portalCloseClip;

	[Tooltip("門が開いているあいだ鳴らすループ。空なら Resources の音バンクから拾う。")]
	[SerializeField]
	private AudioClip portalLoopClip;

	[SerializeField]
	[Range(0f, 1f)]
	private float portalVolume = 0.85f;

	[Header("スキップ（長押し）")]
	[SerializeField]
	private bool allowSkip = true;

	[Tooltip("この秒数が経つまでスキップを受け付けない（誤爆防止）。")]
	[SerializeField]
	[Min(0f)]
	private float skipEnableDelay = 0.6f;

	[Tooltip("押し続けてスキップが成立するまでの秒数。")]
	[SerializeField]
	[Min(0.05f)]
	private float skipHoldSeconds = 0.6f;

	[Tooltip("離したときゲージが戻る速さの倍率。")]
	[SerializeField]
	[Min(0.1f)]
	private float skipReleaseDecayScale = 2f;

	[SerializeField]
	private string skipHintText = "長押しでスキップ";

	[Header("繋ぎ")]
	[Tooltip("ON: 絵が出来上がるまでロード画面を出したままにし、出来た同フレームに閉じて明転する。")]
	[SerializeField]
	private bool holdLoadOverlayUntilShotReady = true;

	[Tooltip("ロード画面を閉じる前に待つフレーム数。Cinemachine の Brain が新しいカメラの姿勢を反映するのに最低 1 フレーム要る。")]
	[SerializeField]
	[Min(1f)]
	private int shotReadyWarmupFrames = 2;

	[Tooltip("1 フレームで演出の時計を進める上限（秒）。重いフレームで演出が一瞬で終わるのを防ぐ。")]
	[SerializeField]
	[Min(0.005f)]
	private float maxFrameStepSeconds = 0.05f;

	[Header("デバッグ")]
	[SerializeField]
	private bool logStateChanges = true;

	private const string PortalPrefabResourcePath = "Dungeon/FloorAscendGate";

	private Canvas _skipCanvas;

	private CanvasGroup _skipGroup;

	private Image _skipGaugeFill;

	private Image _blackout;

	public static bool IsPlaying { get; private set; }

	public static IEnumerator CoPlayIfPending()
	{
		DungeonPortalArrivalSequence sequence = Object.FindFirstObjectByType<DungeonPortalArrivalSequence>(FindObjectsInactive.Include);
		bool temporaryHost = false;
		if (sequence == null)
		{
			GameObject host = new GameObject("DungeonPortalArrivalSequence(Auto)");
			sequence = host.AddComponent<DungeonPortalArrivalSequence>();
			temporaryHost = true;
		}
		try
		{
			if (sequence.ShouldPlayNow())
			{
				yield return sequence.CoRun();
			}
		}
		finally
		{
			if (temporaryHost && sequence != null)
			{
				Object.Destroy(sequence.gameObject);
			}
		}
	}

	private bool ShouldPlayNow()
	{
		if (!enableSequence || !isActiveAndEnabled || IsPlaying)
		{
			return false;
		}
		if (DungeonWakeUpSequence.IsPlaying)
		{
			return false;
		}
		DungeonRunController run = Object.FindFirstObjectByType<DungeonRunController>(FindObjectsInactive.Include);
		if (run == null)
		{
			return false;
		}
		return run.CurrentDepth >= minDepth;
	}

	[ContextMenu("演出テスト再生")]
	private void DebugPlay()
	{
		if (!Application.isPlaying)
		{
			Debug.LogWarning("[DungeonPortalArrivalSequence] Play 中のみテストできます。", this);
		}
		else
		{
			StartCoroutine(CoRun());
		}
	}

	private IEnumerator CoRun()
	{
		Transform player = ResolvePlayer();
		if (player == null)
		{
			Debug.LogWarning("[DungeonPortalArrivalSequence] プレイヤーが見つからないため演出を見送ります。", this);
			yield break;
		}
		GameObject prefab = ResolvePortalPrefab();
		if (prefab == null)
		{
			Debug.LogWarning("[DungeonPortalArrivalSequence] ポータル Prefab が見つかりません。 Inspector で割り当てるか Resources/Dungeon/FloorAscendGate を置いてください。演出を見送ります。", this);
			yield break;
		}
		Vector3 arrivalPosition = player.position;
		Vector3 facing = Flatten(player.forward);
		if (facing.sqrMagnitude < 0.0001f)
		{
			facing = Vector3.forward;
		}
		facing.Normalize();
		if (!TryResolvePortalDistance(arrivalPosition, facing, out var backDistance))
		{
			Debug.LogWarning("[DungeonPortalArrivalSequence] 到着地点の後方に門を置く空きがありません" + $"（必要 {minPortalBackDistance:0.0}m）。演出を見送ります。", this);
			yield break;
		}
		Vector3 portalPosition = arrivalPosition - facing * backDistance;
		if (TryFindGroundY(portalPosition, out var groundY))
		{
			portalPosition.y = groundY;
		}
		Vector3 portalVisualPosition = portalPosition + Vector3.up * portalGroundOffset;
		IsPlaying = true;
		CinematicCameraDirector director = CinematicCameraDirector.TryResolve();
		CharacterController controller = player.GetComponent<CharacterController>();
		SimplePlayerController mover = player.GetComponentOrNull<SimplePlayerController>() ?? player.GetComponentInChildren<SimplePlayerController>();
		GameObject portal = null;
		GameObject cameraRoot = null;
		bool cameraTaken = false;
		CinematicCharacterVeil veil = null;
		Coroutine veilRoutine = null;
		PlayerInputModeState.SetCinematicBlock(block: true);
		try
		{
			portal = Object.Instantiate(prefab, portalVisualPosition, Quaternion.LookRotation(facing, Vector3.up));
			Vector3 portalFullScale = portal.transform.localScale * Mathf.Max(0.05f, portalScaleMultiplier);
			CinematicGateUtility.NeutralizePortalInstance(portal);
			portal.transform.localScale = portalFullScale * 0.0005f;
			TeleportPlayer(player, controller, portalPosition + facing * 0.1f, Quaternion.LookRotation(facing, Vector3.up));
			veil = new CinematicCharacterVeil(player);
			veil.Hide();
			veilRoutine = StartCoroutine(CoKeepVeiled(veil));
			Vector3 subject = Vector3.Lerp(portalPosition, arrivalPosition, 0.45f);
			float sideSign = ChooseOpenSide(subject, facing);
			cameraRoot = new GameObject("PortalArrivalCamera");
			CinemachineVirtualCamera vcam = cameraRoot.AddComponent<CinemachineVirtualCamera>();
			vcam.Follow = null;
			vcam.LookAt = null;
			vcam.Priority = 0;
			vcam.m_Lens.FieldOfView = fieldOfView;
			ApplyCameraPose(vcam.transform, subject, facing, sideSign, 0f);
			if (director != null)
			{
				cameraTaken = director.BeginProceduralShot(vcam);
			}
			if (!cameraTaken)
			{
				Debug.LogWarning("[DungeonPortalArrivalSequence] カメラを確保できないため、 ポータル演出をゲームプレイカメラのまま進めます。", this);
			}
			BuildSkipUi();
			if (cameraTaken)
			{
				for (int i = 0; i < shotReadyWarmupFrames; i++)
				{
					yield return null;
				}
			}
			if (holdLoadOverlayUntilShotReady)
			{
				SceneLoadOverlay.Instance?.Hide();
			}
			SceneTransitionScreenFade fade = SceneTransitionScreenFade.Resolve(this);
			if (fade != null)
			{
				yield return fade.CoFadeInIfOpaque();
			}
			if (logStateChanges)
			{
				Debug.Log("[DungeonPortalArrivalSequence] ポータル登場演出を開始します。" + string.Format(" 後退 {0:0.00}m / カメラ {1}", backDistance, cameraTaken ? "確保" : "無し"), this);
			}
			float totalWalkSeconds = backDistance / Mathf.Max(0.2f, emergeWalkSpeed);
			float sequenceSeconds = portalOpenSeconds + holdAfterOpenSeconds + totalWalkSeconds + arrivalHoldSeconds;
			float elapsed = 0f;
			float held = 0f;
			bool skipped = false;
			bool walking = false;
			bool closing = false;
			bool shown = false;
			bool skipArmed = !IsSkipHeld();
			float closeElapsed = 0f;
			float walkElapsed = 0f;
			PlayPortalSfx(ResolveOpenClip(), portalPosition);
			StartPortalLoop(portal);
			while (elapsed < sequenceSeconds)
			{
				float dt = Mathf.Min(Time.deltaTime, maxFrameStepSeconds);
				elapsed += dt;
				if (!closing)
				{
					float openT = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, portalOpenSeconds));
					portal.transform.localScale = portalFullScale * Mathf.Max(0.0005f, openCurve.Evaluate(openT));
				}
				else
				{
					closeElapsed += dt;
					float closeT = Mathf.Clamp01(closeElapsed / Mathf.Max(0.01f, portalCloseSeconds));
					portal.transform.localScale = portalFullScale * Mathf.Max(0.0005f, closeCurve.Evaluate(closeT));
				}
				if (!walking && elapsed >= portalOpenSeconds + holdAfterOpenSeconds)
				{
					walking = true;
					if (!shown)
					{
						RevealCharacter(ref veilRoutine, veil);
						shown = true;
					}
					if (mover != null)
					{
						mover.BeginScriptedWalk(facing, emergeWalkSpeed);
					}
				}
				if (walking)
				{
					walkElapsed += dt;
					float progress = Mathf.Clamp01(Vector3.Dot(Flatten(player.position - portalPosition), facing) / Mathf.Max(0.01f, backDistance));
					if (mover == null)
					{
						Vector3 next = Vector3.MoveTowards(player.position, arrivalPosition, emergeWalkSpeed * dt);
						MovePlayer(player, controller, next);
						progress = Mathf.Clamp01(Vector3.Dot(Flatten(player.position - portalPosition), facing) / Mathf.Max(0.01f, backDistance));
					}
					if (!closing && progress >= portalCloseStartProgress)
					{
						closing = true;
						closeElapsed = 0f;
						PlayPortalSfx(ResolveCloseClip(), portalPosition);
					}
					if ((progress >= 0.995f || walkElapsed >= maxWalkSeconds) && mover != null && mover.IsScriptedWalkActive)
					{
						mover.EndScriptedWalk();
						MovePlayer(player, controller, arrivalPosition);
						sequenceSeconds = elapsed + arrivalHoldSeconds;
					}
				}
				if (cameraTaken && vcam != null)
				{
					float shotT = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, sequenceSeconds));
					ApplyCameraPose(vcam.transform, subject, facing, sideSign, shotT);
				}
				if (allowSkip && elapsed >= skipEnableDelay)
				{
					ShowSkipUi(Mathf.Clamp01((elapsed - skipEnableDelay) / 0.35f) * 0.85f);
					bool skipDown = IsSkipHeld();
					if (!skipArmed && !skipDown)
					{
						skipArmed = true;
					}
					held = ((!(skipArmed & skipDown)) ? Mathf.Max(0f, held - dt * skipReleaseDecayScale) : (held + dt));
					SetSkipGauge(Mathf.Clamp01(held / skipHoldSeconds));
					if (held >= skipHoldSeconds)
					{
						skipped = true;
						break;
					}
				}
				yield return null;
			}
			if (mover != null && mover.IsScriptedWalkActive)
			{
				mover.EndScriptedWalk();
			}
			if (!shown)
			{
				RevealCharacter(ref veilRoutine, veil);
			}
			if (skipped)
			{
				yield return CoBlackout(1f, fadeOutSeconds);
				MovePlayer(player, controller, arrivalPosition);
				DestroyPortal(ref portal);
				if (cameraTaken && director != null)
				{
					director.EndProceduralShot();
				}
				PlayerInputModeState.SetCinematicBlock(block: false);
				yield return CoBlackout(0f, fadeInSeconds);
			}
			else if ((smoothHandoffToGameplayCamera & cameraTaken) && director != null && vcam != null)
			{
				yield return CoHandoffToGameplayCamera(vcam.transform, player);
				DestroyPortal(ref portal);
				director.EndProceduralShot();
				PlayerInputModeState.SetCinematicBlock(block: false);
			}
			else
			{
				yield return CoBlackout(1f, fadeOutSeconds);
				DestroyPortal(ref portal);
				if (cameraTaken && director != null)
				{
					director.EndProceduralShot();
				}
				PlayerInputModeState.SetCinematicBlock(block: false);
				yield return CoBlackout(0f, fadeInSeconds);
			}
		}
		finally
		{
			DungeonPortalArrivalSequence dungeonPortalArrivalSequence = this;
			dungeonPortalArrivalSequence.RevealCharacter(ref veilRoutine, veil);
			if (portal != null)
			{
				Object.Destroy(portal);
			}
			if (cameraRoot != null)
			{
				Object.Destroy(cameraRoot);
			}
			dungeonPortalArrivalSequence.DestroySkipUi();
			PlayerInputModeState.SetCinematicBlock(block: false);
			IsPlaying = false;
		}
	}

	private void ApplyCameraPose(Transform cam, Vector3 subject, Vector3 facing, float sideSign, float t)
	{
		if (!(cam == null))
		{
			Vector3 dir = Quaternion.AngleAxis(sideSign * (cameraSideAngleDegrees + cameraOrbitDegrees * t), Vector3.up) * facing;
			float distance = cameraDistance * Mathf.Lerp(1f + cameraPushIn, 1f, t);
			Vector3 lookPoint = subject + Vector3.up * cameraLookHeight;
			Vector3 desired = subject + dir * distance + Vector3.up * cameraHeight;
			if (avoidCameraWallClip)
			{
				desired = PullOutOfWall(lookPoint, desired);
			}
			cam.SetPositionAndRotation(desired, Quaternion.LookRotation(lookPoint - desired, Vector3.up));
		}
	}

	private Vector3 PullOutOfWall(Vector3 from, Vector3 to)
	{
		Vector3 delta = to - from;
		float length = delta.magnitude;
		if (length < 0.01f)
		{
			return to;
		}
		Vector3 dir = delta / length;
		if (Physics.SphereCast(from, 0.25f, dir, out var hit, length, environmentMask, QueryTriggerInteraction.Ignore))
		{
			return from + dir * Mathf.Max(0.6f, hit.distance - 0.25f);
		}
		return to;
	}

	private float ChooseOpenSide(Vector3 subject, Vector3 facing)
	{
		Vector3 origin = subject + Vector3.up * cameraLookHeight;
		float right = MeasureOpenDistance(origin, Quaternion.AngleAxis(cameraSideAngleDegrees, Vector3.up) * facing);
		if (!(MeasureOpenDistance(origin, Quaternion.AngleAxis(0f - cameraSideAngleDegrees, Vector3.up) * facing) > right + 0.35f))
		{
			return 1f;
		}
		return -1f;
	}

	private float MeasureOpenDistance(Vector3 origin, Vector3 dir)
	{
		float max = cameraDistance * (1f + cameraPushIn);
		if (!Physics.SphereCast(origin, 0.25f, dir, out var hit, max, environmentMask, QueryTriggerInteraction.Ignore))
		{
			return max;
		}
		return hit.distance;
	}

	/// <summary>
	/// 返す先の背後カメラ。<b>使っていない方を拾わない</b>（2026-10-21）。
	/// 以前は FindFirstObjectByType(Include) で、PersistentBootstrap に残っている止まった Main Camera（(-18, 11.6) あたり）を拾っていた。
	/// そのカメラで背後位置を計算するので、返しの 0.5 秒で全然違う所へ振り回され、最後に本物の背後へ一瞬で切り替わっていた。
	/// </summary>
	private static ThirdPersonFollowCamera ResolveGameplayFollowCamera()
	{
		Camera main = Camera.main;
		if (main != null)
		{
			ThirdPersonFollowCamera onMain = main.GetComponent<ThirdPersonFollowCamera>();
			if (onMain != null)
			{
				return onMain;
			}
		}
		ThirdPersonFollowCamera fallback = null;
		foreach (ThirdPersonFollowCamera f in Object.FindObjectsByType<ThirdPersonFollowCamera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
		{
			if (f == null)
			{
				continue;
			}
			if (f.isActiveAndEnabled)
			{
				return f;
			}
			if (fallback == null && f.gameObject.activeInHierarchy)
			{
				fallback = f;
			}
		}
		return fallback;
	}

	private IEnumerator CoHandoffToGameplayCamera(Transform cam, Transform player)
	{
		Vector3 playerPivot = player.position + Vector3.up * 1.5f;
		ThirdPersonFollowCamera follow = ResolveGameplayFollowCamera();
		Vector3 targetPos;
		Quaternion targetRot;
		if (follow != null)
		{
			follow.SnapBehindTargetImmediate();
			targetPos = follow.transform.position;
			targetRot = follow.transform.rotation;
		}
		else
		{
			Vector3 flat = Flatten(player.forward);
			if (flat.sqrMagnitude < 0.0001f)
			{
				flat = Vector3.forward;
			}
			flat.Normalize();
			targetPos = playerPivot - flat * 4f + Vector3.up * 1f;
			targetRot = Quaternion.LookRotation(playerPivot - targetPos, Vector3.up);
		}
		if (avoidCameraWallClip)
		{
			Vector3 clamped = PullOutOfWall(playerPivot, targetPos);
			if ((clamped - targetPos).sqrMagnitude > 1E-06f)
			{
				targetPos = clamped;
				targetRot = Quaternion.LookRotation(playerPivot - targetPos, Vector3.up);
			}
		}
		Vector3 startPos = cam.position;
		Quaternion startRot = cam.rotation;
		float elapsed = 0f;
		while (elapsed < handoffSeconds)
		{
			elapsed += Time.deltaTime;
			float u = Mathf.Clamp01(elapsed / handoffSeconds);
			u = u * u * (3f - 2f * u);
			Vector3 pos = Vector3.Lerp(startPos, targetPos, u);
			if (avoidCameraWallClip)
			{
				pos = PullOutOfWall(player.position + Vector3.up * cameraLookHeight, pos);
			}
			cam.SetPositionAndRotation(pos, Quaternion.Slerp(startRot, targetRot, u));
			yield return null;
		}
		cam.SetPositionAndRotation(targetPos, targetRot);
		yield return null;
	}

	private bool TryResolvePortalDistance(Vector3 arrival, Vector3 facing, out float distance)
	{
		Vector3 origin = arrival + Vector3.up * 1f;
		Vector3 back = -facing;
		for (float d = portalBackDistance; d >= minPortalBackDistance; d -= 0.2f)
		{
			if (!Physics.SphereCast(origin, portalClearanceRadius, back, out var _, d, environmentMask, QueryTriggerInteraction.Ignore) && TryFindGroundY(arrival + back * d, out var _))
			{
				distance = d;
				return true;
			}
		}
		distance = 0f;
		return false;
	}

	private bool TryFindGroundY(Vector3 position, out float y)
	{
		if (Physics.Raycast(position + Vector3.up * 2.5f, Vector3.down, out var hit, 6f, environmentMask, QueryTriggerInteraction.Ignore))
		{
			y = hit.point.y;
			return true;
		}
		y = position.y;
		return false;
	}

	private GameObject ResolvePortalPrefab()
	{
		return CinematicGateUtility.ResolveGatePrefab(portalPrefab);
	}

	private void DestroyPortal(ref GameObject portal)
	{
		if (!(portal == null))
		{
			Object.Destroy(portal);
			portal = null;
		}
	}

	private void PlayPortalSfx(AudioClip clip, Vector3 position)
	{
		if (!(clip == null))
		{
			GameSfx.PlayAtPoint(clip, position, portalVolume);
		}
	}

	private AudioClip ResolveOpenClip()
	{
		if (!(portalOpenClip != null))
		{
			return DungeonAscentAudioBank.Load()?.portalOpen;
		}
		return portalOpenClip;
	}

	private AudioClip ResolveCloseClip()
	{
		if (!(portalCloseClip != null))
		{
			return DungeonAscentAudioBank.Load()?.portalClose;
		}
		return portalCloseClip;
	}

	private AudioClip ResolveLoopClip()
	{
		if (!(portalLoopClip != null))
		{
			return DungeonAscentAudioBank.Load()?.portalLoop;
		}
		return portalLoopClip;
	}

	private AudioSource StartPortalLoop(GameObject portal)
	{
		AudioClip clip = ResolveLoopClip();
		if (clip == null || portal == null)
		{
			return null;
		}
		GameObject gameObject = new GameObject("PortalLoop");
		gameObject.transform.SetParent(portal.transform, worldPositionStays: false);
		AudioSource audioSource = gameObject.AddComponent<AudioSource>();
		audioSource.clip = clip;
		audioSource.loop = true;
		audioSource.playOnAwake = false;
		audioSource.spatialBlend = 1f;
		audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
		audioSource.minDistance = 3f;
		audioSource.maxDistance = 40f;
		DungeonAscentAudioBank bank = DungeonAscentAudioBank.Load();
		audioSource.volume = ((bank != null) ? bank.portalLoopVolume : 0.5f);
		GameSfx.Route(audioSource, GameSfxBus.Sfx);
		audioSource.Play();
		return audioSource;
	}

	private static Transform ResolvePlayer()
	{
		GameObject go = GameObject.FindGameObjectWithTag("Player");
		if (!(go != null))
		{
			return null;
		}
		return go.transform;
	}

	private static Vector3 Flatten(Vector3 v)
	{
		v.y = 0f;
		return v;
	}

	private static void TeleportPlayer(Transform player, CharacterController controller, Vector3 position, Quaternion rotation)
	{
		int num;
		if (controller != null)
		{
			num = (controller.enabled ? 1 : 0);
			if (num != 0)
			{
				controller.enabled = false;
			}
		}
		else
		{
			num = 0;
		}
		player.SetPositionAndRotation(position, rotation);
		if (num != 0)
		{
			controller.enabled = true;
		}
		PlayerSpawnUtility.SnapCharacterControllerToGround(player);
	}

	private static void MovePlayer(Transform player, CharacterController controller, Vector3 position)
	{
		if (controller != null && controller.enabled)
		{
			Vector3 delta = position - player.position;
			delta.y = 0f;
			controller.Move(delta);
		}
		else
		{
			Vector3 next = position;
			next.y = player.position.y;
			player.position = next;
		}
	}

	private IEnumerator CoKeepVeiled(CinematicCharacterVeil veil)
	{
		while (veil != null)
		{
			veil.Tick();
			yield return null;
		}
	}

	private void RevealCharacter(ref Coroutine routine, CinematicCharacterVeil veil)
	{
		if (routine != null)
		{
			StopCoroutine(routine);
			routine = null;
		}
		veil?.Reveal();
	}

	private static bool IsSkipHeld()
	{
		Keyboard keyboard = Keyboard.current;
		if (keyboard != null && keyboard.anyKey.isPressed)
		{
			return true;
		}
		Mouse mouse = Mouse.current;
		if (mouse != null && mouse.leftButton.isPressed)
		{
			return true;
		}
		Gamepad pad = Gamepad.current;
		if (pad != null && (pad.buttonSouth.isPressed || pad.buttonEast.isPressed || pad.startButton.isPressed))
		{
			return true;
		}
		return false;
	}

	private void BuildSkipUi()
	{
		if (!(_skipCanvas != null))
		{
			CutsceneSkipUiView view = CutsceneSkipUiView.Create(transform, "PortalArrivalSkipUi");
			_skipCanvas = view.canvas;
			_skipGroup = view.skipGroup;
			view.hintLabel.text = GameStrings.ResolveLabel(skipHintText);
			_skipGaugeFill = view.gaugeFill;
			_blackout = view.blackout;
		}
	}

	private static void StretchFull(RectTransform rect)
	{
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.offsetMin = Vector2.zero;
		rect.offsetMax = Vector2.zero;
	}

	private void OnDisable()
	{
		if (IsPlaying)
		{
			IsPlaying = false;
			PlayerInputModeState.SetCinematicBlock(block: false);
		}
	}

	private IEnumerator CoBlackout(float targetAlpha, float seconds)
	{
		if (!(_blackout == null))
		{
			Color color = _blackout.color;
			float start = color.a;
			float elapsed = 0f;
			while (elapsed < seconds)
			{
				elapsed += Time.unscaledDeltaTime;
				color.a = Mathf.Lerp(start, targetAlpha, Mathf.Clamp01(elapsed / seconds));
				_blackout.color = color;
				yield return null;
			}
			color.a = targetAlpha;
			_blackout.color = color;
		}
	}

	private void ShowSkipUi(float alpha)
	{
		if (_skipGroup != null)
		{
			_skipGroup.alpha = Mathf.Clamp01(alpha);
		}
	}

	private void SetSkipGauge(float value01)
	{
		if (_skipGaugeFill != null)
		{
			_skipGaugeFill.fillAmount = Mathf.Clamp01(value01);
		}
	}

	private void DestroySkipUi()
	{
		if (!(_skipCanvas == null))
		{
			Object.Destroy(_skipCanvas.gameObject);
			_skipCanvas = null;
			_skipGroup = null;
			_skipGaugeFill = null;
			_blackout = null;
		}
	}
}
