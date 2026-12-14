using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>
/// 使い回し(Pool)の検証(PoolVerify)を始める。TestMap を開いて、再生する。
/// コマンドラインからは -executeMethod PoolVerifyLauncher.Run(確かめ終わると、エディタを閉じる)。
/// </summary>
public static class PoolVerifyLauncher
{
    [MenuItem("Tools/Pool の検証(TestMap)")]
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/TestMap.unity");
        Directory.CreateDirectory("Temp");
        File.WriteAllText(PoolVerify.FlagPath, "run");
        EditorApplication.EnterPlaymode();
    }
}
