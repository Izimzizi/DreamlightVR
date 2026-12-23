# DreamlightVR: working notes

A VR mod for Disney Dreamlight Valley (formerly DDV-VR), our own code; MIT licence (`LICENSE`), copyright "Izimzizi and contributors" (no real
names). `LICENSES README.txt` (the third-party parts) ships in the release zip. **The user's open tasks are in `TODO.md`** (local only, git-ignored; never commit it). Bug
reports and requests from others are GitHub issues.

## Setup

- The game is at `E:\SteamLibrary\steamapps\common\Disney Dreamlight Valley` (`GameDir` in `Directory.Build.props`).
- Unity 6000.0.62f1 IL2CPP, BepInEx 6 be.788, Rewired 1.1.63. Interop assemblies are in `<game>\BepInEx\interop`.
- The user plays on a **Steam Frame over Steam Link**, with SteamVR as the OpenXR runtime. ViGEm support was removed.

## Build / test

- `cd DreamlightVR && dotnet build -c Release -nologo -o build`, then copy `build\DreamlightVR.dll` to `<game>\BepInEx\plugins\DreamlightVR\`.
- Logs: `<game>\BepInEx\LogOutput.log`; the game's own log is `%USERPROFILE%\AppData\LocalLow\Gameloft\Disney Dreamlight Valley\Player.log`.
- Config: `<game>\BepInEx\config\dreamlightvr.cfg` (the old `ddv.vr.cfg` is taken over once, on the first start).
- Release zip: `powershell -File tools/package.ps1` → `dist/`.
- Repo checks (CI runs the same): `pwsh -File tools/check.ps1 [-Base origin/main]`. CI is `.github/workflows/ci.yml`; releases are made by hand (`CONTRIBUTING.md` > Releasing).

## Test builds

Every install costs the user a headset session, so builds are few and each one answers as much as it can.

- **One recording tour per feature.** Collect every unknown of the feature first, then ship one build that only
  records them all, with one route for the user to walk and one file to send back. Not one build per unknown.
- **Recorders ride along afterwards.** A later feature build may carry recording code for the next step's unknowns.
  A recorder only writes to the log or a file and never changes behaviour; it is removed once its data is in.
- **Tuning is not guessing.** Sizes, distances, timings and positions ship with live sliders in the VR settings and
  are tuned in the headset in the same session; the chosen values are then baked in as defaults and the temporary
  sliders removed. No build per tweak.
- **Guessing stays banned** for how the game behaves and what its data holds: read the game's code or record it first.
- **A way back.** A VR form that replaces a flat game menu has a setting that brings the flat menu back, and falls
  back to it by itself when it fails, so a half-working build never blocks play.
- **One build per list.** Collect the user's feedback as a list and answer it with one build.
- **A test route with each build:** at most ten lines, in walking order, saying which parts are unproven.

## Rules from the user

- The code is our own: written from how the game works, never copied from another mod. Behaviour may change
  when the VR way is better; removed settings go under `Removed` in the changelog.
- Controllers are auto-detected: Steam Frame controllers get the Frame layout, Quest/Index controllers their own
  column in `Layouts.cs`. Both are in `FRAME_LAYOUT.md`.
- In Frame mode the grips are reserved for VR interaction (grabbing).
- No polling for things that don't change mid-game (e.g. controller type comes from an event).
- When the user lists problems, collect the whole list before starting fixes.
- Don't guess. When a fix depends on data you don't have (runtime meshes, poses, skin weights, what the user sees),
  record that data first (log or file dump) and fix from it, the way `Test builds` above says. Never ship
  a guessed fix alongside, and never chain guess-and-test rounds: they waste the user's time and tokens.
- VR UI follows the game's own flat UI: `docs/DESIGN_LANGUAGE.md` is the single source (palette, fonts, frames,
  components, motion). One design language in one place (`UiLook`), shared settings; no colour outside that palette.
- Releases happen only when the user says so: build the zip, the user tests that exact zip, then a draft
  GitHub release with it (CONTRIBUTING.md > Releasing). Versions are our own semver, set only in
  `Plugin.Version`.

## Reading the game's code (set up, use it)

Read the game's code before guessing at a fix or feature that depends on how the game works. This is how the eye
mismatches were fixed (#14). Everything lives in `.decomp/`, which is git-ignored, never committed and local to
this PC. If the game updates, re-run the tools.

- **Decompiled C# (IL2CPP):** dumps from Cpp2IL `2022.1.0-pre-release.21` (the game's metadata is v31, which
  Il2CppDumper doesn't support).
  - `.decomp/cpp2il/isil/IsilDump/<assembly>/<namespace>/<Type>.txt` holds the disassembly of every method,
    with named calls and string literals.
  - `.decomp/cpp2il/cs/DiffableCs/...` holds class outlines with field offsets, to match `[reg+0xNN]` in the
    dumps.
  - To re-run (about 25 s): `.decomp/cpp2il/Cpp2IL-2022.1.0-pre-release.21-Windows.exe --game-path "<game>"
    --output-as isil` (or `diffable-cs`) `--output-to <dir>`.
- **Shaders:** AssetRipper 2.0 is in `.decomp/assetripper/app`.
  - `.decomp/assetripper/export` holds `globalgamemanagers.assets`, where the game's hidden render shaders live
    (e.g. `Hidden/SkyPrePass`, `Hidden/Disney/FogBlend`), exported as YAML.
  - Run it headless: `AssetRipper.GUI.Free.exe --headless --port N`. Then send form-encoded POSTs to
    `/Settings/Update` (`ShaderExportMode=Yaml`), `/LoadFolder` (`path=`, a folder holding a copy of the asset
    files) and `/Export/UnityProject` (`path=`).
  - Its "Decompile" shader mode gives only a dummy. Use
    `python -I .decomp/shaders/carve.py <shader>.asset <outdir>` instead, which LZ4-decodes and cuts out the
    DXBC programs. Then disassemble with
    `"C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\fxc.exe" -dumpbin -Fc out.asm sNN.dxbc`.
  - The YAML's `m_MatrixParams` / `m_VectorParams` map `cb0` byte offsets (`m_Index` / 16) to names.
  - Disassembly already done: `.decomp/shaders/`.
- **Lessons:**
  - Patching URP methods with struct arguments breaks them; methods with class arguments are fine.
  - A `unity_*` camera matrix set on a material is ignored. Set it in a postfix on
    `ScriptableRenderer.SetCameraMatrices`.

## Key internals

- The OpenXR bridge is our own (`OwnXR.cs`, `OwnXRInput.cs`, `OwnXRTypes.cs`; the mod calls it through `XR.cs`),
  managed code against the official Khronos `openxr_loader.dll` (in the plugin folder; Apache 2.0). Main thread:
  xrWaitFrame, eyes and hands located at the exact XrTime. Render thread (`GL.IssuePluginEvent`): CopyResource
  into the swapchains, xrBeginFrame / xrEndFrame with what each frame was drawn with. D3D11 only.
  Struct layouts are by hand: an `XrPosef` (all floats) is 4-byte aligned.
- Input: `Controls` reads the VR controllers (+ Frame extras / `SteamPad`). `GameControls` is our own Rewired
  custom controller (made from the game's "Mobile controller" definition, source id 1) with one map per game
  context built from `Layouts` (Frame column + Quest/Index column); values are set in `ReInput.InputSourceUpdateEvent`.
  The game switches our maps with its own (`SetMapsEnabled(state, category)`). Gamepad mode is kept by postfixes on
  the game's `InputDetectionHelper`. `Gestures` and `HapticCues` sit on top.
