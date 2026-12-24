using Assets.Scripts.Serialization;
using UnityEngine;

namespace ComputeShaders;

// Only the live Unity quality settings change. Stationeers retains control
// of the sun-dependent shadow distance, cascade splits and saved preferences.
internal sealed class SunDetail
{
    private Camera view;
    private string preset, savedResolution;
    private int quality, originalCascades, appliedCascades;
    private int? savedCascades;
    private ShadowResolution originalResolution, appliedResolution;
    private bool manualCascades, manualResolution;

    private bool SamePreset => !ReferenceEquals(view, null) && quality == QualitySettings.GetQualityLevel() &&
        preset == ShadowQualitySetting.Current.GetName;

    // The player can select exactly the value currently imposed by a cap.
    // Check both the runtime value and the menu setting before restoring it.
    private bool ControlCascades => !manualCascades && QualitySettings.shadowCascades == appliedCascades &&
        Settings.CurrentData?.ShadowCascades == savedCascades;
    private bool ControlResolution => !manualResolution && QualitySettings.shadowResolution == appliedResolution &&
        Settings.CurrentData?.ShadowResolution == savedResolution;
    private bool CascadesChanged => originalCascades != appliedCascades && ControlCascades;
    private bool ResolutionChanged => originalResolution != appliedResolution && ControlResolution;

    internal bool Active => SamePreset && (CascadesChanged || ResolutionChanged);
    internal string Status
    {
        get
        {
            if (!Active) return "Native shadow maps";
            string cascades = CascadesChanged ? "Sun cascades 4 → 2" : "";
            if (!ResolutionChanged) return cascades;
            return (cascades.Length > 0 ? cascades + " • " : "") + $"Shadow maps {originalResolution} → {appliedResolution}";
        }
    }

    internal void Tick(Camera camera, int level)
    {
        if (level is not (1 or 2) || !camera || !camera.isActiveAndEnabled ||
            QualitySettings.shadows == ShadowQuality.Disable)
        {
            Reset();
            return;
        }
        if (!ReferenceEquals(view, camera) || !SamePreset)
        {
            Reset();
            view = camera;
            quality = QualitySettings.GetQualityLevel();
            preset = ShadowQualitySetting.Current.GetName;
            savedCascades = Settings.CurrentData?.ShadowCascades;
            savedResolution = Settings.CurrentData?.ShadowResolution;
            originalCascades = appliedCascades = QualitySettings.shadowCascades;
            originalResolution = appliedResolution = QualitySettings.shadowResolution;
        }

        // Yield an independently edited control for the rest of this load
        // interval. Repeated ticks at the same level do not rebuild the maps.
        if (!ControlCascades) manualCascades = true;
        else if (appliedCascades == 4)
            QualitySettings.shadowCascades = appliedCascades = 2;

        if (!ControlResolution) manualResolution = true;
        else
        {
            var cap = level == 1 ? ShadowResolution.High : ShadowResolution.Medium;
            var desired = originalResolution > cap ? cap : originalResolution;
            if (appliedResolution != desired)
                QualitySettings.shadowResolution = appliedResolution = desired;
        }
    }

    internal void Reset()
    {
        if (SamePreset)
        {
            if (CascadesChanged) QualitySettings.shadowCascades = originalCascades;
            if (ResolutionChanged) QualitySettings.shadowResolution = originalResolution;
        }
        view = null;
        preset = savedResolution = null;
        manualCascades = manualResolution = false;
    }
}
