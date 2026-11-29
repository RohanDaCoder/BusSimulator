# CI Build (GitHub Actions + game-ci)

The workflow at `.github/workflows/build.yml` runs the EditMode tests and builds a
Windows x64 player using [game-ci](https://game.ci). Versions verified 2026-11-29:
`game-ci/unity-builder@v4`, `game-ci/unity-test-runner@v4`, `actions/checkout@v7`,
`actions/cache@v6`, `actions/upload-artifact@v7`.

## 1. Get a Unity Personal license file (one time, any OS)

1. Install [Unity Hub](https://unity.com/download) on any machine and sign in with the
   Unity account you will use for CI.
2. Hub → Preferences (⚙) → **Licenses** → **Add** → choose the free **Personal**
   license. You must actually click Add so the `.ulf` file is written.
3. Copy the license file:
   - Windows: `C:\ProgramData\Unity\Unity_lic.ulf`
   - macOS: `/Library/Application Support/Unity/Unity_lic.ulf`
   - Linux: `~/.local/share/unity3d/Unity/Unity_lic.ulf`
4. You can sign out of the Hub afterwards — that is how a Personal seat is returned;
   the file itself is not machine-tied.

## 2. Add the secret

Repository → **Settings → Secrets and variables → Actions → New repository secret**:

| Name | Value |
| --- | --- |
| `UNITY_LICENSE` | the full XML content of your `.ulf` file |

(Professional serials instead use `UNITY_EMAIL` + `UNITY_PASSWORD` + `UNITY_SERIAL`.)

## 3. Enable push builds

The workflow deliberately stays quiet (jobs skip) until it can succeed, so your first
pushes don't show red ❌ builds. To enable push-triggered runs:

**Settings → Secrets and variables → Actions → Variables → New repository variable**:

| Name | Value |
| --- | --- |
| `CI_ENABLED` | `true` |

From then on every push to `main` runs tests + build. **Actions → Build & Test → Run
workflow** always works immediately, regardless of the variable — use that for your
first run to confirm everything is green.

## 4. Download the game

Each successful build produces the artifact **`BusSimulator-Windows-x64`**: a zip with
the player `.exe` and data. Download it from the run's Artifacts section, extract,
run. Test results are uploaded on every run (even failures).

## Troubleshooting

- **Jobs show as skipped on push** — `CI_ENABLED` is not set (that is the design).
- **"License expired/invalid"** — Personal licenses periodically need refreshing:
  repeat step 1 and update the secret.
- **Editor image not found for 2022.3.62f2** — rare; set `customImage: unityci/editor:ubuntu-2022.3.62f2-windows-mono-3.x`
  (check available tags at hub.docker.com/r/unityci/editor) on the builder step.
- **Faster builds** — the `Library` folder is cached with `actions/cache`; first run is
  the slow one.

## Switching to IL2CPP (optional, matches the original game)

The original ships IL2CPP. This scaffold defaults to **Mono**, because that is what the
default game-ci Windows image builds with no extra setup. To switch:

1. Unity: **Edit → Project Settings → Player → Other Settings → Scripting Backend** →
   **IL2CPP** (or delete the `Standalone: 0` override in
   `ProjectSettings/ProjectSettings.asset` and remove the Mono guard in
   `Assets/_BusSim/Editor/ProjectGuarantee.cs`).
2. In `.github/workflows/build.yml`, give the builder step:

   ```yaml
   with:
     targetPlatform: StandaloneWindows64
     versioningMethod: None
     customImage: unityci/editor:ubuntu-2022.3.62f2-windows-il2cpp-3.3.0
   ```

   (match the image tag to the current game-ci image version).
3. Expect longer builds; the payoff is AOT performance and closer parity with the
   original binary's behavior.

## Local build (no CI needed)

Unity 2022.3.62f2 → **File → Build Settings → Windows x86_64 → Build**. The scene is
registered automatically by the editor script on first import (`Tools → Bus Simulator →
Validate Project` re-checks it).
