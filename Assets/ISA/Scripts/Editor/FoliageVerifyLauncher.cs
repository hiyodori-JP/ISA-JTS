using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>
/// Foliage 版 5 の検証(Foliage.FoliageVerify)を始める。TestMap を開いて、再生する。
/// コマンドラインからは -executeMethod FoliageVerifyLauncher.Run(測り終わると、エディタを閉じる)。
/// </summary>
public static class FoliageVerifyLauncher
{
    [MenuItem("Tools/Foliage/版 5 の検証(TestMap)")]
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/TestMap.unity");
        Directory.CreateDirectory("Temp");
        File.WriteAllText(Foliage.FoliageVerify.FlagPath, "run");
        EditorApplication.EnterPlaymode();
    }
}
