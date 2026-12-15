using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(100)]
public class CameraController : MonoBehaviour
{
    public Transform rotateObject;
    public GameObject cameraPosGo;
    public List<Vector3> cameraPosList = new List<Vector3>();
    enum Gesture
    {
        None,
        TurnActor,
        OrbitCamera,
        Pan,
        Pull
    }

    Gesture gesture;
    Mouse dragMouse;
    Camera view;
    Transform actor, defaultActor;
    StarRailWardrobeActor alternate, cachedWardrobe;
    readonly Dictionary<string, ShowcaseActor> exhibits = new Dictionary<string, ShowcaseActor>();
    internal IReadOnlyDictionary<string, ShowcaseActor> Exhibits => exhibits;
    ShowcaseActor exhibit;
    readonly Dictionary<string,(int style,float gloss,bool idle)> actorSettings =
        new Dictionary<string,(int,float,bool)>();
    internal string CurrentCharacter => currentCharacter;
    string currentCharacter = "Keqing";
    bool switching;
    WallpaperSession wallpaper;
    internal bool WallpaperSwitching => switching;
    int desktopButtons;
    bool desktopHover;
    Vector2 desktopPixel;
    bool IsDefaultActor => !alternate && !exhibit;
    StockingInteraction fabric;
    CharacterDrag character;
    Vector3 home, focus, framedHome;
    float framedAspect;
    Quaternion homeRotation, actorRotation;
    Vector2 previous, down, lastClick;
    float clickTime = -1;
    const float OrbitThreshold = 4f;
    const float TurnDegreesPerWidth = 540f;
    const float TurnVelocityResponse = 25f;
    const float TurnDamping = 11f;
    const float MaxTurnSpeed = 440f;
    const float StopTurnSpeed = 5f;
    float turnSpeed;
    bool empty, rotating;
#if UNITY_EDITOR
    void OnValidate()
    {
        if (!cameraPosGo)
            return;
        cameraPosList.Clear();
        foreach (Transform point in cameraPosGo.transform)
            cameraPosList.Add(point.position);
    }

#endif
    void Awake()
    {
        actor = defaultActor = rotateObject.Find("keQing2");
        character = new CharacterDrag(actor);
    }

    void Start()
    {
        foreach (Transform child in rotateObject)
        {
            if (child == defaultActor || !child.TryGetComponent<ShowcaseActor>(out var item)) continue;
            item.Prepare();
            if (child.name == "Keqing" || child.name.Contains("/") || exhibits.ContainsKey(child.name)
                || child.GetComponentInChildren<StarRailWardrobeActor>(true)
                || child.GetComponentInChildren<Renderer>(true) == null || !(item.height > 0))
            {
                Debug.LogError("Invalid showcase actor: " + child.name, item);
                continue;
            }
            exhibits.Add(child.name, item);
        }
        view = GetComponent<Camera>();
        home = cameraPosList.Count > 0 ? cameraPosList[0] : transform.position;
        homeRotation = transform.rotation;
        actorRotation = actor.localRotation;
        ResetView();
        fabric = new StockingInteraction(view, actor, character);
        wallpaper = WallpaperSession.TryAttach(this);
#if UNITY_WEBGL && !UNITY_EDITOR
        int fragment = Application.absoluteURL.IndexOf('#');
        if (fragment >= 0)
        {
            string requested = Application.absoluteURL.Substring(fragment + 1);
            if (exhibits.ContainsKey(requested))
                SelectCharacter(requested);
        }
        StartCoroutine(NotifyFirstFrame());
#endif
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern void LcLSceneReady();

    System.Collections.IEnumerator NotifyFirstFrame()
    {
        yield return new WaitForEndOfFrame();
        WebGLInput.captureAllKeyboardInput = false;
        LcLSceneReady();
#if VIEWER_ACTOR_BUNDLES
        int limit = LcLMipLimit();
        if (limit > 0) yield return StreamViewerDetail(limit);
#endif
    }
#endif

    internal void SelectCharacter(string id)
    {
        if (switching || id == currentCharacter) return;
        CancelPointer();
        StartCoroutine(SwitchCharacter(id));
    }

#if UNITY_WEBGL && VIEWER_ACTOR_BUNDLES && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int LcLMipLimit();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern void LcLRequestMip(string textureName, int width);
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int LcLMipSize();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern void LcLCopyMip(byte[] destination);

    // The packed page starts with Unity's small mips. Keep the texture instance
    // so every shared material and runtime material copy sees the same upgrade.
    System.Collections.IEnumerator StreamViewerDetail(int limit)
    {
        var textures = new List<Texture2D>();
        foreach (var texture in Resources.FindObjectsOfTypeAll<Texture2D>())
            if (texture.name.StartsWith("ViewerMip-", System.StringComparison.Ordinal))
                textures.Add(texture);
        for (int width = 1024; width <= limit; width *= 2)
            foreach (var texture in textures)
            {
                if (!texture || texture.width * 2 != width) continue;
                while (switching || !IsDefaultActor) yield return null;
                LcLRequestMip(texture.name, width);
                int size;
                while ((size = LcLMipSize()) == 0) yield return null;
                if (size > 0) ApplyViewerDetail(texture, width, size, width == limit);
                yield return null;
            }
    }

    static void ApplyViewerDetail(Texture2D texture, int width, int size, bool last)
    {
        var tail = texture.GetRawTextureData();
        var pixels = new byte[size + tail.Length];
        LcLCopyMip(pixels);
        System.Buffer.BlockCopy(tail, 0, pixels, size, tail.Length);
        if (!texture.Reinitialize(width, width, texture.graphicsFormat, true))
        {
            Debug.LogWarning("Could not resize viewer texture: " + texture.name);
            return;
        }
        texture.LoadRawTextureData(pixels);
        texture.Apply(false, last);
    }

    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern void LcLRequestActor(string id);
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern int LcLActorSize();
    [System.Runtime.InteropServices.DllImport("__Internal")]
    static extern void LcLCopyActor(byte[] destination);

    readonly Dictionary<string, GameObject> actorPrefabs = new Dictionary<string, GameObject>();

    // SelectCharacter serializes requests. Retain the loaded prefab, not the download buffer.
    System.Collections.IEnumerator FetchActor(string id)
    {
        LcLRequestActor(id);
        int size;
        while ((size = LcLActorSize()) == 0) yield return null;
        if (size < 0) yield break;
        byte[] bytes = new byte[size];
        LcLCopyActor(bytes);
        var load = AssetBundle.LoadFromMemoryAsync(bytes);
        bytes = null;
        yield return load;
        var bundle = load.assetBundle;
        if (!bundle) yield break;
        try
        {
            var request = bundle.LoadAssetAsync<GameObject>(id);
            yield return request;
            if (!(request.asset is GameObject prefab)) yield break;
            if (prefab.TryGetComponent<StarRailWardrobeActor>(out var actor) && actor.characterId == id)
                actorPrefabs.Add(id, prefab);
        }
        finally { bundle.Unload(false); }
    }
#endif

    System.Collections.IEnumerator SwitchCharacter(string id)
    {
        switching = true;
        fabric.SetCharacterLoading(true);
        StarRailWardrobeActor next = null;
#if UNITY_WEBGL && VIEWER_ACTOR_BUNDLES && !UNITY_EDITOR
        if (id != "Keqing" && !exhibits.ContainsKey(id) && !actorPrefabs.ContainsKey(id))
            yield return FetchActor(id);
#endif
        exhibits.TryGetValue(id, out var nextExhibit);
        if (cachedWardrobe && cachedWardrobe.characterId==id)
            next=cachedWardrobe;
        else if (!nextExhibit && id != "Keqing")
        {
#if UNITY_WEBGL && VIEWER_ACTOR_BUNDLES && !UNITY_EDITOR
            actorPrefabs.TryGetValue(id, out var prefab);
#else
            var request = Resources.LoadAsync<GameObject>("StarRail/Adapted/" + id);
            yield return request;
            var prefab = request.asset as GameObject;
#endif
            if (prefab)
            {
                var instance = Instantiate(prefab, rotateObject, false);
                instance.SetActive(false);
                next = instance.GetComponent<StarRailWardrobeActor>();
                if (!next) Destroy(instance);
            }
            if (!next)
            {
                switching = false;
                fabric.SetCharacter(currentCharacter, alternate, exhibit);
                Debug.LogWarning("Character resource is not available: " + id);
                yield break;
            }
            next.transform.localPosition = defaultActor.localPosition;
            next.transform.localRotation = actorRotation;
            next.transform.localScale = defaultActor.localScale;
            next.BindSharedStage();
            if (next.stockingData)
            {
                next.AttachStockings(view, fabric.audio);
                // Keep the one expensive cloth solver alive across roster changes.
                cachedWardrobe=next;
            }
            else if (actorSettings.TryGetValue(id,out var saved))
            {
                next.SelectStyle(saved.style);
                next.SetGloss(saved.gloss);
                if(saved.idle!=next.Idle)next.ToggleIdle();
            }
        }

        if (alternate)
        {
            alternate.gameObject.SetActive(false);
            if (alternate!=cachedWardrobe)
            {
                actorSettings[currentCharacter]=(alternate.StyleIndex,alternate.Gloss,alternate.Idle);
                Destroy(alternate.gameObject);
            }
        }

        if (exhibit) exhibit.gameObject.SetActive(false);
        exhibit = nextExhibit;
        alternate = next;
        currentCharacter = id;
        defaultActor.gameObject.SetActive(IsDefaultActor);
        actor = exhibit ? exhibit.transform : alternate ? alternate.transform : defaultActor;
        actor.gameObject.SetActive(true);
        ResetView();
        switching = false;
        fabric.SetCharacter(id, alternate, exhibit);
    }

    public void ResetView()
    {
        turnSpeed = 0;
        transform.SetPositionAndRotation(home, homeRotation);
        actor.localRotation = exhibit ? exhibit.InitialRotation : actorRotation;
        if (alternate && alternate.Stockings != null) alternate.CancelGrip();
        focus = HomeFocus;
        FrameHome();
    }

    Vector3 HomeFocus => actor.position + Vector3.up * (exhibit ? exhibit.height * .5f : .8f);
    bool AtHomeView => (transform.position - framedHome).sqrMagnitude < 1e-8f &&
        Quaternion.Angle(transform.rotation, homeRotation) < .01f &&
        (focus - HomeFocus).sqrMagnitude < 1e-8f;

    internal void ToggleTPose()
    {
        if (exhibit) { exhibit.SetPlaying(!exhibit.Playing); return; }
        bool adjustView = AtHomeView;
        if (IsDefaultActor) fabric.ToggleTPose(); else alternate.ToggleIdle();
        if (adjustView)
            FrameHome();
        else
            framedHome = home;
    }

    void FrameHome()
    {
        framedAspect = view.aspect;
        if (exhibit)
        {
            framedHome = HomeFocus + (home - defaultActor.position - Vector3.up * .8f) * (exhibit.height / 1.6f);
            transform.position = framedHome;
            return;
        }
        framedHome = home;
        transform.position = home;
        if (!IsDefaultActor || !character.ShowingTPose) return;

        // In a perspective view the distance from viewport center scales as
        // z / (z + retreat). Reserve room beyond the last finger joint for the skin.
        const float safeHalfWidth = .42f;
        float retreat = 0;
        foreach (var joint in character.handBones)
        {
            var p = view.WorldToViewportPoint(joint.position);
            retreat = Mathf.Max(retreat, p.z * (Mathf.Abs(p.x - .5f) / safeHalfWidth - 1f));
        }
        framedHome -= transform.forward * retreat;
        transform.position = framedHome;
    }

    Vector3 OnPlane(Vector2 pixel, Vector3 anchor)
    {
        var ray = view.ScreenPointToRay(pixel);
        var plane = new Plane(transform.forward, anchor);
        return plane.Raycast(ray, out float d) ? ray.GetPoint(d) : anchor;
    }

    Vector3 ZoomAnchor(Vector2 pixel)
    {
        if (alternate)
            return alternate.TryPick(view, pixel, out var point) ? point : OnPlane(pixel, focus);

        var hit = IsDefaultActor ? fabric.Pick(pixel) : exhibit.Pick(view.ScreenPointToRay(pixel));
        return hit.hit ? hit.world : OnPlane(pixel, focus);
    }

    public void Zoom(Vector2 pixel, float amount)
    {
        Vector3 anchor = ZoomAnchor(pixel);
        float depth = Vector3.Dot(anchor - transform.position, transform.forward);
        if (depth <= 0)
            return;
        float next = Mathf.Clamp(depth * Mathf.Pow(.80f, amount), .38f, 5.6f);
        transform.position = anchor + (transform.position - anchor) * (next / depth);
        focus = anchor;
    }

    void Update()
    {
        if (wallpaper && wallpaper.Paused) return;
        if (IsDefaultActor) fabric?.body.BeforeAnimation();
    }
    void TurnActor(float pixels, float dt)
    {
        // Rotate just the character. The stage also contains the floor and sky.
        // A close-up needs finer control, independent of the last zoom anchor.
        float homeDepth = Mathf.Max(.01f, Vector3.Dot(actor.position - home, homeRotation * Vector3.forward));
        float depth = Vector3.Dot(actor.position - transform.position, transform.forward);
        float scale = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0, depth / homeDepth)), .7f, 1f);
        float width = Mathf.Max(1, Mathf.Min(view.pixelWidth, view.pixelHeight * 1.5f));
        float angle = -pixels * TurnDegreesPerWidth * scale / width;
        if (angle != 0)
            actor.Rotate(Vector3.up, angle, Space.World);
        if (dt <= 0)
            return;

        // Follow the drag directly. Filter only the velocity used on release.
        float speed = Mathf.Clamp(angle / dt, -MaxTurnSpeed, MaxTurnSpeed);
        if (speed * turnSpeed < 0)
            turnSpeed = 0;
        turnSpeed = Mathf.Lerp(turnSpeed, speed, 1f - Mathf.Exp(-TurnVelocityResponse * dt));
    }

    void CoastActor(float dt)
    {
        if (Mathf.Abs(turnSpeed) <= StopTurnSpeed)
        {
            turnSpeed = 0;
            return;
        }

        // Integrate the decay across this frame so the glide is consistent
        // on different refresh rates and after a slow frame.
        float nextSpeed = turnSpeed * Mathf.Exp(-TurnDamping * dt);
        actor.Rotate(Vector3.up, (turnSpeed - nextSpeed) / TurnDamping, Space.World);
        turnSpeed = nextSpeed;
    }

    void Orbit(Vector2 delta)
    {
        float pitch = Mathf.DeltaAngle(0, transform.eulerAngles.x);
        float next = Mathf.Clamp(pitch - delta.y * 120f / Mathf.Max(1, view.pixelHeight), -80, 80);
        transform.RotateAround(focus, Vector3.up, delta.x * 240f / Mathf.Max(1, view.pixelWidth));
        transform.RotateAround(focus, transform.right, next - pitch);
    }

    void UpdateFabric(Vector2 pixel, bool hover)
    {
        if (exhibit)
        {
            fabric.audio.Tick(Time.unscaledDeltaTime, false);
            fabric.TickPanel();
            return;
        }
        if (IsDefaultActor) { fabric.Update(pixel,hover); return; }
        // Pick the pose seen on the previous frame, then remove the procedural
        // layer and evaluate this frame's animation before simulating the outfit.
        alternate.Tick(Time.unscaledDeltaTime);
        if (alternate.Stockings != null)
        {
            alternate.Stockings.body.OutfitWind = fabric.body.skirt.Wind;
            alternate.Stockings.Update(pixel,hover);
            fabric.TickPanel();
        }
        else
        {
            fabric.audio.Tick(Time.unscaledDeltaTime,false);
            fabric.UpdatePointer(pixel, hover, Mathf.Min(.05f, Time.unscaledDeltaTime), alternate);
        }
        alternate.UpdateFace();
    }

    void LateUpdate()
    {
        if (wallpaper && !wallpaper.Interactive)
        {
            if (wallpaper.Paused || fabric == null || switching)
            {
                // Pause/transition invalidation is handled once by WallpaperSession.
                return;
            }
            wallpaper.Pointer?.Publish(actor,view);
            wallpaper.Pointer?.Dispatch(this);
            ProcessPointer(desktopPixel,false,0,false,false,false,
                (desktopButtons&1)!=0,(desktopButtons&2)!=0,(desktopButtons&4)!=0,
                null,Time.unscaledDeltaTime,true);
            UpdateFabric(desktopPixel,desktopHover&&gesture==Gesture.None);
            return;
        }
        if (IsDefaultActor && character.ShowingTPose && !Mathf.Approximately(framedAspect, view.aspect) && AtHomeView)
            FrameHome();
        // Keep one coordinate source until release, even if another pointing
        // device becomes current while the button is held.
        if (dragMouse != null && !dragMouse.added)
            CancelPointer();
        var mouse = dragMouse ?? Mouse.current;
        var keyboard = Keyboard.current;
        var selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
        if (selected && selected.TryGetComponent<UnityEngine.UI.InputField>(out var textField) && textField.isFocused)
            keyboard = null;
        if (mouse == null || fabric == null || switching)
            return;
        Vector2 pixel = mouse.position.ReadValue();
        if (!Application.isFocused)
        {
            UpdateFabric(pixel, false);
            return;
        }

        bool pointerPressed = mouse.leftButton.wasPressedThisFrame ||
                              mouse.rightButton.wasPressedThisFrame ||
                              mouse.middleButton.wasPressedThisFrame;
        if (pointerPressed)
            turnSpeed = 0;
        if (pointerPressed || (keyboard != null && keyboard.anyKey.wasPressedThisFrame))
            fabric.UnlockAudio();

        if (IsDefaultActor && keyboard != null && keyboard.fKey.wasPressedThisFrame)
            fabric.Pin();
        if (keyboard != null && keyboard.hKey.wasPressedThisFrame)
            fabric.ToggleInterface();
        if (keyboard != null && keyboard.pKey.wasPressedThisFrame)
            fabric.CaptureScreenshot();
        bool ui = EventSystem.current && EventSystem.current.IsPointerOverGameObject();
        if (keyboard != null && (keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed) && keyboard.zKey.wasPressedThisFrame)
            UndoTear();
        ProcessPointer(pixel,ui,mouse.scroll.y.ReadValue(),
            mouse.leftButton.wasPressedThisFrame,mouse.rightButton.wasPressedThisFrame,mouse.middleButton.wasPressedThisFrame,
            mouse.leftButton.isPressed,mouse.rightButton.isPressed,mouse.middleButton.isPressed,
            mouse,Time.unscaledDeltaTime,true);
        UpdateFabric(pixel, gesture == Gesture.None && !ui && pixel.x >= 0 && pixel.y >= 0 && pixel.x < Screen.width && pixel.y < Screen.height);
    }

    // Keep the input state machine shared with WebGL and normal edit mode.
    void ProcessPointer(Vector2 pixel,bool ui,float scroll,bool leftDown,bool rightDown,bool middleDown,
        bool leftHeld,bool rightHeld,bool middleHeld,Mouse mouse,float dt,bool advanceIdle)
    {
        if (gesture == Gesture.None && !ui)
        {
            if (scroll != 0)
            {
                turnSpeed = 0;
                Zoom(pixel, Mathf.Sign(scroll));
            }
            if (middleDown)
                gesture = Gesture.Pan;
            else if (rightDown)
            {
                gesture = Gesture.OrbitCamera;
                empty = false;
            }
            else if (leftDown)
            {
                var hit = IsDefaultActor ? fabric.Pick(pixel) : default(StockingSurface.Hit);
                empty = !hit.hit;
                if (IsDefaultActor && fabric.CanGrab(hit))
                {
                    fabric.Begin(hit, pixel);
                    gesture = Gesture.Pull;
                }
                else if (alternate && alternate.TryBegin(view, pixel))
                {
                    if (alternate.HoldingBodice) fabric.BeginPointer(pixel);
                    empty = false;
                    gesture = Gesture.Pull;
                }
                else gesture = Gesture.TurnActor;
            }

            if (gesture != Gesture.None)
            {
                dragMouse = mouse;
                down = previous = pixel;
                rotating = false;
                if (gesture != Gesture.TurnActor || !empty)
                    clickTime = -1;
            }
        }

        Vector2 delta = pixel - previous;
        switch (gesture)
        {
            case Gesture.None:
                if (advanceIdle && turnSpeed != 0)
                    CoastActor(dt);
                break;
            case Gesture.Pull:
                if (IsDefaultActor) fabric.Drag(pixel, leftHeld);
                else alternate.Drag(pixel, leftHeld);
                if (!leftHeld)
                    EndGesture();
                break;
            case Gesture.Pan:
                Vector3 shift = OnPlane(previous, focus) - OnPlane(pixel, focus);
                transform.position += shift;
                focus += shift;
                if (!middleHeld)
                    EndGesture();
                break;
            case Gesture.TurnActor:
            case Gesture.OrbitCamera:
                // Consume the click tolerance once, then follow even small reversals.
                if (!rotating)
                {
                    Vector2 travel = pixel - down;
                    if (travel.sqrMagnitude > OrbitThreshold * OrbitThreshold)
                    {
                        rotating = true;
                        clickTime = -1;
                        delta = travel - travel.normalized * OrbitThreshold;
                    }
                }
                bool orbit = gesture == Gesture.OrbitCamera;
                bool pressed = (orbit ? rightHeld : leftHeld);
                if (rotating)
                {
                    if (orbit && delta.sqrMagnitude > 0)
                        Orbit(delta);
                    else if (!orbit && (pressed || delta.x != 0))
                        TurnActor(delta.x, dt);
                }
                if (!pressed)
                {
                    if (empty && !rotating)
                    {
                        if (Time.unscaledTime - clickTime < .33f && (pixel - lastClick).sqrMagnitude < 100)
                        {
                            ResetView();
                            clickTime = -1;
                        }
                        else
                        {
                            clickTime = Time.unscaledTime;
                            lastClick = pixel;
                        }
                    }

                    EndGesture(coast: !orbit && rotating);
                }

                break;
        }

        previous = pixel;
    }

    internal void ReceiveWallpaperPointer(int type,Vector2 pixel,int value)
    {
        if (!wallpaper || wallpaper.Interactive || wallpaper.Paused || fabric == null || switching)
            return;
        if (type == WallpaperPointerInput.Cancel)
        {
            ResetWallpaperPointer();
            return;
        }
        if (type == WallpaperPointerInput.Leave)
        {
            desktopHover=false;
            return;
        }
        desktopPixel=pixel;
        desktopHover=true;
        if(type==WallpaperPointerInput.Move) return;
        bool leftDown=false,rightDown=false,middleDown=false;
        float scroll=0;
        if(type==WallpaperPointerInput.Down)
        {
            desktopButtons|=value;
            leftDown=(value&1)!=0;
            rightDown=(value&2)!=0;
            middleDown=(value&4)!=0;
            turnSpeed=0;
            fabric.UnlockAudio();
        }
        else if(type==WallpaperPointerInput.Up) desktopButtons&=~value;
        else if(type==WallpaperPointerInput.Wheel) scroll=value;
        ProcessPointer(pixel,false,scroll,leftDown,rightDown,middleDown,
            (desktopButtons&1)!=0,(desktopButtons&2)!=0,(desktopButtons&4)!=0,
            null,Time.unscaledDeltaTime,false);
    }

    internal void ResetWallpaperPointer()
    {
        if(desktopButtons!=0||desktopHover||gesture!=Gesture.None||turnSpeed!=0)
            CancelPointer();
        desktopButtons=0;
        desktopHover=false;
    }

    public void UndoTear()
    {
        EndGesture();
        clickTime = -1;
        if (exhibit) return;
        if (IsDefaultActor) fabric?.Undo(); else alternate.UndoHem();
    }

    public void Repair()
    {
        EndGesture();
        clickTime = -1;
        if (exhibit) return;
        if (IsDefaultActor) fabric?.Repair(); else alternate.ResetFabric();
    }

    void EndGesture(bool coast = false)
    {
        if (!coast)
            turnSpeed = 0;
        gesture = Gesture.None;
        dragMouse = null;
    }

    public void CancelPointer()
    {
        EndGesture();
        clickTime = -1;
        if (IsDefaultActor) fabric?.Cancel();
        else if (alternate)
        {
            alternate.CancelGrip();
            if (alternate.Stockings == null) fabric.HidePointer();
        }
    }

    void OnApplicationFocus(bool focused)
    {
        if (!focused && (!wallpaper || wallpaper.Interactive))
            CancelPointer();
    }

    internal void SetWallpaperPresentation(bool interactive) => fabric?.SetWallpaperPresentation(interactive);

    internal WallpaperSnapshot CaptureWallpaperSnapshot()
    {
        var state = new WallpaperSnapshot
        {
            character = currentCharacter,
            style = exhibit ? -1 : IsDefaultActor ? fabric.wardrobe.Index : alternate.StyleIndex,
            gloss = exhibit ? 0 : IsDefaultActor ? fabric.wardrobe.Gloss : alternate.Gloss,
            cameraPosition = transform.position,
            cameraRotation = transform.rotation,
            actorRotation = actor.localRotation,
            focus = focus,
            idle = exhibit ? exhibit.Playing : IsDefaultActor ? !character.ShowingTPose : alternate.Idle
        };
        fabric.CaptureWallpaperControls(state);
        return state;
    }

    internal void RestoreWallpaperSnapshot(WallpaperSnapshot state)
    {
        if (state == null) return;
        if (exhibit) exhibit.SetPlaying(state.idle);
        else if (IsDefaultActor)
        {
            fabric.SelectStyle(Mathf.Clamp(state.style,0,fabric.wardrobe.styles.Length-1));
            fabric.wardrobe.SetGloss(Mathf.Clamp01(state.gloss));
            if (character.ShowingTPose == state.idle) fabric.ToggleTPose();
        }
        else
        {
            alternate.SelectStyle(Mathf.Clamp(state.style,-1,alternate.Styles.Length-1));
            alternate.SetGloss(Mathf.Clamp01(state.gloss));
            if (alternate.Idle != state.idle) alternate.ToggleIdle();
        }
        if (Finite(state.cameraPosition) && Finite(state.focus) &&
            ValidRotation(state.cameraRotation) && ValidRotation(state.actorRotation) &&
            state.cameraPosition.sqrMagnitude < 1000 && state.focus.sqrMagnitude < 1000 &&
            Vector3.Distance(state.cameraPosition,state.focus) > .1f)
        {
            transform.SetPositionAndRotation(state.cameraPosition,state.cameraRotation);
            focus = state.focus;
            actor.localRotation = state.actorRotation;
        }
        fabric.RestoreWallpaperControls(state);
    }

    static bool Finite(Vector3 v) => !float.IsNaN(v.sqrMagnitude) && !float.IsInfinity(v.sqrMagnitude);
    static bool ValidRotation(Quaternion q)
    {
        float length = q.x*q.x + q.y*q.y + q.z*q.z + q.w*q.w;
        return length > .95f && length < 1.05f;
    }

    void OnDisable() => CancelPointer();
    void OnDestroy()
    {
        fabric?.Dispose();
        if (cachedWardrobe) Destroy(cachedWardrobe.gameObject);
        if (alternate && alternate!=cachedWardrobe) Destroy(alternate.gameObject);
    }
}
