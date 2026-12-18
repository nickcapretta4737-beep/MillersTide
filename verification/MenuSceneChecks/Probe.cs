using System;
using System.IO;
using System.Linq;
using System.Collections;
using Assets.Scripts;
using Assets.Scripts.UI;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Cysharp.Threading.Tasks;
using TerrainSystem;
using Unity.Collections;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Run inside a disposable offline test copy only. Excluded from distribution.
[BepInPlugin("local.millerstide.menucheck", "Menu check", "1.0.0")]
public sealed class MenuProbe : BaseUnityPlugin
{
    string root;
    void Awake()
    {
        if (!Environment.GetCommandLineArgs().Contains("-tide-menu-test")) return;
        root=Directory.GetParent(Application.dataPath).Parent.FullName;
        Application.runInBackground = true;
        Debug.Log("MENU_TEST ready");
        WorldManager.OnGameDataLoaded += Begin;
        Invoke(nameof(Exit),125f);
    }

    private void Exit() => Application.Quit();
    static Vector3[][] CheckBackdrop(MenuCutscene cut, Vector3[][] previous = null)
    {
        var coast = cut.transform.Find("Miller's Tide coast");
        var horizon = coast ? coast.GetComponent<MeshRenderer>() : null;
        if (!horizon || !horizon.enabled || !coast.gameObject.activeInHierarchy ||
            !horizon.sharedMaterial || horizon.sharedMaterial.mainTexture is not Texture2D sky || !sky)
            throw new Exception("Missing visible menu panorama");
        Debug.Log($"MENU_TEST panorama {sky.width}x{sky.height} mips={sky.mipmapCount} filter={sky.filterMode} " +
            $"globalLimit={QualitySettings.globalTextureMipmapLimit} ignore={sky.ignoreMipmapLimit} " +
            $"activeLimit={sky.activeMipmapLimit} readable={sky.isReadable} wrap={sky.wrapModeU}/{sky.wrapModeV}");
        if (sky.width != 3840 || sky.height != 2160 || sky.mipmapCount <= 1 ||
            sky.filterMode != FilterMode.Trilinear || !sky.ignoreMipmapLimit || sky.activeMipmapLimit != 0 ||
            sky.isReadable || sky.wrapModeU != TextureWrapMode.Mirror || sky.wrapModeV != TextureWrapMode.Clamp)
            throw new Exception("Menu panorama lost full-resolution texture settings");

        // Compare the meshes at the two existing screenshot times. A still
        // image or disabled renderer must not pass just by looking sharp.
        string[] layers = { "Miller's Tide spindrift", "Lunar swells" };
        var frame = new Vector3[layers.Length][];
        for (int i = 0; i < layers.Length; i++)
        {
            var child = coast.Find(layers[i]);
            var renderer = child ? child.GetComponent<MeshRenderer>() : null;
            var filter = child ? child.GetComponent<MeshFilter>() : null;
            if (!renderer || !renderer.enabled || !child.gameObject.activeInHierarchy ||
                !filter || !filter.sharedMesh || filter.sharedMesh.vertexCount == 0)
                throw new Exception("Missing active menu mesh " + layers[i]);
            frame[i] = filter.sharedMesh.vertices;
            if (previous != null && previous[i].SequenceEqual(frame[i]))
                throw new Exception("Menu mesh stopped moving " + layers[i]);
        }
        if (previous != null) Debug.Log("MENU_TEST breaker and swells moved between captures");
        return frame;
    }
    static Vector3[][] CheckMenu(MainMenu menu, MenuCutscene cut, bool tide, bool click)
    {
        var window=menu.transform.Find("Panels/PanelMainMenu/MainWindow");
        var selector=window.Find("Menu theme");
        var sea=selector.Find("Miller's Tide").GetComponent<Button>();
        var classic=selector.Find("Classic").GetComponent<Button>();
        var target=tide ? classic : sea;
        bool mars=cut.transform.Find("MenuSceneMars01").gameObject.activeSelf;
        bool coast=cut.transform.Find("Miller's Tide coast");
        bool styled=window.Find("Midnight glass");
        bool correct=sea.IsInteractable()!=tide && classic.IsInteractable()==tide &&
            coast==tide && mars!=tide && styled==tide && window.Cast<Transform>().Count(t=>t.name=="Menu theme")==1;
        var rect=(RectTransform)target.transform;
        var pointer=new PointerEventData(EventSystem.current) {
            position=RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center))
        };
        var hits=new System.Collections.Generic.List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer,hits);
        bool reachable=hits.Count>0 && hits[0].gameObject==target.gameObject;
        Debug.Log($"MENU_TEST preference tide={tide} correct={correct} click={click} target={target.name} reachable={reachable} position={pointer.position} first={hits.FirstOrDefault().gameObject}");
        if (!correct || !reachable) throw new Exception("Menu switch state or raycast failed");
        var frame = tide ? CheckBackdrop(cut) : null;
        if (click) ExecuteEvents.Execute(target.gameObject,pointer,ExecuteEvents.pointerClickHandler);
        return frame;
    }
    private void Begin() => StartCoroutine(Examine());
    static string PathOf(Transform t) => t==null ? "" : PathOf(t.parent)+"/"+t.name;
    static void Inspect(MenuCutscene cut,Camera cam)
    {
        var mannequin=(Component)AccessTools.Field(typeof(MenuCutscene),"_characterMannequin").GetValue(cut);
        Debug.Log($"MENU_TEST mannequin {PathOf(mannequin.transform)} {mannequin.transform.position} local {mannequin.transform.localPosition}");
        Debug.Log($"MENU_TEST lite disables {string.Join(", ",cut.DisableOnMenuLite.Select(go=>go.name))} enables {string.Join(", ",cut.EnableOnMenuLite.Select(go=>go.name))}");
        foreach (Transform child in cut.transform)
            Debug.Log($"CHILD {child.name} {child.position} active {child.gameObject.activeSelf}");
        foreach (var render in cut.GetComponentsInChildren<Renderer>(true))
        {
            var b=render.bounds;
            Debug.Log($"DRAW {PathOf(render.transform)} {render.enabled && render.gameObject.activeInHierarchy} {render.GetType().Name} center={b.center} size={b.size} screen={cam.WorldToViewportPoint(b.center)} bottom={cam.WorldToViewportPoint(b.min)} layer={render.gameObject.layer}");
        }
        foreach(var lc in cut.GetComponentsInChildren<Light>(true))
            Debug.Log($"LIGHT {PathOf(lc.transform)} {lc.color} {lc.intensity} {lc.type}");
        foreach (var canvas in FindObjectsOfType<Canvas>().Where(c=>c.isRootCanvas))
            Debug.Log($"CANVAS {PathOf(canvas.transform)} {canvas.sortingOrder} {canvas.renderMode}");
    }
    IEnumerator Examine()
    {
        yield return new WaitForSecondsRealtime(7);
        var menu = FindObjectOfType<MainMenu>();
        var cut=GameManager.Instance.MenuCutscene;
        var cam=Camera.main;
        Debug.Log($"MENU_TEST state {GameManager.GameState} {Screen.width}x{Screen.height} menu={menu} cut={cut} cam={cam}");
        foreach (var other in Camera.allCameras)
            Debug.Log($"CAMERA {PathOf(other.transform)} {other.depth} {other.fieldOfView} {other.transform.position} {other.transform.eulerAngles} {other.cullingMask}");
        if (cam!=null && cut!=null)
            try { Inspect(cut,cam); } catch(Exception ex) { Debug.LogError("MENU_TEST inspect "+ex); }
        yield return new WaitForEndOfFrame();
        if (menu) foreach(var rect in menu.GetComponentsInChildren<RectTransform>())
        {
            var graphic=rect.GetComponent<UnityEngine.UI.Graphic>();
            var image=graphic as UnityEngine.UI.Image;
            var text=graphic as TMPro.TMP_Text;
            var button=rect.GetComponent<UnityEngine.UI.Button>();
            Debug.Log($"NAV {PathOf(rect)} {rect.rect} anchors={rect.anchorMin}-{rect.anchorMax} pos={rect.anchoredPosition} {string.Join(",",rect.GetComponents<Component>().Select(c=>c?c.GetType().Name:"missing"))} {graphic?.color} {image?.sprite?.name} {text?.text} font={text?.font?.name} {text?.fontSize} {button?.transition}");
        }
        bool chooseClassic=Environment.GetCommandLineArgs().Contains("-tide-classic");
        bool chooseTide=Environment.GetCommandLineArgs().Contains("-tide-restore");
        if(chooseClassic || chooseTide)
        {
            try { CheckMenu(menu,cut,chooseClassic,true); }
            catch(Exception e) { Debug.LogError("MENU_TEST failed "+e); Exit(); yield break; }
            yield return new WaitForSecondsRealtime(.8f);
            yield return new WaitForEndOfFrame();
            try { CheckMenu(menu,cut,chooseTide,false); }
            catch(Exception e) { Debug.LogError("MENU_TEST failed "+e); Exit(); yield break; }
            ScreenCapture.CaptureScreenshot(Path.Combine(root,chooseClassic ? "classic.png" : "restored.png"));
            yield return new WaitForSecondsRealtime(.6f);
            Exit();
            yield break;
        }
        Vector3[][] firstFrame = null;
        try { firstFrame = CheckMenu(menu,cut,true,false); }
        catch(Exception e) { Debug.LogError("MENU_TEST failed "+e); }
        ScreenCapture.CaptureScreenshot(Path.Combine(root,"screen-"+DateTime.Now.ToString("HHmmss")+".png"));
        Debug.Log("MENU_TEST captured");
        yield return new WaitForSecondsRealtime(1.65f);
        yield return new WaitForEndOfFrame();
        try { CheckBackdrop(cut,firstFrame); }
        catch(Exception e) { Debug.LogError("MENU_TEST failed "+e); }
        ScreenCapture.CaptureScreenshot(Path.Combine(root,"screen-"+DateTime.Now.ToString("HHmmss")+".png"));
        yield return new WaitForSecondsRealtime(.6f);
        var coast=cut.transform.Find("Miller's Tide coast");
        var mars=cut.transform.Find("MenuSceneMars01");
        var dust=cut.transform.Find("Dust");
        Debug.Log($"MENU_TEST coast={coast} mars={mars.gameObject.activeSelf} dust={dust.gameObject.activeSelf}");
        if(coast && Environment.GetCommandLineArgs().Contains("-tide-record"))
        {
            var folder=Directory.CreateDirectory(Path.Combine(root,"clip"));
            var plugin=FindObjectOfType(AccessTools.TypeByName("MillersTide.TidePlugin"));
            var scene=AccessTools.Field(plugin.GetType(),"menuScene").GetValue(plugin);
            var start=AccessTools.Field(scene.GetType(),"start");
            Time.captureFramerate=24;
            for(int i=0; i<192; i++)
            {
                start.SetValue(scene,Time.unscaledTime-(2f+i/24f));
                yield return new WaitForEndOfFrame();
                var texture=ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(folder.FullName,$"scene-{i:D3}.jpg"),texture.EncodeToJPG(94));
                Destroy(texture);
                yield return null;
            }
            Time.captureFramerate=0;
        }
        Assets.Scripts.Serialization.Settings.CurrentData.MenuLite=true;
        yield return null;
        yield return null;
        Debug.Log($"MENU_TEST lite restored={!coast && mars.gameObject.activeSelf && dust.gameObject.activeSelf}");
        Assets.Scripts.Serialization.Settings.CurrentData.MenuLite=false;
        yield return new WaitForSecondsRealtime(.6f);
        Debug.Log($"MENU_TEST resume={cut.transform.Find("Miller's Tide coast") && !mars.gameObject.activeSelf}");
        try { CheckBackdrop(cut); }
        catch(Exception e) { Debug.LogError("MENU_TEST failed "+e); }
        if(Environment.GetCommandLineArgs().Contains("-tide-live"))
        {
            LaunchTest();
            yield break;
        }
        cut.gameObject.SetActive(false);
        yield return null;
        yield return null;
        Debug.Log($"MENU_TEST hidden={!cut.transform.Find("Miller's Tide coast") && mars.gameObject.activeSelf}");
        try { VerifyLanding(); }
        catch(Exception ex) { Debug.LogError("MENU_TEST failed "+ex); }
        Exit();
    }

    async void LaunchTest()
    {
        try
        {
            var settings=Assets.Scripts.Serialization.Settings.CurrentData;
            if(settings.StartLocalHost || !Application.dataPath.Contains("menu-103")) throw new Exception("offline test only");
            settings.AutoSave=false;
            var start=AccessTools.TypeByName("MillersTide.TideAsteroidStart");
            var active=AccessTools.Field(start,"active").GetValue(null);
            var choice=AccessTools.Field(start,"choice").GetValue(active);
            WorldSetting.SetCurrent(WorldSetting.Find("MillerTide"),DataCollection.Get<StartConditionData>("MillerTideStandardCommunity"),
                DataCollection.Get<StartLocationData>("MillerTideRoundRobin"));
            DifficultySetting.SetCurrent("Normal");
            AccessTools.Field(choice.GetType(),"joining").SetValue(choice,false);
            AccessTools.Field(choice.GetType(),"selected").SetValue(choice,"MillerTideNightfall");
            Debug.Log("MENU_TEST starting local Nightfall");
            await World.StartNewWorld("TideTest"+DateTime.Now.ToString("HHmmss"));
            var gravityAt=AccessTools.Method(AccessTools.TypeByName("MillersTide.TideAsteroidGravity"),"At");
            int elapsed=0;
            bool attemptedExit=false;
            foreach(int delay in new[]{4000,4000,4000,5000,300,2700,4000})
            {
                await UniTask.Delay(delay,DelayType.Realtime);
                elapsed+=delay;
                var player=Human.LocalHuman;
                Debug.Log($"MENU_TEST t={elapsed}ms {GameManager.GameState} world={WorldManager.CurrentWorldId} player={player?.Position:F3} site={player?.StartLocation?.Id} mode={player?.MovementController?.ControlMode}");
                if(!player) continue;
                var body=player.ActiveRigidbody;
                var slot=player.ParentSlot;
                var movement=player.MovementController;
                var ground=movement ? AccessTools.Property(movement.GetType(),"IsGround")?.GetValue(movement) : null;
                var acceleration=(Vector3)gravityAt.Invoke(null,new object[]{player.Position});
                Debug.Log($"MENU_TEST pose transform={player.transform.position:F3} euler={player.transform.eulerAngles:F1} body={body?.position:F3} vel={body?.velocity:F3} kinematic={body?.isKinematic} sleeping={body?.IsSleeping()} gravity={acceleration:F4} grounded={ground} camera={CameraController.CurrentCamera?.transform.position:F3} slot={slot?.Parent?.PrefabName}/{slot?.SlotIndex} seat={slot?.Location?.position:F3} locked={player.LockedToSeat}");
                foreach(var t in OcclusionManager.AllThings.Active())
                    if(t && (t.PrefabName=="LanderMkII" || t.PrefabName=="LanderCapsuleSmall" || t.PrefabName=="DynamicCrate"))
                        Debug.Log($"CARGO {t.PrefabName} {t.Position:F3} euler={t.transform.eulerAngles:F1} parent={(t as DynamicThing)?.ParentSlot?.Parent?.PrefabName} slots={t.TotalSlots} empty={t.GetFreeSlotCount()}");
                if(elapsed>=17000 && !attemptedExit && slot?.Parent is LanderCapsule capsule)
                {
                    Debug.Log($"MENU_TEST exit target={capsule.GetExitPosition(player):F3} mode={capsule.LanderMode} locked={capsule.IsLocked} open={capsule.IsOpen}");
                    attemptedExit=player.ExitAnything();
                    Debug.Log($"MENU_TEST native ExitAnything={attemptedExit} parent={player.ParentSlot?.Parent?.PrefabName} body={player.ActiveRigidbody?.position:F3}");
                }
            }
            var p=Human.LocalHuman;
            if (p && p.Position.y>1800 && p.ParentSlot==null)
            {
                var m=p.MovementController;
                var ground=p.ActiveRigidbody.position;
                p.ActiveRigidbody.position = ground + Vector3.up * 46f;
                p.ActiveRigidbody.velocity = Vector3.zero;
                await UniTask.Delay(1600,DelayType.Realtime);
                Debug.Log($"MENU_TEST in space has pack={p.TryGetJetpack(out var pack)} {pack?.PrefabName} has authority={p.HasAuthority} room={p.Room} keys={KeyManager.InputState} cursor={Cursor.visible} inventory={Assets.Scripts.Inventory.InventoryManager.CurrentMode}");
                if(pack) m.ControlMode=MovementController.Mode.Jetpack;
                await UniTask.Delay(600,DelayType.Realtime);
                var flight=AccessTools.TypeByName("MillersTide.TideEvaFlight");
                var pilot=AccessTools.Field(flight,"pilot");
                var attitude=AccessTools.Field(flight,"attitude");
                var steer=AccessTools.Method(flight,"Steer");
                Debug.Log($"MENU_TEST orbit={p.Position} mode={m.ControlMode} pilot={pilot.GetValue(null)}");
                if (pilot.GetValue(null)!=null)
                {
                    var q=(Quaternion)attitude.GetValue(null);
                    for(int i=0;i<10;i++) q=(Quaternion)steer.Invoke(null,new object[]{q,0f,0f,1,.1f});
                    attitude.SetValue(null,q);
                    await UniTask.Delay(500,DelayType.Realtime);
                    Debug.Log($"MENU_TEST suit roll diff={Quaternion.Angle(q,p.CharacterRotationY.rotation)} camera diff={Quaternion.Angle(q,CameraController.CurrentCamera.transform.rotation)} up={p.CharacterRotationY.up}");
                    CameraController.Instance.SetThirdPersonCamera(true,true);
                    await UniTask.Delay(450,DelayType.Realtime);
                    Debug.Log($"MENU_TEST orbit cam suit delta={Quaternion.Angle(q,p.CharacterRotationY.rotation)} third-person delta={Quaternion.Angle(q,CameraController.CurrentCamera.transform.rotation)}");
                    CameraController.Instance.SetThirdPersonCamera(false,true);
                    p.ActiveRigidbody.position=ground+Vector3.up*3f;
                    p.ActiveRigidbody.velocity=Vector3.zero;
                    await UniTask.Delay(600,DelayType.Realtime);
                    Debug.Log($"MENU_TEST returned to gravity={pilot.GetValue(null)==null} suit up={p.CharacterRotationY.up}");
                }
            }
        }
        catch(Exception ex) { Debug.LogError("MENU_TEST live test failure "+ex); }
        Exit();
    }

    static void VerifyLanding()
    {
        var start=AccessTools.TypeByName("MillersTide.TideAsteroidStart");
        var join=Resources.FindObjectsOfTypeAll<UI.MainMenuPage>().First(p => p.name=="PanelJoinServer");
        // Exercise the real panel and click listener without starting a server search.
        AccessTools.Method(start,"ShowChoice").Invoke(null,new object[] {join});
        var active=AccessTools.Field(start,"active").GetValue(null);
        var choice=AccessTools.Field(start,"choice").GetValue(active);
        foreach(var (title,id) in new[]{("Nightfall asteroid","MillerTideNightfall"),("Miller's Moon","MillerTideMoon")})
        {
            var option=join.transform.Find("MainWindow/Miller's Tide arrival/"+title);
            if(!option) throw new Exception("Missing arrival button "+title);
            option.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            var take=AccessTools.Method(choice.GetType(),"Take");
            if((string)take.Invoke(choice,new object[]{true})!=id || take.Invoke(choice,new object[]{true})!=null)
                throw new Exception("Incorrect first-arrival selection for "+id);
            Debug.Log($"MENU_TEST clicked {id}");
        }

        WorldSetting.SetCurrent(WorldSetting.Find("MillerTide"));
        DifficultySetting.SetCurrent("Normal");
        if(GridController.World==null) GridController.InitializeWorldController();
        var path=Path.Combine(Path.GetDirectoryName(Application.dataPath),"mods","MillerTide","GameData","Worlds","MillerTide","Terrain");
        VoxelConstants.SetWorldSizeOffset(4096);
        var oct=new OctTreeCluster(4096);
        VoxelTerrain.ReadOnlyOctree=oct;
        VoxelTerrain.SetMaxDepth(oct);
        using(var scratch=new NativeArray<byte>(LoadTerrainWorker.WORKING_ARRAY_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory))
            for(int n=0;n<oct.Octrees.Length;n++) oct.Octrees[n].Deserialize(Path.Combine(path,$"Terrain{n}.dat"),scratch);
        VoxelTerrain.Octree=new VoxelOctree(oct);
        VoxelTerrain.Octree.PrepareOctree();
        var type=AccessTools.Inner(start,"Landing");
        var prepare=AccessTools.Method(type,"TryPrepare");
        var acceleration=AccessTools.Method(AccessTools.TypeByName("MillersTide.TideAsteroidGravity"),"At");
        foreach(string target in new[]{"MillerTideNightfall","MillerTideMoon"})
        foreach(string tier in new[]{"Standard","Brutal","BrutalBrutal"})
        foreach(string mode in new[]{"","Community"})
        foreach(bool respawn in new[]{false,true})
        {
            var registered=DataCollection.Get<StartLocationData>(target);
            var args=new object[]{target,"MillerTide"+tier+mode,respawn,null};
            if(!(bool)prepare.Invoke(null,args)) throw new Exception("landing unavailable "+args[1]+" respawn="+respawn);
            var landing=(StartLocationData)args[3];
            var pod=landing.WorldPosition();
            var cargo=(Vector3)AccessTools.Field(type,"cargoPosition").GetValue(landing);
            Vector3 Gravity(Vector3 at)=>(Vector3)acceleration.Invoke(null,new object[]{at});
            var plan=(DynamicSpawnData)AccessTools.Field(type,"cargo").GetValue(landing);
            Debug.Log($"MENU_TEST {target} {args[1]} respawn={respawn} hash={landing.IdHash} pod={pod:F2} cargo={plan?.PrefabId} {cargo:F2} gravity={Gravity(pod):F4} approach={Gravity(pod+6*Vector3.up):F4}");
            float pull=target=="MillerTideMoon" ? -1.6f : -.49f;
            if(landing.IdHash!=registered.IdHash || Gravity(pod).y>pull ||
               (!respawn && (Gravity(cargo).y>pull || Mathf.Abs(Vector3.Distance(pod,cargo)-8f)>.1f)))
                throw new Exception("landing invariant failed");
        }
        Debug.Log("MENU_TEST orbital arrivals validated");
    }
}
