using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

[Serializable]
internal sealed class WallpaperSnapshot
{
    public int version = 1;
    public string character = "Keqing";
    public int style;
    public float gloss;
    public Vector3 cameraPosition, focus;
    public Quaternion cameraRotation, actorRotation;
    public float lightTime, lightDirection, floorBlur, music, effects, wind;
    public bool bloom, outline, rim, lockLight, idle = true;
}

// Opt-in native player mode only. Browser and regular standalone runs never
// touch the wallpaper files or change the render budget.
internal sealed class WallpaperSession : MonoBehaviour
{
    CameraController viewer;
    internal WallpaperPointerInput Pointer { get; private set; }
    string runtimeDirectory, snapshotPath, lastSaved;
    float nextPoll, nextSave;
    string modePath, performancePath;
    DateTime modeWriteTime;
    int targetFps = 60, frameCount, gpuSamples;
    double reportStart, previousFrame, gpuMs;
    readonly FrameTiming[] timings = new FrameTiming[1];
    readonly float[] frameTimes = new float[256];
    ulong lastTimingStamp;
    bool warnedControl, warnedReport;

    [Serializable] sealed class PerformanceSample
    {
        public string mode, quality, character;
        public int targetFps, frames, overBudget, width, height, msaa, cascades, textureLimit;
        public float renderedFps, renderScale, shadowDistance, gpuFrameMs, p95Ms, p99Ms, maxMs;
        public bool gpuTimingAvailable;
    }

    bool restoring = true, failedSave, ready;
    internal bool Interactive { get; private set; }
    internal bool Paused { get; private set; }

    internal static WallpaperSession TryAttach(CameraController viewer)
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "--silk-wallpaper-dir");
        if (index < 0 || index + 1 >= args.Length) return null;
        string dir = Path.GetFullPath(args[index + 1]);
        if (!Directory.Exists(dir)) return null;
        var session = viewer.gameObject.AddComponent<WallpaperSession>();
        session.viewer = viewer;
        session.runtimeDirectory = dir;
        session.snapshotPath = Path.Combine(Directory.GetParent(dir).FullName, "viewer.json");
        session.Begin();
        return session;
#else
        return null;
#endif
    }

    void Begin()
    {
        Application.runInBackground = true;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = targetFps;
        modePath = Path.Combine(runtimeDirectory, "mode.txt");
        performancePath = Path.Combine(runtimeDirectory, "performance.json");
        viewer.SetWallpaperPresentation(false);
        Pointer = new WallpaperPointerInput(runtimeDirectory);
        Poll();
        StartCoroutine(Restore());
    }

    IEnumerator Restore()
    {
        WallpaperSnapshot state = null;
        try
        {
            if (File.Exists(snapshotPath))
            {
                var candidate = JsonUtility.FromJson<WallpaperSnapshot>(File.ReadAllText(snapshotPath));
                if (candidate != null && candidate.version == 1) state = candidate;
            }
        }
        catch (Exception ex) { Debug.LogWarning("Wallpaper config ignored: " + ex.Message); }
        if (state != null)
        {
            if (state.character == "HuangQuan" || state.character == "JinLiu" || state.character == "YaeMiko"
                || (state.character != null && viewer.Exhibits.ContainsKey(state.character)))
            {
                viewer.SelectCharacter(state.character);
                float deadline = Time.realtimeSinceStartup + 25;
                while (viewer.WallpaperSwitching && Time.realtimeSinceStartup < deadline) yield return null;
            }
            if (state.character == viewer.CurrentCharacter)
                viewer.RestoreWallpaperSnapshot(state);
        }
        restoring = false;
        yield return new WaitForEndOfFrame();
        try
        {
            AtomicWrite(Path.Combine(runtimeDirectory,"ready.txt"), "ready");
            ready = true;
            ResetSample(Time.realtimeSinceStartupAsDouble);
            if(Paused)OnDemandRendering.renderFrameInterval=1000000;
        }
        catch (Exception ex) { Debug.LogWarning("Wallpaper ready: " + ex.Message); }
        Save();
    }

    void Update()
    {
        if (Time.realtimeSinceStartup >= nextPoll)
        {
            nextPoll = Time.realtimeSinceStartup + .08f;
            Poll();
        }
        ObservePerformance();
        if (!restoring && !Paused && Time.realtimeSinceStartup >= nextSave)
        {
            nextSave = Time.realtimeSinceStartup + 2f;
            Save();
        }
    }

    void Poll()
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(modePath);
            if (stamp == modeWriteTime) return;
            string raw = File.ReadAllText(modePath).Trim();
            var fields = raw.Split('|');
            if (fields.Length != 3 || !int.TryParse(fields[1], out int fps) || (fps != 45 && fps != 60) ||
                (fields[0] != "interactive" && fields[0] != "wallpaper" && fields[0] != "paused") ||
                (fields[2] != "0" && fields[2] != "1"))
                throw new IOException("Unrecognized wallpaper mode: " + raw);

            bool interactive = fields[0] == "interactive", pause = fields[0] == "paused";
            bool changed = Interactive != interactive || Paused != pause;
            if (changed)
            {
                Pointer?.Invalidate();
                viewer.ResetWallpaperPointer();
                viewer.CancelPointer();
                viewer.SetWallpaperPresentation(interactive);
                if (!interactive && !restoring) Save();
            }
            if (changed || fps != targetFps) ResetSample(0);
            Interactive = interactive;
            Paused = pause;
            Time.timeScale = pause ? 0f : 1f;
            targetFps = fps;
            Application.targetFrameRate = pause ? 12 : fps;
            // Leave the original PC pipeline intact, even on battery and while idle.
            // Keep processing mode changes while covered without drawing new frames.
            OnDemandRendering.renderFrameInterval = pause && ready ? 1000000 : 1;
            AudioListener.pause = pause || fields[2] != "1";
            modeWriteTime = stamp;
            warnedControl = false;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            if (!warnedControl) Debug.LogWarning("Wallpaper mode: " + ex.Message);
            warnedControl = true;
        }
    }

    void ResetSample(double start)
    {
        previousFrame = reportStart = start;
        frameCount = gpuSamples = 0;
        gpuMs = 0;
    }

    void ObservePerformance()
    {
        if (!ready) return;
        double now = Time.realtimeSinceStartupAsDouble;
        if (reportStart == 0) { ResetSample(now); return; }
        if (!Paused && OnDemandRendering.willCurrentFrameRender)
        {
            if (now > previousFrame)
                frameTimes[frameCount++] = (float)((now - previousFrame) * 1000);
            previousFrame = now;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timings) > 0)
            {
                var timing = timings[0];
                if (timing.gpuFrameTime > 0 && timing.cpuTimePresentCalled != lastTimingStamp)
                {
                    lastTimingStamp = timing.cpuTimePresentCalled;
                    gpuMs += timing.gpuFrameTime;
                    gpuSamples++;
                }
            }
        }
        if (now - reportStart < 4 && frameCount < frameTimes.Length) return;
        var pipeline = UniversalRenderPipeline.asset;
        var data = new PerformanceSample {
            mode = Paused ? "paused" : Interactive ? "interactive" : "wallpaper",
            quality = QualitySettings.names[QualitySettings.GetQualityLevel()],
            character = viewer.CurrentCharacter, width = Screen.width, height = Screen.height,
            renderScale = pipeline.renderScale, msaa = pipeline.msaaSampleCount,
            textureLimit = QualitySettings.masterTextureLimit,
            shadowDistance = pipeline.shadowDistance, cascades = pipeline.shadowCascadeCount,
            targetFps = Paused ? 0 : targetFps, frames = frameCount,
            renderedFps = (float)(frameCount / (now - reportStart)),
            gpuTimingAvailable = gpuSamples > 0, gpuFrameMs = gpuSamples > 0 ? (float)(gpuMs / gpuSamples) : 0
        };
        if (frameCount > 0)
        {
            Array.Sort(frameTimes, 0, frameCount);
            data.p95Ms = frameTimes[Mathf.CeilToInt(.95f * frameCount) - 1];
            data.p99Ms = frameTimes[Mathf.CeilToInt(.99f * frameCount) - 1];
            data.maxMs = frameTimes[frameCount - 1];
            for (int i = frameCount - 1; i >= 0 && frameTimes[i] > 1000f / 30; --i) data.overBudget++;
        }
        try
        {
            AtomicWrite(performancePath, JsonUtility.ToJson(data, true));
            warnedReport = false;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            if (!warnedReport) Debug.LogWarning("Wallpaper performance report: " + ex.Message);
            warnedReport = true;
        }
        ResetSample(now);
    }

    void Save()
    {
        if (!viewer || restoring || viewer.WallpaperSwitching) return;
        try
        {
            string value = JsonUtility.ToJson(viewer.CaptureWallpaperSnapshot(),true);
            if (value == lastSaved) return;
            AtomicWrite(snapshotPath,value);
            lastSaved = value;
        }
        catch (Exception ex)
        {
            if (!failedSave) Debug.LogWarning("Wallpaper save failed: " + ex.Message);
            failedSave = true;
        }
    }

    static void AtomicWrite(string path, string value)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp,value);
        if (File.Exists(path)) File.Replace(tmp,path,null);
        else File.Move(tmp,path);
    }

    void OnDestroy()
    {
        Pointer?.Dispose();
        OnDemandRendering.renderFrameInterval=1;
        Time.timeScale=1;
    }

    void OnApplicationQuit()
    {
        Save();
        if (ready) try { File.Delete(Path.Combine(runtimeDirectory,"ready.txt")); } catch {}
    }
}
