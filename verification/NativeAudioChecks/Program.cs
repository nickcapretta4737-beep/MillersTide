// dotnet run --project verification/NativeAudioChecks -c Release
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Inventory;
using Assets.Scripts.Sound;
using HarmonyLib;
using MillersTide;
using UnityEngine;
using static Assets.Scripts.Sound.AtmosphericAudioHandler;
using static Assets.Scripts.Sound.ListenerEffectManager;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var audio = new TideNativeAudio();
void Tick(float pressure, float depth = 0f, float waveDepth = 0f)
{
    TideSound.Update(pressure, depth, waveDepth, 0.5f);
    audio.Tick();
}

string[] outside = ["External", "Occluded", "OccludedStorm", "LocalPlayer", "World", "Vacuum"];
string[] personal = ["LocalPlayerInternal", "LocalPlayerInternalNoFx", "HelmetClosed", "HelmetFX",
    "Interface", "System", "Menu", "Music", "Silent", "ThirdPartyVoice"];
var loops = outside.Select(name => new AudioSource(name, blend: 0f)).ToArray();
var protectedSounds = personal.Select(name => new AudioSource(name)).ToArray();
var ungroupedWorld = new AudioSource(null, blend: 0.5f);
var ungroupedUi = new AudioSource(null, blend: 0f);
var alreadyMuted = new AudioSource("External", muted: true);
var waiting = new AudioSource("External", playing: false);

var air = new Cell { PressureGasses = new Pressure(101f) };
var player = InventoryManager.Parent = new Player { WorldAtmosphere = air };
Tick(101f);
Check(Harmony.Count == 6 && UnityEngine.Object.Scans == 0, "Expected six hooks and no dry scan");
Check(loops.All(s => !s.mute) && alreadyMuted.mute && Filter("External", 9000f) == 9000f, "Changed dry audio");
Check(ShouldPoll(), "Blocked normal wind");
air.BeingDestroyed = true;
Check(!ShouldPoll(), "Retiring cell interrupted weather audio before LateUpdate");
air.BeingDestroyed = false;
player.WorldAtmosphere = null;
Check(!ShouldPoll(), "Missing tile interrupted weather audio");
InventoryManager.Parent = null;
Check(ShouldPoll(), "Blocked weather cleanup on loss of player");
InventoryManager.Parent = player;
CameraController.IsUnderWater = true;
Check(ShouldPoll(), "Blocked native underwater behavior");
CameraController.IsUnderWater = false;
TidePlugin.OnMap = false;
Check(ShouldPoll(), "Changed another map");
TidePlugin.OnMap = true;
GameManager.GameState = GameState.None;
Check(ShouldPoll(), "Blocked world shutdown");
GameManager.GameState = GameState.Running;
WorldManager.IsGamePaused = true;
Check(ShouldPoll(), "Changed pause behavior");
WorldManager.IsGamePaused = false;
player.WorldAtmosphere = air;
air.PressureGasses = new Pressure(0f);
Check(!ShouldPoll(), "Native weather stopped on the first empty tile sample");
Tick(0f);
Check(!ShouldPoll(), "Native weather stopped halfway through grace");
Check(loops.All(s => !s.mute) && UnityEngine.Object.Scans == 0, "Brief pressure loss muted native loops or scanned the scene");
Check(!new GameAudioSource(new AudioSource("External", playing: false)).MutedAtStart(scheduled: true),
    "Scheduled voice muted while terrain refilled");
air.PressureGasses = new Pressure(101f);
Check(ShouldPoll(), "Native weather must resume polling immediately on recovery");
Tick(101f);
air.PressureGasses = new Pressure(0f);
Tick(0f);
Check(loops.All(s => !s.mute) && UnityEngine.Object.Scans == 0, "A second dug tile inherited the first timeout");
Tick(0f);
Check(ShouldPoll(), "Native wind stayed on past grace");
Check(loops.All(s => s.mute) && UnityEngine.Object.Scans == 1, "Sustained vacuum did not mute native loops after one second");
for (int i = 0; i < 10; ++i) Tick(0f);
Check(UnityEngine.Object.Scans == 1, "Rescanned sources while remaining in vacuum");
Check(loops.All(s => s.mute && s.isPlaying) && ungroupedWorld.mute, "Missed ambient or spatial loop");
Check(protectedSounds.All(s => !s.mute) && !ungroupedUi.mute && !waiting.mute, "Muted personal or idle audio");
Console.WriteLine("PASS vacuum entry, running loops, mixer categories, ungrouped sources and scan count");

var pooled = new GameAudioSource(waiting);
Check(pooled.MutedAtStart(), "Initial external playback leaked");
waiting.outputAudioMixerGroup = new("LocalPlayerInternal");
Check(!pooled.MutedAtStart(scheduled: true), "Recycled suit voice stayed muted");
waiting.outputAudioMixerGroup = new("OccludedStorm");
Check(pooled.MutedAtStart(scheduled: true), "Scheduled external playback leaked");
waiting.outputAudioMixerGroup = new("Interface");
Check(!pooled.MutedAtStart(), "Recycled UI voice stayed muted");
var untouched = new GameAudioSource(alreadyMuted);
Check(untouched.MutedAtStart(), "Unmuted a source muted by the game");
alreadyMuted.outputAudioMixerGroup = new("Interface");
Check(untouched.MutedAtStart(), "Recycling removed a mute owned by somebody else");
var expired = new AudioSource("External");
Check(new GameAudioSource(expired).MutedAtStart(), "New external voice was audible");
expired.Destroyed = true;
Tick(101f);
Check(loops.All(s => !s.mute && s.isPlaying) && !ungroupedWorld.mute && alreadyMuted.mute,
    "Returning to air did not restore just the owned mutes");
Console.WriteLine("PASS immediate and scheduled starts, pool reuse, destroyed sources and existing mute ownership");

Tick(0f);
Tick(0f, 4f);
Check(!TideSound.Vacuum && loops.All(s => !s.mute), "Gas-free water stayed silent");
float calm = Filter("External", 22000f);
Check(calm is > 500f and < 1400f && Filter("LocalPlayer", 12000f) == calm,
    "Expected the same water cutoff for world audio and local tools");
Check(Filter("External", 200f) == 200f && Filter("LocalPlayerInternal", 18000f) == 18000f,
    "Overrode a stronger stock filter or altered helmet audio");
Tick(0f, 4f, 2f);
Check(Filter("External", 22000f) < calm, "Wave should be more muffled than calm water");
for (int i = 0; i < 4; ++i) Tick(101f);
Check(Filter("External", 22000f) == 22000f, "Filter persisted after resurfacing");
Console.WriteLine("PASS flooded vacuum, wave cutoff, helmet isolation, stock limits and resurfacing");

Tick(0f);
Tick(0f);
audio.Reset();
TideSound.Reset();
Check(!loops[0].mute && alreadyMuted.mute && Harmony.Count == 6, "Reset lost ownership or hooks");
Tick(0f);
Check(loops[0].mute, "Failed vacuum re-entry after reset");
int scansBeforeExit = UnityEngine.Object.Scans;
WorldManager.CurrentWorldId = "Mars";
GameManager.Exit();
WorldManager.CurrentWorldId = TidePlugin.WorldId;
GameManager.IsBatchMode = true;
GameManager.Exit();
GameManager.IsBatchMode = false;
GameManager.IsQuitting = true;
GameManager.Exit();
GameManager.IsQuitting = false;
GameManager.IsThread = true;
GameManager.Exit();
GameManager.IsThread = false;
Check(UnityEngine.Object.Scans == scansBeforeExit, "Scanned a foreign world, server, process shutdown or worker");

var destroyed = new Sound.PooledAudioSource { Destroyed = true };
var template = new Sound.PooledAudioSource { GamePool = null };
var menu = new Sound.PooledAudioSource();
menu.GameAudioSource.Parent = null;
var returned = new Sound.PooledAudioSource();
returned.transform.parent = new Transform();
var stale = new Sound.PooledAudioSource();
stale.GameAudioSource.ParentPooledAudioSource = returned;
var faulty = new Sound.PooledAudioSource { Fault = true };
var fading = new Sound.PooledAudioSource();
fading.transform.parent = new Transform { parent = fading.transform.parent };
var idle = new Sound.PooledAudioSource { Idle = true };
GameManager.GameState = GameState.None;
GameManager.Exit();
Check(Debug.Warnings == 1 && fading.Returns == 1 && idle.Returns == 1,
    "One faulty emitter blocked the rest of the world cleanup");
faulty.Destroyed = true;
GameManager.Exit();
Check(new[] { destroyed, template, menu, returned, stale }.All(s => s.Stops == 0 && s.Returns == 0),
    "Stopped a destroyed, unpooled, parentless, returned or reused voice");
Check(fading.Stops == 1 && fading.Returns == 1 && idle.Stops == 1 && idle.Returns == 1,
    "Did not return each fading and idle world source exactly once");
Console.WriteLine("PASS exit cleanup, invalid owners, pool reuse, idle sounds, thread and world isolation");
audio.Dispose();
Check(Harmony.Count == 0 && loops.All(s => !s.mute) && alreadyMuted.mute, "Dispose left hooks or mutes");
TideSound.Update(0f, 4f, 2f, 0.5f);
Check(Filter("External", 12000f) == 12000f && !new GameAudioSource(loops[0]).MutedAtStart(),
    "Playback changed after disposal");
TideSound.Reset();
Console.WriteLine("PASS reset, re-entry and disposal");
