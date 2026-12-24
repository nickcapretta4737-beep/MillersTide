using ComputeShaders;
using MillersTide;
using UnityEngine;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.UI;
using InputSystem;

var client = new SphereComputePlugin();
ComputeDevice.Main = Environment.CurrentManagedThreadId;
void Verify(bool test, string why) { if (!test) throw new Exception(why); }
void Frame(KeyCode k = KeyCode.None, bool poll = true) {
    Input.Press=k; Time.frameCount++; Time.unscaledTime += .625f;
    client.InvokeUnity("Update");
    CameraController.CurrentCamera?.Render();
    if (poll) TideGpu.Begin();
    client.InvokeUnity("OnGUI");
}
object Field(string name) => typeof(SphereComputePlugin).GetField(name,BindingFlags.NonPublic | BindingFlags.Instance).GetValue(client);
void Choose(object config, string name) {
    var p=config.GetType().GetProperty("Value",BindingFlags.NonPublic|BindingFlags.Instance);
    p.SetValue(config,Enum.Parse(p.PropertyType,name));
}
client.InvokeUnity("Awake");
Verify(client.Config.Target.Value==120, "120 FPS default");
int Upgrade(string version,int saved)
{
    var file=Path.GetTempFileName();
    try
    {
        File.WriteAllText(file, $"## Settings file was created by plugin Compute Shaders v{version}\n");
        var conf=new BepInEx.Configuration.ConfigFile { ConfigFilePath=file, Prior=saved };
        _ = new WorldView(conf);
        return conf.Target.Value;
    }
    finally { File.Delete(file); }
}
Verify(Upgrade("0.3.0",90)==120 && Upgrade("0.3.0",75)==75 && Upgrade("0.4.0",90)==90,
    "migrate prior default once and preserve later explicit target");
Frame();
Verify(TideGpu.Level(1)==0,"Disabled load");
client.InvokeUnity("OnEnable");
Frame();
Verify(Enumerable.Range(1,11).All(i=>TideGpu.Level(i)==2),"Balanced defaults");
Verify(client.Config.Status.Contains("Ready — Balanced • 0 effects"),"opening idle status");
Verify(TideGpu.Data(9,30,4,4,4,Array.Empty<Vector4>())?.Length==16,"Balanced data");
Frame();
Verify(client.Config.Status.Contains("Active — Balanced • 1 effect\n") && !client.Config.Status.Contains("Ready"),
    "settings with monitor off, singular count");
EffectRuntime.Count=3;
Frame(KeyCode.F9);
Verify(GUI.Message.Contains("Active — Balanced • 3 effects") && client.Config.Status.Contains("Active — Balanced • 3 effects"),
    "monitor matches settings");
EffectRuntime.Count=0;
Frame();
Verify(GUI.Message.Contains("Ready — Balanced • 0 effects") && !GUI.Message.Contains("Active"),"idle after active");
EffectRuntime.Failure=true;
Frame();
Verify(GUI.Message.Contains("Standard graphics") && !GUI.Message.Contains("Ready") && !client.Config.Status.Contains("Active"),
    "do not hide failed effects");
EffectRuntime.Failure=false;
EffectRuntime.Count=1;
Frame(KeyCode.F9);
Choose(Field("preset"),"Ultra"); Frame(); Verify(TideGpu.Level(11)==3,"Ultra");
Choose(Field("preset"),"Performance"); Frame();
Verify(Owner()==null && Enumerable.Range(1,11).All(i=>TideGpu.Level(i)==0) && MillerLighting.SphereLightingLink.Find()==null &&
    EffectRuntime.Stops==1 && client.Config.Status.Contains("effects off"),"Performance detaches both providers and releases GPU work");
Choose(Field("preset"),"Custom");
Choose(((Array)Field("settings")).GetValue(5),"Off"); Frame();
Verify(TideGpu.Level(5)==0 && TideGpu.Level(6)==2,"Custom");
Verify(TideGpu.Data(5,20,4,4,4,Array.Empty<Vector4>())==null,"disabled pass");
Verify(TideGpu.Data(9,30,4,4,4,Array.Empty<Vector4>())?.Length==16,"client dispatch");
Verify(!MillerLighting.SphereLightingLink.Find().Item1(default,default,0,0) && OrbitalLighting.Open==0,"duplicate legacy worker");
Frame(KeyCode.F9);Frame();Verify(GUI.Message.Contains("FPS") && GUI.Message.Contains("rendered"),"monitor");
Verify(GUI.Message.Contains("Active — Custom • 1 effect"), "current profile");
Frame(KeyCode.F8);
Verify(TideGpu.Level(1)==0 && EffectRuntime.Stops==2 && MillerLighting.SphereLightingLink.Find()==null,"stock mode and cleanup");
Verify(client.Config.Status.Contains("Off") && !client.Config.Status.Contains("Active"), "comparison cleared active badge");
Frame(KeyCode.F8);Frame();
Verify(TideGpu.Level(1)==2 && TideGpu.Level(5)==0,"restore Custom");
Verify(client.Config.Status.Contains("Ready — Custom • 0 effects"), "restored with no uploads");
client.Config.Enabled.Value=false;Frame();Verify(TideGpu.Level(9)==0,"master off");
client.Config.Enabled.Value=true;Frame();Verify(TideGpu.Level(9)==2,"master on");
const string key = "local.millerstide.sphere.compute/views/v2";
object Owner() => AppDomain.CurrentDomain.GetData(key);
void Wait(int frames, bool poll=true) { for (int i=0; i<frames; i++) Frame(poll:poll); }
WorldManager.CurrentWorldId="MillerTide";
GameManager.GameState=GameState.Running;
var original = Owner();
EffectRuntime.Throw=true;
Verify(TideGpu.Data(9,30,4,4,4,Array.Empty<Vector4>())==null && TideGpu.Level(1)==0,"simulated callback failure");
EffectRuntime.Throw=false;
Frame(KeyCode.F9);
Verify(client.Config.Status.Contains("Connecting to MillerTide"),"known map, missing renderer");
Wait(2);
Verify(ReferenceEquals(Owner(),original) && TideGpu.Level(9)==0,"join grace");
Wait(5);
Verify(!ReferenceEquals(Owner(),original) && TideGpu.Level(9)==2 && TideGpu.Level(5)==0,"automatic retry with monitor closed");
Verify(TideGpu.Data(9,30,4,4,4,Array.Empty<Vector4>())?.Length==16 && client.Config.Status.Contains("Active"),"recovered output");
var foreign=new object();
AppDomain.CurrentDomain.SetData(key,foreign);
Wait(12);
Verify(ReferenceEquals(Owner(),foreign) && client.Config.Status.Contains("Another graphics provider"),"preserve foreign provider");
AppDomain.CurrentDomain.SetData(key,null);
Wait(8);
Verify(TideGpu.Level(9)==2,"lost slot recovered");
TideGpu.End();
GameManager.GameState=GameState.None;
Wait(2,false);
WorldManager.CurrentWorldId="Mars";
GameManager.GameState=GameState.Running;
original=Owner();
var main = CameraController.CurrentCamera = new Camera();
Choose(Field("preset"), "Balanced");
Verify(client.Config.Features["Automatic benchmarking"].Value, "default automatic comparisons");
client.Config.Features["Automatic benchmarking"].Value=false;
QualitySettings.vSyncCount=1;
Time.unscaledDeltaTime=1f/60;
Frame(poll:false);
Verify(SpinWait.SpinUntil(()=>ComputeDevice.Calls==3,2500),"generate all three tables once in background");
Wait(300,false);
Verify(ReferenceEquals(original,Owner()) && !((bool)Field("inMap")) && (int)Field("attempts")==0 &&
    client.Config.Status.Contains("GPU color • Natural") && client.Config.Status.Contains("60 FPS target") &&
    Graphics.mode==1 && OcclusionManager.MaxShadowedLights==8, "stock Mars, no map callbacks, respect VSync");
Choose(Field("preset"),"Performance");
Wait(4,false);
Verify(client.Config.Status.Contains("Monitoring") && client.Config.Status.Contains("Color off") &&
       !main.Filter, "Performance reports actual monitoring without a color pass");
Choose(Field("preset"),"Balanced");
Wait(4,false);
main.targetTexture=new RenderTexture();
Frame(poll:false);
Verify(Graphics.mode==0,"screenshot bypass");
main.targetTexture=null;
QualitySettings.vSyncCount=0;
Application.targetFrameRate=72;
Time.unscaledDeltaTime=1f/46;
Wait(224,false);
Verify(client.Config.Status.Contains("72 FPS target") && OcclusionManager.MaxShadowedLights==2 && !main.Filter,
    "46 fps reduces base shadows and stops automatic color");
Verify(MachineDetail.Level==1 && StructureDetail.Level==1 && BatchDetail.Level==1 && SunDetail.Level==0 &&
    VisibilityGrid.Sampling && client.Config.Status.Contains("p99") && client.Config.Status.Contains("timing unavailable"),
    "adaptive support without frame counters");
Frame(KeyCode.F8,false);
Verify(MachineDetail.Level+StructureDetail.Level+BatchDetail.Level+SunDetail.Level==0 &&
    MachineDetail.HiddenDetail==null && !VisibilityGrid.Sampling,"standard view releases all optimizers");
Verify(OcclusionManager.MaxShadowedLights==8 && Owner()==null,"comparison immediately releases shadow budget");
Frame(KeyCode.F8,false);
var worldView=Field("worldView");
var color=worldView.GetType().GetField("color",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(worldView);
Choose(color,"ShadowDetail");
Choose(Field("preset"),"Performance");
QualitySettings.activeColorSpace=ColorSpace.Linear;
WorldManager.CurrentWorldId="Unrelated_CustomPlanet";
Wait(224,false);
Verify(!main.Filter && OcclusionManager.MaxShadowedLights==1 && !VisibilityGrid.Sampling &&
    client.Config.Status.Contains("effects off") && !((bool)Field("inMap")), "Performance overrides explicitly saved color");
var oldFilter=main.Filter;
WorldManager.IsGamePaused=true;
Time.unscaledDeltaTime=1f/120;
Wait(2000,false);
Verify(OcclusionManager.MaxShadowedLights==1,"paused game holds shadow budget");
WorldManager.IsGamePaused=false;
Choose(Field("preset"),"Balanced");
CameraController.CurrentCamera=new Camera();
Choose(color,"Vivid");
Wait(4,false);
Verify(!oldFilter && Graphics.mode==3 && ComputeDevice.Calls==3 &&
    OcclusionManager.MaxShadowedLights==8, "camera swap, cached tables and restoration");
Graphics.Fail=true;
Wait(3,false);
Verify(Graphics.mode==0 && !CameraController.CurrentCamera.Filter && client.Config.Status.Contains("Color unavailable"),
    "failed color pass safely blits the source and detaches");
Graphics.Fail=false;
Choose(color,"Automatic");
Choose(Field("preset"),"Custom");
Application.targetFrameRate=-1;
GameManager.GameState=GameState.None;
Wait(2,false);
Verify(!CameraController.CurrentCamera.Filter && OcclusionManager.MaxShadowedLights==8, "unload without bridge");
FrameTimingManager.Available=true;
FrameTimingManager.Cpu=21;
FrameTimingManager.Gpu=5;
GameManager.GameState=GameState.Running;
Choose(Field("preset"),"Balanced");
Time.unscaledDeltaTime=1f/46;
Wait(224,true);
Verify(client.Config.Status.Contains("120 FPS target") && client.Config.Status.Contains("CPU likely") &&
    BatchDetail.Level==1 && MachineDetail.Level==1 && StructureDetail.Level==0 && SunDetail.Level==0 &&
    TideGpu.Level(1)==1, "CPU limited and balanced map effects");
client.Config.Features["Adaptive map effects"].Value=false;
Frame();
Verify(TideGpu.Level(1)==2, "disable reduced map effects");
client.Config.Features["Adaptive map effects"].Value=true;
FrameTimingManager.Cpu=5; FrameTimingManager.Gpu=21;
Wait(145,true);
Verify(client.Config.Status.Contains("GPU likely") && !VisibilityGrid.Sampling && SunDetail.Level==1 &&
    StructureDetail.Level==1, "GPU likely reduces shadow maps and suspends visibility work");
Choose(Field("preset"),"Performance");
Wait(190,true);
Verify(SunDetail.Level==2 && MachineDetail.Level==2 && BatchDetail.Level==2 && StructureDetail.Level==2,
    "all aggressive under sustained GPU load");
Verify(TideGpu.Level(9)==0 && Owner()==null && !VisibilityGrid.Sampling && !CameraController.CurrentCamera.Filter &&
    TideGpu.Data(9,30,4,4,20,Array.Empty<Vector4>())==null &&
    TideGpu.Texture(5,20,4,4,20,true,false,false,Array.Empty<Vector4>())==null,
    "Performance requests no GPU or particle work, even under load");
client.Config.Features["Machine animations"].Value=false;
client.Config.Features["Repeated structures"].Value=false;
Wait(3,true);
Verify(MachineDetail.Level+BatchDetail.Level==0 && SunDetail.Level==2, "per-feature opt out");
Choose(Field("preset"),"Ultra");
Wait(3,true);
Verify(SunDetail.Level+StructureDetail.Level==0 && TideGpu.Level(1)==3,"Ultra restores detail");
client.Config.Features["Machine animations"].Value=true;
client.Config.Features["Repeated structures"].Value=true;
Choose(Field("preset"),"Custom");
FrameTimingManager.Available=false;
Time.unscaledDeltaTime=1f/120;
GameManager.GameState=GameState.None;
TideGpu.End();
Wait(2,false);
Console.WriteLine("PASS 120 FPS migration, CPU/GPU profiles, map refresh budget and manual overrides");
// Feed the plugin a steady 10 FPS regression at an otherwise unchanged base.
void Live(int fps, KeyCode keyDown = KeyCode.None)
{
    Input.Press=keyDown;
    Time.frameCount++;
    Time.unscaledDeltaTime=1f/fps;
    Time.unscaledTime+=Time.unscaledDeltaTime;
    client.InvokeUnity("Update");
}
var view = (WorldView)worldView;
// Replay the beach-to-base approach. Unity reported VSync at 59.94 Hz and
// a game limit of 120 even while the client sustained over 100 FPS.
void Play(int count, int fps) { for(int i=0;i<count;i++) Live(fps); }
Choose(Field("preset"),"Performance");
WorldManager.CurrentWorldId="MillerTide";
GameManager.GameState=GameState.Running;
QualitySettings.vSyncCount=1;
Application.targetFrameRate=120;
CameraController.CurrentCamera=new Camera();
Play(310,62);
Verify(view.EffectiveTarget==60 && !view.Loaded, "rounding and jitter cannot defeat VSync");
Play(120,106);
ConsoleWindow.IsOpen=true;
Play(400,150);
ConsoleWindow.IsOpen=false;
Play(120,106);
Verify(view.EffectiveTarget==60, "ignore menu frames and don't join unrelated bursts");
Play(140,104);
Verify(view.EffectiveTarget==120 && view.Report.Contains("exceeded reported 60 FPS"),
    "two playable windows disprove the lower VSync estimate");
Play(95,90); Play(84,80); Play(220,69);
Verify(view.EffectiveTarget==120 && view.Loaded && BatchDetail.Level==2 && MachineDetail.Level==2 &&
    !VisibilityGrid.Sampling && OcclusionManager.MaxShadowedLights==1,
    "activate Performance adjustments during approach without GPU passes");
Live(58,KeyCode.F8);
Play(260,52);
Verify(view.EffectiveTarget==120 && OcclusionManager.MaxShadowedLights==8 && BatchDetail.Level==0,
    "slower standard comparison keeps the calibrated target");
Live(58,KeyCode.F8);
Play(160,57);
Verify(view.EffectiveTarget==120 && view.Loaded, "slow base does not reinstate a disproved cap");
client.Config.Target.Value=85;
Play(100,80);
Verify(view.EffectiveTarget==85, "honor lower custom target");
client.Config.Target.Value=120;
Application.targetFrameRate=90;
Play(90,60);
Verify(view.EffectiveTarget==60, "changed limiter rechecks VSync");
Play(280,90);
Verify(view.EffectiveTarget==90, "respect higher real game limit after disproving VSync");
QualitySettings.vSyncCount=0;
Application.targetFrameRate=60;
Play(190,60);
Verify(view.EffectiveTarget==60, "genuine game cap respected");
Play(255,105);
Verify(view.EffectiveTarget==120 && Application.targetFrameRate==60 && QualitySettings.vSyncCount==0,
    "ineffective frame limit detected without touching settings");
GameManager.GameState=GameState.None;
Live(60);
GameManager.GameState=GameState.Running;
Play(65,60);
Verify(view.EffectiveTarget==60,"new session reassesses nominal cap");
Application.targetFrameRate=-1;
GameManager.GameState=GameState.None;
Live(60);
Console.WriteLine("PASS 106 -> 90 -> 80 -> 69 FPS, stale VSync, real caps, custom target, F8, menus, session reset");
var isolated = new[]{"Machine animations","Adaptive shadows","Small part shadows","Adaptive sun shadows","GPU visibility"};
foreach (var feature in isolated) client.Config.Features[feature].Value=false;
client.Config.Features["Automatic benchmarking"].Value=true;
Choose(Field("preset"),"Performance");
WorldManager.CurrentWorldId="Private_Test_Name";
GameManager.GameState=GameState.Running;
var testCamera=CameraController.CurrentCamera=new Camera();
for(int i=0;i<260;i++)
{
    testCamera.position=new Vector3(i*.5f,0,0);
    Live(50);
    Verify(!view.Testing, "moving camera prevents testing");
}
Verify(BatchDetail.Level==2,"batch enabled at low FPS");
void ReachOffWindow()
{
    for(int i=0;i<400 && !(view.Testing && BatchDetail.Level==0);i++) Live(50);
    Verify(view.Testing && BatchDetail.Level==0,"trial actually switches the batch optimizer off");
    Verify(((PerformanceReport)Field("measurements")).Summary.Contains("Warming up"),"omit trial from manual sample");
}
ReachOffWindow();
testCamera.position+=Vector3.up;
Live(60);
Verify(!view.Testing && BatchDetail.Level==2, "movement cancels test and restores optimizer");
ReachOffWindow();
ConsoleWindow.IsOpen=true;
Live(60,KeyCode.F10);
ConsoleWindow.IsOpen=false;
Verify(!view.Testing && BatchDetail.Level==2 && !Directory.Exists(BepInEx.Paths.ConfigPath), "console cancels trial and blocks export");
ReachOffWindow();
Choose(Field("preset"),"Ultra");
Live(60);
Verify(!view.Testing && BatchDetail.Level==0, "profile switch cancels trial");
Choose(Field("preset"),"Performance");
for(int i=0;i<1200;i++) Live(BatchDetail.Level>0?50:60);
Verify(BatchDetail.Level==0 && !view.Testing && view.Report.Contains("slower, switched off"),"retire repeatable slowdown");
Live(60,KeyCode.F8);
for(int i=0;i<600;i++) Live(60);
Live(60,KeyCode.F10);
var report=File.ReadAllText(Directory.GetFiles(Path.Combine(BepInEx.Paths.ConfigPath,"ComputeShaders-Reports")).Single());
Verify(report.Contains("slower, switched off") && report.Contains("p99") && report.Contains("120 FPS") &&
    report.Contains("Profile minus standard   0.0 FPS") && !report.Contains("Private_Test_Name") &&
    !report.Contains(BepInEx.Paths.ConfigPath), "F10 contains settled comparison and trial diagnostics without map name or path");
Live(60,KeyCode.F8);
for(int i=0;i<230;i++) Live(60);
Verify(!view.Testing && BatchDetail.Level==0 && view.Report.Contains("slower, switched off"), "retain verdict after F8");
GameManager.GameState=GameState.None;
Live(60);
Verify(!view.Report.Contains("switched off"),"clear history on leaving");
GameManager.GameState=GameState.Running;
for(int i=0;i<135;i++) Live(50);
Verify(BatchDetail.Level==2 && !view.Report.Contains("switched off"),"new world can retest");
GameManager.GameState=GameState.None;
Live(120);
foreach (var feature in isolated) client.Config.Features[feature].Value=true;
client.Config.Features["Automatic benchmarking"].Value=false;
Choose(Field("preset"),"Custom");
Wait(2,false);
Console.WriteLine("PASS integrated 10 FPS regression, movement, console, profile interruption, F8 exclusion, F10, rejoin");
Console.WriteLine("PASS stock and custom maps without bridge, camera switch, 46 FPS, VSync, frame cap, GPU color, fallback and restore");
WorldManager.CurrentWorldId="MillerTideSphereAtlas";
GameManager.GameState=GameState.Paused;
Wait(38,false);
Verify((int)Field("attempts")==3 && client.Config.Status.Contains("No local map plugin"),"retry cap and absent plugin report");
original=Owner();
Wait(40,false);
Verify(ReferenceEquals(original,Owner()),"no repeated publication");
Frame();
Verify(TideGpu.Level(1)==2 && !client.Config.Status.Contains("No local"),"late connection");
Frame(KeyCode.F8);
Wait(35);
Verify(Owner()==null && client.Config.Status.Contains("Off"),"do not undo standard mode");
Frame(KeyCode.F8);
Wait(1);
// New map session check
Verify(TideGpu.Connected && !TideGpu.ReceivedOutput, "linked vs delivered");
EffectRuntime.Throw=true;
original=Owner();
Verify(TideGpu.Data(9,30,4,4,4,Array.Empty<Vector4>())==null && !TideGpu.Connected,"second graphics fault");
EffectRuntime.Throw=false;
TideGpu.LeaveWorld();
Frame();
Verify(ReferenceEquals(Owner(),original) && TideGpu.Connected && !TideGpu.ReceivedOutput &&
    TideGpu.Data(9,30,4,4,4,Array.Empty<Vector4>())?.Length==16 && TideGpu.ReceivedOutput,"clean rejoin on the same provider");
Frame();
Verify(TideGpu.Connected && !TideGpu.ReceivedOutput,"no stale activity");
// End new map session check
const string compare = "Compare graphics", monitor = "Toggle monitor";
bool Draw(string row, string click = null, KeyCode keyDown = KeyCode.None)
{
    ++Time.frameCount;
    Input.Press = keyDown;
    ImGuiNET.ImGui.Click = click;
    return client.Config.Hotkeys[row]();
}
bool Monitoring() => ((BepInEx.Configuration.ConfigEntry<bool>)Field("metrics")).Value;
var wasMonitoring = Monitoring();
Cursor.visible = true;
Verify(!Draw(compare, "F8") && !Draw(compare, keyDown:KeyCode.Escape) &&
       !Draw(compare, keyDown:KeyCode.L) && client.Config.Saved.Count == 0, "escape cancels capture");
Draw(compare, "F8");
Wait(2);
Verify(!Draw(compare, keyDown:KeyCode.L), "closing the panel cancels capture");
Draw(compare, "F8");
Verify(!Draw(compare, keyDown:KeyCode.LeftAlt) && !Draw(compare, keyDown:KeyCode.Mouse0) &&
       Draw(compare, keyDown:KeyCode.F9), "keyboard capture with reserved Alt and ignored mouse");
Verify(client.Config.Saved[compare] == KeyCode.F9 && client.Config.Saved[monitor] == KeyCode.F8, "duplicate keys swap");
var reloaded = new SphereComputePlugin();
foreach (var pair in client.Config.Saved) reloaded.Config.Saved.Add(pair.Key,pair.Value);
reloaded.InvokeUnity("Awake");
Verify((KeyCode)typeof(SphereComputePlugin).GetField("compareKey",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(reloaded)==KeyCode.F9 &&
       (KeyCode)typeof(SphereComputePlugin).GetField("monitorKey",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(reloaded)==KeyCode.F8,
       "swapped keys survive reload");
Verify(Draw(compare, "Default") && client.Config.Saved[monitor] == KeyCode.F9, "reset and reverse swap");
Draw(compare,"F8");
Verify(Draw(compare,keyDown:KeyCode.L), "new compare key");
Draw(monitor,"F9");
Verify(Draw(monitor,keyDown:KeyCode.M), "new monitor key");
const string exportKey="Save performance report";
Draw(exportKey,"F10");
Verify(Draw(exportKey,keyDown:KeyCode.K) && client.Config.Saved[exportKey]==KeyCode.K,"new export key");
Frame(KeyCode.L);
Cursor.visible=false;
Frame(KeyCode.F8); Frame(KeyCode.F9);
var reportFolder=Path.Combine(BepInEx.Paths.ConfigPath,"ComputeShaders-Reports");
Frame(KeyCode.F10);
Verify(Directory.GetFiles(reportFolder).Length==1,"old report key inactive");
Frame(KeyCode.K);
Verify(Directory.GetFiles(reportFolder).Length==2,"remapped report saved");
ConsoleWindow.IsOpen=true; Frame(KeyCode.L); ConsoleWindow.IsOpen=false;
InputWindowBase.IsInputWindow=true; Frame(KeyCode.M); InputWindowBase.IsInputWindow=false;
KeyManager.InputState=KeyInputState.Chat; Frame(KeyCode.M); KeyManager.InputState=KeyInputState.Game;
Application.isFocused=false; Frame(KeyCode.L); Application.isFocused=true;
Stationpedia.IsOpenAndLocked=true; Frame(KeyCode.M); Stationpedia.IsOpenAndLocked=false;
Verify(TideGpu.Level(1)==2 && Monitoring()==wasMonitoring, "old keys, settings, console, text, chat and focus guard");
Frame(KeyCode.M);
Verify(Monitoring()!=wasMonitoring && TideGpu.Level(1)==2, "remapped monitor");
Frame(KeyCode.L);
Verify(Owner()==null, "remapped comparison");
var shortcutSetting = (BepInEx.Configuration.ConfigEntry<bool>)Field("shortcuts");
shortcutSetting.Value=false; Frame(KeyCode.M);
Verify(Monitoring()!=wasMonitoring && TideGpu.Level(1)==2, "disabling shortcuts restores configured graphics");
Console.WriteLine("PASS press-to-bind, reserved keys, cancel, duplicate swap, persistence, reset, typing and remapped shortcuts");
client.InvokeUnity("OnDisable");Frame();Verify(TideGpu.Level(11)==0,"unload");
SystemInfo.supportsComputeShaders=false;
GameManager.GameState=GameState.Running;
WorldManager.CurrentWorldId="Luna";
Time.unscaledDeltaTime=1f/46;
Choose(Field("preset"),"Performance");
client.InvokeUnity("OnEnable");
Wait(225);
Verify(Owner()==null && TideGpu.Level(1)==0 && MachineDetail.Level==2 && SunDetail.Level==0 &&
    OcclusionManager.MaxShadowedLights==1 && MachineDetail.HiddenDetail==null && !VisibilityGrid.Sampling &&
    !CameraController.CurrentCamera.Filter && client.Config.Status.Contains("Client optimizations only"),
    "hardware without compute uses safe optimizations without publishing any GPU callbacks");
Choose(Field("preset"),"Balanced");
Wait(225);
Verify(Owner()==null && MachineDetail.Level==1 && !VisibilityGrid.Sampling &&
    client.Config.Status.Contains("GPU effects unavailable"),"Balanced without compute hardware");
client.InvokeUnity("OnDisable");
Verify(OcclusionManager.MaxShadowedLights==8 && MachineDetail.Level+SunDetail.Level==0,
    "non-compute client releases changes");
SystemInfo.supportsComputeShaders=true;
Console.WriteLine("PASS client optimization fallback without compute support");
client.InvokeUnity("OnDestroy");
Console.WriteLine("PASS profiles, monitor, F8, guest recovery, lost slot, provider ownership, retry cap, other maps and late joins");
internal static class WorldManager { internal static string CurrentWorldId; internal static bool IsGamePaused; }
namespace Assets.Scripts.GridSystem { internal enum GameState { None, Running, Paused } }
namespace ComputeShaders {
    internal sealed class EffectRuntime : IDisposable {
        public static int Stops;
        public static bool Throw;
        internal static float Frequency;
        public object Request(int e,int q,int p,int w,int h,float rate,int flags,Vector4[] data)
        {
            Frequency=rate;
            return Throw ? throw new Exception("client join") : new uint[w*h];
        }
        internal static int Count=1;
        internal static bool Failure;
        public string Summary(float f,float t,string[] n,out int count,out bool fallback)
        {
            count=Count;
            fallback=Failure;
            return Failure ? "Standard graphics" : "rendered";
        }
        public void ResetMetrics(){}
        public void Dispose()=>Stops++;
    }
}
namespace UnityEngine {
    internal record struct Vector4(float x,float y,float z,float w);
    internal enum KeyCode {None,F8,F9,F10,Q,E,K,C,L,M,Escape,LeftAlt,RightAlt,Mouse0}
    internal static class Input {
        internal static KeyCode Press;
        internal static bool anyKeyDown => Press != KeyCode.None;
        public static bool GetKeyDown(KeyCode k)=>k==Press;
    }
    internal enum EventType {Repaint}
    internal class Event { public static Event current=new(); public EventType type=>EventType.Repaint; }
    internal class GUIContent { public string text; }
    internal record struct Rect(float x,float y,float w,float h);
    internal static class Screen {
        public static int width=>1920;
        public static int height=>1080;
        internal static Resolution currentResolution=>new();
        internal class Resolution { public Rate refreshRateRatio=>new(); }
        internal class Rate { public double value=>59.94; }
    }
    internal class GUI {
        public static GUI skin=new(); public GUI box=>this; public static string Message="";
        public float CalcHeight(GUIContent c,float w)=>50;
        public static void Box(Rect r,GUIContent c)=>Message=c.text;
    }
}
