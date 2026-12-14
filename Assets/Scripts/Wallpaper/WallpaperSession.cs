using System;
using System.Collections;
using System.Globalization;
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
    string runtimeDirectory, snapshotPath, lastMode, lastSaved;
    float nextPoll, nextSave, nextReport, nextTune;
    int targetFps=20, renderFrames, reportReflectionFrames, scaleChanges;
    float reportStart, appliedScale=-1, profileScale=.8f;
    string profile;
    readonly FrameTiming[] timings=new FrameTiming[1];
    double cpuMs,gpuMs;
    ulong lastTimingStamp;
    int gpuSamples,slowWindows,fastWindows;
    float reportedFps,reportedGpu,reportedCpu;
    internal bool AutoTuning => profile=="auto";
    [Serializable] sealed class PerformanceSample
    {
        public string mode, profile;
        public int targetFps, reflectionFrames, scaleChanges;
        public float renderedFps, renderScale, cpuFrameMs, gpuFrameMs;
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
        Application.targetFrameRate = 20;
        reportStart=Time.realtimeSinceStartup;
        nextReport=reportStart+2;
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
            if(Paused)OnDemandRendering.renderFrameInterval=1000000;
        }
        catch (Exception ex) { Debug.LogWarning("Wallpaper ready: " + ex.Message); }
        Save();
    }

    void Update()
    {
        if (Time.realtimeSinceStartup >= nextPoll)
        {
            nextPoll = Time.realtimeSinceStartup + .12f;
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
            string path = Path.Combine(runtimeDirectory,"mode.txt");
            if (!File.Exists(path)) return;
            string raw = File.ReadAllText(path).Trim();
            if (raw == lastMode) return;
            var fields = raw.Split('|');
            if ((fields.Length != 4 && fields.Length != 5) || !int.TryParse(fields[1],out int fps) ||
                !float.TryParse(fields[2], NumberStyles.Float,CultureInfo.InvariantCulture,out float scale))
                return;
            if (fields[0] != "wallpaper" && fields[0] != "interactive" && fields[0] != "paused") return;
            bool interactive = fields[0] == "interactive";
            bool pause = fields[0] == "paused";
            if (Interactive != interactive || Paused != pause)
            {
                Pointer?.Invalidate();
                viewer.ResetWallpaperPointer();
                viewer.CancelPointer();
                viewer.SetWallpaperPresentation(interactive);
                if (!interactive && !restoring) Save();
            }
            bool modeChanged=Interactive!=interactive||Paused!=pause;
            Interactive = interactive;
            Paused = pause;
            Time.timeScale = pause ? 0f : 1f;
            targetFps=Mathf.Clamp(fps,8,60);
            Application.targetFrameRate=targetFps;
            // A fully covered desktop needs input/control polling, not rendering.
            // Preserve the last visible image instead of rendering at 0.5 FPS.
            OnDemandRendering.renderFrameInterval = pause && ready ? 1000000 : 1;
            AudioListener.pause = pause || fields[3] != "1";
            string nextProfile=fields.Length==5?fields[4]:"balanced";
            float nextScale=Mathf.Clamp(scale,.55f,1f);
            if(nextProfile!=profile||!Mathf.Approximately(profileScale,nextScale)||appliedScale<0)
            {
                profile=nextProfile;profileScale=nextScale;
                ApplyScale(profileScale);
                slowWindows=fastWindows=0;nextTune=Time.realtimeSinceStartup+8f;
                ConfigureReflection();
            }
            if(modeChanged)
            {
                ConfigureReflection();
                renderFrames=0;gpuSamples=0;cpuMs=gpuMs=0;
                reportStart=Time.realtimeSinceStartup;
                nextReport=reportStart+2f;
                slowWindows=fastWindows=0;
            }
            lastMode = raw;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void ApplyScale(float scale)
    {
        if(Mathf.Approximately(appliedScale,scale))return;
        if(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)
        {
            if(!Mathf.Approximately(pipeline.renderScale,scale))pipeline.renderScale=scale;
            pipeline.shadowCascadeCount=profile=="quality"?4:2;
            pipeline.shadowDistance=profile=="quality"?10f:6f;
        }
        appliedScale=scale;scaleChanges++;
    }

    void ConfigureReflection()
    {
        PlanerReflection.WallpaperMaxSize=profile=="economy"?640:profile=="quality"?1280:960;
        PlanerReflection.WallpaperReflectionInterval=Interactive?1f/30f:
            profile=="economy"?1f/10f:profile=="quality"?1f/22f:1f/15f;
    }

    void ObservePerformance()
    {
        if(!ready)return;
        float now=Time.realtimeSinceStartup;
        if(!Paused && OnDemandRendering.willCurrentFrameRender)
        {
            renderFrames++;
            FrameTimingManager.CaptureFrameTimings();
            if(FrameTimingManager.GetLatestTimings(1,timings)>0)
            {
                double gpu=timings[0].gpuFrameTime;
                if(gpu>0.01&&gpu<1000&&timings[0].cpuTimePresentCalled!=lastTimingStamp)
                {
                    lastTimingStamp=timings[0].cpuTimePresentCalled;
                    gpuMs+=gpu;cpuMs+=timings[0].cpuFrameTime;gpuSamples++;
                }
            }
        }
        if(now<nextReport)return;
        float elapsed=Mathf.Max(.001f,now-reportStart);
        reportedFps=renderFrames/elapsed;
        reportedGpu=gpuSamples>0?(float)(gpuMs/gpuSamples):0;
        reportedCpu=gpuSamples>0?(float)(cpuMs/gpuSamples):0;
        int reflections=PlanerReflection.WallpaperReflectionFrames;
        var data=new PerformanceSample{
            mode=Paused?"paused":Interactive?"interactive":"wallpaper",profile=profile,
            targetFps=Paused?0:targetFps,renderedFps=reportedFps,renderScale=appliedScale,
            cpuFrameMs=reportedCpu,gpuFrameMs=reportedGpu,gpuTimingAvailable=gpuSamples>0,
            reflectionFrames=reflections-reportReflectionFrames,scaleChanges=scaleChanges};
        try{AtomicWrite(Path.Combine(runtimeDirectory,"performance.json"),JsonUtility.ToJson(data,true));}catch(IOException){}
        catch(UnauthorizedAccessException){}
        // Slow hysteresis: adapt only to sustained load. Never resize during
        // full control mode or immediate interaction boosts, or while paused.
        if(AutoTuning&&!Paused&&!Interactive&&targetFps<=30&&now>=nextTune)
        {
            float budget=1000f/targetFps;
            bool slow=reportedFps<targetFps*.87f||(gpuSamples>0&&reportedGpu>budget*.9f);
            bool fast=reportedFps>=targetFps*.96f&&gpuSamples>0&&reportedGpu<budget*.45f;
            slowWindows=slow?slowWindows+1:0;fastWindows=fast?fastWindows+1:0;
            if(slowWindows>=3&&appliedScale>.651f)
            {
                ApplyScale(Mathf.Max(.65f,appliedScale-.05f));
                slowWindows=fastWindows=0;nextTune=now+12f;
            }
            else if(fastWindows>=5&&appliedScale<profileScale-.001f)
            {
                ApplyScale(Mathf.Min(profileScale,appliedScale+.05f));
                slowWindows=fastWindows=0;nextTune=now+15f;
            }
        }
        else{slowWindows=fastWindows=0;}
        reportReflectionFrames=reflections;renderFrames=gpuSamples=0;cpuMs=gpuMs=0;
        reportStart=now;nextReport=now+(Paused?4f:2f);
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
        PlanerReflection.WallpaperMaxSize=0;
        PlanerReflection.WallpaperReflectionInterval=0;
        OnDemandRendering.renderFrameInterval=1;
        Time.timeScale=1;
    }

    void OnApplicationQuit()
    {
        Save();
        if (ready) try { File.Delete(Path.Combine(runtimeDirectory,"ready.txt")); } catch {}
    }
}
