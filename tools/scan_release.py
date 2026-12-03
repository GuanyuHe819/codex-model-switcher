"""Scan release trees, nested ZIPs, and optionally all reachable Git blobs."""

import argparse
import io
import pathlib
import re
import subprocess
import sys
import zipfile


RULES = {
    "private key": rb"-----BEGIN (?:RSA |OPENSSH |EC |DSA |ENCRYPTED )?PRIVATE KEY-----",
    "model API key": rb"(?i)\bsk-(?:proj-|svcacct-|cp-)?[A-Za-z0-9_-]{18,}\b",
    "GitHub or Slack token": rb"\b(?:gh[pousr]_[A-Za-z0-9]{24,}|github_pat_[A-Za-z0-9_]{24,}|xox[baprs]-[A-Za-z0-9-]{16,})",
    "AWS access key": rb"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b",
    "JWT": rb"\beyJ[A-Za-z0-9_-]{12,}\.eyJ[A-Za-z0-9_-]{12,}\.[A-Za-z0-9_-]{12,}",
    "personal Windows home": rb"(?i)\b[A-Z]:[\\/]+Users[\\/]+[a-z0-9_.-]+[\\/]",
    "personal email": rb"(?i)\b[a-z0-9._%+-]+@(gmail\.com|outlook\.com|qq\.com|polyu\.edu\.hk)\b",
}
FORBIDDEN = {"auth.json", "config.toml", "providers.json", "settings.json", "deepseek-key.bin"}
FINDINGS = []
COUNT = 0


def scan(name, data, deny, depth=0):
    global COUNT
    COUNT += 1
    leaf = pathlib.PurePosixPath(name.replace("\\", "/")).name.lower()
    if leaf in FORBIDDEN or leaf.startswith(".env") or leaf.endswith((".dpapi", ".lnk")):
        FINDINGS.append("private state filename")
    representations = [data]
    if b"\x00" in data:
        # Executables and Windows resources can store paths in UTF-16LE.
        representations += [data[offset:].decode("utf-16le", errors="ignore").encode("utf-8") for offset in (0, 1)]
    for label, expression in RULES.items():
        # The definitions in this script are pattern source rather than a payload.
        if leaf != "scan_release.py" and any(re.search(expression, value) for value in representations):
            FINDINGS.append(label)
    for identity in deny:
        if any(identity.lower() in value.lower() for value in representations) or identity.lower() in name.encode().lower():
            FINDINGS.append("explicitly denied identifier")
    if leaf.endswith(".zip") and depth < 2:
        with zipfile.ZipFile(io.BytesIO(data)) as archive:
            for member in archive.infolist():
                if not member.is_dir():
                    scan(member.filename, archive.read(member), deny, depth + 1)


def scan_paths(paths, deny):
    for path in paths:
        if path.is_file():
            scan(path.name, path.read_bytes(), deny)
            continue
        if not path.is_dir():
            raise FileNotFoundError(path.name)
        for file in path.rglob("*"):
            relative = file.relative_to(path)
            if file.is_file() and not {".git", "__pycache__"}.intersection(relative.parts):
                scan(relative.as_posix(), file.read_bytes(), deny)


def scan_history(repo, deny):
    def git(*args):
        return subprocess.check_output(["git", "-C", str(repo), *args])

    seen = set()
    # Walk paths per commit so a private filename is found even when its blob
    # was previously used under a different name.
    for commit in git("rev-list", "--all").splitlines():
        scan("git-commit-message-and-metadata", git("cat-file", "commit", commit.decode("ascii")), deny)
        for entry in git("ls-tree", "-r", "-z", commit.decode("ascii")).split(b"\0"):
            if not entry:
                continue
            metadata, raw_name = entry.split(b"\t", 1)
            _, kind, ref = metadata.split()
            if kind != b"blob" or (ref, raw_name) in seen:
                continue
            seen.add((ref, raw_name))
            scan(raw_name.decode("utf-8", errors="replace"), git("cat-file", "blob", ref.decode("ascii")), deny)
    for ref in git("for-each-ref", "--format=%(objecttype) %(objectname)", "refs/tags").splitlines():
        kind, object_id = ref.split()
        if kind == b"tag":
            scan("git-annotated-tag", git("cat-file", "tag", object_id.decode("ascii")), deny)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("paths", type=pathlib.Path, nargs="+")
    parser.add_argument("--history", type=pathlib.Path)
    parser.add_argument("--deny-identity", action="append", default=[])
    args = parser.parse_args()
    deny = [value.encode("utf-8") for value in args.deny_identity]
    scan_paths(args.paths, deny)
    if args.history:
        scan_history(args.history, deny)
    if FINDINGS:
        print("Review required: " + ", ".join(sorted(set(FINDINGS))), file=sys.stderr)
        return 1
    print(f"PASS: scanned {COUNT} files or archive/history entries. No configured patterns matched.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
