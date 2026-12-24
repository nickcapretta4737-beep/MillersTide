// dotnet run --project verification/RoomViewChecks -c Release
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using MillersTide;
using UnityEngine;

int checks = 0;
void Check(bool pass, string name)
{
    if (!pass) throw new InvalidOperationException(name);
    checks++;
}

var sea = new TideVisuals();
var rooms = RoomController.World;
var water = AtmosphericsController.World.Surfaces;
var room = new Room();
var eye = new Vector3(2.03f, 17.5f, 1f);
var body = new Vector3(1.8f, 17f, 1f);
var outside = new WorldGrid(eye);
var inside = new WorldGrid(body);

void Depth(float expected, string test, Room context = null, bool cabin = false)
{
    float depth = TideUnderwaterSurface.DepthAt(eye, context, cabin, sea, out float surge);
    Check(Math.Abs(depth - expected) < 0.0001f && surge == 0f, test);
}

TideSeaAccess.Connected = false;
Depth(0f, "An unregistered dry mine below the sea has no underwater fog");
water[outside.Value] = 17.65f;
Depth(.15f, "A disconnected mine uses the measured depth of finite water");
water.Clear();
Check(TideSeaAccess.Probes == 1, "Camera depth samples reuse the same terrain search");
sea.WaveVisible = true;
Check(TideUnderwaterSurface.DepthAt(eye, null, false, sea, out float directWave) > 5 && directWave > 5,
    "The visible surge stays independent of the calm sea");
sea.WaveVisible = false;
TideSeaAccess.Connected = true;
GameManager.FixedUpdateFrame += 4;
Depth(0.5f, "Opening the submerged route brings ocean immersion back");
Check(TideSeaAccess.Probes == 2, "A gate change is resampled within four physics ticks");
TideSeaAccess.Connected = false;
bool workerWet = true;
var probe = new Thread(() => workerWet = TideOpenOcean.Connected(GridController.World, outside));
probe.Start();
probe.Join();
Check(!workerWet && TideOpenOcean.Connected(GridController.World, outside),
    "Worker and camera keep independent route searches even on the same tick");
Check(!TideOpenOcean.Connected(new GridController(), outside), "No cached ocean across world swaps");
TideSeaAccess.Connected = true;
Depth(0.5f, "Open ocean");
sea.Swell = 0.25f;
Depth(0.75f, "Surface swell");
sea.WaveVisible = true;
float wave = TideUnderwaterSurface.DepthAt(eye, null, false, sea, out float waveDepth);
Check(wave > 5f && waveDepth == wave, "The passing wave should reach an exposed camera");
Depth(0f, "Previously resolved shelter", room);

var player = Human.LocalHuman = new Human { CenterPosition = body, WorldGrid = inside };
rooms.Cells[inside] = room;
Check(TideUnderwaterSurface.ViewRoom(eye, rooms, out var anchor) == room && anchor == inside.Value.ToVector3(),
    "First-person clipping must use the occupied cell, not the exterior neighbor");
water[outside.Value] = 18f;
Depth(0f, "Exterior liquid must stay outside");
Depth(0f, "Supplying the camera room must retain the interior liquid sample", room);
water[inside.Value] = 17.75f;
Depth(0.25f, "Real room flood measured from eye height");
water[inside.Value] = 18f;
var ceiling = new WorldGrid(inside.Value + Grid3.Up);
water[ceiling.Value] = 19f;
Depth(0.5f, "Pool on roof");
rooms.Cells[ceiling] = new Room();
Depth(0.5f, "Disconnected upstairs pool");
rooms.Cells[ceiling] = room;
Depth(1.5f, "Connected flooded room");
water.Clear();

var adjoining = new Room();
rooms.Cells[outside] = adjoining;
Check(TideUnderwaterSurface.ViewRoom(eye, rooms, out anchor) == adjoining && anchor == eye, "Valid eye room wins");
adjoining.IsDeletionCandidate = true;
player.WorldGrid = outside;
Check(TideUnderwaterSurface.ViewRoom(eye, rooms, out anchor) == room && anchor == body, "Body room fallback");
rooms.Cells.Clear();
player.Room = room;
Check(TideUnderwaterSurface.ViewRoom(eye, rooms, out anchor) == room && anchor == body, "Player room fallback");
room.IsDeletionCandidate = true;
Check(TideUnderwaterSurface.ViewRoom(eye, rooms, out anchor) == null && anchor == eye, "Deleted rooms cannot shelter");
room.IsDeletionCandidate = false;

CameraController.IsThirdPerson = true;
Check(TideUnderwaterSurface.DepthAt(eye, null, false, sea, out waveDepth) > 5f && waveDepth > 5f,
    "Outside third-person camera still sees the wave");
CameraController.IsThirdPerson = false;
player.CenterPosition = body with { z = 4f };
Check(TideUnderwaterSurface.ViewRoom(eye, rooms, out anchor) == null && anchor == eye, "Distant camera");
player.CenterPosition = body;
player.GridController = new GridController();
Check(TideUnderwaterSurface.ViewRoom(eye, rooms, out anchor) == null, "Different grid");
Human.LocalHuman = null;
Cell.Modules[outside] = new Cabin();
water[outside.Value] = 18f;
Depth(0f, "Closed cabin");
Cell.Modules[outside].IsOpen = true;
Depth(0f, "Caller already detected cabin", cabin: true);
Check(TideUnderwaterSurface.DepthAt(eye, null, false, sea, out waveDepth) > 5f, "Open cabin");
RoomController.World = null;
Depth(0.5f, "Native liquid survives a missing room controller");
water.Clear();
Depth(0f, "Wait for room data before drawing the virtual ocean");
eye = eye with { y = float.NaN };
Depth(0f, "Invalid eye position");
Console.WriteLine($"PASS {checks} room, seam, liquid and wave checks");
