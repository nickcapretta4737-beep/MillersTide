using Assets.Scripts.Objects.Pipes;
using UnityEngine;

namespace MillersTide;

// Attached only to the completed laser's renderer. Unity remaps both
// serialized references when it clones the prefab for each placement.
internal sealed class TideLunarDefenseIndicator : MonoBehaviour
{
    [SerializeField] private Device laser;
    [SerializeField] private Renderer panel;
    [SerializeField] private int slot;
    private static MaterialPropertyBlock green;
    private bool lit;

    internal void Bind(Device owner, Renderer screen, int index)
    {
        laser = owner;
        panel = screen;
        slot = index;
    }

    internal static bool IsReady(Device owner) => owner && !owner.IsCursor && !owner.IsBeingDestroyed &&
        owner.IsStructureCompleted && !owner.IsBroken && owner.OnOff && owner.Powered;

    private void OnWillRenderObject()
    {
        bool ready = IsReady(laser);
        if (lit == ready || !panel) return;
        if (ready && green == null)
        {
            green = new MaterialPropertyBlock();
            var color = new Color(.10f, 1.25f, .46f, 1f);
            green.SetColor("_Color", color);
            green.SetColor("_EmissionColor", color);
        }
        // The block is copied to this renderer's label only. The kit,
        // original ceramic material, and other laser instances stay untouched.
        panel.SetPropertyBlock(ready ? green : null, slot);
        lit = ready;
    }
}
