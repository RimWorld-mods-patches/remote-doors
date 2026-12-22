---
name: report-mod-issue
description: Draft and file a bug report in another RimWorld mod's repository (an "upstream" issue), with a fixed title format, the target repository's own issue template or a nine-section fallback, plain-language rules from WCAG 2.2 Guideline 3.1, redaction and a person's approval before posting. Use whenever a finding belongs to a mod itself rather than to Multiplayer-Compatibility or our own code, for example a mod dropping its Multiplayer API, a mod reading the viewed map during a tick, or any request to "report this upstream", "open an issue on the mod's repo", "draft an upstream issue" or "tell the mod author".
---

# Report a mod issue upstream

**Approval rule:** draft the issue, and file it only after a person approves
it. Upstream issues are public and go out under a personal GitHub account.
Never post first, and never treat silence or an earlier approval of a
different draft as approval.

## 1. Check before drafting

1. **Is it the mod's bug?** File upstream only when the cause is in the mod's
   own code or packaging. A gap in our compat patch is a compat ticket, not an
   upstream issue. Say which one it is and why in one sentence.
2. **Find where reports go.** Read the mod's `About/About.xml` (`url`), the
   Workshop page and the repository. Note forks: the About URL can point to a
   fork with issues turned off while the original repo takes them. If the repo
   that takes issues looks abandoned (no push for years) or the Workshop item
   is published by someone else, name both places in the approval comment and
   let the person choose. If the Workshop page cannot be read (Steam often
   answers HTTP 429), say so in the approval comment and ask the person to
   check it for a source link, a Discord link and existing reports.
3. **No GitHub issues?** If the mod has no public repository or its issues are
   off (Workshop-only mods), still find where reports go (step 2), draft with
   the fallback sections, and post the approval comment (section 5, step 1),
   marked "Workshop only: a person posts this on the Workshop page or
   Discord". Skip the GitHub duplicate search and the filing, and ask the
   person to check the Workshop page's comments for an existing report.
4. **Duplicates.** Search open and closed issues
   (`gh issue list -R <owner>/<repo> --state all --search "<keywords>"`, then
   read likely matches). If one matches, draft a comment with the new evidence
   for that issue instead of a new issue. Write it as short plain text, not a
   template: what is new (versions, multiplayer, which player sees it), the
   environment lines that differ, new steps if any, and a trimmed, redacted
   log. Attach a save when it reproduces something the issue does not cover.
5. **The repo's own template comes first.** Look in `.github/ISSUE_TEMPLATE/`
   (issue forms `*.yml` and Markdown `*.md`), `.github/ISSUE_TEMPLATE.md` and
   `CONTRIBUTING*`. If there is one, fill it: keep every required field and its
   headings, and put the facts our fallback sections would carry into its
   fields. Put the save in the template's field for files or extra context;
   if it has none, add a closing `## Savegame` section after its own fields.
   Use the fallback sections only when the repo has no template.
   For an issue form (`*.yml`), write one `### <label>` section per field, in
   the form's order, and put facts with no field of their own (such as the
   environment) in the closest one (mod list, versions, extra context). A field
   with `render:` gets a code block when filed through the form. Keep that
   code block in the draft, and note in the approval comment that a person
   pasting into the form leaves it out. When a person files it, they paste each
   section into its field. When the agent files it (no save), the `###`
   sections, code blocks included, become the body, which is how GitHub stores
   a filed form anyway; add the form's `labels` with `--label`.

## 2. Draft

Read `templates/issue.md` and fill it. Read `references/example.md` for one
finished issue built from a real finding.

**Title:** `<feature> <what goes wrong>`. Add ` in multiplayer` at the end only
when the bug needs multiplayer. Examples: `Replace designator always uses wood`,
`Self-tend toggle changes only one player's game in multiplayer`. No prefixes
such as `[Bug]` or `MP:`, no trailing full stop, under 80 characters.

**Facts only.** Every version, Workshop ID, update date, case ID and log line
comes from something you read or ran in this session, or from a recorded
result (a pull request, a ticket comment) that you name as the source. Mark
anything predicted but not reproduced as predicted, for example
`**Actual (single player, predicted):**` next to
`**Actual (multiplayer, tested):**`. Ask the person for what you cannot find,
such as their OS. A Workshop mod's update date is its `timeupdated` in
`steamapps/workshop/appworkshop_294100.acf` (a Unix time; write it as a date).

**Mod list with links,** so a reviewer can set up the same mods quickly:

- A Workshop mod:
  `Workshop [<id>](https://steamcommunity.com/sharedfiles/filedetails/?id=<id>)`.
- Our Multiplayer fork (`rwmt.Multiplayer` built from
  `RimWorld-mods-patches/Multiplayer`) and our Multiplayer Compatibility build
  (`rwmt.MultiplayerCompatibility` from
  `RimWorld-mods-patches/Multiplayer-Compatibility`): link the GitHub release
  page, not the file, and name the file to download in the text. For example:
  ``from the [integration release](https://github.com/RimWorld-mods-patches/Multiplayer/releases/tag/integration-latest), download `Multiplayer-mod-integration.20261206+457e0f2.zip` ``.
- Find the file name with
  `gh release view integration-latest -R RimWorld-mods-patches/<repo> --json assets --jq '.assets[].name'`.
  Name the mod zip (`Multiplayer-mod-*.zip` or
  `Multiplayer-Compatibility-integration.*.zip`), not the `livetests` or
  `server` files, and check its build stamp (`<date>+<commit>`) matches the
  build you ran. If that build is no longer in the release, name the stamp and
  say so in the approval comment.

**Savegame: attach one.** A reviewer reproduces fastest from a save, so the
draft should include one. Make it with exactly the environment above and the
same mod list, with the colony set up only for this bug: if two colonists are
needed, there are exactly two. Save through the game or RIMAPI
(`POST /api/v1/game/save` with `wait_for_write`, see the `use-rimapi` skill),
zip the `.rws` file, and attach the zip to the approval comment. For a
multiplayer bug, make a single-player save that the host can load and host.
Leaving the save out is an exception: keep the Savegame section and write in
it why there is none, for example "No savegame: it happens on any new colony".
`gh` cannot attach files, so a draft with a save is filed by the person (see
section 5).

**Confirming a cause without source.** Decompile the mod's per-version
`<version>/Assemblies/*.dll` with the decompiler that the `build-mod` skill
bundles (`skills/build-mod/decompile`, run in Docker). Write the output to a
scratch folder outside any repository, and compare builds when a version
changed the behaviour. Cite types and methods, not decompiled line numbers.
Put a mod name that holds an abbreviation tag, such as `[PL] Trading Spot`, in
backticks.

## 3. Plain language (WCAG 2.2, Guideline 3.1 Readable)

| Criterion | Rule for issue text |
| --- | --- |
| 3.1.1 Language of Page | Write the whole issue in one language: the repo's language, English by default. |
| 3.1.2 Language of Parts | Put code, identifiers, file paths and log lines in backticks or code blocks. Quote text in another language and say which language it is. |
| 3.1.3 Unusual Words | Explain jargon the first time it appears, for example "desync (the two players' games stop matching)" or "tick (one step of the game simulation)". No idioms. |
| 3.1.4 Abbreviations | Spell out each abbreviation on first use, such as "downloadable content (DLC)" and "Multiplayer (MP)". |
| 3.1.5 Reading Level | Summary, Steps to reproduce, and Expected and actual are readable at a lower secondary school level: sentences under 20 words, common words, active voice, one idea per sentence. Technical depth goes in Evidence and Cause, which open with a one-sentence plain summary. |
| 3.1.6 Pronunciation | Where a word means different things depending on how it is read (for example "read", or "live" as in live tests), reword it so it has one meaning. |

Before you post the draft for approval, reread it against this table and fix
anything that fails. Then run the checker from this skill's folder. It catches
the mechanical part: sentence length, unexplained abbreviations, title format,
the save, mod list links, redaction and attribution. Use any Python 3
launcher, for example `python3`, `py -3` or `uv run --no-project python`:

```sh
python3 scripts/check_draft.py <path-to>/draft.md
python3 scripts/check_draft.py --comment <path-to>/comment.md
```

A draft file starts with `Title: <title>`, a blank line, then the body. A
comment for a duplicate issue has no title: check it with `--comment`, which
skips the title and savegame checks. Fix every reported problem, or say in the
approval comment why one is a false positive. The checker does not judge
idioms, jargon or two-way words; you do.

## 4. Privacy and attribution

- Redact Steam IDs (`7656119…`), user home paths (`C:\Users\<name>`,
  `/Users/<name>` and `/home/<name>` become `<user>` in place of the name),
  user names, IP addresses and internal links (Multica, private repos) from
  logs and text.
- Links: only public ones that matter for this issue, such as our compat pull
  request or our automated test suite in Multiplayer-Compatibility. No
  Multica links.
- No "Generated with Claude Code", no "Requested by", no agent signature in
  the upstream text.

## 5. Approval, then filing

1. Post the draft as a comment on the Multica ticket: target repository (or
   "Workshop only"), duplicate search result, which template you used, then
   the title and body in a fence of four backticks (` ````markdown `), so a
   code block inside the draft does not close it. Attach the save zip. Leave
   the ticket waiting for a person.
2. File only after a person approves in the ticket, and file exactly the
   approved text.
   - **With a save:** the person files it, because `gh` cannot attach files.
     They open a new issue in the browser, paste the approved title and body
     (or, for an issue form, each section into its field), and drop the zip
     into the Savegame section or the template's field for files. Ask them to
     reply with the issue URL.
   - **Without a save:** write the body, without the `Title:` line, to its own
     file, then run
     `gh issue create -R <owner>/<repo> --title "<title>" --body-file body.md`.
   - **Duplicate with a save:** the person posts the comment in the browser
     and drops the zip into it, for the same reason. Ask them to reply with
     the comment URL.
   - **Duplicate without a save:** post the approved comment on the existing
     issue with `gh issue comment <number> -R <owner>/<repo> --body-file comment.md`.
3. After filing: link the issue URL on the Multica ticket, add the `upstream`
   label to the ticket, and note the URL on the compat fix ticket if there is one.

## When to stop and ask

- The cause could be in our compat code or in the mod: ask before drafting.
- You cannot reproduce it and have only a code reading: say so in the draft
  and ask whether to file it as predicted.
- The repo's template asks for something you cannot get (a save, a video,
  a full mod list from a player): leave the field visibly empty and ask.
