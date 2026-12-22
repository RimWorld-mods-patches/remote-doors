# Example: Nice Health Tab 1.7 changes settings for one player only

A finished draft from a real finding, our automated `nice-health-tab` test
suite in Multiplayer-Compatibility. The mod has no public repository, so the
draft went to a person to post on the Workshop page. A GitHub version would be
the same text with the repository's template, if it has one.

Notes on choices made here:

- Title: the feature first, the problem second, and `in multiplayer` because
  the bug needs multiplayer.
- Terms explained once: Multiplayer (MP), desync, sync method, Harmony prefix.
  No idioms, and no word with two readings: "turn on the checkbox", not "tick
  the box", since "tick" also means one step of the game.
- Steps say which player acts. Code names appear only in backticks, mainly in
  Evidence and Cause, which each open with one plain sentence.
- The "Environment" lines come from the installed files: `Version.txt`,
  each mod's `About/About.xml` and `About/Manifest.xml` (versions), and
  `timeupdated` in `steamapps/workshop/appworkshop_294100.acf` (update
  dates). Workshop IDs are links. Our Multiplayer build links its GitHub
  release page and names the exact file that was tested, so a reviewer can
  install the same mods. Multiplayer Compatibility is left out because this
  bug does not need it. Nice Health Tab has no version number of its own.
- The save is attached, holds exactly what the steps need (two surgeries, so
  one can be dragged above the other), and the Savegame section says so.
- The draft sits in a fence of four backticks, so a code block inside it
  would not close the fence.

---

````markdown
Title: Health tab settings change only one player's game in multiplayer

## Summary

With the Multiplayer (MP) mod on RimWorld 1.7, four health tab controls change one player's game only.
Only the player who clicks sees the change.
The two players' games then stop matching, which MP calls a desync.

## Environment

- RimWorld 1.7.5041 rev1065
- Downloadable content (DLC): none
- Operating system: Windows 11
- Mods, in load order:
  1. Harmony (`brrainz.harmony`), version 3.0.5.0,
     Workshop [2009463077](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077),
     updated 2026-12-12
  2. Core
  3. Multiplayer (`rwmt.Multiplayer`), build 20261206+457e0f2:
     from the [integration release](https://github.com/RimWorld-mods-patches/Multiplayer/releases/tag/integration-latest),
     download `Multiplayer-mod-integration.20261206+457e0f2.zip`
  4. Nice Health Tab (`Andromeda.NiceHealthTab`), no version number,
     Workshop [3328729902](https://steamcommunity.com/sharedfiles/filedetails/?id=3328729902),
     updated 2026-12-12

## Savegame

The attached `nice-health-tab-self-tend.zip` holds one save made with exactly these mods.
The colony has one colonist and nothing else.
The colonist has self-tend off and two surgeries waiting.
Load it in single player to check the mods, or host it to reproduce the bug.

## Steps to reproduce

1. Host: host the attached save as a multiplayer game.
2. Client: join the game.
3. Client: select the colonist and open the Health tab.
4. Client: turn on the self-tend checkbox.
5. Host and client: look at the self-tend checkbox.

The same happens with three more controls.
The medicine row in the Icons style is one.
The pause button on a surgery is another.
Dragging the second surgery above the first is the last.

## Expected and actual

**Expected:** both players see self-tend turned on.

**Actual:** only the client sees it turned on. The host still has it off.

## Evidence

Our automated two-player tests show the four controls change one game only.

| Test case | Control | Host keeps | Client has |
| --- | --- | --- | --- |
| NHT01 | Self-tend checkbox, `NHTSync.SetSelfTend` | `selfTend` False | `selfTend` True |
| NHT02 | Medicine row, `MedicalCareUtility.MedicalCareSetter` in `OverviewTabWidget.DrawMedicineRow` | `medCare` Best | `medCare` NoMeds |
| NHT05 | Surgery pause, `NHTSync.SetBillSuspended` | `suspended` false | `suspended` true |
| NHT05 | Surgery drag, `NHTSync.ReorderMedicalBills` | old order | new order |

Three other controls change both games, which shows the tests work.
They are the Legacy-style medicine dropdown, the food policy, and adding or deleting surgeries.

The test suite linked below runs as `multiplayer-compat-livetests --suite nice-health-tab`.
We ran it twice, with the same result both times.

## Cause

The 1.7 build no longer tells MP which of its methods to run on both players.
The 1.6 folder ships `0MultiplayerAPI.dll` and registers the `NiceHealthTab.NHTSync` methods as sync methods (methods MP runs on every player's game).
The 1.7 folder has no `0MultiplayerAPI.dll` and registers nothing.
The new health tab also adds a Harmony prefix (code that runs before a game method) to `HealthCardUtility.DrawPawnHealthCard`.
That prefix stops the game's own method from running.
So `HealthCardUtility.DrawOverviewTab`, where MP watches `medCare` and `selfTend`, never runs.

## Suggested fix

Ship the Multiplayer application programming interface (API) again for 1.7.
With it, register `NHTSync.SetSelfTend`, `SetBillSuspended`, `ReorderMedicalBills` and `SetAutoExtract` as sync methods.
Send the medicine row change through the same kind of synced call.
We are glad to test a build, or to send the change if the source is public.

## Links

- Our two-player test suite for this mod: https://github.com/RimWorld-mods-patches/Multiplayer-Compatibility/pull/11
````
