using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using HarmonyLib;
using LudeonTK;
using Multiplayer.Client;
using RimWorld;
using Verse;
using Verse.AI;

namespace LiveTests;

// Remote Doors: a door or traps behind a power switch, and pawns that walk through or over them. What changes the game
// runs as a synchronized command, so both peers start a case alike. Cells are offsets from the first map's centre.
public static partial class Actions
{
    private const string Switch = "switch";

    // A colonist who does nothing but basic work, such as flicking switches.
    private const string Worker = "worker";

    // Half the side of the cleared square. The largest explosion reaches 10 cells.
    private const int SiteRadius = 17;

    // How often the door looks at its power, in ticks.
    private const int DoorRefresh = 15;

    // What happened to the named things on this peer, with the exact tick: a wait at a high speed stops a little late.
    private static readonly List<(int Tick, string Thing, string What)> remoteEvents = [];

    static partial void RegisterCasePack()
    {
        RegisterRunUntil();
        Sync.RegisterSyncMethod(typeof(Actions), nameof(RemoteLayout));
        Sync.RegisterSyncMethod(typeof(Actions), nameof(SendPawn));
        Sync.RegisterSyncMethod(typeof(Actions), nameof(ChangeThing));
        StateGroups["remote"] = RemoteState;
        RegisterRemoteWaits();
        GuiHarmony.Patch(AccessTools.Method(typeof(MapEvents), nameof(MapEvents.Notify_DoorOpened)),
            postfix: new HarmonyMethod(typeof(Actions), nameof(LogDoorOpened)));
        GuiHarmony.Patch(AccessTools.Method(typeof(MapEvents), nameof(MapEvents.Notify_DoorClosed)),
            postfix: new HarmonyMethod(typeof(Actions), nameof(LogDoorClosed)));
        GuiHarmony.Patch(AccessTools.PropertySetter(typeof(CompPowerTrader), nameof(CompPowerTrader.PowerOn)),
            prefix: new HarmonyMethod(typeof(Actions), nameof(LogPower)));
        GuiHarmony.Patch(AccessTools.Method(typeof(Building_Trap), "CheckSpring"),
            prefix: new HarmonyMethod(typeof(Actions), nameof(LogStep)));
        GuiHarmony.Patch(AccessTools.Method(typeof(CompExplosive), "Detonate"),
            prefix: new HarmonyMethod(typeof(Actions), nameof(LogExplosion)));
        GuiHarmony.Patch(AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob)),
            prefix: new HarmonyMethod(typeof(Actions), nameof(LogEscape)));
        GuiHarmony.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.ExitMap)),
            prefix: new HarmonyMethod(typeof(Actions), nameof(LogExit)));
    }

    private static void RegisterRemoteWaits()
    {
        StopConditions["power"] = request =>
        {
            var (name, on) = (Str(request, "thing"), Flag(request, "on"));
            return () => NamedThing(name) is { Spawned: true } thing && Powered(thing) == on;
        };
        StopConditions["door"] = request =>
        {
            var (name, open) = (Str(request, "thing"), Flag(request, "open"));
            return () => NamedThing(name) is Building_Door door && door.Open == open;
        };
        StopConditions["looks in"] = request =>
        {
            // The tick is worked out here, as a slow computer runs several in one frame and could pass it every time.
            var wait = GenMath.PositiveMod(LooksIn(NamedThing(Str(request, "thing"))) - Int(request, "count", 0), DoorRefresh);
            var end = MapTicks + wait;
            return () => MapTicks >= end;
        };
        StopConditions["gone"] = request =>
        {
            var name = Str(request, "thing");
            return () => NamedThing(name) is not { Spawned: true };
        };
        // The pawn stands on the cell "x", "z", or the thing "or_gone" is gone.
        StopConditions["arrived"] = request =>
        {
            var name = Str(request, "pawn");
            var orGone = Str(request, "or_gone");
            var cell = Center + Offset(request, "");
            return () => (orGone != null && NamedThing(orGone) is not { Spawned: true })
                || NamedThing(name) is Pawn { Spawned: true } pawn && pawn.Position == cell && !pawn.pather.Moving;
        };
    }

    private static Map RemoteMap => Find.Maps.First();

    private static IntVec3 Center => RemoteMap.Center;

    // The map's own clock. With async time the world's runs ahead of it while something slows the map to normal speed, such
    // as an escaping prisoner, and between the map's ticks the game shows the world's.
    private static int MapTicks => RemoteMap.AsyncTime().mapTicks;

    // Ticks until the door looks at its power again, 1 to 15.
    private static int LooksIn(Thing door) => DoorRefresh - GenMath.PositiveMod(MapTicks + door.thingIDNumber.HashOffset(), DoorRefresh);

    private static bool Powered(Thing thing) => thing.TryGetComp<CompPowerTrader>()?.PowerOn ?? false;

    private static IntVec3 Offset(JsonElement entry, string prefix)
    {
        return new IntVec3(Int(entry, prefix + "x", 0), 0, Int(entry, prefix + "z", 0));
    }

    /// <summary>
    /// Clears the site, takes every other pawn off the map and builds a full battery, a switch called "switch" and a
    /// conduit from it to the site's centre. "power" is whether the switch is on. "things" lists what hangs on it: "name",
    /// "def", "x", "z"; more than 6 cells from the conduit a thing has no power. "room" puts walls around the cells north
    /// of the centre, which leaves the centre as the only way in. "walker" is the cell of a colonist who waits there, and
    /// "prisoner" that of a prisoner, who waits until "think" of <see cref="ChangeThingRequest"/>. For example
    /// {"power": true, "things": [{"name": "door", "def": "RemoteDoor", "x": 0, "z": 0}], "walker": {"x": 0, "z": 3}}.
    /// </summary>
    [DebugAction(Category, "Live: remote layout", allowedGameStates = AllowedGameStates.PlayingOnMap)]
    public static void RemoteLayoutRequest()
    {
        RemoteLayout(Request().GetRawText());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void RemoteLayout(string json)
    {
        RequireSynchronized("Laying out a case must be synchronized");
        var layout = JsonDocument.Parse(json).RootElement;
        var map = RemoteMap;
        var earlier = map.mapPawns.AllPawnsSpawned.ToList();
        ClearRemoteSite(map);
        Named.ids.Clear();

        // The new colonist comes before the old ones go, as a colony without any is lost.
        SpawnColonist(Worker, new IntVec3(-11, 0, -8));
        if (layout.TryGetProperty("walker", out var walker))
        {
            SpawnColonist("walker", Offset(walker, ""));
        }

        if (layout.TryGetProperty("prisoner", out var prisoner))
        {
            SpawnPrisoner("prisoner", Offset(prisoner, ""));
        }

        foreach (var pawn in earlier)
        {
            pawn.Destroy();
        }

        var battery = Build("Battery", new IntVec3(-14, 0, -6));
        battery.TryGetComp<CompPowerBattery>().SetStoredEnergyPct(1f);
        // Rain would short-circuit it.
        foreach (var cell in battery.OccupiedRect())
        {
            map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
        }

        foreach (var x in Enumerable.Range(-13, 14).Where(x => x != -11))
        {
            Build("PowerConduit", new IntVec3(x, 0, -6));
        }

        foreach (var z in Enumerable.Range(-5, 4))
        {
            Build("PowerConduit", new IntVec3(0, 0, z));
        }

        var flickable = Build("PowerSwitch", new IntVec3(-11, 0, -6), Switch).TryGetComp<CompFlickable>();
        if (!Flag(layout, "power"))
        {
            AccessTools.Field(typeof(CompFlickable), "wantSwitchOn").SetValue(flickable, false);
            flickable.SwitchIsOn = false;
        }

        if (Flag(layout, "room"))
        {
            foreach (var cell in new CellRect(-3, 0, 7, 7).EdgeCells.Where(c => c != IntVec3.Zero))
            {
                Build("Wall", cell);
            }
        }

        foreach (var entry in layout.GetProperty("things").EnumerateArray())
        {
            Build(Str(entry, "def"), Offset(entry, ""), Str(entry, "name"));
        }

        Emit("remote_layout", new { center = map.Center.ToString(), mod_sha1 = RemoteDoorsSha1(), things = Named.ids.Keys.OrderBy(n => n).ToArray() });
    }

    // Which build the game loaded: the DLL in the folder of the running mod.
    private static string RemoteDoorsSha1()
    {
        var mod = LoadedModManager.RunningModsListForReading.Single(m => m.PackageIdPlayerFacing == "romangr.remotedoors");
        var dll = Directory.GetFiles(mod.RootDir, "RemoteDoors.dll", SearchOption.AllDirectories).Single();
        using var sha1 = SHA1.Create();
        return BitConverter.ToString(sha1.ComputeHash(File.ReadAllBytes(dll))).Replace("-", "").ToLowerInvariant();
    }

    private static void ClearRemoteSite(Map map)
    {
        var concrete = DefDatabase<TerrainDef>.GetNamed("Concrete");
        foreach (var cell in CellRect.CenteredOn(map.Center, SiteRadius).ClipInsideMap(map))
        {
            foreach (var thing in cell.GetThingList(map).ToList().Where(t => t is not Pawn && !t.Destroyed && t.def.destroyable))
            {
                thing.Destroy();
            }

            map.roofGrid.SetRoof(cell, null);
            map.terrainGrid.SetTerrain(cell, concrete);
            map.fogGrid.Unfog(cell);
        }
    }

    private static Thing Build(string defName, IntVec3 offset, string name = null)
    {
        var def = DefDatabase<ThingDef>.GetNamed(defName);
        var thing = ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
        thing.SetFactionDirect(Faction.OfPlayer);
        GenSpawn.Spawn(thing, Center + offset, RemoteMap);
        if (name != null)
        {
            Named.ids[name] = thing.thingIDNumber;
        }

        return thing;
    }

    private static void SpawnColonist(string name, IntVec3 offset)
    {
        var basic = DefDatabase<WorkTypeDef>.GetNamed("BasicWorker");
        var pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer,
            canGeneratePawnRelations: false, dontGiveWeapon: true, validatorPreGear: p => !p.WorkTypeIsDisabled(basic)));
        GenSpawn.Spawn(pawn, Center + offset, RemoteMap);
        Named.ids[name] = pawn.thingIDNumber;
        pawn.workSettings.EnableAndInitializeIfNotAlreadyInitialized();
        foreach (var work in DefDatabase<WorkTypeDef>.AllDefsListForReading.Where(w => !pawn.WorkTypeIsDisabled(w)))
        {
            pawn.workSettings.SetPriority(work, work == basic && name == Worker ? 1 : 0);
        }

        for (var hour = 0; hour < GenDate.HoursPerDay; hour++)
        {
            pawn.timetable.SetAssignment(hour, TimeAssignmentDefOf.Work);
        }

        // An enemy who walks over a trap does not chase the worker away from the switch.
        pawn.playerSettings.hostilityResponse = HostilityResponseMode.Ignore;
        pawn.needs.food.CurLevel = pawn.needs.food.MaxLevel;
        pawn.needs.rest.CurLevel = pawn.needs.rest.MaxLevel;
        if (name != Worker)
        {
            pawn.jobs.StartJob(LongWait(), JobCondition.InterruptForced);
        }
    }

    // Without a prisoner's bed the room is no prison cell, so there is no prison break, which comes by chance.
    private static void SpawnPrisoner(string name, IntVec3 offset)
    {
        var kind = PawnKindDefOf.Pirate;
        // Healthy enough for the long walk to the map's edge.
        var pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind,
            Find.FactionManager.FirstFactionOfDef(kind.defaultFactionDef ?? FactionDefOf.Pirate),
            validatorPostGear: p => !p.Downed && p.health.capacities.GetLevel(PawnCapacityDefOf.Moving) >= 0.9f));
        Require(!pawn.Downed && pawn.health.capacities.GetLevel(PawnCapacityDefOf.Moving) >= 0.9f, "The prisoner can't walk well");
        // A new prisoner drops what they carry, and an item in the doorway would hold the door open.
        pawn.equipment?.DestroyAllEquipment();
        pawn.inventory.DestroyAll();
        GenSpawn.Spawn(pawn, Center + offset, RemoteMap);
        pawn.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
        Require(pawn.IsPrisonerOfColony && pawn.guest.PrisonerIsSecure, "The prisoner is not a secure prisoner of the colony");
        Named.ids[name] = pawn.thingIDNumber;
        pawn.needs.food.CurLevel = pawn.needs.food.MaxLevel;
        pawn.needs.rest.CurLevel = pawn.needs.rest.MaxLevel;
        // A mental break would also keep them from escaping.
        pawn.needs.mood.CurLevel = pawn.needs.mood.MaxLevel;
        pawn.jobs.StartJob(LongWait(), JobCondition.InterruptForced);
    }

    private static Job LongWait()
    {
        var job = JobMaker.MakeJob(JobDefOf.Wait);
        job.expiryInterval = GenDate.TicksPerDay;
        return job;
    }

    /// <summary>
    /// Sends the pawn "pawn" to the cell "x", "z" on every peer, where it waits. With "kind" it is a new enemy of that
    /// kind, without weapons and clothes, which starts at the cell "from_x", "from_z". For example
    /// {"pawn": "enemy", "kind": "Pirate", "from_x": -5, "from_z": 0, "x": 5, "z": 0}.
    /// </summary>
    [DebugAction(Category, "Live: send pawn", allowedGameStates = AllowedGameStates.PlayingOnMap)]
    public static void SendPawnRequest()
    {
        var request = Request();
        SendPawn(Str(request, "pawn"), Str(request, "kind"), Offset(request, "from_"), Offset(request, ""));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SendPawn(string name, string kindName, IntVec3 from, IntVec3 to)
    {
        RequireSynchronized("Sending a pawn must be synchronized");
        if (kindName != null)
        {
            var kind = DefDatabase<PawnKindDef>.GetNamed(kindName);
            // A nimble pawn seldom sets off a trap.
            var enemy = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind,
                Find.FactionManager.FirstFactionOfDef(kind.defaultFactionDef ?? FactionDefOf.Pirate),
                validatorPostGear: p => p.GetStatValue(StatDefOf.PawnTrapSpringChance) >= 1f));
            Require(enemy.GetStatValue(StatDefOf.PawnTrapSpringChance) >= 1f, "The enemy may walk over a trap without setting it off");
            Require(enemy.Faction.HostileTo(Faction.OfPlayer), $"{enemy.Faction} is no enemy");
            enemy.equipment?.DestroyAllEquipment();
            // Armour can stop all the damage of an explosion.
            enemy.apparel?.DestroyAll();
            GenSpawn.Spawn(enemy, Center + from, RemoteMap);
            Named.ids[name] = enemy.thingIDNumber;
        }

        var pawn = (Pawn)NamedThing(name);
        var walk = JobMaker.MakeJob(JobDefOf.Goto, Center + to);
        walk.playerForced = true;
        walk.locomotionUrgency = LocomotionUrgency.Jog;
        pawn.jobs.StartJob(walk, JobCondition.InterruptForced);
        pawn.jobs.jobQueue.EnqueueFirst(LongWait());
        Emit("pawn_sent", new { pawn = name, from = pawn.Position.ToString(), to = (Center + to).ToString() });
    }

    /// <summary>
    /// Changes the thing "thing" on every peer at once: "do" is "flick" for a switch, without a colonist, "break down",
    /// "cut", which removes the conduits it could connect to, so that it loses its power in the same moment, also in a paused
    /// game, "shoot", which fires a revolver's bullet at it from 6 cells away, or for a pawn "wait", which makes it
    /// stay where it is, or "think", which ends its job, so that the game itself decides what it does from then on.
    /// </summary>
    [DebugAction(Category, "Live: change thing", allowedGameStates = AllowedGameStates.PlayingOnMap)]
    public static void ChangeThingRequest()
    {
        var request = Request();
        ChangeThing(Str(request, "thing"), Str(request, "do"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ChangeThing(string name, string change)
    {
        RequireSynchronized("Changing a thing must be synchronized");
        var thing = NamedThing(name);
        switch (change)
        {
            case "flick":
                var flickable = thing.TryGetComp<CompFlickable>();
                AccessTools.Field(typeof(CompFlickable), "wantSwitchOn").SetValue(flickable, !flickable.SwitchIsOn);
                flickable.DoFlick();
                break;
            case "break down":
                thing.TryGetComp<CompBreakdownable>().DoBreakdown();
                break;
            case "cut":
                foreach (var conduit in thing.Map.listerThings.ThingsOfDef(ThingDefOf.PowerConduit)
                    .Where(c => c.Position.InHorDistOf(thing.Position, 9f)).ToList())
                {
                    conduit.Destroy();
                }

                break;
            case "shoot":
                var bullet = (Projectile)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("Bullet_Revolver"), thing.Position + new IntVec3(6, 0, 0), thing.Map);
                bullet.Launch(NamedThing(Worker), thing, thing, ProjectileHitFlags.IntendedTarget);
                break;
            case "wait":
                ((Pawn)thing).jobs.StartJob(LongWait(), JobCondition.InterruptForced);
                break;
            case "think":
                ((Pawn)thing).jobs.EndCurrentJob(JobCondition.InterruptForced);
                break;
            default:
                throw new InvalidOperationException($"Unknown change {change}");
        }

        Emit("thing_changed", new { thing = name, change });
    }

    /// <summary>Reports the loaded definitions "defs" as far as a remote IED depends on them, without building any.</summary>
    [DebugAction(Category, "Live: remote defs", allowedGameStates = AllowedGameStates.PlayingOnMap)]
    public static void RemoteDefs()
    {
        var names = Request().GetProperty("defs").EnumerateArray().Select(n => n.GetString());
        Emit("remote_defs", new { defs = names.ToDictionary(n => n, OneRemoteDef) });
    }

    private static object OneRemoteDef(string name)
    {
        if (DefDatabase<ThingDef>.GetNamedSilentFail(name) is not { } def)
        {
            return null;
        }

        var explosive = def.GetCompProperties<CompProperties_Explosive>();
        return new
        {
            thing_class = def.thingClass.FullName,
            connects_to_power = def.ConnectToPower,
            uses_power = def.GetCompProperties<CompProperties_Power>() is { PowerConsumption: > 0f },
            explosion = explosive?.explosiveDamageType?.defName,
            set_off_by = explosive?.startWickOnDamageTaken?.Select(d => d.defName).OrderBy(n => n, StringComparer.Ordinal).ToArray(),
        };
    }

    private static void LogRemote(Thing thing, string what)
    {
        if (Current.ProgramState == ProgramState.Playing && Named?.ids.FirstOrDefault(p => p.Value == thing.thingIDNumber).Key is { } name)
        {
            remoteEvents.Add((MapTicks, name, what));
        }
    }

    private static void LogDoorOpened(Building_Door door) => LogRemote(door, "opened");

    private static void LogDoorClosed(Building_Door door) => LogRemote(door, "closed");

    private static void LogPower(CompPowerTrader __instance, bool value)
    {
        if (__instance.PowerOn != value)
        {
            LogRemote(__instance.parent, value ? "power on" : "power off");
        }
    }

    private static void LogStep(Building_Trap __instance) => LogRemote(__instance, "stepped on");

    private static void LogExplosion(CompExplosive __instance) => LogRemote(__instance.parent, "exploded");

    private static void LogEscape(Pawn ___pawn, Job newJob)
    {
        if (newJob.exitMapOnArrival)
        {
            LogRemote(___pawn, "heads for the map's edge");
        }
    }

    private static void LogExit(Pawn __instance) => LogRemote(__instance, "left the map");

    // The number is the first tick whose events count: a client that joined later has none from before.
    private static object RemoteState(JsonElement since)
    {
        var map = RemoteMap;
        var site = CellRect.CenteredOn(map.Center, SiteRadius).ClipInsideMap(map);
        // Leaves out what only decorates the screen, which every game makes for itself.
        var things = site.Cells.SelectMany(c => c.GetThingList(map)).Distinct()
            .Where(t => t.def.category is ThingCategory.Building or ThingCategory.Item or ThingCategory.Filth).ToList();
        return new
        {
            tick = MapTicks,
            events = remoteEvents.Where(e => e.Tick >= since.GetInt32()).Select(e => $"{e.Tick} {e.Thing} {e.What}").ToArray(),
            things = Named.ids.Keys.OrderBy(n => n, StringComparer.Ordinal).ToDictionary(n => n, n => OneRemoteState(NamedThing(n))),
            site = things.GroupBy(t => t.def.defName).OrderBy(g => g.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => $"{g.Count()}, {g.Sum(t => t.HitPoints)} hit points"),
        };
    }

    private static object OneRemoteState(Thing thing)
    {
        return thing switch
        {
            Pawn pawn => new
            {
                cell = pawn.Spawned ? (pawn.Position - Center).ToString() : null,
                dead = pawn.Dead,
                health = Math.Round(pawn.health.summaryHealth.SummaryHealthPercent, 3),
                // In a room, and not outside, which reaches the edge of the map.
                shut_in = pawn.Spawned && !pawn.GetRoom().TouchesMapEdge,
            },
            Building_Door door => new
            {
                open = door.Open,
                hold_open = door.HoldOpen,
                power = Powered(door),
                free_passage = door.FreePassage,
                // What the door saw when it last looked.
                saw_power = (bool)AccessTools.Field(door.GetType(), "wasPowered").GetValue(door),
                looks_in = LooksIn(door),
                text = door.GetInspectString(),
            },
            // Not its text, which counts the food in the pen, at a tick that depends on when this peer last looked.
            { Spawned: true } when thing.TryGetComp<CompAnimalPenMarker>() is { } marker => new { enclosed = marker.PenState.Enclosed },
            { Spawned: true } => new { power = Powered(thing), hit_points = thing.HitPoints, text = thing.GetInspectString() },
            _ => null,
        };
    }
}
