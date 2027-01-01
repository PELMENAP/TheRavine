# TheRavine desktop release build

Use a clean checkout of the desired commit, Git, Python 3.10+ and licensed Unity
6000.7.1f1 with the matching desktop IL2CPP module and native toolchain. Build
Windows x64 on Windows and Linux x64 on Linux. Run from the repository root.
Choose a new output directory for each invocation.

```sh
python3 tools/release.py linux ../out-linux --unity /path/to/Editor/Unity
python tools/release.py windows ../out-win --unity "C:/path/to/Editor/Unity.exe"
```

The wrapper exports the clean Git index into a temporary project. Unity runs
`ReleaseBuild.Run` there. The entry point accepts the previous 0.1.0 or current
0.2.0 settings, applies 0.2.0 through PlayerSettings, validates Menu and FirstAct,
requires StrictMode and checks the BuildReport. Temporary settings are restored
in finally. To persist the settings in a working project, use
**Tools/TheRavine/Release/Apply 0.2.0 settings** in the Editor and save the project.
The lighting variant menus are separate.

Only use output from a successful command. The directory contains
`TheRavine-0.2.0-<platform>-x64.zip` and its `.zip.sha256`. Run
`sha256sum -c *.sha256` in that directory. The archive includes build.json
with the Git revision, target, editor, version and build GUID. Unity generates
a new GUID for each build. Extract with executable permissions preserved on Linux.

The unity-tests workflow runs on main, claude/**, release/** and manual dispatch.
The Linux job packages a fresh checkout after Unity succeeds. The unity-gate job
requires both the Player artifact and complete EditMode results. Skipped or
inconclusive tests require a full rerun on suitable hardware. Run performance
tests separately as described in BENCHMARKS.md. Before distribution, run the
Player from a clean user profile, exercise saving, quitting, restarting, switching
worlds and multiplayer, and compare the startup GUID with build.json.
