using System;
using System.Collections.Generic;
using System.Text.Json;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace LiveTests;

// Stops the game while something is still going on. The runner's own pause comes a request after the one that saw the
// condition, and on a slow connection a drive or a flight is over by then. From Multiplayer Compatibility's test mod, which
// does not have the limit in ticks and the check for a game that stands still.
public static partial class Actions
{
    /// <summary>
    /// What "run until" can wait for, by name: each takes the request and returns the condition. They are asked every frame,
    /// so they only read plain fields: making a thing's buttons, for example, can change it.
    /// </summary>
    private static readonly Dictionary<string, Func<JsonElement, Func<bool>>> StopConditions = new();

    // What the running game waits for before it pauses, on the peer that was asked.
    private static Func<bool> stopWhen;
    private static string stopReason;

    // The tick at which it gives up.
    private static int stopLimit;

    // The last tick seen, and when it came.
    private const float StallSeconds = 30f;
    private static int lastTick;
    private static float lastTickTime;

    private static void RegisterRunUntil()
    {
        GuiHarmony.Patch(AccessTools.Method(typeof(Root_Play), nameof(Root_Play.Update)),
            postfix: new HarmonyMethod(typeof(Actions), nameof(StopOnceReached)));
        StopConditions["ticks"] = request =>
        {
            var end = Find.TickManager.TicksGame + Int(request, "count", 0);
            return () => Find.TickManager.TicksGame >= end;
        };
    }

    /// <summary>
    /// Runs the game at "speed" (Normal without one), pauses it as soon as "until" holds, one of
    /// <see cref="StopConditions"/> with its own arguments, and then reports "run_stopped". It gives up, with "reached"
    /// false, after "limit" ticks, as something that can't happen any more must not run on for days, or, with "stalled"
    /// true, when no tick has passed for <see cref="StallSeconds"/>, as after a desync. "nothing" pauses at once and
    /// forgets what an earlier request waited for.
    /// </summary>
    [DebugAction(Category, "Live: run until", allowedGameStates = AllowedGameStates.Playing)]
    public static void RunUntil()
    {
        var request = Request();
        stopWhen = null;
        stopReason = Str(request, "until");
        if (stopReason == "nothing")
        {
            StopNow(reached: true);
            return;
        }

        Require(stopReason != null && StopConditions.ContainsKey(stopReason), $"Unknown thing to wait for: {stopReason}");
        Require(System.Enum.TryParse(Str(request, "speed") ?? nameof(TimeSpeed.Normal), out TimeSpeed speed) && speed != TimeSpeed.Paused,
            "\"speed\" is Normal, Fast, Superfast or Ultrafast");
        var limit = Int(request, "limit", 0);
        Require(limit > 0, "\"limit\" is the number of ticks after which the game stops waiting");
        lastTick = Find.TickManager.TicksGame;
        lastTickTime = Time.realtimeSinceStartup;
        stopLimit = lastTick + limit;
        stopWhen = StopConditions[stopReason](request.Clone());
        SetSpeed(speed);
    }

    private static void StopOnceReached()
    {
        if (stopWhen is not { } condition || Current.ProgramState != ProgramState.Playing)
        {
            return;
        }

        var tick = Find.TickManager.TicksGame;
        if (tick != lastTick)
        {
            lastTick = tick;
            lastTickTime = Time.realtimeSinceStartup;
        }

        // Forgotten first, so that a condition that throws does so once.
        stopWhen = null;
        if (condition())
        {
            StopNow(reached: true);
        }
        else if (tick >= stopLimit)
        {
            StopNow(reached: false);
        }
        else if (Time.realtimeSinceStartup - lastTickTime > StallSeconds)
        {
            StopNow(reached: false, stalled: true);
        }
        else
        {
            stopWhen = condition;
        }
    }

    // The ordinary pause, a command that both peers run at the same tick.
    private static void StopNow(bool reached, bool stalled = false)
    {
        SetSpeed(TimeSpeed.Paused);
        Emit("run_stopped", new { until = stopReason, reached, stalled, tick = Find.TickManager.TicksGame });
    }
}
