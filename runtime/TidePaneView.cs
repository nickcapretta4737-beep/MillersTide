using UnityEngine;

namespace MillersTide;

// Fog and water project outward through the same two-metre openings. Only
// the geometry depends on the view. Keep all door and room checks live.
internal sealed class TidePaneView
{
    private readonly Plane[] frustum = new Plane[6];
    private readonly Plane[] previous = new Plane[6];
    private readonly Vector3[] reach = new Vector3[6];
    private Vector3 lastEye;

    internal bool Changed(Camera camera, Vector3 eye, bool refreshed)
    {
        GeometryUtility.CalculateFrustumPlanes(camera, frustum);
        bool changed = refreshed || !eye.Equals(lastEye);
        for (int i = 0; !changed && i < frustum.Length; i++)
            changed = frustum[i].distance != previous[i].distance ||
                !frustum[i].normal.Equals(previous[i].normal);
        if (!changed) return false;

        lastEye = eye;
        for (int i = 0; i < frustum.Length; i++)
        {
            previous[i] = frustum[i];
            Vector3 n = frustum[i].normal;
            float x = Mathf.Abs(n.x), y = Mathf.Abs(n.y), z = Mathf.Abs(n.z);
            // Use the actual pane axes on the four side planes, with a
            // centimetre of slack. Keep the full box at near and far.
            reach[i] = i < 4
                ? new Vector3(y + z + .01f, x + z + .01f, x + y + .01f)
                : Vector3.one * (x + y + z + .01f);
        }
        return true;
    }

    internal bool Outside(Vector3 center, Vector3 normal)
    {
        for (int i = 0; i < frustum.Length; i++)
        {
            Vector3 r = reach[i];
            float radius = normal.y != 0f ? r.y : normal.x == 0f ? r.z : normal.z == 0f ? r.x :
                r.x + r.z; // Conservative if a mod supplies a diagonal face.
            if (frustum[i].GetDistanceToPoint(center) < -radius) return true;
        }
        return false;
    }
}
