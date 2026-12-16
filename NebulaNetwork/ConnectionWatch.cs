#region

using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using NebulaModel.Logger;
using NebulaModel.Networking;
using UnityEngine;
using WebSocketSharp;

#endregion

namespace NebulaNetwork;

// Lab diagnostic: logs a connection that has gone silent (nothing received for SilentS seconds although the peer
// sends several messages a second while in game), with what the socket layers hold at that moment. After KickS seconds
// of silence it wakes the runtime's socket selector once (a loopback UDP receive) and logs whether data flows again.
internal static class ConnectionWatch
{
    private const float CHECK_INTERVAL = 1f;
    private const double SILENT_S = 3;
    private const double KICK_S = 20;
    private const double REPEAT_S = 30;

    private static float timer;
    private static Socket kickSocket;
    private static readonly byte[] kickBuffer = new byte[1];

    private class State
    {
        public bool Silent;
        public bool Kicked;
        public double LastLogAt;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NebulaConnection, State> states = new();

    public static bool Due()
    {
        timer += Time.unscaledDeltaTime;
        if (timer < CHECK_INTERVAL)
        {
            return false;
        }
        timer = 0;
        return true;
    }

    public static void Check(NebulaConnection conn, string side)
    {
        if (conn == null)
        {
            return;
        }
        try
        {
            var state = states.GetOrCreateValue(conn);
            var quiet = conn.SecondsSinceReceived;
            if (quiet < SILENT_S)
            {
                if (state.Silent)
                {
                    Log.Info($"[stall-watch] {side} {conn.Id}: data again after a silence (kicked {state.Kicked}); {Describe(conn)}");
                }
                state.Silent = false;
                state.Kicked = false;
                return;
            }
            if (!state.Silent)
            {
                state.Silent = true;
                state.LastLogAt = quiet;
                Log.Info($"[stall-watch] {side} {conn.Id}: nothing received for {quiet:F1} s; {Describe(conn)}");
            }
            else if (quiet - state.LastLogAt >= REPEAT_S)
            {
                state.LastLogAt = quiet;
                Log.Info($"[stall-watch] {side} {conn.Id}: still nothing after {quiet:F1} s; {Describe(conn)}");
            }
            if (!state.Kicked && quiet >= KICK_S)
            {
                state.Kicked = true;
                Kick();
                Log.Info($"[stall-watch] {side} {conn.Id}: woke the socket selector at {quiet:F1} s");
            }
        }
        catch (Exception e)
        {
            Log.Warn($"[stall-watch] {side}: {e.GetType().Name}: {e.Message}");
        }
    }

    // A receive on a fresh loopback UDP socket makes the runtime's IO selector thread wake up and poll every socket
    // again; the datagram sent to itself completes that receive.
    private static void Kick()
    {
        if (kickSocket == null)
        {
            kickSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            kickSocket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        }
        kickSocket.BeginReceive(kickBuffer, 0, 1, SocketFlags.None, ar =>
        {
            try
            {
                kickSocket.EndReceive(ar);
            }
            catch (Exception)
            {
                // diagnostic only
            }
        }, null);
        kickSocket.SendTo(kickBuffer, kickSocket.LocalEndPoint);
    }

    private static string Describe(NebulaConnection conn)
    {
        var ws = conn.peerSocket;
        var text = $"ws {ws?.ReadyState}, send in flight {conn.SendInFlight} (last done {conn.SecondsSinceSendDone:F1} s ago), " +
                   $"queued sends {conn.PendingSends}";
        if (ws == null)
        {
            return text;
        }
        text += $", ws inMessage {Field(ws, "_inMessage")}, ws queued messages {Count(Field(ws, "_messageEventQueue"))}";
        var socket = SocketOf(ws);
        if (socket == null)
        {
            return text + ", socket not found";
        }
        int available;
        try
        {
            available = socket.Available;
        }
        catch (Exception e)
        {
            return text + $", socket.Available failed: {e.GetType().Name}";
        }
        var readSem = Field(socket, "ReadSem") as SemaphoreSlim;
        var writeSem = Field(socket, "WriteSem") as SemaphoreSlim;
        return text + $", unread bytes in the kernel {available}, mono read posted {(readSem == null ? "?" : (readSem.CurrentCount == 0).ToString())}" +
               $", mono write sem {(writeSem == null ? "?" : writeSem.CurrentCount.ToString())}, blocking {socket.Blocking}";
    }

    private static Socket SocketOf(WebSocket ws)
    {
        if (Field(ws, "_stream") is NetworkStream stream)
        {
            return typeof(NetworkStream).GetProperty("Socket", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                ?.GetValue(stream) as Socket;
        }
        return (Field(ws, "_tcpClient") as TcpClient)?.Client;
    }

    private static object Field(object target, string name)
    {
        for (var type = target.GetType(); type != null; type = type.BaseType)
        {
            var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (field != null)
            {
                return field.GetValue(target);
            }
        }
        return null;
    }

    private static string Count(object collection)
    {
        if (collection is not ICollection c)
        {
            return "?";
        }
        // Never wait on websocket-sharp's lock from the main thread for long.
        if (!Monitor.TryEnter(c.SyncRoot, 50))
        {
            return "locked";
        }
        try
        {
            return c.Count.ToString();
        }
        finally
        {
            Monitor.Exit(c.SyncRoot);
        }
    }
}
