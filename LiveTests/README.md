# Remote Doors live tests

Remote Doors' suite for the [RimWorld live-test harness](https://github.com/RimWorld-mods-patches/rimworld-livetests).
The runner starts two muted RimWorld 1.7 games with throwaway profiles, a host and a client in one Multiplayer game,
drives them through RIMAPI and the test mod's actions, and writes a report. After each step both games must report the
same: the ticks at which a door opened or closed, power came or went and a trap was stepped on or exploded, and the hit
points of everything around it.

| Path | What it is |
|---|---|
| `Runner/` | The suite, registered in `RemoteDoorsSuites.cs` |
| `TestMod/RemoteDoorsActions.cs` | The layout with battery, switch and conduits, enemies, a prisoner, breakdowns, the bullet, and the event log |
| `TestMod/RunUntilActions.cs` | Runs the game until something happens and pauses it then, or gives up after a number of ticks; from Multiplayer Compatibility, which has no such limit |
| `livetests.proj` | The harness pin (repository, version, commit) and this repo's settings |
| `livetests-wrapper.targets` | The harness's wrapper, copied unchanged |
| `livetests.json` | The mods of a run: Remote Doors is this repo's own, Multiplayer comes from the fork's `integration-latest` release |

## Cases

| Case | What it checks |
|---|---|
| `RD-join` | Host and join |
| `RD01` | A door that gets power opens and stays open |
| `RD02` | The power goes: the door closes within 16 ticks; with a colonist in the doorway, only after they left, and an animal pen behind it is enclosed again although the door is still open |
| `RD03` | Without power a colonist opens the door by hand; "hold open" keeps it open until power came and went |
| `RD04` | A client joins between the power cut and the door's closing: it closes as soon as without the join |
| `RD05` | A powered door breaks down and closes |
| `RD06` | A powered door is a free way through: an animal pen behind it counts as open, and a prisoner finds the way out and leaves the map. After the power cut the pen is enclosed and the prisoner stays |
| `RI01` | An enemy walks over a powered IED; nothing explodes |
| `RI02` | The same without power: it explodes and hurts the enemy |
| `RI03` | The power goes while an enemy stands on an IED: it explodes only when the enemy steps on it again |
| `RI04` | A bullet sets off a powered IED |
| `RI05` | A client joins with a powered and an armed IED: only the armed one explodes |
| `RI06` | The loaded definitions of all four IED types: each is a remote IED, uses power, can explode and reacts to bullets and arrows |

The four IEDs share one class and differ only in their definitions, so the other cases use the high-explosive one.

When a player joins, everyone loads the game, also the host. A value the mod forgets to save is then wrong on both peers
alike, so `RD04` also limits the time the door may take.

## Building and running

Build the mod and package it, then build the runner. Without a local `dotnet`, run both in the .NET SDK container:

```sh
docker run --rm -v "$PWD":/mod -v rimworld-nuget:/root/.nuget/packages -w /mod \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet build Source/RemoteDoors/RemoteDoors.csproj -c Release
mkdir -p artifacts/mod/RemoteDoors && cp -R 1.6 About Languages LoadFolders.xml LICENSE NOTICE artifacts/mod/RemoteDoors/
docker run --rm -e GH_TOKEN -v "$PWD":/mod -v rimworld-nuget:/root/.nuget/packages \
  -v rimworld-livetests-cache:/root/.cache/rimworld-livetests -w /mod mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet msbuild LiveTests/livetests.proj -t:Bundle -p:LiveTestsMods=/mod/artifacts/mod/RemoteDoors \
  -p:LiveTestsStamp=local -p:LiveTestsOutput=/mod/artifacts/livetests-downloads
```

`Bundle` writes a self-contained runner for Windows and for both kinds of Mac (a zip only to keep the executable bit).
Unzip the one for this machine and run it; its bundle already holds Remote Doors and Multiplayer:

```sh
./remote-doors-livetests
./remote-doors-livetests --help
```

To use a local Multiplayer build, add its folder to `LiveTestsMods`, separated by `;`. To change the harness and this
suite together, set `LiveTestsHarnessSource` to a harness checkout.
