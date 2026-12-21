using UnityEngine;

[DisallowMultipleComponent]
public class TitleNewsLink : MonoBehaviour
{
	[Tooltip("オンにするとウィッシュリスト（kind は使わない）")]
	public bool wishlist;

	public CommunityLinks.Kind kind;
}
