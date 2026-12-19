#region

using System;
using NebulaAPI;
using NebulaAPI.Networking;
using NebulaAPI.Packets;

#endregion

namespace NebulaScenarios.Agent;

// Peers process packets in order, so a peer that processed barrier n has processed everything sent before it
// on the same way: client -> host -> clients.
// v2: the packet carries its sender's index and Stopwatch time at sending, and every peer logs the barrier as an
// event: barrier_send at the sender, barrier_relay at the host as it passes it on (the host's apply time), and
// barrier_reach at every peer that processed it, the sender included. Events: id = barrier id, aux = sender index,
// value = the sender's Stopwatch time at sending (comparable with sw_ns only on the sender's machine),
// aid = sender << 24 | id & 0xFFFFFF.
public static class Barrier
{
    public static int Reached { get; set; }

    public static void Send(int id)
    {
        var session = NebulaModAPI.MultiplayerSession;
        var packet = new BarrierPacket { Id = id, Sender = Events.ClientIndex, TSendSw = Events.NowNs() };
        Events.Emit(Ev.BarrierSend, Planet(), id: id, value: packet.TSendSw, aid: Aid(packet), aux: packet.Sender);
        session.Network.SendPacket(packet);
        if (session.LocalPlayer.IsHost)
        {
            Reach(packet);
        }
    }

    public static void Reach(BarrierPacket packet)
    {
        Events.Emit(Ev.BarrierReach, Planet(), id: packet.Id, value: packet.TSendSw, aid: Aid(packet), aux: packet.Sender);
        Reached = Math.Max(Reached, packet.Id);
    }

    public static void Relay(BarrierPacket packet)
    {
        Events.Emit(Ev.BarrierRelay, Planet(), id: packet.Id, value: packet.TSendSw, aid: Aid(packet), aux: packet.Sender);
        NebulaModAPI.MultiplayerSession.Network.SendPacket(packet);
    }

    private static int Aid(BarrierPacket packet)
    {
        return Events.Aid(packet.Sender, packet.Id);
    }

    private static int Planet()
    {
        return GameMain.localPlanet?.id ?? 0;
    }
}

public class BarrierPacket
{
    public int Id { get; set; }
    // v2: the sender's client index and Stopwatch nanoseconds when it sent the barrier
    public int Sender { get; set; }
    public long TSendSw { get; set; }
}

[RegisterPacketProcessor]
public class BarrierPacketProcessor : BasePacketProcessor<BarrierPacket>
{
    public override void ProcessPacket(BarrierPacket packet, INebulaConnection conn)
    {
        if (IsHost)
        {
            // To all clients, the sender included
            Barrier.Relay(packet);
        }
        Barrier.Reach(packet);
    }
}
