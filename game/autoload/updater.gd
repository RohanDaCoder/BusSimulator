extends Node
## Updater service (autoload): the launch-time update check and the
## verified self-install of a new build.
##
## Why a static manifest instead of the GitHub API: api.github.com is
## rate-limited (60 requests/hour anonymous) and blocked on some networks,
## while `releases/latest/download/bs_update.json` is a plain HTTPS fetch of
## a static release asset - no auth, no API, no rate limit. release.yml
## writes that manifest with tools/update_manifest.py (asset URL, SHA-256,
## size, notes URL, snooze hours), so the game never talks to the API.
##
## Install model (single-file swap - the export presets embed their .pck
## and the .NET publish output, so one executable IS the whole game):
##   Windows: the running .exe is RENAMED to <exe>.old (a running exe can
##            be renamed, just not deleted), the staged download is copied
##            to the original name, and the next boot deletes the stale
##            .old. No CLI helper, no elevation prompt.
##   Linux:   the running binary is DELETED (POSIX keeps the inode alive
##            for the running process), the staged download is copied to
##            the same path and chmod 755.
## Both then restart into the new file: the exe path is captured at boot
## and the new process spawned directly - NOT via OS.set_restart_on_exit,
## which on Linux re-reads /proc/self/exe and gets "<path> (deleted)"
## after the unlink (found by the end-to-end test; see AGENTS.md §4).
##
## Nothing here may ever crash or block the game: no network, a bad
## manifest, or an unwritable game directory all degrade to "play the
## current version" with the reason in the debug log. The delay file
## (user://bs_update_delay) holds a unix timestamp until which the update
## board stays hidden ("Remind me later").
##
## Dev/verification hooks (like --scs=): `--update-url=<manifest url>`
## overrides the release URL and also lifts the editor/headless guards so
## the flow can be driven end-to-end against a local server;
## `--update-auto` installs a found update without waiting for a click.

const MANIFEST_URL := "https://github.com/RohanDaCoder/BusSimulator/releases/latest/download/bs_update.json"
const DELAY_PATH := "user://bs_update_delay"
const STAGE_PATH := "user://bs_update_staged.bin"
## The release can retune how long "Remind me later" snoozes (hours).
const DEFAULT_DELAY_HOURS := 24
## Windows: where the previous version's executable is parked during a swap.
const OLD_SUFFIX := ".old"
## rwxr-xr-x - GDScript has no 0o numeric literals, so this is decimal.
const EXEC_BITS := 493

signal update_available(info: Dictionary)
signal install_failed(reason: String)

## The available update in parse_manifest()'s shape, {} until a check finds
## one. The update board only opens with this filled.
var info: Dictionary = {}
## Install phase: "" | "download" | "verify" | "apply" (the board polls it).
var phase := ""
var installing := false

var _manifest_url := ""
var _http: HTTPRequest
## The running executable, captured at boot. On Linux get_executable_path()
## is a LIVE /proc/self/exe read - after the swap it would report
## "<path> (deleted)" - so the swap target and the relaunch both use this.
var _exe_path := ""


func _ready() -> void:
        # A download must survive SceneTree.paused - the player can close the
        # board and start driving while the update streams in.
        process_mode = Node.PROCESS_MODE_ALWAYS
        _manifest_url = Game.arg_value("--update-url=")
        _exe_path = OS.get_executable_path()


# ---------------------------------------------------------------------------
# the launch check
# ---------------------------------------------------------------------------

## Fetch the manifest and, if it names a newer version that is not snoozed,
## emit update_available (ui.gd opens the board; --update-auto installs).
func check() -> void:
        _cleanup_stale_old()
        if not _check_allowed():
                return
        var url := _manifest_url if _manifest_url != "" else MANIFEST_URL
        Debug.dlog("[update] checking %s" % url)
        if not _request(url, _on_manifest_done):
                Debug.dlog("[update] cannot start the check - playing on")


## Where self-updates may run at all. The editor binary must never replace
## itself, and CI (headless) must stay offline-deterministic; --update-url
## is the explicit opt-out for both (local end-to-end verification).
func _check_allowed() -> bool:
        if _manifest_url != "":
                return true
        if OS.has_feature("editor") or not OS.has_feature("template"):
                return false
        if DisplayServer.get_name() == "headless":
                return false
        return true


func _on_manifest_done(result: int, code: int, _headers: PackedStringArray,
                body: PackedByteArray) -> void:
        _free_http()
        if result != HTTPRequest.RESULT_SUCCESS or code != 200:
                Debug.dlog("[update] manifest fetch failed (result %d, code %d) - playing on" % [result, code])
                return
        var parsed := parse_manifest(body.get_string_from_utf8())
        if parsed.is_empty():
                Debug.dlog("[update] manifest rejected - playing on")
                return
        if not is_newer(str(parsed["version"]), Game.version()):
                Debug.dlog("[update] up to date (v%s)" % Game.version())
                return
        info = parsed
        if is_delayed():
                Debug.dlog("[update] v%s available, snoozed until %d" % [parsed["version"], delay_until()])
                return
        Debug.dlog("[update] v%s available" % parsed["version"])
        update_available.emit(info)
        if "--update-auto" in Game.args:
                install()


# ---------------------------------------------------------------------------
# manifest parsing + version comparison (pure - the test suite drives these)
# ---------------------------------------------------------------------------

## Validate the manifest and pick this platform's asset. Returns the update
## info {version, url, sha256, size, notes_url, delay_hours} or {} when
## anything is off - a malformed manifest must never install anything.
## Every field is typeof-guarded: JSON hands back Variants (and floats for
## numbers), this project errors on untyped inference.
func parse_manifest(text: String) -> Dictionary:
        var parsed = JSON.parse_string(text)
        if typeof(parsed) != TYPE_DICTIONARY:
                return {}
        var root: Dictionary = parsed
        var version := str(root.get("version", ""))
        if version == "":
                return {}
        var platforms = root.get("platforms", {})
        if typeof(platforms) != TYPE_DICTIONARY:
                return {}
        var platform_key := "windows" if OS.has_feature("windows") else "linux"
        var entry = (platforms as Dictionary).get(platform_key, {})
        if typeof(entry) != TYPE_DICTIONARY:
                return {}
        var e: Dictionary = entry
        var url := str(e.get("url", ""))
        var sha := str(e.get("sha256", "")).to_lower()
        if url == "" or sha.length() != 64 or not sha.is_valid_hex_number():
                return {}
        var size := int(e.get("size", 0))
        if size <= 0:
                return {}
        return {
                "version": version,
                "url": url,
                "sha256": sha,
                "size": size,
                "notes_url": str(root.get("notes_url", "")),
                "delay_hours": maxi(int(root.get("delay_hours", DEFAULT_DELAY_HOURS)), 1),
        }


## True when `remote` is a newer version than `current` ("0.8.0" > "0.7.1",
## "0.10.0" > "0.9.9", "v"-prefixed tags accepted). A pre-release
## ("0.8.0-beta.1") is OLDER than its own release ("0.8.0"); two
## pre-releases compare their suffixes as text, which orders the tags this
## repo uses (beta.1 < beta.2 < rc.1).
func is_newer(remote: String, current: String) -> bool:
        var r := _core_nums(remote)
        if r.is_empty():
                return false
        var c := _core_nums(current)
        if c.is_empty():
                return true
        for i in maxi(r.size(), c.size()):
                var rv: int = r[i] if i < r.size() else 0
                var cv: int = c[i] if i < c.size() else 0
                if rv != cv:
                        return rv > cv
        var rpre := _prerelease(remote)
        var cpre := _prerelease(current)
        if rpre == "" and cpre == "":
                return false
        if cpre == "":
                return false    # remote is a pre-release of the version we run
        if rpre == "":
                return true     # remote is the release of the pre-release we run
        return rpre > cpre


## "v0.7.1-beta.1" -> [0, 7, 1]; [] when the numeric core is malformed.
func _core_nums(v: String) -> PackedInt32Array:
        var core := v.strip_edges()
        if core.begins_with("v") or core.begins_with("V"):
                core = core.substr(1)
        var dash := core.find("-")
        if dash >= 0:
                core = core.substr(0, dash)
        var out := PackedInt32Array()
        for part in core.split("."):
                var p := str(part)
                if p.is_empty() or not p.is_valid_int():
                        return PackedInt32Array()
                out.append(int(p))
        return out


## "v0.7.1-beta.1" -> "beta.1"; "" when there is no pre-release suffix.
func _prerelease(v: String) -> String:
        var core := v.strip_edges()
        var dash := core.find("-")
        if dash < 0:
                return ""
        return core.substr(dash + 1)


# ---------------------------------------------------------------------------
# the snooze file (user://bs_update_delay - a bare unix timestamp)
# ---------------------------------------------------------------------------

func is_delayed() -> bool:
        return delay_until() > int(Time.get_unix_time_from_system())


func delay_until() -> int:
        if not FileAccess.file_exists(DELAY_PATH):
                return 0
        var f := FileAccess.open(DELAY_PATH, FileAccess.READ)
        if f == null:
                return 0
        var raw := f.get_as_text().strip_edges()
        f.close()
        if not raw.is_valid_int():
                return 0
        return int(raw)


## Snooze the update board for `hours` ("Remind me later").
func delay_update(hours: int) -> void:
        var until := int(Time.get_unix_time_from_system()) + maxi(hours, 1) * 3600
        var f := FileAccess.open(DELAY_PATH, FileAccess.WRITE)
        if f != null:
                f.store_string(str(until))
                f.close()
        Debug.dlog("[update] snoozed until %d (%dh)" % [until, maxi(hours, 1)])


# ---------------------------------------------------------------------------
# install: download -> verify -> swap -> restart
# ---------------------------------------------------------------------------

## Install the found update (the board's "Update now"). Progress is polled
## by the board through phase / progress_bytes() / progress_total();
## anything wrong emits install_failed and the board re-enables itself.
func install() -> void:
        if info.is_empty() or installing:
                return
        installing = true
        phase = "download"
        Debug.dlog("[update] installing v%s from %s" % [info["version"], info["url"]])
        if not _request(str(info["url"]), _on_binary_done, STAGE_PATH):
                _fail("Cannot start the download - check your connection and try again.")


func _on_binary_done(result: int, code: int, _headers: PackedStringArray,
                _body: PackedByteArray) -> void:
        _free_http()
        if result != HTTPRequest.RESULT_SUCCESS or code != 200:
                _fail("Download failed (result %d, code %d) - try again." % [result, code])
                return
        phase = "verify"
        if not verify_sha256(STAGE_PATH, str(info["sha256"])):
                _fail("The downloaded file does not match its checksum - try again.")
                return
        phase = "apply"
        var reason := _apply_binary(_exe_path, ProjectSettings.globalize_path(STAGE_PATH))
        if reason != "":
                _fail(reason)
                return
        DirAccess.remove_absolute(ProjectSettings.globalize_path(STAGE_PATH))
        Debug.dlog("[update] v%s installed over %s - restarting" % [info["version"], _exe_path])
        relaunch()


func progress_bytes() -> int:
        if _http != null and phase == "download":
                return _http.get_downloaded_bytes()
        return 0


func progress_total() -> int:
        if _http != null and phase == "download":
                return _http.get_body_size()
        return 0


## SHA-256 of a file (streamed in 1 MiB chunks) as lowercase hex, against
## an expected hex digest. The only trust gate between download and swap.
func verify_sha256(path: String, expected: String) -> bool:
        var f := FileAccess.open(path, FileAccess.READ)
        if f == null:
                return false
        var ctx := HashingContext.new()
        ctx.start(HashingContext.HASH_SHA256)
        const CHUNK := 1 << 20
        while true:
                var chunk := f.get_buffer(CHUNK)
                if chunk.is_empty():
                        break
                ctx.update(chunk)
        f.close()
        return ctx.finish().hex_encode() == expected.to_lower()


## Replace the running executable with the staged download. Returns "" on
## success, otherwise a player-readable reason (the board shows it).
func _apply_binary(target: String, staged: String) -> String:
        if OS.has_feature("windows"):
                # a running exe can be RENAMED but not deleted: park it, then write
                # the new file under the original name (the next boot cleans up)
                var old := target + OLD_SUFFIX
                if FileAccess.file_exists(old):
                        DirAccess.remove_absolute(old)
                var err := DirAccess.rename_absolute(target, old)
                if err != OK:
                        return "Cannot move the running game aside (error %d) - install the new version from the releases page." % err
                err = DirAccess.copy_absolute(staged, target)
                if err != OK:
                        DirAccess.rename_absolute(old, target)    # put it back
                        return "Cannot write the new game file (error %d) - install the new version from the releases page." % err
        else:
                # POSIX keeps the deleted inode alive for the running process: just
                # unlink and write the new file under the same path
                var err2 := DirAccess.remove_absolute(target)
                if err2 != OK:
                        return "Cannot remove the running game file (error %d) - install the new version from the releases page." % err2
                err2 = DirAccess.copy_absolute(staged, target)
                if err2 != OK:
                        return "Cannot write the new game file (error %d) - install the new version from the releases page." % err2
                FileAccess.set_unix_permissions(target, EXEC_BITS)
        return ""


## Windows only: delete the .old binary a previous update left behind. It
## legitimately fails while that older instance is still quitting - the
## next boot simply tries again.
func _cleanup_stale_old() -> void:
        if not OS.has_feature("windows"):
                return
        var old := _exe_path + OLD_SUFFIX
        if FileAccess.file_exists(old):
                DirAccess.remove_absolute(old)


## Restart the game: spawn the (already replaced) binary at the path
## captured at boot, then quit. OS.set_restart_on_exit is unusable here:
## on Linux it re-reads /proc/self/exe, which after the swap resolves to
## "<path> (deleted)" and the exec fails silently.
func relaunch() -> void:
        OS.create_process(_exe_path, [])
        get_tree().quit()


# ---------------------------------------------------------------------------
# HTTP plumbing (one request at a time; the manifest then the binary)
# ---------------------------------------------------------------------------

func _request(url: String, on_done: Callable, download_to := "") -> bool:
        if _http != null:
                _http.queue_free()
        _http = HTTPRequest.new()
        # the manifest is tiny (fail fast); a multi-MB build gets room to
        # finish on slow links (the board shows progress meanwhile)
        _http.timeout = 15.0 if download_to == "" else 300.0
        if download_to != "":
                _http.download_file = download_to
        add_child(_http)
        _http.request_completed.connect(on_done)
        var err := _http.request(url)
        if err != OK:
                Debug.dlog("[update] cannot start request: %s" % error_string(err))
                _free_http()
                return false
        return true


func _free_http() -> void:
        if _http != null:
                _http.queue_free()
                _http = null


func _fail(reason: String) -> void:
        phase = ""
        installing = false
        Debug.dlog("[update] install failed: %s" % reason)
        install_failed.emit(reason)
