# SWARM.md — swarm protocol for this repo

How the orchestrator (main session) runs subagents on Bus Simulator work.
Spawn rule first, because everything else hangs off it:

**Every subagent is spawned with `model = "opencode/deepseek-v4.1-flash-free"`
(DeepSeek V4.1 Flash Free).** Always explicit — never inherit the session
model.

Quota fallback: if DeepSeek hits its free-usage limit mid-wave, workers may
run on the session model (`opencode/muse-ember-1.1-free` on this machine)
ONLY with a ledger ruling + user awareness; revert to DeepSeek when quota
durably returns.

Dead workers can leave orphaned uncommitted diffs with no report — the
replacement worker must review-and-verify such diffs before trusting them
(never discard blindly, never trust blindly).

## 1. When to swarm

- 3+ failing suites, or 2+ independent workstreams (debug + cleanup,
  loader + boot, map + world).
- Each agent gets one problem domain, disjoint files, one clear goal.
- Never swarm shared state: do not run multiple implementers on the same
  files, and never let one agent's build race another's edit.

## 2. Roles

- **Orchestrator** (main session): owns the plan, the ledger, builds,
  commits, final verification, and the report to the user. Never trusts an
  agent's "done" without its own run.
- **Implementer subagents**: edit code in their domain, write a report file,
  return a 4-line status. They do not commit and (by default) do not build.
- **Reviewer subagents** (optional, for big waves): read the diff, return
  verdicts. The review never replaces the orchestrator's test run.

## 3. Dispatch contract

Every subagent prompt carries:

1. The repo path and branch it works in.
2. The exact files to read first, with the line numbers that matter.
3. The verified facts (log lines, exception text, file counts) — never
   "go figure it out".
4. The required changes, including what must NOT change.
5. Constraints: English only; no build/run; no commit; no editor GUI;
   no other files.
6. The report contract (see §4).

Wave pattern (1 message = parallel):

```text
subagent(general, model="opencode/deepseek-v4.1-flash-free", background=true, "Task 1 scope...")
subagent(general, model="opencode/deepseek-v4.1-flash-free", background=true, "Task 2 scope...")
subagent(general, model="opencode/deepseek-v4.1-flash-free", background=true, "Task 3 scope...")
```

All three in one response = they run concurrently. One per response =
sequential (only use that when a later task depends on an earlier one's id
or output).

## 4. Report contract

Each implementer writes its report in the EXECUTING tree — worktree:
`<tree>/.superpowers/map-wave/task-N-report.md`; main-tree work:
`.superpowers/sdd/bs-swarm/task-N-report.md` — and returns only:

```text
Status: DONE | DONE_WITH_CONCERNS | BLOCKED
Files: <files touched>
Summary: <one line>
Concerns: <one line, or "none">
```

Full detail lives in the report file, never in the return message — the
return message is re-read on every later turn, the report is not.

## 5. Integration (orchestrator only)

1. `git diff --stat` + read the diff of every touched file.
2. `dotnet build game/BusSimulator.csproj` — must be 0 warnings.
3. Full headless suite via the real Godot console exe (see §7).
4. When loader/map code changed, the real-content suite (`--scs=...`) is
   part of integration — not optional (see §7).
5. Revert import noise before committing (`godot --import` rewrites e.g.
   `game/icon.svg.import`; check `git status` for files no worker owns).
6. UI changes need the screenshot set + review (AGENTS.md §0) before
   "done".
7. Grey-area fixes the agents flagged go to the ledger, not into scope
   creep.
8. One Conventional Commit per logical change on `main`, authored as
   `RohanDaCoder <102975537+RohanDaCoder@users.noreply.github.com>`.
9. Report the tally (`N checks, M failed`, exit code) to the user.

## 6. Ledger

`.superpowers/sdd/bs-swarm/progress.md` in the MAIN tree — one line per
task, regardless of where code was edited (worktree or main tree).
Reports live in the executing tree instead (see §4):

```text
Task N: <status> (<short summary>). Build/run: <pending|green|red>.
```

Parking notes (found-but-not-fixed) also go here, so a later wave picks
them up instead of rediscovering them.

## 7. Toolchain (Windows, this machine)

- Godot .NET 4.7.2 via winget `GodotEngine.GodotEngine.Mono`. The `godot`
  alias is a symlink; the mono build resolves `GodotSharp/` from its real
  exe path, so the alias crashes with "Assemblies not found". Always call
  the real console exe:

```powershell
$exe = "C:\Users\User\AppData\Local\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
```

- Canonical checks (AGENTS.md §1):

```powershell
dotnet build game/BusSimulator.csproj
& $exe --headless --path game --import
& $exe --headless --path game res://tests/test_scene.tscn
& $exe --headless --path game res://tests/test_scene.tscn -- "--scs=C:/Users/User/Documents/Euro Truck Simulator 2/mod"
```

- Python on this machine: use `py` (uv-managed CPython 3.14); bare
  `python`/`python3` resolve to the Microsoft Store stub and fail.
- Throwaway probe projects live under `%TEMP%\opencode\hashprobe*` —
  never in the repo.

## 8. Worktrees

- Debug and small waves run on `main` in the main tree.
- Feature waves run in `.worktrees/<name>` on `feature/<name>`; the dir is
  gitignored, baseline must be verified green before agents dispatch.
- The user may already have the worktree set up; reuse it, never duplicate.

## 9. Hard rules (from AGENTS.md, non-negotiable)

- English only, everywhere.
- Every game-visible change ships screenshots; internal fixes ship the
  suite tally.
- Never open the Godot editor GUI from an agent session.
- One purpose per file; typed C#; `GameLog` is the only log path.
- Reference fixes by `file_path:line_number` in reports and messages.
- A fresh subagent per task. Implementers never spawn subagents.

## 10. Failure patterns seen so far (2026-12-13)

- `TestRunner` `async void _Ready` + no try/catch = one throwing suite
  hangs the whole gate (no Quit, no tally). Every suite boundary must be
  exception-safe; the tally prints from `finally`.
- A test reading a live-owned file (`GameLog`'s open writer) must open with
  `FileShare.ReadWrite | FileShare.Delete`; `File.ReadAllText` cannot
  coexist with an existing write handle on Windows.
- Rewriting a fixture dir while a `ScsContent` handle is open fails on
  Windows; close the set first, restore after.
- Vendored TruckLib `Dictionary.Add` on a UID present in both `.aux` and
  `.base` throws `ArgumentException` and takes the whole map down on real
  BSN content. The map reader must be tolerant per sector: last copy wins,
  argument errors drop the sector, never the map.
- The first hard crash you fix is rarely the last: re-run the real-content
  suite after every reader patch and read the new stack, not the old one.
- Orphaned-diff pattern: a worker dies on quota mid-edit, leaving an
  uncommitted diff and no report — verify by probe/replication, then
  keep/repair/revert per evidence (never blind-discard, never blind-trust).
- Offline-simulation verification is NOT compile verification: the first
  integration build failed with 7 errors its author predicted — the
  orchestrator `dotnet build` is the compile gate; budget one fix-loop
  round per wave.
- `DirAccess.FileExistsAbsolute` trap: it does not exist in the Godot 4.7
  C# bindings — use `FileAccess.FileExists(path)` (see AGENTS.md §4).
