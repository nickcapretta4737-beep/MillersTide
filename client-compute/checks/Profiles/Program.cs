using ComputeShaders;
using MillersTide;
using UnityEngine;
using System.Reflection;

var client = new SphereComputePlugin();
void Verify(bool test, string why) { if (!test) throw new Exception(why); }
void Frame(KeyCode k = KeyCode.None) {
    Input.Press=k; Time.frameCount++; Time.unscaledTime += .625f;
    client.InvokeUnity("Update");
    TideGpu.Begin();
    client.InvokeUnity("OnGUI");
}
object Field(string name) => typeof(SphereComputePlugin).GetField(name,BindingFlags.NonPublic | BindingFlags.Instance).GetValue(client);
void Choose(object config, string name) {
    var p=config.GetType().GetProperty("Value",BindingFlags.NonPublic|BindingFlags.Instance);
    p.SetValue(config,Enum.Parse(p.PropertyType,name));
}
client.InvokeUnity("Awake");
Frame();
Verify(TideGpu.Level(1)==0,"Disabled load");
client.InvokeUnity("OnEnable");
Frame();
Verify(Enumerable.Range(1,11).All(i=>TideGpu.Level(i)==2),"Balanced defaults");
Choose(Field("preset"),"Ultra"); Frame(); Verify(TideGpu.Level(11)==3,"Ultra");
Choose(Field("preset"),"Performance"); Frame(); Verify(TideGpu.Level(7)==1,"Performance");
Choose(Field("preset"),"Custom");
Choose(((Array)Field("settings")).GetValue(5),"Off"); Frame();
Verify(TideGpu.Level(5)==0 && TideGpu.Level(6)==2,"Custom");
Verify(TideGpu.Data(5,20,4,4,4,Array.Empty<Vector4>())==null,"disabled pass");
Verify(TideGpu.Data(9,30,4,4,4,Array.Empty<Vector4>())?.Length==16,"client dispatch");
Verify(!MillerLighting.SphereLightingLink.Find().Item1(default,default,0,0) && OrbitalLighting.Open==0,"duplicate legacy worker");
Frame(KeyCode.F9);Frame();Verify(GUI.Message.Contains("FPS") && GUI.Message.Contains("rendered"),"monitor");
Frame(KeyCode.F8);
Verify(TideGpu.Level(1)==0 && EffectRuntime.Stops==1 && MillerLighting.SphereLightingLink.Find()==null,"stock mode and cleanup");
Frame(KeyCode.F8);Frame();
Verify(TideGpu.Level(1)==2 && TideGpu.Level(5)==0,"restore Custom");
client.Config.Enabled.Value=false;Frame();Verify(TideGpu.Level(9)==0,"master off");
client.Config.Enabled.Value=true;Frame();Verify(TideGpu.Level(9)==2,"master on");
client.InvokeUnity("OnDisable");Frame();Verify(TideGpu.Level(11)==0,"unload");
client.InvokeUnity("OnDestroy");
Console.WriteLine("PASS live profile, individual control, monitor, A/B, master switch and no duplicate renderer");
namespace ComputeShaders {
    internal sealed class EffectRuntime : IDisposable {
        public static int Stops;
        public object Request(int e,int q,int p,int w,int h,float rate,int flags,Vector4[] data)=>new uint[w*h];
        public string Summary(float f,float t,string[] n)=>"rendered";
        public void ResetMetrics(){}
        public void Dispose()=>Stops++;
    }
}
namespace UnityEngine {
    internal record struct Vector4(float x,float y,float z,float w);
    internal enum KeyCode {None,F8,F9}
    internal static class Input {internal static KeyCode Press;public static bool GetKeyDown(KeyCode k)=>k==Press;}
    internal enum EventType {Repaint}
    internal class Event { public static Event current=new(); public EventType type=>EventType.Repaint; }
    internal class GUIContent { public string text; }
    internal record struct Rect(float x,float y,float w,float h);
    internal static class Screen { public static int width=>1920; }
    internal class GUI {
        public static GUI skin=new(); public GUI box=>this; public static string Message="";
        public float CalcHeight(GUIContent c,float w)=>50;
        public static void Box(Rect r,GUIContent c)=>Message=c.text;
    }
}
