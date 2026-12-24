using Assets.Scripts.Serialization;
using Assets.Scripts.Sound;
using MillersTide;
using UnityEngine;
using UnityEngine.Audio;

static void Require(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static void Near(float actual, float expected, string message) =>
    Require(MathF.Abs(actual - expected) < 0.0001f, $"{message}. Expected {expected}, got {actual}.");

static void CheckListener()
{
    TideSound.Reset();
    foreach (float pressure in new[] { -1f, 0f, 0.999f, float.NaN, float.PositiveInfinity })
    {
        TideSound.Update(pressure, 0f, 0f, 0.05f);
        Require(TideSound.Vacuum && TideSound.Gain == 0f, $"Dry atmosphere at {pressure} kPa must be silent.");
    }

    foreach (float pressure in new[] { 1f, 2f, 3f, 101f })
    {
        TideSound.Update(pressure, 0f, 0f, 0.05f);
        Require(!TideSound.Vacuum, $"Air at {pressure} kPa should transmit sound.");
        Near(TideSound.Gain, Math.Min(1f, pressure / 3f), $"Air gain at {pressure} kPa");
    }

    TideSound.Reset();
    TideSound.Update(0f, 0.02f, 4f, 0.05f);
    Require(TideSound.Vacuum, "A grazing waterline should not transmit sound in vacuum.");
    TideSound.Update(0f, 0.1f, 0f, 0.01f);
    Require(!TideSound.Vacuum && TideSound.Immersion is > 0f and < 1f, "Immersion must fade in.");
    for (int i = 0; i < 40; i++) TideSound.Update(0f, 0.1f, 0f, 0.05f);
    float shallowGain = TideSound.Gain, shallowCutoff = TideSound.Cutoff;
    Require(shallowGain is > 0f and < 1f && shallowCutoff is > 0f and < 2000f, "Shallow immersion");
    for (int i = 0; i < 40; i++) TideSound.Update(0f, 8f, 0f, 0.05f);
    float deepGain = TideSound.Gain, deepCutoff = TideSound.Cutoff;
    Require(deepGain < shallowGain && deepCutoff < shallowCutoff, "Depth should further muffle sound.");
    for (int i = 0; i < 40; i++) TideSound.Update(0f, 8f, 8f, 0.05f);
    Require(TideSound.Surge > 0.99f && TideSound.Gain > 0f && TideSound.Gain < deepGain &&
        TideSound.Cutoff > 0f && TideSound.Cutoff < deepCutoff, "A wave should muffle more than still water.");

    TideSound.Update(0f, 0f, 0f, 0.01f);
    Require(TideSound.Vacuum && TideSound.Gain == 0f && TideSound.Immersion == 0f && TideSound.Surge == 0f,
        "A direct exit from water to vacuum must immediately silence the listener.");
    TideSound.Update(0f, 4f, 0f, 0.1f);
    TideSound.Update(90f, 0f, 0f, 0.01f);
    Require(TideSound.Immersion is > 0f and < 1f, "Immersion must fade out.");
    TideSound.Reset();
    Require(!TideSound.Vacuum && TideSound.Gain == 1f && TideSound.Cutoff == 22000f, "Reset cleared vacuum.");
}

static void CheckDigging()
{
    TideSound.Reset();
    TideSound.Update(90f, 0f, 0f, 0.05f);
    foreach (float pressure in new[] { 0f, float.NaN, 0.5f, float.PositiveInfinity })
    {
        TideSound.Update(pressure, 0f, 0f, 0.2f);
        Require(!TideSound.Vacuum && TideSound.Gain == 1f, "A filling tile silenced or attenuated the listener.");
    }

    // Air recovers in one tile, then the player steps into another fresh cut.
    TideSound.Update(1.5f, 0f, 0f, 0.05f);
    TideSound.Update(0f, 0f, 0f, 0.75f);
    TideSound.Update(0.999f, 0f, 0f, 0.125f);
    Require(!TideSound.Vacuum && TideSound.Gain == 0.5f, "Recovery did not renew the last thin-air volume.");
    TideSound.Update(0f, 0f, 0f, 0.125f);
    Require(TideSound.Vacuum && TideSound.Gain == 0f, "A full second of dry vacuum must mute world audio.");
    TideSound.Update(1f, 0f, 0f, 0.01f);
    Near(TideSound.Gain, 1f / 3f, "Pressure recovery at the threshold must be immediate");
    TideSound.Update(0f, 0f, 0f, 0.25f);
    TideSound.Update(0f, 4f, 0f, 0.1f);
    Require(TideSound.Immersion > 0f && !TideSound.Vacuum, "Water must override a pending mute.");
    TideSound.Update(0f, 0f, 0f, 0.01f);
    Require(TideSound.Vacuum, "Water retained air from the previous tile.");
    TideSound.Update(90f, 0f, 0f, 0.05f);
    TideSound.Reset();
    TideSound.Update(0f, 0f, 0f, 0.01f);
    Require(TideSound.Vacuum, "New world inherited the last air sample.");
}

static void CheckWorld(bool sheltered, bool useMixer)
{
    TideSound.Reset();
    AudioSource.All.Clear();
    Settings.CurrentData.MasterVolume = 50f;
    Settings.CurrentData.SoundVolume = 40f;
    AudioManager.Instance = useMixer ? new AudioManager() : null;
    var mixer = useMixer ? new AudioMixerGroup() : null;
    AudioManager.Instance?.MixerGroups.Add(Animator.StringToHash("World"), mixer);
    float outputGain = useMixer ? 1f : 0.2f;
    Require(TideCoastalAudio.CrestGain(-16f) == 0f && TideCoastalAudio.CrestGain(-16f, true) > 0f &&
        TideCoastalAudio.CrestGain(-24f, true) == 0f, "King Tide roar should last exactly as long as its wake.");
    using var coast = new TideCoastalAudio();
    using var storm = new TideThunderAudio();
    using var impact = new TideStructureImpactFeedback();
    using var turbine = new TideTurbineAudio();
    var random = new System.Random(128);
    var listener = new Vector3(1f, 20f, 3f);

    void Strike() => storm.Play(listener, sheltered, random, 5f, 1f);
    void Tick(float pressure, float depth = 0f, float wave = 0f, int frames = 40)
    {
        for (int i = 0; i < frames; i++)
        {
            Time.time += Time.unscaledDeltaTime;
            TideSound.Update(pressure, depth, wave, Time.unscaledDeltaTime);
            if (i % 4 == 0) coast.Tick(listener, listener, 1f, 0f, 90, sheltered);
            storm.Poll();
            impact.Update(listener, true, sheltered);
            turbine.Tick(listener, 1f);
        }
    }

    Tick(101f);
    Strike();
    impact.Hit(listener, TideSchedule.PressurePsi, 0);
    impact.Update(listener, true, sheltered);
    AudioSource Find(string name) => AudioSource.All.Single(s => s.Owner.Name == $"Miller's Tide {name}" && s.isPlaying);
    var surf = Find("CoastalSurf");
    var roar = Find("TidalApproach");
    var thunder = Find("thunder");
    var boom = Find("structural impact");
    var rotor = Find("turbine");
    AudioSource[] sources = [surf, roar, thunder, boom, rotor];
    float[] dryGains = sheltered ? [0.45f * 0.35f, 0.74f * 0.49f, 0.90f * 0.56f, 0.82f, 0.27f] :
        [0.45f, 0.74f, 0.90f, 1f, 0.27f];
    float[] dryCutoffs = sheltered ? [1500f, 1500f, 1100f, 1850f, 22000f] :
        [22000f, 22000f, 22000f, 22000f, 22000f];

    void CheckLevels(string phase)
    {
        for (int i = 0; i < sources.Length; i++)
        {
            var source = sources[i];
            string context = $"{phase}, {source.Owner.Name}, sheltered={sheltered}, mixer={useMixer}";
            Require(source.outputAudioMixerGroup == mixer, $"Mixer routing in {context}");
            Near(source.AudibleGain, dryGains[i] * outputGain * TideSound.Gain, $"Gain in {context}");
            Near(source.Cutoff, dryCutoffs[i], $"Filter in {context}");
        }
    }

    CheckLevels("dry");
    Tick(0f, frames: 19);
    Require(!TideSound.Vacuum && TideSound.Gain == 1f, "Brief pressure loss changed world volume.");
    CheckLevels("digging");
    Tick(101f, frames: 1);
    Require(sources.All(s => s.isPlaying && s.Plays == 1), "Brief pressure loss stopped or restarted a voice.");
    Tick(1.5f);
    CheckLevels("thin air");
    Tick(0f, 8f);
    foreach (var source in sources)
    {
        Require(source.Plays == 1 && source.AudibleGain > 0f && source.Cutoff is > 0f and < 900f,
            $"Live {source.Owner.Name} must muffle without restarting in gas-free water.");
    }
    float[] wetGains = sources.Select(s => s.AudibleGain).ToArray();
    Tick(0f, 8f, 8f);
    for (int i = 0; i < sources.Length; i++)
        Require(sources[i].AudibleGain > 0f && sources[i].AudibleGain < wetGains[i] && sources[i].Cutoff < 550f,
            $"Wave filtering did not reach {sources[i].Owner.Name}.");

    Tick(90f);
    CheckLevels("resurfaced");
    Require(sources.All(s => s.Plays == 1), "Resurfacing restarted an existing voice.");
    Tick(0.99f, frames: 19);
    Require(sources.All(s => s.isPlaying), "A live sound stopped before the grace period elapsed.");
    Tick(0.99f, frames: 1);
    Require(AudioSource.All.All(s => !s.isPlaying), "A live sound continued in vacuum.");
    int plays = AudioSource.All.Sum(s => s.Plays);
    Strike();
    impact.Hit(listener, TideSchedule.PressurePsi, 1);
    var shake = impact.Update(listener, true, sheltered);
    Require(shake.Amplitude > 0f && impact.GetSprayContact() != null, "Muting impacts must preserve motion and spray.");
    Tick(0f, frames: 1);
    Require(AudioSource.All.Sum(s => s.Plays) == plays, "A new sound started in vacuum.");
    Tick(90f, frames: 1);
    Require(!storm.IsPlaying && !boom.isPlaying, "Restoring pressure replayed a strike or impact from vacuum.");
    Require(surf.isPlaying && roar.isPlaying && rotor.isPlaying, "Continuous sources failed to resume.");
    Tick(0f, 8f, 8f);
    Strike();
    impact.Hit(listener, TideSchedule.PressurePsi, 2);
    impact.Update(listener, true, sheltered);
    Require(Find("thunder").Cutoff < 550f && boom.isPlaying && boom.Cutoff < 550f,
        "A sound starting inside the wave bypassed the filter.");
    Tick(0f, frames: 1);
    Require(AudioSource.All.All(s => !s.isPlaying), "Exiting water into vacuum left audible voices.");
}

static void CheckMenu()
{
    AudioSource.All.Clear();
    Settings.CurrentData.MasterVolume = Settings.CurrentData.SoundVolume = 100f;
    using var menu = new TideMenuAmbience();
    TideSound.Update(0f, 0f, 0f, 0.1f);
    menu.Tick();
    Time.time += 4f;
    menu.Tick();
    var shore = AudioSource.All.Single();
    Near(shore.AudibleGain, 0.036f, "Menu in vacuum");
    TideSound.Update(0f, 8f, 8f, 0.5f);
    Time.time += 0.1f;
    menu.Tick();
    Near(shore.AudibleGain, 0.036f, "Menu in a wave");
    Require(shore.Plays == 1 && shore.Cutoff == 22000f && shore.spatialBlend == 0f, "Menu inherited world effects.");
    Settings.CurrentData.SoundVolume = 0f;
    Time.time += 0.1f;
    menu.Tick();
    Require(!shore.isPlaying, "Menu ignored the effects mute.");
}

CheckListener();
CheckDigging();
foreach (bool sheltered in new[] { false, true })
    foreach (bool useMixer in new[] { false, true })
        CheckWorld(sheltered, useMixer);
CheckMenu();
TideSound.Reset();
Console.WriteLine("PASS  Digging audio continuity, sustained vacuum, immersion, surf, crest, thunder, impacts, turbine, shelter, mixer and menu independence.");
