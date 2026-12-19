#region

using System;
using NebulaScenarios.Contracts;
using UnityEngine;

#endregion

namespace NebulaScenarios.Agent;

// Exec stamps: when the main thread started a player action, how long it ran, and an exec_* event with them, so the
// runner can tell its own command latency (rpc_sent .. rpc_done) from what the game did after the action.
// Event fields: aid, sw_ns = start, planet = local planet, pos = target point or the player, proto = the item (or as
// the handler says), id = ActionResult.Count, value = run time in ns, aux = Outcome (0 Done, 1 Rejected, 2 Missing,
// -1 threw).
public static class Exec
{
    public static ActionResult Run(Ev ev, int aid, Vector3? pos, int proto, Func<ActionResult> action)
    {
        aid = aid != 0 ? aid : Events.NextAid();
        var frame = Time.frameCount;
        var tick = GameMain.gameTick;
        var planet = GameMain.localPlanet?.id ?? 0;
        var start = Events.NowNs();
        ActionResult result;
        try
        {
            result = action();
        }
        catch
        {
            Events.Emit(ev, start, planet, pos.HasValue, pos ?? default, proto, 0, Events.NowNs() - start, aid, -1);
            throw;
        }
        var took = Events.NowNs() - start;
        Events.Emit(ev, start, planet, pos.HasValue, pos ?? default, proto, result.Count, took, aid, (int)result.Outcome);
        result.Aid = aid;
        result.ExecSwNs = start;
        result.ExecNs = took;
        result.Frame = frame;
        result.Tick = tick;
        return result;
    }
}
