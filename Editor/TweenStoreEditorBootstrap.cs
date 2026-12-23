using UnityEditor;
using dyvoid.FeatherTween.Internal;

namespace dyvoid.FeatherTween.Editor
{
	internal static class TweenStoreEditorBootstrap
	{
		[InitializeOnLoadMethod]
		private static void OnLoad()
		{
			TweenStore.Reset();
			EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
		}

		// Leaving play mode does not reload the domain, so tweens started by the
		// game (and any time scale it set) would live on in the store and
		// EditorRunner would keep playing them in edit mode, writing to whatever
		// outlived the scene, such as materials and ScriptableObjects.
		private static void OnPlayModeStateChanged(PlayModeStateChange change)
		{
			if (change == PlayModeStateChange.EnteredEditMode)
			{
				TweenStore.Reset();
				FeatherTweenRunner.Reset();
			}
		}
	}
}
