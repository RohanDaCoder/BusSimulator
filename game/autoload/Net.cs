using System;
using System.Linq;
using Godot;
using BusSimulator.Core;

namespace BusSimulator.Autoloads;

/// <summary>
/// Multiplayer stub (autoload) - the netcode skeleton for the planned
/// multiplayer mode (see AGENTS.md roadmap). High-level ENet API following
/// the godot-multiplayer skill: host/join from the command line, connection
/// signals printed for the two-instance headless smoke test:
///
///   godot --headless --path game -- --host &gt; server.log 2&gt;&amp;1 &amp;
///   sleep 2
///   godot --headless --path game -- --join 127.0.0.1 &gt; client.log 2&gt;&amp;1
///
/// Gameplay replication (MultiplayerSpawner/MultiplayerSynchronizer on the
/// bus, host-authoritative traffic) is intentionally NOT wired yet: the
/// game is single-player until the initial implementation is stable.
/// </summary>
public sealed partial class Net : Node
{
    public const int DefaultPort = 24565;
    public const int MaxPlayers = 8;

    [Signal] public delegate void SessionStartedEventHandler(string role);
    [Signal] public delegate void SessionFailedEventHandler(string reason);

    public bool Active;

    public override void _Ready()
    {
        string[] args = OS.GetCmdlineUserArgs();
        Multiplayer.PeerConnected += (long id) => GameLog.Info($"net: peer_connected {id}");
        Multiplayer.PeerDisconnected += (long id) => GameLog.Info($"net: peer_disconnected {id}");
        Multiplayer.ConnectedToServer += () => GameLog.Info("net: connected_to_server");
        Multiplayer.ConnectionFailed += () => GameLog.Info("net: connection_failed");
        Multiplayer.ServerDisconnected += () => GameLog.Info("net: server_disconnected");
        if (args.Contains("--host"))
            Host();
        else if (args.Contains("--join"))
        {
            int i = Array.IndexOf(args, "--join");
            Join(i + 1 < args.Length ? args[i + 1] : "127.0.0.1");
        }
    }

    public bool Host()
    {
        ENetMultiplayerPeer peer = new();
        Error err = peer.CreateServer(DefaultPort, MaxPlayers);
        if (err != Error.Ok)
        {
            GameLog.Error($"net: cannot host on port {DefaultPort}: {err}");
            EmitSignal(SignalName.SessionFailed, err.ToString());
            return false;
        }
        Multiplayer.MultiplayerPeer = peer;
        Active = true;
        GameLog.Info($"net: hosting on port {DefaultPort}");
        EmitSignal(SignalName.SessionStarted, "host");
        return true;
    }

    public bool Join(string address)
    {
        ENetMultiplayerPeer peer = new();
        Error err = peer.CreateClient(address, DefaultPort);
        if (err != Error.Ok)
        {
            GameLog.Error($"net: cannot join {address}: {err}");
            EmitSignal(SignalName.SessionFailed, err.ToString());
            return false;
        }
        Multiplayer.MultiplayerPeer = peer;
        Active = true;
        GameLog.Info($"net: joining {address}:{DefaultPort}");
        EmitSignal(SignalName.SessionStarted, "client");
        return true;
    }

    public void Leave()
    {
        Multiplayer.MultiplayerPeer = new OfflineMultiplayerPeer();
        Active = false;
        GameLog.Info("net: left session");
    }
}
