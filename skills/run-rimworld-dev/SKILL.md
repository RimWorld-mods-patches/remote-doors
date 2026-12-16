---
name: run-rimworld-dev
description: Run a configured RimWorld mod against an isolated disposable profile, autoload a test save, operate the developer UI or API, and verify behavior from logs. Use for in-game testing, debug actions, runtime faults, and save/reload checks.
---

# Run RimWorld for mod development

Read the consumer's `.rimworld-dev.json` and `.rimworld-dev.md` for active mods,
reset save, scenario setup, and required evidence. Keep usernames out of shared
skills. Resolve the current checkout and its repository-local runtime paths:

```sh
RW_REPO_ROOT="$(git rev-parse --show-toplevel)"
RW_DEV_ENV="$(python3 "$RW_REPO_ROOT/.shared/rimworld-dev-skills/scripts/dev-env.py" --shell)" && eval "$RW_DEV_ENV"
```

Stop if configuration resolution fails. The default app is the current user's
macOS Steam library; export `RW_RIMWORLD_APP` before resolution for another
install. This workflow is macOS-specific; do not run its process/UI commands on
another platform without adapting them to the verified executable.

## Isolate the profile and process

All mutable test state belongs under ignored `.runtime/`, never the user's normal
profile. Do not copy normal user saves. The profile holds disposable `Config/`,
`Saves/`, and mod data. A clone contains the skills, not private runtime
profiles/saves. Prepare and check them with the setup helper:

```sh
python3 "$RW_REPO_ROOT/.shared/rimworld-dev-skills/scripts/setup-dev.py"          # report only
python3 "$RW_REPO_ROOT/.shared/rimworld-dev-skills/scripts/setup-dev.py" --apply  # make changes
```

It reports the game, Docker, every `baseline_mods` entry, the profile's
`ModsConfig.xml`/`Prefs.xml` and the baseline save. `--apply` writes the profile
config from `baseline_mods` (lowercase IDs), ensures `Prefs.xml` starts the game
windowed with every audio bus muted and developer mode on, links this checkout
and missing Workshop items into the game's `Mods/` folder as `dev-<packageId>`,
and downloads GitHub-release mods named in `mod_sources` into `.runtime/mods`. It
reuses any installed copy of a test mod, repoints only a symlink of this mod that
targets another checkout, and never replaces a real folder or edits the normal
profile. Unsubscribed Workshop items are reported with their URL. Run it from the
checkout you are testing; another worktree's run repoints the mod link to itself.
Links in `Mods/` are visible to the normal profile too, but stay inactive unless
enabled there. With Steam running, a linked Workshop item loads twice; launch the
disposable profile without Steam, as below.

When everything else is ready and the baseline save is absent, `--apply` creates
it: it refuses while the disposable profile runs or any game answers on the
RIMAPI port, removes the throwaway `autostart.rws`, launches the profile with
`-quicktest` (a new Crashlanded colony on a random tile), saves it under the
`baseline_save` name through RIMAPI's `POST /api/v1/game/save` with
`wait_for_write` (RIMAPI 2.0.0), which answers once the file is written, checks the
file in this profile, and stops the game it started. Without RIMAPI, create a
developer quick-test colony by hand (main menu **Dev quicktest**), save it as the
baseline name and stop the game before testing. A mod present in `Mods/`
is not automatically active; the profile's `ModsConfig.xml` decides. RIMAPI is
test instrumentation, not a shipped mod dependency.
Optional-mod tests must restore the configured baseline order afterwards
(`setup-dev.py --apply` resets it).

Before building, resetting saves, editing configs, or relaunching, query the exact
disposable process:

```sh
ps -axo pid=,command= | rg -F 'RimWorld by Ludeon Studios' \
  | rg -F -- "-savedatafolder=$RW_PROFILE_DIR" | rg -v '/bin/zsh -c|rg -F'
```

Verify full command lines before sending `kill -TERM` to any exact PID. Repeat
until no matching process remains. Never use `killall` or a name-only match.
macOS may retain the game after its terminal exits; Ctrl-C is not proof it stopped.
Then build through [build-mod](../build-mod/SKILL.md). Only after it stops, restore
the disposable autoload copy without overwriting the immutable reset save:

```sh
cp "$RW_BASELINE_SAVE" "$RW_PROFILE_DIR/Saves/autostart.rws"
mkdir -p "$RW_REPO_ROOT/.runtime/logs"
"$RW_RIMWORLD_APP/Contents/MacOS/RimWorld by Ludeon Studios" \
  -savedatafolder="$RW_PROFILE_DIR" -logFile "$RW_LOG_FILE"
```

Steam need not be running. Retain the launch session and verify exactly one
matching process. Preserve logs needed from the preceding run before relaunching.
Keep `-logFile`; use separate flag/path arguments. The equals-sign form
`-logFile=...` was unreliable in this macOS setup. Check command-line/profile,
loaded-mod list, native autoload message, consumer startup markers and exceptions
in the selected log; visible map readiness alone is insufficient.

App-name/bundle-ID bindings can switch to another running game. Before new UI
sessions, after unexpected screens, and after process exit, verify the disposable
PID/profile and screen again. If it is gone, send no further UI input; the window
may belong to the user's normal game.

## Prefer the API

The API starts after a colony loads, not at the main menu. Use RIMAPI 2.0.0
(RimWorld 1.7 only). Use `localhost` (the
tested macOS listener is IPv6-backed) and bypass proxies. Discover version-specific
routes with `GET /api/v1/dev/endpoints`:

Export `RW_RIMAPI_BASE` before environment resolution to override the default
address/port; shell variables alone are not inherited by the Python helper.

```sh
curl --noproxy '*' --fail --silent --show-error --max-time 4 "$RW_RIMAPI_BASE/api/v1/game/state"
curl --noproxy '*' --fail --silent --show-error --max-time 4 "$RW_RIMAPI_BASE/api/v1/maps"
```

RIMAPI starts listening with a delay: a request sent right after the save loads,
even after a consumer's game-loaded log marker, can be refused. That is normal
startup, not a failure. Before the first action, poll the read-only state route
until it answers with JSON `success: true` and `program_state` `Playing`:

```sh
for i in $(seq 1 36); do
  curl --noproxy '*' --fail --silent --max-time 4 "$RW_RIMAPI_BASE/api/v1/game/state" |
    grep -q '"program_state":"Playing"' && break
  sleep 5
done
```

Treat it as a failure only when the API still hasn't answered after this window
(about 3 minutes), or stops answering mid-run. Then inspect the log and the
process; don't invoke actions blindly.

If every request fails at once (`Failed to connect ... after 0 ms`) even though
the game is up, check whether it listens: `lsof -nP -iTCP:<port> -sTCP:LISTEN`.
When it listens but the requests still fail, the agent's command sandbox is
probably blocking local network access. Rerun the requests with network
permission instead of restarting the game.

Read [use-rimapi](../use-rimapi/SKILL.md) before invoking
a debug action. Prefer its checked runner for supported methods; require fresh
completion/failure evidence for queued generation. HTTP success proves invocation
only. Backgrounding/locking can delay requests: foreground the verified test game
and retry a read-only request. Inspect effects before retrying a timed-out POST.

Useful routes: `game/state`, `version`, `maps`, `map/pawns?map_id=ID`,
`colonists/positions`, `map/terrain?map_id=ID`, and POST `camera/screenshot` or
`game/speed?speed=0|1|2|3`, under `/api/v1`. Check HTTP and JSON `success`;
use snake_case keys and send `{}` plus JSON content type for otherwise bodyless
POSTs so Content-Length is present. Map/pawn edits and dev endpoints are God Mode
mutations, not read-only diagnosis. The tested `game/save` route produced a null
reference; prefer native save/load UI or a consumer's dedicated action.

After arrival/reload, re-query maps, target pawns, and pause state. Resolve the
actual target map; never assume map 0 or `Find.CurrentMap` is the encounter.
Verify audits and screenshots target it. Explicitly resume for tick-based
lifecycle/movement checks and pause before inspection. Consumer notes define
which actions keep a hostile map loaded and which markers establish acceptance.

## UI fallback and verification loop

Use Computer Use bound to `ludeon.rimworld`, then confirm the disposable window.
Unity exposes little accessibility information. For an unsupported API action:
press `slash`, type the exact label, then `Tab` and `Return` only when a single
result is confirmed. Refresh state/screenshot before the next input. Use English
keyboard input; coordinates were unreliable with Retina scaling. `grave` toggles
developer logs, `F8` toggles map/world, `space` pauses, and `1`/`2`/`3` set speed.
Inspect file logs before closing an automatic error overlay. Refresh UI state if
Computer Use reports the user changed apps.

Loop: resolve config → verify stopped → build/test → restore baseline → launch
one process → confirm loaded mods/startup → invoke → await consumer evidence →
recheck map/pause → runtime assertions → stop before the next edit/build.
Never substitute a screenshot, API invocation result, or stale log event for the
consumer's generation, initialization, lifecycle, reload, and error assertions.
