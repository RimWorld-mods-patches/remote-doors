using System.Text.Json.Nodes;

namespace LiveTests.Runner;

/// <summary>
/// The remote door and the remote IED in a Multiplayer game, behind a power switch. Each peer logs when a door opens
/// or closes, power comes or goes, a pawn steps on a trap and a trap explodes, with the exact tick. The peers must have the
/// same log, texts and hit points.
/// </summary>
internal sealed class RemoteDoorsSuite(Peer hostPeer, Peer clientPeer, CancellationToken token)
    : MultiplayerSuite(hostPeer, clientPeer, token)
{
    private const string Open = "Held open (powered)", Manual = "Unpowered - manual operation";

    private const string Safe = "Safe (powered)", Armed = "Armed - no power";

    // Two in-game hours. The longest wait so far took 435 ticks: a colonist walks to the switch, and the net reacts.
    private const int WaitTicks = 5000;

    // The door looks at its power every 15 ticks and closes on the next one.
    private const int CloseTicks = 16;

    // The walk to the edge of the map took a prisoner 5000 ticks.
    private const int EscapeTicks = 15000;

    // How long a prisoner behind a closed door gets to find a way out. With the door open they must find it sooner.
    private const int StayTicks = 2500;

    // The four types share one class and differ only in their definitions, so one stands for all. RI06 checks the definitions.
    private const string Trap = "RemoteIED_HighExplosive";

    private static readonly string[] AllTraps = [Trap, "RemoteIED_Incendiary", "RemoteIED_EMP", "RemoteIED_Smoke"];

    public static readonly SuiteDefinition Definition = Define("remote-doors",
        "Remote doors and remote IEDs with and without power, on a host and a client",
        [new("romangr.remotedoors", "Remote Doors", "https://github.com/RimWorld-mods-patches/remote-doors")],
        (h, c, ct) => new RemoteDoorsSuite(h, c, ct));

    private List<CaseResult>? cases;

    // The first tick of the current case whose events count.
    private int since;

    public override List<CaseResult> Cases => cases ??= AllCases.Select(c => new CaseResult(c.Id, c.Name)).ToList();

    private List<(string Id, string Name, Func<Task<JsonNode>> Run)> AllCases =>
    [
        // One clock for the map and the world, as Multiplayer hosts by default. With async time an escaping prisoner slows only
        // the map to normal speed, and the world runs ahead of it.
        ("RD-join", "Host and direct join", () => Connect(asyncTime: false)),
        ("RD01", "A door gets power; it opens and stays open", PowerOpensAsync),
        ("RD02", "Client has the switch turned off; the door closes, with a colonist in the doorway only after they left", PowerCutClosesAsync),
        ("RD03", "Without power a colonist opens the door and it closes; client's \"hold open\" lasts until power came and went", ManualDoorAsync),
        ("RD04", "Client joins between the power cut and the door's closing; the door closes as soon as without the join", JoinBeforeClosingAsync),
        ("RD05", "A powered door breaks down and closes", BreakdownAsync),
        ("RD06", "An open powered door is a way out for a prisoner and opens an animal pen; after the power cut neither", WayOutAsync),
        ("RI01", "An enemy walks over a powered IED; nothing explodes", PoweredIsSafeAsync),
        ("RI02", "Client has the switch turned off; an enemy sets off the IED, with the same damage on both peers", ArmedExplodesAsync),
        ("RI03", "The power goes while an enemy stands on an IED; it explodes only when the enemy steps on it again", StandingEnemyAsync),
        ("RI04", "A bullet hits a powered IED; it explodes", BulletAsync),
        ("RI05", "Client joins with powered and armed IEDs, and an enemy on a powered one; only the armed one explodes", JoinWithTrapsAsync),
        ("RI06", "Every IED type is a remote IED, uses power, can explode and reacts to bullets and arrows", DefinitionsAsync),
    ];

    public override async Task RunAsync()
    {
        for (var i = 0; i < AllCases.Count; i++)
        {
            try
            {
                await Step(AllCases[i].Id, AllCases[i].Run);
            }
            // The cases are independent: the next one starts from a fresh join. Without the first join nothing can run.
            catch (CaseFailure) when (i > 0 && i < AllCases.Count - 1)
            {
                await ResyncClientAsync();
            }
        }
    }

    private async Task<JsonNode> PowerOpensAsync()
    {
        var layout = await LayOutAsync(power: false, [Thing("door", "RemoteDoor")]);
        var before = await StateAsync();
        await PressSwitchAsync();
        await RunUntilAsync("door", new JsonObject { ["thing"] = "door", ["open"] = true });
        var opened = await StateAsync();
        // 50 times the time the door stays open by itself. Also measures how fast the game runs.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await RunForAsync(5000);
        var seconds = watch.Elapsed.TotalSeconds;
        var after = await StateAsync();
        return Check(!DoorOpen(before) && Text(before, "door").Contains(Manual) && DoorOpen(after) && Text(after, "door").Contains(Open)
                && Ticks(after, "door", "opened").Count == 1 && Ticks(after, "door", "closed").Count == 0,
            "The door did not open once and stay open", ("before", before), ("opened", opened), ("after", after),
            ("mod_sha1", layout["mod_sha1"]!), ("ticks_per_second", (int)((Tick(after) - Tick(opened)) / seconds)));
    }

    private async Task<JsonNode> PowerCutClosesAsync()
    {
        await LayOutAsync(power: true, [Thing("door", "RemoteDoor")]);
        await OpenedAsync();
        await PressSwitchAsync();
        await RunUntilAsync("door", new JsonObject { ["thing"] = "door", ["open"] = false });
        var closed = await StateAsync();
        var delay = LastTick(closed, "door", "closed") - LastTick(closed, "door", "power off");

        // The colonist holds the door open from the start, so wait until the door has seen its power. The door is the only way
        // into an animal pen, which shows whether it counts as a free way through: without power not even while it is open.
        await LayOutAsync(power: true, [Thing("door", "RemoteDoor"), Thing("pen", "PenMarker", 2, 3)], walker: (0, 0), room: true);
        await RunUntilAsync("power", new JsonObject { ["thing"] = "door", ["on"] = true });
        await RunForAsync(30);
        var powered = await StateAsync();
        await PressSwitchAsync();
        await RunUntilAsync("power", new JsonObject { ["thing"] = "door", ["on"] = false });
        await RunForAsync(600);
        var occupied = await StateAsync();
        await SendAsync("walker", 0, 4);
        await RunUntilAsync("door", new JsonObject { ["thing"] = "door", ["open"] = false });
        var left = await StateAsync();
        return Check(delay is >= 0 and <= CloseTicks && Text(closed, "door").Contains(Manual)
                && SawPower(powered) && !PenEnclosed(powered) && PenEnclosed(occupied)
                && DoorOpen(occupied) && Ticks(occupied, "door", "closed").Count == 0
                && LastTick(left, "door", "closed") > Tick(occupied) && !DoorOpen(left),
            $"The door closed {delay} ticks after the power went, or while a colonist stood in it, or the pen was not open with power and enclosed without",
            ("closed", closed), ("powered", powered), ("occupied", occupied), ("left", left), ("delay", delay));
    }

    private async Task<JsonNode> ManualDoorAsync()
    {
        await LayOutAsync(power: false, [Thing("door", "RemoteDoor")], walker: (0, 3), room: true);
        await WalkAsync("walker", 0, -5);
        await RunUntilAsync("door", new JsonObject { ["thing"] = "door", ["open"] = false });
        var through = await StateAsync();
        await PressAsync("door", "CommandToggleDoorHoldOpen");
        await WalkAsync("walker", 0, 3);
        await RunForAsync(1000);
        var held = await StateAsync();
        await ChangeAsync("switch", "flick");
        await RunUntilAsync("power", new JsonObject { ["thing"] = "door", ["on"] = true });
        await RunForAsync(60);
        var powered = await StateAsync();
        await ChangeAsync("switch", "flick");
        await RunUntilAsync("door", new JsonObject { ["thing"] = "door", ["open"] = false });
        var after = await StateAsync();
        return Check(Ticks(through, "door", "opened").Count == 1 && Ticks(through, "door", "closed").Count == 1
                && DoorOpen(held) && HeldOpen(held) && DoorOpen(powered) && !HeldOpen(powered) && !DoorOpen(after),
            "The door did not work by hand, or \"hold open\" did not end with the power",
            ("through", through), ("held", held), ("powered", powered), ("after", after));
    }

    // Everyone loads the game when a player joins, also the host. A door that forgot that it had power until just now would
    // stay open for up to 45 ticks, alike on both peers, so the time counts and not only that they agree.
    private async Task<JsonNode> JoinBeforeClosingAsync()
    {
        await LayOutAsync(power: true, [Thing("door", "RemoteDoor")]);
        await OpenedAsync();
        await StopBeforeLookAsync();
        await ChangeAsync("door", "cut");
        var cut = await StateAsync();
        await WarmJoinAsync();
        // The power cut itself is only in the host's log: the client's game is new.
        since = Tick(cut) + 1;
        var joined = await StateAsync();
        await RunUntilAsync("door", new JsonObject { ["thing"] = "door", ["open"] = false });
        var after = await StateAsync();
        var delay = LastTick(after, "door", "closed") - Tick(cut);
        if (!SawPower(cut) || !DoorOpen(joined) || Power(joined, "door") || Tick(joined) - Tick(cut) >= LooksIn(cut))
        {
            throw new CaseFailure("Setup: the client did not join before the door looked at its power again, with the door still open",
                new JsonObject { ["cut"] = cut.DeepClone(), ["joined"] = joined.DeepClone() });
        }

        return Check(delay is >= 0 and <= CloseTicks, $"The door closed {delay} ticks after the power went",
            ("cut", cut), ("joined", joined), ("after", after), ("delay", delay));
    }

    // Stops the game when the door will not look at its power for a few ticks: it runs a tick or two while a client joins.
    // The pause comes a few ticks after the wanted one, how many depends on the computer, so each try aims at another tick.
    // At Normal, as Ultrafast runs 15 ticks per step, just as many as the door has between its looks.
    private async Task StopBeforeLookAsync()
    {
        var seen = new JsonArray();
        for (var aim = 15; aim > 0; aim -= 2)
        {
            await RunUntilAsync("looks in", new JsonObject { ["thing"] = "door", ["count"] = aim }, speed: "Normal");
            var looksIn = LooksIn(await StateAsync());
            if (looksIn >= 5)
            {
                return;
            }

            seen.Add(looksIn);
        }

        throw new CaseFailure("Setup: the game never stopped at least 5 ticks before the door's next look at its power",
            new JsonObject { ["looks_in"] = seen });
    }

    private async Task<JsonNode> BreakdownAsync()
    {
        await LayOutAsync(power: true, [Thing("door", "RemoteDoor")]);
        await OpenedAsync();
        await ChangeAsync("door", "break down");
        var broken = await StateAsync();
        await RunUntilAsync("door", new JsonObject { ["thing"] = "door", ["open"] = false });
        await RunForAsync(600);
        var after = await StateAsync();
        var delay = LastTick(after, "door", "closed") - Tick(broken);
        return Check(delay is >= 0 and <= CloseTicks && !DoorOpen(after) && Text(after, "door").Contains(Manual),
            $"The door closed {delay} ticks after it broke down, or opened again", ("broken", broken), ("after", after), ("delay", delay));
    }

    // The same prisoner stays while the door is closed and leaves once it is open, so nothing but the door kept them. Everything
    // is looked at before the case fails, so that a failure says both what the prisoner did and what the pen was.
    private async Task<JsonNode> WayOutAsync()
    {
        await LayOutAsync(power: true, [Thing("door", "RemoteDoor"), Thing("pen", "PenMarker", 2, 3)], room: true, prisoner: (0, 3));
        await OpenedAsync();
        await RunForAsync(60);
        var open = await StateAsync();

        await PressSwitchAsync();
        await RunUntilAsync("power", new JsonObject { ["thing"] = "door", ["on"] = false });
        // The worker stays at the switch. Otherwise they stroll about once they have nothing to do, also through the door.
        await ChangeAsync("worker", "wait");
        await RunUntilAsync("door", new JsonObject { ["thing"] = "door", ["open"] = false });
        await ChangeAsync("prisoner", "think");
        await RunForAsync(StayTicks);
        var closed = await StateAsync();

        await ChangeAsync("switch", "flick");
        await OpenedAsync();
        await RunForAsync(60);
        var reopened = await StateAsync();
        await RunUntilAsync("gone", new JsonObject { ["thing"] = "prisoner" }, limit: EscapeTicks, mayMiss: true);
        var after = await StateAsync();

        var stayed = Ticks(closed, "prisoner", "heads for the map's edge").Count == 0 && ShutIn(closed, "prisoner");
        var opened = LastTick(after, "door", "opened");
        var heads = Ticks(after, "prisoner", "heads for the map's edge").DefaultIfEmpty(int.MaxValue).First();
        var escaped = heads >= opened && heads - opened < StayTicks && Ticks(after, "prisoner", "left the map").Count == 1;
        var whole = new[] { "Wall", "RemoteDoor" }.All(t => (string?)after["site"]![t] == (string?)open["site"]![t]);
        var pen = $"{Pen(open)} with power, {Pen(closed)} without, {Pen(reopened)} with power again";
        return Check(DoorOpen(open) && !DoorOpen(closed) && DoorOpen(reopened) && stayed && escaped && whole
                && !PenEnclosed(open) && PenEnclosed(closed) && !PenEnclosed(reopened),
            $"The prisoner {(stayed ? "stayed" : "did not stay")} behind the closed door and {(escaped ? "escaped" : "did not escape")} "
                + $"through the open one{(whole ? "" : ", with damage to the walls or the door")}; the pen was {pen}",
            ("open", open), ("closed", closed), ("reopened", reopened), ("after", after),
            ("ticks_to_find_the_way", heads == int.MaxValue ? -1 : heads - opened),
            ("ticks_to_leave", escaped ? LastTick(after, "prisoner", "left the map") - opened : -1));
    }

    private async Task<JsonNode> PoweredIsSafeAsync()
    {
        await PoweredTrapAsync();
        await SendAsync("enemy", 5, 0, "Pirate", -5, 0);
        // An enemy killed by the IED never arrives.
        await RunUntilAsync("arrived", new JsonObject { ["pawn"] = "enemy", ["x"] = 5, ["z"] = 0, ["or_gone"] = "trap" });
        await RunForAsync(120);
        var after = await StateAsync();
        return Check(Ticks(after, "trap", "stepped on").Count == 1 && Ticks(after, "trap", "exploded").Count == 0
                && Text(after, "trap").Contains(Safe) && !Hurt(after, "enemy"),
            "The IED did not stay safe under an enemy", ("after", after));
    }

    private async Task<JsonNode> ArmedExplodesAsync()
    {
        await PoweredTrapAsync();
        await PressSwitchAsync();
        await RunUntilAsync("power", new JsonObject { ["thing"] = "trap", ["on"] = false });
        var armed = await StateAsync();
        await SendAsync("enemy", 0, 0, "Pirate", -5, 0);
        await RunUntilAsync("gone", new JsonObject { ["thing"] = "trap" });
        await RunForAsync(30);
        var after = await StateAsync();
        return Check(Text(armed, "trap").Contains(Armed) && Ticks(after, "trap", "exploded").Count == 1 && Hurt(after, "enemy"),
            "The IED was not armed, or its explosion did not hurt the enemy", ("armed", armed), ("after", after));
    }

    private async Task<JsonNode> StandingEnemyAsync()
    {
        await PoweredTrapAsync();
        await WalkAsync("enemy", 0, 0, "Pirate", -5, 0);
        await PressSwitchAsync();
        await RunUntilAsync("power", new JsonObject { ["thing"] = "trap", ["on"] = false });
        await RunForAsync(600);
        var standing = await StateAsync();
        await WalkAsync("enemy", 3, 0);
        var left = await StateAsync();
        await SendAsync("enemy", -5, 0);
        await RunUntilAsync("gone", new JsonObject { ["thing"] = "trap" });
        var after = await StateAsync();
        return Check(Ticks(standing, "trap", "stepped on").Count == 1 && Ticks(left, "trap", "exploded").Count == 0
                && Text(left, "trap").Contains(Armed) && Ticks(after, "trap", "stepped on").Count == 2
                && Ticks(after, "trap", "exploded").Count == 1,
            "The IED exploded under a standing enemy, or not when they came back", ("standing", standing), ("left", left), ("after", after));
    }

    private async Task<JsonNode> BulletAsync()
    {
        await PoweredTrapAsync();
        var before = await StateAsync();
        await ChangeAsync("trap", "shoot");
        await RunUntilAsync("gone", new JsonObject { ["thing"] = "trap" });
        var after = await StateAsync();
        return Check(Text(before, "trap").Contains(Safe) && Ticks(after, "trap", "exploded").Count == 1
                && Ticks(after, "trap", "power off").Count == 0,
            "The bullet did not set off the powered IED", ("before", before), ("after", after));
    }

    private async Task<JsonNode> JoinWithTrapsAsync()
    {
        // The second is out of the conduit's reach.
        await LayOutAsync(power: true, [Thing("trap", Trap), Thing("armed trap", Trap, 0, 12)]);
        await RunUntilAsync("power", new JsonObject { ["thing"] = "trap", ["on"] = true });
        await WalkAsync("enemy", 0, 0, "Pirate", -5, 0);
        var before = await StateAsync();
        await WarmJoinAsync();
        since = Tick(before) + 1;
        var joined = await StateAsync();
        await RunForAsync(300);
        await WalkAsync("enemy", 5, 0);
        await WalkAsync("enemy", -5, 0);
        await SendAsync("second enemy", 5, 12, "Pirate", -5, 12);
        await RunUntilAsync("gone", new JsonObject { ["thing"] = "armed trap" });
        var after = await StateAsync();
        return Check(Text(joined, "trap").Contains(Safe) && Text(joined, "armed trap").Contains(Armed)
                && Ticks(after, "trap", "stepped on").Count == 1 && Ticks(after, "trap", "exploded").Count == 0
                && Ticks(after, "armed trap", "exploded").Count == 1 && Text(after, "trap").Contains(Safe),
            "Not only the armed IED exploded after the join", ("before", before), ("joined", joined), ("after", after));
    }

    private async Task<JsonNode> DefinitionsAsync()
    {
        var evidence = new JsonObject();
        var good = true;
        foreach (var peer in new[] { host, client })
        {
            var request = new JsonObject { ["defs"] = new JsonArray(AllTraps.Select(t => (JsonNode)t).ToArray()) };
            var defs = (await peer.RequestAsync("remote defs", "remote_defs", request, ct))["defs"]!;
            evidence[peer.Role] = defs.DeepClone();
            good &= AllTraps.All(t => defs[t] is { } def && (string?)def["thing_class"] == "RemoteDoors.Building_RemoteIED"
                && (bool)def["connects_to_power"]! && (bool)def["uses_power"]! && def["explosion"] is not null
                && def["set_off_by"] is JsonArray by
                && new[] { "Bullet", "Arrow", "ArrowHighVelocity" }.All(d => by.Any(b => (string?)b == d)));
        }

        return good ? evidence : throw new CaseFailure("An IED type is missing, or its definition lacks something", evidence);
    }

    private async Task PoweredTrapAsync()
    {
        await LayOutAsync(power: true, [Thing("trap", Trap)]);
        await RunUntilAsync("power", new JsonObject { ["thing"] = "trap", ["on"] = true });
    }

    private Task OpenedAsync() => RunUntilAsync("door", new JsonObject { ["thing"] = "door", ["open"] = true });

    private static JsonObject Thing(string name, string def, int x = 0, int z = 0)
    {
        return new JsonObject { ["name"] = name, ["def"] = def, ["x"] = x, ["z"] = z };
    }

    private async Task<JsonObject> LayOutAsync(bool power, JsonNode[] things, (int X, int Z)? walker = null, bool room = false,
        (int X, int Z)? prisoner = null)
    {
        await host.InvokeAsync("pause", ct);
        var layout = new JsonObject { ["power"] = power, ["things"] = new JsonArray(things), ["room"] = room };
        if (walker is var (x, z))
        {
            layout["walker"] = new JsonObject { ["x"] = x, ["z"] = z };
        }

        if (prisoner is var (px, pz))
        {
            layout["prisoner"] = new JsonObject { ["x"] = px, ["z"] = pz };
        }

        since = (int)(await host.SnapshotAsync(ct))["maps"]![0]!["ticks"]!;
        var laidOut = await host.RequestAsync("remote layout", "remote_layout", layout, ct);
        await StateAsync();
        return laidOut;
    }

    // The client asks for the switch to be flicked; the worker does it.
    private Task PressSwitchAsync() => PressAsync("switch", "CommandDesignateTogglePowerLabel");

    private Task PressAsync(string thing, string labelKey)
    {
        return client.RequestAsync("press", "pressed", new JsonObject { ["thing"] = thing, ["label_key"] = labelKey }, ct);
    }

    private Task ChangeAsync(string thing, string change)
    {
        return host.RequestAsync("change thing", "thing_changed", new JsonObject { ["thing"] = thing, ["do"] = change }, ct);
    }

    private Task SendAsync(string pawn, int x, int z, string? kind = null, int fromX = 0, int fromZ = 0)
    {
        var request = new JsonObject { ["pawn"] = pawn, ["x"] = x, ["z"] = z, ["kind"] = kind, ["from_x"] = fromX, ["from_z"] = fromZ };
        return host.RequestAsync("send pawn", "pawn_sent", request, ct);
    }

    private async Task WalkAsync(string pawn, int x, int z, string? kind = null, int fromX = 0, int fromZ = 0)
    {
        await SendAsync(pawn, x, z, kind, fromX, fromZ);
        await RunUntilAsync("arrived", new JsonObject { ["pawn"] = pawn, ["x"] = x, ["z"] = z });
    }

    private Task RunForAsync(int ticks)
    {
        return RunUntilAsync("ticks", new JsonObject { ["count"] = ticks }, limit: ticks);
    }

    // Runs the game until it pauses itself, as soon as the condition of the test mod's run until action holds on the host.
    // A condition that doesn't come within the limit of ticks fails the case, on a fast and on a slow computer alike. The
    // limit in seconds is only for a game that answers nothing: at 13 ticks per second, as seen on a slow computer, RD01's
    // 5000 ticks take 385 s.
    private async Task RunUntilAsync(string until, JsonObject with, int limit = WaitTicks, int timeoutSeconds = 600, string speed = "Ultrafast",
        bool mayMiss = false)
    {
        with["until"] = until;
        with["speed"] = speed;
        with["limit"] = limit;
        JsonObject stopped;
        try
        {
            stopped = await host.RequestAsync("run until", "run_stopped", with, ct, timeoutSeconds);
        }
        catch (TimeoutException)
        {
            await host.RequestAsync("run until", "run_stopped", new JsonObject { ["until"] = "nothing" }, ct);
            // A desync also stops the game; the failure then names it.
            await WaitPair();
            var state = await host.RequestAsync("state", "state", new JsonObject { ["remote"] = since }, ct);
            throw new CaseFailure($"The game did not answer within {timeoutSeconds} s: {with.ToJsonString()}", state.DeepClone());
        }

        await WaitPair(p => p.All(MultiplayerAcceptance.Paused));
        if (!(bool)stopped["reached"]! && !(mayMiss && !(bool)stopped["stalled"]!))
        {
            var why = (bool)stopped["stalled"]! ? "The game stood still for 30 s in this wait" : $"This did not happen within {limit} ticks";
            throw new CaseFailure($"{why}: {with.ToJsonString()}", await StateAsync());
        }
    }

    // What both peers report, once they agree on it.
    private async Task<JsonObject> StateAsync()
    {
        var report = (await WaitState(new JsonObject { ["remote"] = since }))[0];
        return report["remote"]!.DeepClone().AsObject();
    }

    private static int Tick(JsonObject state) => (int)state["tick"]!;

    private static List<int> Ticks(JsonObject state, string thing, string what)
    {
        return state["events"]!.AsArray().Select(e => ((string)e!).Split(' ', 2)).Where(e => e[1] == $"{thing} {what}")
            .Select(e => int.Parse(e[0])).ToList();
    }

    private static int LastTick(JsonObject state, string thing, string what) => Ticks(state, thing, what).DefaultIfEmpty(-1).Last();

    private static bool DoorOpen(JsonObject state) => (bool)state["things"]!["door"]!["open"]!;

    private static bool SawPower(JsonObject state) => (bool)state["things"]!["door"]!["saw_power"]!;

    private static int LooksIn(JsonObject state) => (int)state["things"]!["door"]!["looks_in"]!;

    private static bool HeldOpen(JsonObject state) => (bool)state["things"]!["door"]!["hold_open"]!;

    private static bool Power(JsonObject state, string thing) => (bool)state["things"]![thing]!["power"]!;

    // Empty for a thing that is gone, such as an IED that exploded.
    private static string Text(JsonObject state, string thing) => (string?)state["things"]![thing]?["text"] ?? "";

    private static bool ShutIn(JsonObject state, string pawn) => state["things"]![pawn] is { } p && (bool)p["shut_in"]!;

    private static bool PenEnclosed(JsonObject state) => (bool)state["things"]!["pen"]!["enclosed"]!;

    private static string Pen(JsonObject state) => PenEnclosed(state) ? "enclosed" : "open";

    private static bool Hurt(JsonObject state, string pawn) =>
        state["things"]![pawn] is not { } p || (bool)p["dead"]! || (double)p["health"]! < 1;

    private static JsonNode Check(bool passed, string failure, params (string Name, JsonNode Value)[] parts)
    {
        var evidence = new JsonObject(parts.Select(p => KeyValuePair.Create(p.Name, (JsonNode?)p.Value.DeepClone())));
        return passed ? evidence : throw new CaseFailure(failure, evidence);
    }
}
