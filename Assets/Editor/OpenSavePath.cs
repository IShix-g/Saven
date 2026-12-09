using UnityEngine;
using UnityEditor;

namespace Saven.Editor
{
	public class OpenSavePath : EditorWindow
	{
		[MenuItem("Tools/open save directory")]
		public static void Open()
		{
			EditorUtility.RevealInFinder(Application.persistentDataPath);
		}

		[MenuItem("Tools/open tmp save directory")]
		public static void OpenTmp()
		{
			EditorUtility.RevealInFinder(Application.temporaryCachePath);
		}
	}
}

