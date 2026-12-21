using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;

[DefaultExecutionOrder(-50)]
public class DimglyphLayerDriver : MonoBehaviour
{
	private static bool armed;

	private static readonly string[] OutsideLayerScenes = new string[3] { "ShopScene", "GuildScene", "TitleScene" };

	private int lastEntryEpoch = -2147483648;

	public static void MarkArmed()
	{
		Arm();
	}

	public static void ConsumeForNextLayer()
	{
		LayerRunState.Clear();
		int count = DimglyphRun.Count;
		if (count > 0)
		{
			HashSet<DimglyphEffectId> taken = new HashSet<DimglyphEffectId>();
			for (int i = 0; i < count; i++)
			{
				DimglyphEffect effect = DimglyphEffects.PickOne(DimglyphRun.Held[i], taken);
				if (effect != null)
				{
					taken.Add(effect.Id);
					LayerRunState.Apply(effect.Id);
				}
			}
			DimglyphRun.Clear();
		}
		Arm();
		Debug.Log("[Dimglyph] 次の層の修飾: " + LayerRunState.DebugSummary());
	}

	private static void Arm()
	{
		armed = LayerRunState.HasAny;
	}

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
	private static void Bootstrap()
	{
		armed = false;
		GameObject gameObject = new GameObject("__DimglyphLayerDriver");
		gameObject.hideFlags = HideFlags.HideInHierarchy;
		gameObject.AddComponent<DimglyphLayerDriver>();
		UnityEngine.Object.DontDestroyOnLoad(gameObject);
		SceneManager.sceneLoaded -= OnSceneLoaded;
		SceneManager.sceneLoaded += OnSceneLoaded;
	}

	private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		if (Array.IndexOf(OutsideLayerScenes, scene.name) >= 0 && LayerRunState.HasAny && LayerRunState.OwnerDepth != -2147483648)
		{
			Debug.Log("[Dimglyph] 層を出たので、その層の修飾を消した: " + LayerRunState.DebugSummary() + "（depth " + LayerRunState.OwnerDepth + "）");
			LayerRunState.Clear();
			armed = false;
		}
	}

	private void Update()
	{
		TickDepth();
	}

	private void TickDepth()
	{
		int epoch = DungeonRunController.LayerEntryEpoch;
		if (epoch == lastEntryEpoch)
		{
			return;
		}
		lastEntryEpoch = epoch;
		int depth = DungeonRunController.LastEnteredDepth;
		if (armed)
		{
			armed = false;
			LayerRunState.OwnerDepth = depth;
		}
		else if (LayerRunState.HasAny)
		{
			if (depth == LayerRunState.OwnerDepth)
			{
				Debug.Log("[Dimglyph] 同じ層に入り直したので修飾はそのまま: " + LayerRunState.DebugSummary());
				return;
			}
			Debug.Log("[Dimglyph] 別の層へ移ったので修飾を消した");
			LayerRunState.Clear();
		}
	}

	private void TickDebugKeys()
	{
#if UNITY_EDITOR || DEVELOPMENT_BUILD
		Keyboard kb = Keyboard.current;
		if (kb != null && kb.leftCtrlKey.isPressed)
		{
			if (kb.digit0Key.wasPressedThisFrame)
			{
				LayerRunState.Clear();
				Debug.Log("[Dimglyph] 修飾を全部消した");
			}
			else if (kb.digit9Key.wasPressedThisFrame)
			{
				Debug.Log("[Dimglyph] 今の修飾: " + LayerRunState.DebugSummary() + " / 所持 " + DimglyphRun.Count + "枚");
			}
			else
			{
				TryDebugApply(kb.digit1Key, DimglyphEffectId.MorePots);
				TryDebugApply(kb.digit2Key, DimglyphEffectId.MoreChests);
				TryDebugApply(kb.digit3Key, DimglyphEffectId.RevealMap);
				TryDebugApply(kb.digit4Key, DimglyphEffectId.Culling);
				TryDebugApply(kb.digit5Key, DimglyphEffectId.Lode);
				TryDebugApply(kb.digit6Key, DimglyphEffectId.Frenzy);
			}
		}
#endif
	}

	private static void TryDebugApply(KeyControl key, DimglyphEffectId id)
	{
		if (key != null && key.wasPressedThisFrame)
		{
			LayerRunState.Apply(id);
		}
	}
}
