"""Tests for check_draft.py, the mechanical part of the report-mod-issue rules."""

from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parent))
import check_draft  # noqa: E402

SKILL = Path(__file__).resolve().parents[1]

GOOD = """Title: Replace designator always uses wood

## Summary

The replace tool always builds the new wall from wood.
The player picked steel, so the colony loses wood.

## Savegame

No savegame: it happens on any new colony.

## Steps to reproduce

1. Pick the replace tool and choose steel.
2. Click a wood wall.

## Expected and actual

**Expected:** a steel wall.

**Actual:** a wood wall.

## Evidence

The replace order stores the wrong material.

```
Exception in `Designator_Replace.DesignateSingleCell`: a long technical log line that may run for many many words
```
"""


def problems(text):
    return check_draft.check(text)


class CheckDraftTests(unittest.TestCase):
    def test_good_draft_passes(self):
        self.assertEqual([], problems(GOOD))

    def test_bundled_example_passes(self):
        self.assertEqual([], problems((SKILL / "references/example.md").read_text(encoding="utf-8")))

    def test_template_hints_are_reported(self):
        found = problems((SKILL / "templates/issue.md").read_text(encoding="utf-8"))
        self.assertTrue(any(p.startswith("title:") for p in found))
        self.assertTrue(any(p.startswith("template:") for p in found))

    def test_missing_title_line_is_an_error(self):
        with self.assertRaises(ValueError):
            problems("## Summary\n\nText.\n")

    def test_title_rules(self):
        for title in ("[Bug] Replace designator uses wood", "MP: Self-tend toggle desyncs",
                      "Replace designator uses wood.", "Multiplayer breaks the self-tend toggle",
                      "Self-tend toggle desyncs in MP", "x" * 80):
            with self.subTest(title=title):
                self.assertTrue(problems(GOOD.replace("Replace designator always uses wood", title)))
        ok = GOOD.replace("Replace designator always uses wood",
                          "Self-tend toggle changes only one player's game in multiplayer")
        self.assertEqual([], problems(ok))

    def test_long_sentence_in_plain_section(self):
        long = "The replace tool " + "really " * 20 + "builds wood."
        found = problems(GOOD.replace("The replace tool always builds the new wall from wood.", long))
        self.assertTrue(any(p.startswith("Summary: sentence has") for p in found))

    def test_long_sentence_allowed_after_plain_opening(self):
        tail = "\nThe `Designator_Replace` stores " + "the stuff def " * 10 + "before it checks.\n"
        self.assertEqual([], problems(GOOD + tail))

    def test_evidence_must_open_plainly(self):
        opening = "The replace order " + "very " * 20 + "stores the wrong material."
        found = problems(GOOD.replace("The replace order stores the wrong material.", opening))
        self.assertTrue(any(p.startswith("Evidence: open with") for p in found))

    def test_abbreviations_need_a_first_use_expansion(self):
        found = problems(GOOD.replace("from wood.", "from wood with the DLC."))
        self.assertIn("abbreviation: spell out 'DLC' on first use, for example 'full words (DLC)'", found)
        self.assertEqual([], problems(GOOD.replace(
            "from wood.", "from wood with the downloadable content (DLC). The DLC is old.")))
        self.assertEqual([], problems(GOOD.replace("from wood.", "from wood in MP (Multiplayer).")))

    def test_code_is_exempt(self):
        self.assertEqual([], problems(GOOD.replace("from wood.", "from wood in `NHTSync.API`.")))

    def test_privacy(self):
        for leak in (r"C:\Users\alice\AppData\log.txt", "76561198012345678", "10.0.0.12",
                     "https://multica.ai/issues/1"):
            with self.subTest(leak=leak):
                found = problems(GOOD + "\n```\n" + leak + "\n```\n")
                self.assertTrue(any(p.startswith("privacy:") for p in found))
        self.assertEqual([], problems(GOOD + "\n```\nC:\\Users\\<user>\\AppData\n```\n"))
        self.assertEqual([], problems(GOOD + "\nHarmony version 3.0.5.0 and v1.2.3.4 and version `3.0.5.0`.\n"))

    def test_savegame_section_is_required_and_filled(self):
        without = GOOD.replace("## Savegame\n\nNo savegame: it happens on any new colony.\n\n", "")
        self.assertTrue(any(p.startswith("savegame: attach") for p in problems(without)))
        empty = GOOD.replace("No savegame: it happens on any new colony.\n", "")
        self.assertTrue(any(p.startswith("savegame: describe") for p in problems(empty)))

    def test_workshop_ids_are_linked(self):
        bare = GOOD + "\n## Environment\n\n1. Harmony (`brrainz.harmony`), Workshop 2009463077\n"
        self.assertTrue(any(p.startswith("mods: link the Workshop item") for p in problems(bare)))
        linked = GOOD + ("\n## Environment\n\n1. Harmony (`brrainz.harmony`), Workshop "
                         "[2009463077](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)\n")
        self.assertEqual([], problems(linked))

    def test_our_multiplayer_builds_need_a_release_link_and_file_name(self):
        for package in ("rwmt.Multiplayer", "rwmt.MultiplayerCompatibility"):
            with self.subTest(package=package):
                bare = GOOD + f"\n## Environment\n\n1. Multiplayer (`{package}`), build 20261206+457e0f2\n"
                self.assertTrue(any(p.startswith(f"mods: for `{package}`") for p in problems(bare)))
                release = ("[integration release](https://github.com/RimWorld-mods-patches/"
                           "Multiplayer/releases/tag/integration-latest)")
                no_file = bare.rstrip("\n") + f": from the {release}\n"
                self.assertTrue(any(p.startswith(f"mods: for `{package}`") for p in problems(no_file)))
                direct = bare.rstrip("\n") + (", [download](https://github.com/RimWorld-mods-patches/"
                                               "Multiplayer/releases/download/integration-latest/x.zip)\n")
                self.assertTrue(any(p.startswith(f"mods: for `{package}`") for p in problems(direct)))
                linked = no_file.rstrip("\n") + ", download `Multiplayer-mod-integration.20261206+457e0f2.zip`\n"
                self.assertEqual([], problems(linked))

    def test_repo_template_draft_passes_with_the_save_in_its_own_field(self):
        draft = """Title: Replace designator always uses wood

### Describe the bug

The replace tool always builds the new wall from wood.

### To reproduce

1. Pick the replace tool and choose steel.
2. Click a wood wall.

### Expected behavior

A steel wall.

### Mod version

1.2.0

### Additional context

Savegame: the attached `replace-wood.zip` has one colonist and one wood wall.
"""
        self.assertEqual([], problems(draft))
        no_save = draft.replace("Savegame: the attached `replace-wood.zip` has one colonist and one wood wall.",
                                "Nothing else.")
        self.assertTrue(any(p.startswith("savegame: attach") for p in problems(no_save)))
        self.assertEqual([], problems(no_save.replace("Nothing else.", "No savegame: any new colony shows it.")))

    def test_home_paths_on_every_os_are_redacted(self):
        for leak in ("/Users/alice/Library/Application Support/RimWorld/Player.log",
                     "/home/bob/.config/unity3d/Player.log"):
            with self.subTest(leak=leak):
                found = problems(GOOD + "\n```\n" + leak + "\n```\n")
                self.assertTrue(any(p.startswith("privacy:") for p in found))
        self.assertEqual([], problems(GOOD + "\n```\n/Users/<user>/Library\n/home/<user>/x\n```\n"))
        self.assertTrue(any(p.startswith("privacy:") for p in problems(GOOD + "\n```\nc:\\users\\dave\\log\n```\n")))

    def test_comment_mode_skips_the_title_and_the_save(self):
        comment = "We see the same on RimWorld 1.7 with Multiplayer (MP).\nThe host keeps the old value.\n"
        self.assertEqual([], check_draft.check(comment, comment=True))
        self.assertTrue(any(p.startswith("abbreviation:") for p in check_draft.check(comment + "UI too.\n", comment=True)))
        with self.assertRaises(ValueError):
            check_draft.check(comment)

    def test_four_backtick_fence_keeps_an_inner_code_block(self):
        inner = GOOD + "\n```\nsome log line\n```\n\nThe UI shows it.\n"
        document = "Notes.\n\n````markdown\n" + inner + "````\n"
        self.assertTrue(any("'UI'" in p for p in problems(document)))

    def test_folding_html_is_not_a_template_hint(self):
        folded = GOOD + "\n<details>\n<summary>Full log</summary>\n\n```\nlog\n```\n\n</details>\n"
        self.assertEqual([], problems(folded))
        self.assertEqual([], problems(GOOD + '\n<img src="shot.png" width="300">\n'))
        self.assertEqual([], problems(GOOD + "\n<details open>\n<summary>Log</summary>\n\nText.\n\n</details>\n"))
        for hint in ("<summary of what the player sees>", "<code of the failing method>",
                     "<details about the colony>"):
            with self.subTest(hint=hint):
                self.assertIn(f"template: replace the hint {hint}", problems(GOOD + "\n" + hint + "\n"))

    def test_four_part_version_after_a_package_id_is_not_an_address(self):
        self.assertEqual([], problems(GOOD + "\n## Environment\n\n1. Harmony (`brrainz.harmony`) 2.3.6.0\n"))
        self.assertEqual([], problems(GOOD + "\n## Environment\n\n- Mods:\n  1. Core\n"
                                             "  2. Harmony (`brrainz.harmony`) 2.3.6.0,\n     updated 2026-12-12\n"))
        self.assertEqual([], problems(GOOD + "\nHarmony version 3.0.5.0 is loaded.\n"))

    def test_addresses_outside_a_mod_list_entry_are_reported(self):
        for leak in ("Connecting to (host) 192.168.1.20.", "`server` 10.0.0.12 refused.",
                     "\n```\nConnected to server (direct) 192.168.1.20\n```",
                     "\n```\n1. Harmony (`brrainz.harmony`) 192.168.1.20\n```"):
            with self.subTest(leak=leak):
                found = problems(GOOD + "\n" + leak + "\n")
                self.assertTrue(any(p.startswith("privacy:") for p in found), found)

    def test_multiplayer_named_outside_the_mod_list_needs_no_link(self):
        cause = GOOD + "\nThe mod writes the value directly, and `rwmt.Multiplayer` does not watch it.\n"
        self.assertEqual([], problems(cause))

    def test_mod_list_entry_may_continue_on_the_next_line(self):
        entry = GOOD + ("\n## Environment\n\n1. Multiplayer (`rwmt.Multiplayer`), build 20261206+457e0f2:\n"
                        "   from the [integration release](https://github.com/RimWorld-mods-patches/"
                        "Multiplayer/releases/tag/integration-latest),\n"
                        "   download `Multiplayer-mod-integration.20261206+457e0f2.zip`\n")
        self.assertEqual([], problems(entry))

    def test_main_takes_a_comment_flag(self):
        import tempfile, os
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "comment.md")
            Path(path).write_text("The host keeps the old value.\n", encoding="utf-8")
            self.assertEqual(0, check_draft.main(["check_draft.py", "--comment", path]))
            self.assertEqual(2, check_draft.main(["check_draft.py", path]))

    def test_attribution(self):
        for line in ("Generated with Claude Code", "Requested by someone", "— Claude, Multica agent"):
            with self.subTest(line=line):
                found = problems(GOOD + "\n" + line + "\n")
                self.assertTrue(any(p.startswith("attribution:") for p in found))


if __name__ == "__main__":
    unittest.main()
