# Weave params experiment (2026-12-02)

These are the sources behind section 10 of `../PLAN-weave-params.md`. They are evidence, not a build: project files carry a `.txt` suffix, so nothing here is picked up by a solution.

To rerun:

1. Make a tl worktree at main `353b20dc`.
2. In `src/Tl.Core/LibraryView.cs`, add `public ushort FirstBind; public ushort SecondBind;` after `SecondValueIndex` (the struct stays 64 B).
3. Copy `tl-bindexp` to `demos/bindexp` and rename each `*.csproj.txt` to `.csproj`: `BindExp.Gen.csproj` goes in `Gen/`, `BindExp.Patched3.csproj` in `Patched3/`. Put the timelines in `Gen/timelines/`, and move the `loop` and `rebake` copies into their own folders, each with its own `tl.project.json`.
4. Build `Gen` with `-p:EmitCompilerGeneratedFiles=true`, bake the libraries with `tools/Tl.Bake library`, then run `python3 patch3.py <generated TlSystems*.g.cs> Patched3/generated/TlSystemsBindExp_Gen.patched.cs` and copy the generated `Auto` and `Pulses` files beside it.
5. Run the trace (`<dll> act.tlib trace`, with `PULSE_TABLE=0` for the bound pulse) and compare with main on `act-rebaked-player.tlib`. Run `count` under `perf stat -e instructions:u`.

`TlSystemsBindExp_Gen.patched.cs.txt` is the patched output for reference. `sv-resolve` builds against `src/Sv.Columns`. `council1/` holds council member 1's perf scripts. `export DOTNET_ROOT=$HOME/.dotnet PATH=$HOME/.dotnet:$PATH` (SDK 10.0.401).
