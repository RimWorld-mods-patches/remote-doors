#!/usr/bin/env python3
"""Check an upstream issue draft for the mechanical part of the report-mod-issue rules.

The draft starts with a `Title: <title>` line, a blank line, then the body. A file
whose draft sits in a fenced ```markdown or ````markdown block (such as
references/example.md) is also accepted: the first fenced block starting with
`Title:` is checked, up to a closing fence of the same length.

With --comment, the file is a comment for an existing issue: it has no title,
and the title and savegame checks are skipped.

Checked: title format, sentence length in the plain sections, abbreviations
spelled out on first use, the save (a Savegame section, or a mention of the
save or of "No savegame:"), linked Workshop IDs, a release page link and file
name (or a Workshop link) for Multiplayer and Multiplayer Compatibility in the
mod list, leftover template hints, redaction and attribution.
Not checked (the agent judges these): idioms, jargon, words with two readings,
and whether the text is in one language.

Exit status 0 when the draft passes, 1 when it has problems, 2 on bad input.
"""

import re
import sys
from pathlib import Path

MAX_WORDS = 19  # "sentences under 20 words"
MAX_TITLE = 80
PLAIN_SECTIONS = re.compile(r"summary|steps|reproduc|expected|actual|what happen|describe", re.I)
OPENING_SECTIONS = re.compile(r"evidence|cause|log|technical", re.I)
ABBREVIATION = re.compile(r"\b([A-Z][A-Z]+)s?\b")
ALLOWED_ABBREVIATIONS = {"OK"}
TITLE_PREFIX = re.compile(r"^\s*(\[[^\]]*\]|(bug|mp|multiplayer|issue|fix)\s*:)", re.I)
IP_ADDRESS = re.compile(r"\b(?:\d{1,3}\.){3}\d{1,3}\b")
# A four-part number right after "version" or "v" is a version, not an address.
VERSION_BEFORE = re.compile(r"(?:version|ver\.?|\bv)\s*`?$", re.I)
# In a mod-list entry (never in a code block), a four-part number right after a package ID
# or a closing parenthesis is a version too: "Harmony (`brrainz.harmony`) 3.0.5.0".
AFTER_PACKAGE = re.compile(r"[`)][ \t]+$")
HTML_TAGS = {"details", "summary", "br", "sub", "sup", "kbd", "b", "i", "code", "pre", "img", "p"}
# Attributes are name=value pairs, or a known bare (boolean) attribute such as <details open>.
# Any bare word is not allowed: "<summary of what the player sees>" is a template hint.
HTML_TAG = re.compile(r"</?([a-z]+)(?:\s+(?:[a-z-]+=(?:\"[^\"]*\"|'[^']*'|[^\s>]+)|open|hidden))*\s*/?>")
ENVIRONMENT_SECTIONS = re.compile(r"environment|\bmods?\b|mod list|load order|version|setup", re.I)
FENCED_BLOCK = re.compile(r"^(`{3,}|~{3,}).*?^\1\s*$", re.M | re.S)
PRIVACY = [
    (re.compile(r"(?:\b[A-Za-z]:[\\/]+Users|(?<![\w.])/Users|(?<![\w.])/home)[\\/]+(?!<user>)[^\\/\s`'\"<>]+",
                re.I),
     "a user home path; put <user> in place of the name"),
    (re.compile(r"\b7656119\d{10}\b"), "a Steam ID; redact it"),
    (IP_ADDRESS, "something that looks like an IP address; redact it"),
    (re.compile(r"multica\.ai|mention://", re.I), "an internal Multica link; remove it"),
]
ATTRIBUTION = re.compile(r"generated with|requested by|co-authored-by|multica agent", re.I)


def extract(text):
    """Return (title, body) from a draft or from the first fenced draft in a document."""
    fenced = re.search(r"^(`{3,})[a-z]*\n(Title:.*?)^\1\s*$", text, re.M | re.S)
    if fenced and not text.lstrip().startswith("Title:"):
        text = fenced.group(2)
    text = re.sub(r"<!--.*?-->", "", text, flags=re.S).lstrip("\n")
    first, _, body = text.partition("\n")
    if not first.startswith("Title:"):
        raise ValueError("the draft must start with a 'Title: <title>' line")
    return first[len("Title:"):].strip(), body


def prose(text):
    """Drop code blocks, inline code and URLs, which the language rules do not cover."""
    text = FENCED_BLOCK.sub("", text)
    text = re.sub(r"`[^`\n]*`", "code", text)
    return re.sub(r"https?://\S+", "link", text)


def sections(body):
    """Yield (heading, text) pairs; text before the first heading has heading ''."""
    heading, lines = "", []
    for line in body.splitlines():
        match = re.match(r"^#{1,6}\s+(.*)", line)
        if match:
            yield heading, "\n".join(lines)
            heading, lines = match.group(1).strip(), []
        else:
            lines.append(line)
    yield heading, "\n".join(lines)


def sentences(text):
    """Split prose into sentences; every list item and table-free line ends one."""
    result = []
    for line in text.splitlines():
        line = line.strip()
        if not line or line.startswith("|"):
            continue
        line = re.sub(r"^(?:[-*+]|\d+[.)])\s+", "", line)
        line = re.sub(r"\*\*([^*]+)\*\*", r"\1", line)
        result.extend(part for part in re.split(r"(?<=[.!?])\s+", line) if part.strip())
    return result


def words(sentence):
    return re.findall(r"[A-Za-z0-9][A-Za-z0-9'’.-]*", sentence)


def check_title(title):
    problems = []
    if not title or title.startswith("<"):
        problems.append("title: fill in '<feature> <what goes wrong>'")
    if TITLE_PREFIX.search(title):
        problems.append("title: drop the prefix; start with the feature")
    if title.endswith("."):
        problems.append("title: drop the trailing full stop")
    if len(title) >= MAX_TITLE:
        problems.append(f"title: {len(title)} characters; keep it under {MAX_TITLE}")
    if re.search(r"\bMP\b", title):
        problems.append("title: write 'multiplayer', not 'MP'")
    if re.search(r"multiplayer", title, re.I) and not title.lower().endswith(" in multiplayer"):
        problems.append("title: put multiplayer at the end, as '... in multiplayer'")
    return problems


def check_body(body, comment=False):
    problems = []
    plain_body = prose(body)
    for heading, text in sections(plain_body):
        label = heading or "text before the first heading"
        found = sentences(text)
        if PLAIN_SECTIONS.search(heading):
            for sentence in found:
                count = len(words(sentence))
                if count > MAX_WORDS:
                    problems.append(f"{label}: sentence has {count} words, keep it under 20: {sentence[:60]}...")
        elif OPENING_SECTIONS.search(heading) and found:
            count = len(words(found[0]))
            if count > MAX_WORDS:
                problems.append(f"{label}: open with one plain sentence under 20 words ({count} now)")

    text = "\n".join(line for line in plain_body.splitlines() if not line.lstrip().startswith("#"))
    seen = set()
    for match in ABBREVIATION.finditer(text):
        abbreviation = match.group(1)
        if abbreviation in seen or abbreviation in ALLOWED_ABBREVIATIONS:
            continue
        seen.add(abbreviation)
        before, after = text[:match.start()], text[match.end():]
        defined = before.endswith("(") and after.startswith(")") or after.startswith(" (")
        if not defined:
            problems.append(f"abbreviation: spell out '{abbreviation}' on first use, "
                            f"for example 'full words ({abbreviation})'")

    problems.extend(check_environment(body, comment))

    for line in prose(body).splitlines():
        for hint in re.finditer(r"<[a-z/][^<>\n]*>", line):
            tag = HTML_TAG.fullmatch(hint.group(0))
            if hint.group(0) != "<user>" and not (tag and tag.group(1) in HTML_TAGS):
                problems.append(f"template: replace the hint {hint.group(0)}")

    versions = mod_list_versions(body)
    for pattern, message in PRIVACY:
        for match in pattern.finditer(body):
            if pattern is IP_ADDRESS and (VERSION_BEFORE.search(body[max(0, match.start() - 12):match.start()])
                                          or (match.group(0), body.count("\n", 0, match.start())) in versions):
                continue
            problems.append(f"privacy: '{match.group(0)}' is {message}")
    for match in ATTRIBUTION.finditer(body):
        problems.append(f"attribution: remove '{match.group(0)}'")
    return problems


def list_items(text):
    """Yield each list item with its indented continuation lines joined to it."""
    item = None
    for line in text.splitlines():
        if re.match(r"^\s*(?:[-*+]|\d+[.)])\s+", line):
            if item is not None:
                yield item
            item = line.strip()
        elif item is not None and line.startswith((" ", "\t")) and line.strip():
            item += " " + line.strip()
        else:
            if item is not None:
                yield item
            item = None
    if item is not None:
        yield item


def mod_list_versions(body):
    """Return (number, line index) pairs for versions written after a package ID in a mod-list entry."""
    found = set()
    code_lines = set()
    for block in FENCED_BLOCK.finditer(body):
        first = body.count("\n", 0, block.start())
        code_lines.update(range(first, first + block.group(0).count("\n") + 1))
    heading = ""
    in_item = False
    for index, line in enumerate(body.splitlines()):
        match = re.match(r"^#{1,6}\s+(.*)", line)
        if match:
            heading, in_item = match.group(1), False
            continue
        if index in code_lines:
            in_item = False
            continue
        if re.match(r"^\s*(?:[-*+]|\d+[.)])\s+", line):
            in_item = True
        elif not (in_item and line.startswith((" ", "\t")) and line.strip()):
            in_item = False
        if not in_item or (heading and not ENVIRONMENT_SECTIONS.search(heading)):
            continue
        for number in IP_ADDRESS.finditer(line):
            if AFTER_PACKAGE.search(line[:number.start()]):
                found.add((number.group(0), index))
    return found


def check_environment(body, comment=False):
    """The save is there or explained; mod list entries carry links a reviewer can follow."""
    problems = []
    raw = FENCED_BLOCK.sub("", body)
    found = list(sections(raw))
    if not comment:
        savegame = next((text for heading, text in found if re.search(r"save", heading, re.I)), None)
        mentioned = re.search(r"no savegame:|savegame|\bsave\b[^\n]*\.(?:zip|rws)\b", raw, re.I)
        if savegame is None and not mentioned:
            problems.append("savegame: attach a save and describe it in a Savegame section (or the repo "
                            "template's field for files), or write 'No savegame:' and the reason")
        elif savegame is not None and not savegame.strip():
            problems.append("savegame: describe the attached save, or write 'No savegame:' and the reason")
    for match in re.finditer(r"\bWorkshop\s+(?:ID\s+)?(\d{6,})", raw):
        problems.append(f"mods: link the Workshop item, as 'Workshop [{match.group(1)}]"
                        f"(https://steamcommunity.com/sharedfiles/filedetails/?id={match.group(1)})'")
    for heading, text in found:
        if not ENVIRONMENT_SECTIONS.search(heading) and heading:
            continue
        for line in list_items(text):
            for package in re.findall(r"`(rwmt\.Multiplayer(?:Compatibility)?)`", line):
                release = re.search(r"\]\(https://github\.com/[^)\s]+/releases/tag/[^)\s]+\)", line)
                file_name = re.search(r"`[^`]+\.zip`", line)
                if "steamcommunity.com" in line or (release and file_name):
                    continue
                problems.append(f"mods: for `{package}`, link the GitHub release page (.../releases/tag/...) "
                                f"and name the tested `.zip` file, or link its Workshop item")
    return problems


def check(text, comment=False):
    if comment:
        return check_body(re.sub(r"<!--.*?-->", "", text, flags=re.S), comment=True)
    title, body = extract(text)
    return check_title(title) + check_body(body)


def main(argv):
    args = argv[1:]
    comment = "--comment" in args
    args = [arg for arg in args if arg != "--comment"]
    if len(args) != 1:
        print("usage: check_draft.py [--comment] <draft.md>", file=sys.stderr)
        return 2
    try:
        problems = check(Path(args[0]).read_text(encoding="utf-8"), comment)
    except (OSError, ValueError) as error:
        print(f"error: {error}", file=sys.stderr)
        return 2
    for problem in problems:
        print(problem)
    print("OK: no mechanical problems found" if not problems else f"{len(problems)} problem(s)")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
