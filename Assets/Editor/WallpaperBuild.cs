using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

public static class WallpaperBuild
{
    public static void BuildWindows()
    {
        string output = Environment.GetEnvironmentVariable("SILK_WALLPAPER_BUILD");
        if (string.IsNullOrEmpty(output)) output = Path.GetFullPath("Build/WallpaperPlayer");
        Directory.CreateDirectory(output);
        // Called on an isolated build copy; never mutate source WebGL settings.
        PlayerSettings.companyName = "LcL";
        PlayerSettings.productName = "SilkAndShadeWallpaper";
        PlayerSettings.bundleVersion = "0.2.4";
        const string iconPath = "Assets/Editor/SilkAndShade.png";
        var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath);
        if (!icon) throw new BuildFailedException("Missing wallpaper icon: " + iconPath);
        var sizes = PlayerSettings.GetIconSizesForTargetGroup(BuildTargetGroup.Standalone);
        if (sizes.Length == 0) throw new BuildFailedException("Windows player icon slots unavailable");
        PlayerSettings.SetIconsForTargetGroup(BuildTargetGroup.Standalone, sizes.Select(_ => icon).ToArray());
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone,ScriptingImplementation.Mono2x);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D11});
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.runInBackground = true;
        PlayerSettings.enableFrameTimingStats = true;
        PlayerSettings.resizableWindow = true;
        PlayerSettings.displayResolutionDialog = ResolutionDialogSetting.Disabled;
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[]{"Assets/Scenes/Main.unity"},
            target = BuildTarget.StandaloneWindows64,
            locationPathName = Path.Combine(output,"SilkWallpaperPlayer.exe"),
            options = BuildOptions.CleanBuildCache
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new Exception("Wallpaper build failed: " + report.summary.result);
        Debug.Log("WALLPAPER_WINDOWS_BUILD PASS bytes=" + report.summary.totalSize);
    }
}
