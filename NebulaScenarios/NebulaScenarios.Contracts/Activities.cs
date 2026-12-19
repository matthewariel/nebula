#region

using System.Collections.Generic;

#endregion

namespace NebulaScenarios.Contracts;

// Commands for scripted players that keep a host busy (dsp-lab benchmarks): travel, build and tear down, open stations.

// Every planet of the galaxy as the local player knows it.
public class GetPlanets : Command<List<PlanetInfo>>
{
    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

public class PlanetInfo
{
    public int Id { get; set; }
    public int StarId { get; set; }
    public string Name { get; set; }
    public bool Gas { get; set; }
    // Interstellar stations on the planet in the galactic transport data every peer has: a sign of a factory
    public int Stations { get; set; }
    // This peer has the planet's factory (a client asks the host for it on its first visit)
    public bool FactoryLoaded { get; set; }
    // Buildings in the factory as this peer has it; 0 when it never had the factory
    public int Entities { get; set; }
    // From the local player, in light years
    public double Distance { get; set; }
}

// The sandbox fast travel to the planet's landing point. Setup shortcut: it works outside sandbox mode too.
// The player arrives once the planet's factory is loaded; poll GetStatus (Travelling, LocalPlanetId).
public class TravelToPlanet : Command<ActionResult>
{
    public int PlanetId { get; set; }

    // Action id for the exec stamp; 0: the agent picks the next one
    public int Aid { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Teleports the local player next to the Index-th station of the local planet (by station id). Setup shortcut.
public class MoveToStation : Command<ActionResult>
{
    public int Index { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Opens the window of the Index-th station of the local planet, as clicking it does; the player must be near it.
public class OpenStationAt : Command<ActionResult>
{
    public int Index { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Shuts every open window and stops inspecting, as Esc does.
public class CloseWindows : Command<Done>
{
    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// One click of the dismantle tool on whatever stands East and North meters away from the player (building or
// prebuild). Done when something was under the cursor and the tool accepted it.
public class DismantleAt : Command<ActionResult>
{
    public float East { get; set; }
    public float North { get; set; }

    // Action id for the exec stamp; 0: the agent picks the next one
    public int Aid { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}
