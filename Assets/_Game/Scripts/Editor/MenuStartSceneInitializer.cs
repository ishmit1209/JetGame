using UnityEditor;
using UnityEditor.SceneManagement;

namespace JetCombat.Editor
{
    /// <summary>
    /// Ensures pressing Play in the Editor always starts from MenuShowcase (Home screen),
    /// regardless of which scene is currently open for editing.
    /// </summary>
    [InitializeOnLoad]
    public static class MenuStartSceneInitializer
    {
        static MenuStartSceneInitializer()
        {
            var menuScene = AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/_Game/Scenes/MenuShowcase.unity");
            if (menuScene != null && EditorSceneManager.playModeStartScene != menuScene)
            {
                EditorSceneManager.playModeStartScene = menuScene;
            }
        }
    }
}
