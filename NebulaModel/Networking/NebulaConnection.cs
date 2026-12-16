#region

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Text;
using NebulaAPI.Networking;
using NebulaModel.Logger;
using NebulaModel.Networking.Serialization;
using WebSocketSharp;

#endregion

namespace NebulaModel.Networking;

public class NebulaConnection : INebulaConnection
{
    private readonly NebulaNetPacketProcessor packetProcessor;

    private readonly EndPoint peerEndpoint;

    // Temporarily public until refactor finished
    public WebSocket peerSocket { get; private set; }

    private readonly Queue<byte[]> pendingPackets = new();
    private bool enable = true;
    private EConnectionStatus connectionStatus = EConnectionStatus.Undefined;

    public bool IsAlive => peerSocket?.IsAlive ?? false;

    // Liveness bookkeeping (Stopwatch timestamps): when the last message arrived from the peer, and when the last
    // send handed to the socket completed.
    private long lastReceived = Stopwatch.GetTimestamp();
    private long lastSendDone = Stopwatch.GetTimestamp();

    public void MarkReceived() => Interlocked.Exchange(ref lastReceived, Stopwatch.GetTimestamp());

    public double SecondsSinceReceived =>
        (Stopwatch.GetTimestamp() - Interlocked.Read(ref lastReceived)) / (double)Stopwatch.Frequency;

    public double SecondsSinceSendDone =>
        (Stopwatch.GetTimestamp() - Interlocked.Read(ref lastSendDone)) / (double)Stopwatch.Frequency;

    // A send is in flight (handed to the socket, not completed yet) and how many wait behind it.
    public bool SendInFlight => !enable;

    public int PendingSends
    {
        get { lock (pendingPackets) return pendingPackets.Count; }
    }

    public int Id { get; }

    public EConnectionStatus ConnectionStatus
    {
        get => connectionStatus;
        set
        {
            if (value < connectionStatus)
                throw new InvalidOperationException("Connection Status cannot be rolled back to a lower state.");

            connectionStatus = value;
        }
    }

    public NebulaConnection(WebSocket peerSocket, EndPoint peerEndpoint, NebulaNetPacketProcessor packetProcessor)
    {
        this.peerEndpoint = peerEndpoint;
        this.peerSocket = peerSocket;
        this.packetProcessor = packetProcessor;
        this.Id = peerEndpoint.GetHashCode();
    }


    public void SendPacket<T>(T packet) where T : class, new()
    {
        lock (pendingPackets)
        {
            lock (packetProcessor)
            {
                var rawData = packetProcessor.Write(packet); //not-threadsafe
                pendingPackets.Enqueue(rawData);
            }
            ProcessPacketQueue();
        }
    }

    public void SendRawPacket(byte[] rawData)
    {
        lock (pendingPackets)
        {
            pendingPackets.Enqueue(rawData);
            ProcessPacketQueue();
        }
    }

    public bool Equals(INebulaConnection connection)
    {
        return connection != null && ((NebulaConnection)connection).peerEndpoint.Equals(peerEndpoint);
    }

    private void ProcessPacketQueue()
    {
        if (!enable || pendingPackets.Count <= 0)
        {
            return;
        }

        var packet = pendingPackets.Dequeue();
        if (peerSocket.ReadyState == WebSocketState.Open)
        {
            peerSocket.SendAsync(packet, OnSendCompleted);
            enable = false;
        }
        else
        {
            Log.Warn($"Cannot send packet to a {peerSocket.ReadyState} connection {peerEndpoint.GetHashCode()}");
        }
    }

    private void OnSendCompleted(bool result)
    {
        Interlocked.Exchange(ref lastSendDone, Stopwatch.GetTimestamp());
        lock (pendingPackets)
        {
            enable = true;
            ProcessPacketQueue();
        }
    }

    public static bool operator ==(NebulaConnection left, NebulaConnection right)
    {
        return Equals(left, right);
    }

    public static bool operator !=(NebulaConnection left, NebulaConnection right)
    {
        return !Equals(left, right);
    }

    public override bool Equals(object obj)
    {
        if (obj is null)
        {
            return false;
        }

        if (ReferenceEquals(this, obj))
        {
            return true;
        }

        return obj.GetType() == GetType() && ((NebulaConnection)obj).peerEndpoint.Equals(peerEndpoint);
    }

    public override int GetHashCode()
    {
        return peerEndpoint?.GetHashCode() ?? 0;
    }
}
