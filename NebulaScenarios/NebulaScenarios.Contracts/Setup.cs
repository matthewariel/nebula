namespace NebulaScenarios.Contracts;

// Shortcuts to a scenario's starting state; they write the game state directly instead of taking the player path.

// Into the local player's inventory; returns how many fit.
public class GiveItems : Command<int>
{
    public int ItemId { get; set; }
    public int Count { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Unlocks the tech that unlocks the item, with its prerequisites. Host only, the host syncs it.
public class UnlockItem : Command<Done>
{
    public int ItemId { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Unlocks the tech with its prerequisites; returns its name in the game's language. Host only.
public class UnlockTech : Command<string>
{
    public int TechId { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Moves items from the local player's inventory into the Index-th building of BuildingItemId (by entity id) on the
// local planet that has a storage, through the call the storage window's transfer makes, so Nebula syncs it as a
// player's change. Returns how many went in; what does not fit stays in the inventory.
public class PutInStorage : Command<int>
{
    public int ItemId { get; set; }
    public int Count { get; set; }
    public int BuildingItemId { get; set; }
    public int Index { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Teleports the local player along the ground of the local planet.
public class MovePlayer : Command<Done>
{
    public float East { get; set; }
    public float North { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}
