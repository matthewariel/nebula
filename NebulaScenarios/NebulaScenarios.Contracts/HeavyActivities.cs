#region

using System.Collections.Generic;

#endregion

namespace NebulaScenarios.Contracts;

// Heavier scripted play for dsp-lab benchmarks: items in bulk, blueprints, and planet tours that make the host send
// a factory again. Item stacks come from GiveItems (the game's own inventory call); the rest goes through the game's
// tools and windows where a player has one.

// Opens the window of the building standing East and North meters from the player (within 3 m of the point), as
// clicking it does.
public class OpenBuildingAt : Command<ActionResult>
{
    public float East { get; set; }
    public float North { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// With a storage window open and its contents shown: moves everything from the inventory into the box (ToStorage)
// or from the box into the inventory, as the window's transfer does. Count: items moved.
public class MoveStorage : Command<ActionResult>
{
    public bool ToStorage { get; set; }

    // Action id for the exec stamp; 0: the agent picks the next one
    public int Aid { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Throws Stacks full stacks of ItemId from the inventory onto the ground at the player's feet. Count: items thrown.
public class DropItems : Command<ActionResult>
{
    public int ItemId { get; set; }
    public int Stacks { get; set; }

    // Action id for the exec stamp; 0: the agent picks the next one
    public int Aid { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Picks up the items lying on the local planet within RadiusM of the player, as the pick-up key does.
// Count: piles picked up.
public class PickUpItems : Command<ActionResult>
{
    public float RadiusM { get; set; }

    // Action id for the exec stamp; 0: the agent picks the next one
    public int Aid { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Teleports the player beside the nearest belt of the local planet that carries ItemId. Setup shortcut.
public class MoveToBelt : Command<ActionResult>
{
    public int ItemId { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Puts up to Count items of ItemId from the inventory onto the belts within RadiusM of the player that carry it,
// one per belt, as the belt window's put does. Count: items put on.
public class PutOnBelts : Command<ActionResult>
{
    public int ItemId { get; set; }
    public int Count { get; set; }
    public float RadiusM { get; set; }

    // Action id for the exec stamp; 0: the agent picks the next one
    public int Aid { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Copies the buildings, belts, sorters and power poles within RadiusM of the Index-th building of ItemId on the local
// planet into a blueprint (the game's copy tool, at most MaxBuildings), and keeps it for PasteBlueprint.
// Returns the items the blueprint needs, by item id; empty when nothing was copied.
public class CopyBlueprint : Command<Dictionary<int, int>>
{
    public int ItemId { get; set; }
    public int Index { get; set; }
    public float RadiusM { get; set; }
    public int MaxBuildings { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Opens paste mode with the copied blueprint, as picking it from the blueprint browser does. The paste tool is
// active from the next frame on.
public class SelectBlueprint : Command<ActionResult>
{
    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// One click of the paste tool East and North meters from the player, then out of paste mode.
// Count: buildings handed to the game (a client asks the host, which makes the prebuilds). Rejected: the game
// refused the spot; Reason says why.
public class PasteBlueprint : Command<ActionResult>
{
    public float East { get; set; }
    public float North { get; set; }

    // Action id for the exec stamp; 0: the agent picks the next one
    public int Aid { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// One frame of the dismantle tool's area brush (largest size) held down on the point East and North meters from the
// player. A drag over an area is one call per spot. Count: buildings and prebuilds the brush took in.
// SelectDismantle first.
public class DismantleArea : Command<ActionResult>
{
    public float East { get; set; }
    public float North { get; set; }

    // Action id for the exec stamp; 0: the agent picks the next one
    public int Aid { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Buildings ("entities") and prebuilds of the local planet within RadiusM of the point East, North from the player.
public class CountNear : Command<Dictionary<string, int>>
{
    public float East { get; set; }
    public float North { get; set; }
    public float RadiusM { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// The next time the player arrives on the planet, ask the host for its factory again although this client has it
// (a client normally asks only on its first visit). The planet must not be the local one. Client only.
public class ReloadFactory : Command<ActionResult>
{
    public int PlanetId { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Runs the garbage collector (GC.Collect, finalizers, GC.Collect) and starts Unity's unload of unused assets, to tell
// memory a client still needs from memory it merely has not collected yet (lab diagnostics; a real client does not).
// Returns the managed heap and the process's private bytes and working set before and after, in bytes.
public class CollectGarbage : Command<Dictionary<string, long>>
{
    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Teleports the player to Position ([x, y, z] on the local planet, as GetStatus gives it). Setup shortcut.
public class TeleportTo : Command<Done>
{
    public float[] Position { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Contents of the storage boxes of the local planet within RadiusM of Position: "box at (x, y, z)" -> "item:count ...".
public class GetStoragesNear : Command<Dictionary<string, string>>
{
    public float[] Position { get; set; }
    public float RadiusM { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}
