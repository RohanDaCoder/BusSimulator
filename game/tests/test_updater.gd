extends TestCase
## Updater service: manifest parsing/validation, version comparison, the
## snooze file, checksum verification and the binary swap - everything that
## runs without a network. The Windows swap branch (park as .old) is
## exercised on Windows runs; this suite covers the POSIX branch everywhere
## else. The launch check itself must stay OFF under headless (the CI gate
## runs offline-deterministic) - that is asserted here too.

const PAYLOAD := "bus simulator update payload"
## sha256(PAYLOAD), cross-checked with `printf ... | sha256sum`
const PAYLOAD_SHA := "79b23d3fe6c0322f12d2e345692f0fd047b58038345ab97e3478e38f2fc45beb"


func run() -> void:
	print("=== updater (manifest, versions, snooze, swap) ===")

	# --- version comparison -----------------------------------------------
	_check("update: newer version detected", Updater.is_newer("0.8.0", "0.7.2"))
	_check("update: same version is not newer", not Updater.is_newer("0.7.2", "0.7.2"))
	_check("update: older version is not newer", not Updater.is_newer("0.7.0", "0.7.2"))
	_check("update: numeric compare, not lexicographic", Updater.is_newer("0.10.0", "0.9.9"))
	_check("update: major bump detected", Updater.is_newer("1.0.0", "0.9.9"))
	_check("update: shorter version zero-padded", Updater.is_newer("0.8", "0.7.9"))
	_check("update: v-prefixed tags compare", Updater.is_newer("v0.8.0", "0.7.2"))
	_check("update: prerelease of a newer version is newer", Updater.is_newer("0.8.0-beta.1", "0.7.2"))
	_check("update: prerelease of the same version is not newer", not Updater.is_newer("0.7.2-beta.1", "0.7.2"))
	_check("update: release beats its own prerelease", Updater.is_newer("0.7.2", "0.7.2-rc.1"))
	_check("update: garbage is never newer", not Updater.is_newer("soon", "0.7.2"))

	# --- manifest parsing + validation ------------------------------------
	var info := Updater.parse_manifest(_manifest({"url": "https://example.com/new",
			"sha256": "cd".repeat(32), "size": 300}))
	_check("update: manifest parses", not info.is_empty())
	_check("update: version read", str(info.get("version", "")) == "0.8.0")
	_check("update: this platform's asset picked", str(info.get("url", "")) == "https://example.com/new")
	_check("update: size coerced from the json float", int(info.get("size", -1)) == 300)
	_check("update: checksum carried", str(info.get("sha256", "")) == "cd".repeat(32))
	_check("update: notes url carried", str(info.get("notes_url", "")) == "https://example.com/notes")
	_check("update: snooze hours carried", int(info.get("delay_hours", 0)) == 24)

	_check("update: garbage json rejected", Updater.parse_manifest("{not json").is_empty())
	_check("update: json array rejected", Updater.parse_manifest("[]").is_empty())
	_check("update: missing version rejected", Updater.parse_manifest('{"platforms": {}}').is_empty())
	_check("update: missing this platform rejected", Updater.parse_manifest(_manifest_missing_self()).is_empty())
	_check("update: short checksum rejected", Updater.parse_manifest(
			_manifest({"url": "u", "sha256": "abcd", "size": 5})).is_empty())
	_check("update: non-hex checksum rejected", Updater.parse_manifest(
			_manifest({"url": "u", "sha256": "zz".repeat(32), "size": 5})).is_empty())
	_check("update: zero size rejected", Updater.parse_manifest(
			_manifest({"url": "u", "sha256": "ab".repeat(32), "size": 0})).is_empty())
	_check("update: empty url rejected", Updater.parse_manifest(
			_manifest({"url": "", "sha256": "ab".repeat(32), "size": 5})).is_empty())

	# --- the snooze file ---------------------------------------------------
	_clear_snooze()
	_check("update: no snooze by default", not Updater.is_delayed())
	_write(Updater.DELAY_PATH, str(int(Time.get_unix_time_from_system()) + 3600))
	_check("update: future timestamp snoozes", Updater.is_delayed())
	_write(Updater.DELAY_PATH, str(int(Time.get_unix_time_from_system()) - 10))
	_check("update: past timestamp does not snooze", not Updater.is_delayed())
	_write(Updater.DELAY_PATH, "not a timestamp")
	_check("update: garbage timestamp does not snooze", not Updater.is_delayed())
	Updater.delay_update(24)
	_check("update: delay_update writes the future",
			Updater.is_delayed() and Updater.delay_until() > int(Time.get_unix_time_from_system()) + 23 * 3600)
	_clear_snooze()

	# --- checksum verification ---------------------------------------------
	var staged := "user://test_updater_payload.bin"
	_write(staged, PAYLOAD)
	_check("update: checksum verifies", Updater.verify_sha256(staged, PAYLOAD_SHA))
	_check("update: checksum is case-insensitive", Updater.verify_sha256(staged, PAYLOAD_SHA.to_upper()))
	_check("update: wrong checksum rejected", not Updater.verify_sha256(staged, "00".repeat(32)))
	_check("update: missing file rejected", not Updater.verify_sha256("user://test_updater_missing.bin", PAYLOAD_SHA))
	_clear_file("test_updater_payload.bin")

	# --- the binary swap (real files; the staged download stands in) --------
	var fake_target := "user://test_updater_game.bin"
	var fake_staged := "user://test_updater_new.bin"
	_write(fake_target, "OLD GAME")
	_write(fake_staged, "NEW GAME")
	var reason := Updater._apply_binary(
			ProjectSettings.globalize_path(fake_target),
			ProjectSettings.globalize_path(fake_staged))
	_check("update: binary swap applies", reason == "")
	var swapped := ""
	var rf := FileAccess.open(fake_target, FileAccess.READ)
	if rf != null:
		swapped = rf.get_as_text()
		rf.close()
	_check("update: swapped file has the new content", swapped == "NEW GAME")
	if OS.has_feature("windows"):
		_check("update: previous binary parked as .old", FileAccess.file_exists(fake_target + ".old"))
	var bad := Updater._apply_binary(
			ProjectSettings.globalize_path(fake_target),
			ProjectSettings.globalize_path("user://test_updater_missing.bin"))
	_check("update: a broken swap reports a reason", bad != "")
	_clear_file("test_updater_game.bin")
	_clear_file("test_updater_game.bin.old")
	_clear_file("test_updater_new.bin")

	# --- the launch-check gate ----------------------------------------------
	# headless (this suite) must never start a network check - the CI gate
	# stays offline-deterministic
	_check("update: no self-update check under headless", not Updater._check_allowed())


# ---------------------------------------------------------------------------
# fixtures
# ---------------------------------------------------------------------------

## A full manifest for both platforms with THIS platform's entry overridden
## by `entry` (bad values exercise the validation paths).
func _manifest(entry: Dictionary) -> String:
	var platforms := {
		"windows": {"url": "https://example.com/win.exe", "sha256": "ab".repeat(32), "size": 100},
		"linux": {"url": "https://example.com/lin", "sha256": "ab".repeat(32), "size": 200},
	}
	var key := "windows" if OS.has_feature("windows") else "linux"
	platforms[key] = entry
	return JSON.stringify({
		"version": "0.8.0",
		"notes_url": "https://example.com/notes",
		"delay_hours": 24,
		"platforms": platforms,
	})


## A manifest that only ships the OTHER platform - nothing for this one.
func _manifest_missing_self() -> String:
	var other := "linux" if OS.has_feature("windows") else "windows"
	return JSON.stringify({
		"version": "0.8.0",
		"platforms": {other: {"url": "https://example.com/x", "sha256": "ab".repeat(32), "size": 9}},
	})


func _write(path: String, text: String) -> void:
	var f := FileAccess.open(path, FileAccess.WRITE)
	f.store_string(text)
	f.close()


func _clear_file(name: String) -> void:
	var d := DirAccess.open("user://")
	if d.file_exists(name):
		d.remove(name)


func _clear_snooze() -> void:
	_clear_file(Updater.DELAY_PATH.get_file())
