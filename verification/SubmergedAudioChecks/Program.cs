// dotnet run --project verification/SubmergedAudioChecks -c Release
using Assets.Scripts;
using Assets.Scripts.Serialization;
using Assets.Scripts.Sound;
using MillersTide;
using UnityEngine;

static void Require(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

var audio = new TideSubmergedAudio();
audio.Tick(1f, 0f);
Settings.CurrentData = new() { MasterVolume = 50, SoundVolume = 20 };
GameManager.IsBatchMode = true;
audio.Tick(1f, 1f);
GameManager.IsBatchMode = false;
Application.isBatchMode = true;
audio.Tick(1f, 1f);
Application.isBatchMode = false;
audio.Tick(0f, 1f);
Require(AudioClip.Last == null && GameObject.Last == null, "Allocated audio before settings, on server or in air");

audio.Tick(1f, 0f);
var source = AudioSource.Last;
Require(source && source.loop && source.isPlaying && !source.playOnAwake && source.spatialBlend == 0f,
    "Expected one non-spatial loop");
float fallback = source.volume;
AudioManager.Instance = new();
var group = new UnityEngine.Object();
AudioManager.Instance.MixerGroups[Animator.StringToHash("World")] = group;
audio.Tick(1f, 0f);
float calm = source.volume;
Require(source.outputAudioMixerGroup == group && MathF.Abs(calm * 0.1f - fallback) < 1e-6f,
    "Master and sound sliders should apply exactly once");
audio.Tick(0.5f, 0f);
Require(MathF.Abs(source.volume - calm / 2f) < 1e-6f, "Immersion gain failed to track the listener");
audio.Tick(1f, 1f);
float surge = source.volume;
Require(surge > calm && source.Plays == 1, "Surge should rise without restarting");

var pcm = source.clip.Samples;
int rate = source.clip.Rate;
double peak = pcm.Max(x => Math.Abs(x)), dc = pcm.Average();
double rms = Math.Sqrt(pcm.Average(x => x * x));
double seam = Math.Abs(pcm[^1] - pcm[0]);
double slope = Math.Sqrt(pcm.Zip(pcm.Skip(1), (x, y) => (x - y) * (x - y)).Average());
var levels = pcm.Chunk(rate).Select(block => Math.Sqrt(block.Average(x => x * x))).ToArray();
Require(peak < 0.95 && Math.Abs(dc) < 0.001 && rms * calm is > 0.005 and < 0.025 && rms * surge < 0.035,
    "Clipped, biased or unbalanced signal");
Require(seam < slope * 3 && slope < 0.45 * rms, "Click at wrap or excessive high frequencies");
Require(levels.Length >= 20 && levels.Max() > levels.Min() * 1.12 && levels.Min() > rms * 0.4,
    "Wash should roll continuously");
Console.WriteLine($"PASS {levels.Length}s at {rate} Hz, peak {peak:F4}, RMS {rms:F4}, DC {dc:F6}, seam {seam:F4} vs RMS step {slope:F4}");
Console.WriteLine($"PASS calm {20*Math.Log10(calm*rms):F1} dBFS, surge {20*Math.Log10(surge*rms):F1} dBFS, mixer and fallback");

Settings.CurrentData.SoundVolume = 0;
audio.Tick(1f, 0f);
Require(!source.isPlaying, "Sound mute ignored");
Settings.CurrentData.SoundVolume = 100;
Time.unscaledTime = 9.5f;
audio.Tick(1f, 0f);
Require(source.isPlaying && source.Plays == 2 && source.timeSamples > 0 && AudioSource.Last == source,
    "Dipping again should reuse the loop at a later phase");
audio.Stop();
Require(!source.isPlaying, "Stop ignored");
audio.Dispose();
Require(!source.clip && !GameObject.Last && group, "Cleanup missed owned resources or destroyed the mixer");
AudioClip.Fail = true;
using var failed = new TideSubmergedAudio();
failed.Tick(1f, 0f);
failed.Tick(1f, 0f);
Require(!AudioClip.Last && Debug.Warnings == 1, "Failure should release the clip and log only once");
Console.WriteLine("PASS server exclusion, mute, re-entry, stop, cleanup and failure handling");
