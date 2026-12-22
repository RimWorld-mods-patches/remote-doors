<!--
Use this only when the target repository has no issue template of its own
(.github/ISSUE_TEMPLATE/, .github/ISSUE_TEMPLATE.md, CONTRIBUTING). If it has
one, fill that instead and carry these facts into its fields.

Delete these comments and every hint line in angle brackets before you check
the draft. Keep a section heading only when the section has content; the
optional ones are marked.
-->
Title: <feature> <what goes wrong>[ in multiplayer]

## Summary

<One or two short sentences: what breaks and what the player sees, such as a
desync (the two players' games stop matching), a wrong result or an error.>

## Environment

- RimWorld <version> (build <build number>)
- Downloadable content (DLC): <none, or the list>
- Operating system: <name and version>
- Mods, in load order (the smallest list that reproduces it):
  1. Harmony (`brrainz.harmony`), version <x.y.z.w>,
     Workshop [2009463077](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077),
     updated <YYYY-MM-DD>
  2. Core
  3. Multiplayer (`rwmt.Multiplayer`), build <date>+<commit>:
     from the [integration release](https://github.com/RimWorld-mods-patches/Multiplayer/releases/tag/integration-latest),
     download `Multiplayer-mod-integration.<date>+<commit>.zip`
  4. Multiplayer Compatibility (`rwmt.MultiplayerCompatibility`), build <date>+<commit>:
     from the [integration release](https://github.com/RimWorld-mods-patches/Multiplayer-Compatibility/releases/tag/integration-latest),
     download `Multiplayer-Compatibility-integration.<date>+<commit>.zip`
  5. <Mod name> (`<packageId>`), version <x.y.z, or "no version number">,
     Workshop [<id>](https://steamcommunity.com/sharedfiles/filedetails/?id=<id>),
     updated <YYYY-MM-DD>

<Keep Multiplayer and Multiplayer Compatibility only when the bug needs them.>

## Savegame

<Attach a zip of a save made with exactly the environment above. Set the
colony up only for this bug and remove everything extra: if two colonists are
needed, there are exactly two. Say what is in it. Only if there is no save,
write "No savegame:" and the reason.>

## Steps to reproduce

<Numbered. For multiplayer bugs, start each step with "Host:" or "Client:".>

1. <step>
2. <step>

## Expected and actual

**Expected:** <what should happen>

**Actual:** <what happens>

## Evidence

<One plain sentence first. Then our automated test case ID and result, the
command that runs the test suite, and a trimmed log or desync trace in a code
block. Fold a long log in <details> with a <summary> line.>

## Cause

<Optional. One plain sentence first. Then the file and method, and why it
goes wrong, for example it runs interface code that changes game state, or it
reads the viewed map during a tick (one step of the game simulation).>

## Suggested fix

<Optional. The smallest change, and an offer of a pull request when we can
make one.>

## Links

<Optional. Only public links that matter for this issue, such as our compat
pull request or our automated test suite. No Multica links.>
