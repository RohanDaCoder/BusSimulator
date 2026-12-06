extends Node
## Multiplayer stub (autoload) - the netcode skeleton for the planned
## multiplayer mode (see AGENTS.md roadmap). High-level ENet API following
## the godot-multiplayer skill: host/join from the command line, connection
## signals printed for the two-instance headless smoke test:
##
##   godot --headless --path game -- --host > server.log 2>&1 &
##   sleep 2
##   godot --headless --path game -- --join 127.0.0.1 > client.log 2>&1
##
## Gameplay replication (MultiplayerSpawner/MultiplayerSynchronizer on the
## bus, host-authoritative traffic) is intentionally NOT wired yet: the
## game is single-player until the initial implementation is stable.

const DEFAULT_PORT := 24565
const MAX_PLAYERS := 8

signal session_started(role: String)
signal session_failed(reason: String)

var active := false


func _ready() -> void:
	var args := OS.get_cmdline_user_args()
	multiplayer.peer_connected.connect(func(id: int) -> void:
		print("net: peer_connected ", id))
	multiplayer.peer_disconnected.connect(func(id: int) -> void:
		print("net: peer_disconnected ", id))
	multiplayer.connected_to_server.connect(func() -> void:
		print("net: connected_to_server"))
	multiplayer.connection_failed.connect(func() -> void:
		print("net: connection_failed"))
	multiplayer.server_disconnected.connect(func() -> void:
		print("net: server_disconnected"))
	if "--host" in args:
		host()
	elif "--join" in args:
		var i := args.find("--join")
		join(args[i + 1] if i + 1 < args.size() else "127.0.0.1")


func host() -> bool:
	var peer := ENetMultiplayerPeer.new()
	var err := peer.create_server(DEFAULT_PORT, MAX_PLAYERS)
	if err != OK:
		push_error("net: cannot host on port %d: %s" % [DEFAULT_PORT, error_string(err)])
		session_failed.emit(error_string(err))
		return false
	multiplayer.multiplayer_peer = peer
	active = true
	print("net: hosting on port ", DEFAULT_PORT)
	session_started.emit("host")
	return true


func join(address: String) -> bool:
	var peer := ENetMultiplayerPeer.new()
	var err := peer.create_client(address, DEFAULT_PORT)
	if err != OK:
		push_error("net: cannot join %s: %s" % [address, error_string(err)])
		session_failed.emit(error_string(err))
		return false
	multiplayer.multiplayer_peer = peer
	active = true
	print("net: joining ", address, ":", DEFAULT_PORT)
	session_started.emit("client")
	return true


func leave() -> void:
	multiplayer.multiplayer_peer = OfflineMultiplayerPeer.new()
	active = false
	print("net: left session")
