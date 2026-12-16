# Test rig: checking a build without the headset

The mod's test mode (`[Test] Enabled`, off by default; `TestRig.cs`) runs a script that stands in for the person in
the headset: scripted head and hand poses replace tracking, scripted buttons replace the controllers. It saves what
each eye sees as pictures and writes `Test:` lines to `BepInEx\LogOutput.log` (PASS / FAIL where a thing can be
measured: the armband's top in your view, its text height in mm, nothing flat floating in play, the tablet shown).
The command list is at the top of `TestRig.cs`.

A run, on the PC with the game (only while nobody is playing): if SteamVR (vrserver, vrmonitor, vrcompositor) or
the game is running, stop there and do none of the steps below (step 1 refuses, and the rest must not go on without
it). Run it on the person's own config (only [Test] changed), so the checks see their values.

1. `pwsh -File tools/test-rig/use-null-headset.ps1`: backs up `steamvr.vrsettings` to `dist\test-rig\backup\` and
   turns on SteamVR's null headset (it refuses while SteamVR or the game runs).
2. Back up `BepInEx\config\dreamlightvr.cfg`, then add to it:
   `[Test]` / `Enabled = true` / `Script = <a script in tools\test-rig\scripts>` / `Output = <a folder>`.
3. Start the game through Steam (`steam://rungameid/1401590`). The script presses A until you stand in the valley
   (about 35 s), runs, and quits the game.
4. Look at the pictures (a folder per run) and the `Test:` lines. Each `capture` also saves `NAME_arm.png`: the
   armband's screen cut out of the left eye at its full size, to read its text as drawn. Judge a page only from what
   can be read in that picture, every word and number written down, and anything cut at an edge noted.
5. Put the config back from its backup, then `pwsh -File tools/test-rig/restore-steamvr.ps1`: SteamVR's settings
   back from the newest backup, checked byte for byte. Run it yourself any time SteamVR doesn't find the headset.

What it can't check: how anything feels in the hand, comfort and reach, real tracking, Steam Link and the Frame
controllers.
