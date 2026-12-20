using UnityEngine;

namespace ComputeShaders
{
    internal sealed class OrbitalLighting : IDisposable
    {
        internal static int Open, Polls;
        internal static bool Ready, Lost;
        internal static Vector3 Sun;
        public OrbitalLighting() => Open++;
        public bool Failed => Lost;
        public string Failure => "device lost";
        public bool TryShade(Color32[] pixels, int w, int h, Vector3 sun, Vector3 view, float eclipse)
        {
            if (w != 512 || h != 256 || pixels.Length != w * h) throw new Exception("Wrong map");
            Polls++;
            Sun = sun;
            return Ready && !Lost;
        }
        public void Dispose() => Open--;
    }
}
