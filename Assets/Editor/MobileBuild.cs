// Đặt file này ở: Assets/Editor/MobileBuild.cs
// Chỉ cấu hình + build mobile trên CI. Không đụng gameplay, không đụng LICENSE.
// Lưu ý: game-ci gọi method này thay cho bước build mặc định, nên method phải TỰ gọi BuildPipeline.
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class MobileBuild
{
    static string BundleId =>
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BUNDLE_ID"))
            ? "com.yourname.silkandshade"
            : Environment.GetEnvironmentVariable("BUNDLE_ID");

    // Đọc tham số dòng lệnh do game-ci truyền vào (-customBuildPath, -customBuildName)
    static string Arg(string name, string fallback)
    {
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
        return fallback;
    }

    static string[] Scenes()
    {
        // Ưu tiên scene bật trong Build Settings; rồi tới biến SCENES (cách nhau bằng dấu ';');
        // cuối cùng thử Assets/Scenes/Main.unity (đường dẫn repo gốc dùng).
        var enabled = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (enabled.Length > 0) return enabled;
        var env = Environment.GetEnvironmentVariable("SCENES");
        if (!string.IsNullOrEmpty(env)) return env.Split(';');
        if (File.Exists("Assets/Scenes/Main.unity")) return new[] { "Assets/Scenes/Main.unity" };
        throw new Exception("Không có scene nào để build. Repo này không kèm Main.unity/model nhân vật: " +
                            "thêm scene của bạn vào Build Settings hoặc đặt biến SCENES.");
    }

    static void CommonSetup()
    {
        // Xoay ngang + dọc đều được (điện thoại và iPad)
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToPortrait = true;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;

        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, BundleId);
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.iOS, BundleId);
        var ver = Environment.GetEnvironmentVariable("APP_VERSION");
        if (!string.IsNullOrEmpty(ver)) PlayerSettings.bundleVersion = ver;
        PlayerSettings.runInBackground = false;
    }

    static void Build(BuildTarget target, string path)
    {
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = Scenes(),
            target = target,
            locationPathName = path,
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new Exception("Build thất bại: " + report.summary.result);
        Debug.Log("MOBILE_BUILD PASS " + target + " bytes=" + report.summary.totalSize);
    }

    public static void BuildAndroid()
    {
        CommonSetup();
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64 | AndroidArchitecture.ARMv7;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel24;
        EditorUserBuildSettings.buildAppBundle = false; // APK, không phải AAB
        var dir = Arg("-customBuildPath", "build/Android");
        Directory.CreateDirectory(dir);
        Build(BuildTarget.Android, Path.Combine(dir, Arg("-customBuildName", "SilkAndShade") + ".apk"));
    }

    public static void BuildIOS()
    {
        CommonSetup();
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.iOS, ScriptingImplementation.IL2CPP);
        PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
        PlayerSettings.iOS.requiresFullScreen = false; // iPad xoay/đa nhiệm
        var dir = Arg("-customBuildPath", "build/iOS");
        Directory.CreateDirectory(dir);
        Build(BuildTarget.iOS, dir); // iOS xuất ra thư mục project Xcode
    }
}
