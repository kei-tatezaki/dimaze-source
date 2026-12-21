using UnityEngine;

public static class BakedUiPrefab
{
	public const string ResourcesDir = "RuntimeUi/";

	public const string AssetDir = "Assets/_Project/RogueAI/UI/Resources/RuntimeUi/";

	public static T Spawn<T>(Transform parent) where T : Component
	{
		string name = typeof(T).Name;
		T prefab = Resources.Load<T>("RuntimeUi/" + name);
		if (prefab == null)
		{
			Debug.LogWarning("[BakedUiPrefab] RuntimeUi/" + name + ".prefab が見つからないので、実行時に組み立てます。メニュー RogueAI / UI / Runtime UI Prefabs / Bake Missing で作れます。");
			return null;
		}
		T val = ((parent != null) ? Object.Instantiate(prefab, parent, worldPositionStays: false) : Object.Instantiate(prefab));
		val.gameObject.name = name;
		return val;
	}
}
public interface IBakedUi
{
	void BakeLayout();
}
