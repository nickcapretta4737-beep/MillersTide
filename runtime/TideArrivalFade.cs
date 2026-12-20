using System;
using UnityEngine;

namespace MillersTide;

// The route can finish before the host assigns and replicates the berth.
// Cover that handoff once, without interrupting any intermediate leg.
internal sealed class TideArrivalFade
{
    private enum Phase { Idle, Approach, Handoff, Reveal }
    private Phase phase;
    private float last, age, rate, fade;
    private bool advanced, ready;
    private GUIStyle caption;

    internal float Alpha => fade * fade * (3f - 2f * fade);

    internal void Reset()
    {
        phase = Phase.Idle;
        last = age = rate = fade = 0f;
        advanced = ready = false;
    }

    internal void Tick(bool flying, bool finalLeg, float progress, bool arrived, float dt)
    {
        // The caller supplies zero when paused. Never hold a mask over
        // the menu or carry it into a different route.
        if (!(dt > 0f && dt < 1f) || flying && (!finalLeg || !float.IsFinite(progress)))
        {
            Reset();
            return;
        }
        if (phase == Phase.Handoff)
        {
            age += dt;
            ready |= arrived;
            // The host retries parking every half second. A delayed or
            // unavailable berth must never leave a player in the dark.
            if (ready && age >= .055f || age >= .72f) phase = Phase.Reveal;
            return;
        }
        if (phase == Phase.Reveal)
        {
            fade -= dt / .22f;
            if (fade <= 0f) Reset();
            return;
        }
        if (!flying || arrived)
        {
            if (advanced && (arrived || last >= .8f && age <= .3f))
            {
                phase = Phase.Handoff;
                ready = arrived;
                age = 0f;
                fade = 1f;
            }
            else Reset();
            return;
        }

        progress = Math.Clamp(progress, 0f, 1f);
        if (phase == Phase.Idle || progress < last)
        {
            Reset();
            phase = Phase.Approach;
            last = progress;
            return;
        }
        // Estimate time remaining from observed movement. A fixed fraction
        // of the leg would obscure several seconds of a slow approach.
        age += dt;
        if (age > .24f) rate = 0f;
        if (progress > last)
        {
            advanced = true;
            if (age <= .24f)
            {
                float sample = (progress - last) / age;
                rate = rate > 0f ? rate + (sample - rate) * Math.Min(1f, age * 9f) : sample;
            }
            last = progress;
            age = 0f;
        }
        float target = 0f;
        if (rate > 0f && progress >= .75f)
        {
            float remaining = (1f - progress) / rate - Math.Min(age, .15f);
            // Only a confirmed handoff may go fully black. A stopped
            // engine fades back to the live view even at 99.99 percent.
            target = Math.Clamp((.25f - remaining) / .24f, 0f, .83f);
        }
        fade += Math.Clamp(target - fade, -dt / .16f, dt / .16f);
    }

    internal bool Draw()
    {
        float alpha = Alpha;
        if (alpha <= .001f || Event.current.type != EventType.Repaint) return false;
        Color saved = GUI.color;
        try
        {
            GUI.color = new Color(0f, 0f, 0f, alpha);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            caption ??= new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter, fontSize = 18,
                normal = { textColor = Color.white }
            };
            GUI.color = new Color(.88f, .93f, 1f, alpha * alpha);
            GUI.Label(new Rect(0f, Screen.height * .5f - 20f, Screen.width, 40f), "Final approach", caption);
        }
        finally { GUI.color = saved; }
        return true;
    }
}
