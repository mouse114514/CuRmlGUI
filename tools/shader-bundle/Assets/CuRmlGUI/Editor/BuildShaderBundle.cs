using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把 CuRmlGUI 的 GPU 玻璃 shader 编译成 AssetBundle（游戏运行时 Shader.CreateShader
/// 不可用，必须预先编译）。
///
/// 用法（batchmode，仓库根 tools/shader-bundle）：
///   Unity.exe -batchmode -quit -projectPath tools\shader-bundle ^
///             -executeMethod BuildShaderBundle.Build -logFile build.log
///
/// 输出：仓库 native/out/shaders/curaglglass（gitignore，deploy 时复制到插件 assets/shaders/）。
/// </summary>
public static class BuildShaderBundle
{
    public static void Build()
    {
        try
        {
            // 匹配游戏色彩空间（GpuGlassLayer.Draw 里 GL.sRGBWrite=true → 游戏是 Linear）。
            PlayerSettings.colorSpace = ColorSpace.Linear;

            string[] guids = AssetDatabase.FindAssets("t:Shader", new[] { "Assets/CuRmlGUI/Shaders" });
            if (guids.Length == 0)
            {
                Debug.LogError("[BuildShaderBundle] no shader found under Assets/CuRmlGUI/Shaders");
                EditorApplication.Exit(1);
                return;
            }

            foreach (string g in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                AssetImporter importer = AssetImporter.GetAtPath(path);
                importer.assetBundleName = "curaglglass";
                importer.assetBundleVariant = "";
                Debug.Log("[BuildShaderBundle] marked " + path);
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string output = @"D:\BepInEx\CuRmlGUI\native\out\shaders";
            Directory.CreateDirectory(output);

            AssetBundleManifest report = BuildPipeline.BuildAssetBundles(output,
                BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);
            if (report == null)
            {
                Debug.LogError("[BuildShaderBundle] BuildAssetBundles returned null");
                EditorApplication.Exit(1);
                return;
            }

            foreach (string n in report.GetAllAssetBundles())
                Debug.Log("[BuildShaderBundle] bundle " + n + " ok");

            Debug.Log("[BuildShaderBundle] DONE -> " + output);
            EditorApplication.Exit(0);
        }
        catch (System.Exception e)
        {
            Debug.LogError("[BuildShaderBundle] exception: " + e);
            EditorApplication.Exit(1);
        }
    }
}
