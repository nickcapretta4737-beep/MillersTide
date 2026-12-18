using System.Collections.Generic;
using UnityEngine;

namespace MillersTide;

// Match adjacent ticks by the fixed outlet, independently of network order.
// A missing outlet disappears immediately, without a particle tail.
internal sealed class TideWaterfallTracking
{
    private TideSpillStream[] current = new TideSpillStream[TideWaterfallGeometry.MaxFalls];
    private TideSpillStream[] scratch = new TideSpillStream[TideWaterfallGeometry.MaxFalls];
    private int lastFrame;
    internal int Count { get; private set; }
    internal TideSpillStream this[int index] => current[index];

    internal void Clear() => Count = 0;

    internal void Update(IReadOnlyList<TideSpillStream> streams, int frame, float dt, int count = int.MaxValue)
    {
        if (frame != lastFrame + 1 || !(dt > 0f && dt < .25f)) Clear();
        lastFrame = frame;
        // Same response as TideLiquidSurface so the lip follows the donor.
        float retention = Count == 0 ? 0f : Mathf.Exp(-14f * dt);
        int consumed = 0, next = 0;
        for (int i = 0; i < streams.Count && i < count && next < scratch.Length; i++)
        {
            var s = streams[i];
            if (!TideWaterfallGeometry.Valid(s)) continue;
            int match = -1;
            float minimum = 2f;
            for (int j = 0; j < Count; j++)
            {
                if ((consumed & (1 << j)) != 0) continue;
                ref readonly var old = ref current[j];
                float difference = Mathf.Abs(old.Lip.y - s.Lip.y);
                if (difference >= minimum || old.Lip.x != s.Lip.x || old.Lip.z != s.Lip.z ||
                    (old.Direction - s.Direction).sqrMagnitude > .0001f) continue;
                match = j;
                minimum = difference;
            }
            if (match >= 0)
            {
                consumed |= 1 << match;
                ref readonly var old = ref current[match];
                Vector3 lip = s.Lip;
                lip.y = Mathf.Lerp(lip.y, old.Lip.y, retention);
                // Recompute drop from the measured contact plane, so a
                // receding source cannot leave foam floating over a pool.
                float drop = lip.y - (s.Lip.y - s.Distance);
                if (drop > .025f)
                    s = new TideSpillStream(lip, s.Direction, Mathf.Lerp(s.Depth, old.Depth, retention), drop, s.Reach,
                        Mathf.Lerp(s.Width, old.Width, retention), Mathf.Lerp(s.Strength, old.Strength, retention), s.Landed);
            }
            scratch[next++] = s;
        }
        Count = next;
        (current, scratch) = (scratch, current);
    }
}
