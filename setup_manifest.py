"""Validate the differential manifest used by the single-file installer build."""

import re

_HEADER_RE = re.compile(r"^OZ1\t17763934\t[0-9a-f]{64}$")
_SHA256_RE = re.compile(r"^[0-9a-f]{64}$")
_PATH_RE = re.compile(r"^[A-Za-z0-9._\-/ ]+$")
_PAYLOAD_RE = re.compile(r"^payload/[0-9a-f]{32}\.gz$")
_INT_RE = re.compile(r"^[1-9][0-9]*$")


def _validate_path(path):
    if not path.startswith("Ignorance_Data/"):
        raise ValueError(f"target path must start with Ignorance_Data/: {path!r}")
    if not _PATH_RE.match(path):
        raise ValueError(f"target path has disallowed characters: {path!r}")
    segments = path.split("/")
    for segment in segments:
        if segment == "":
            raise ValueError(f"target path has an empty segment: {path!r}")
        if segment in (".", ".."):
            raise ValueError(f"target path has a forbidden segment: {path!r}")
        if segment.endswith(('.', ' ')):
            raise ValueError(f"target path segment has Windows ambiguity: {segment!r}")
        if re.fullmatch(r"(?i)(con|prn|aux|nul|com[1-9]|lpt[1-9])", segment.split(".")[0].strip()):
            raise ValueError(f"target path segment is a reserved name: {segment!r}")


def read_targets(text):
    lines = text.replace("\r\n", "\n").split("\n")
    if lines and lines[-1] == "":
        lines.pop()
    if not lines:
        raise ValueError("manifest is empty")
    if not _HEADER_RE.match(lines[0]):
        raise ValueError("line 1: invalid header")
    rows = []
    seen = set()
    for lineno, line in enumerate(lines[1:], start=2):
        cols = line.split("\t")
        if len(cols) != 6:
            raise ValueError(f"line {lineno}: expected 6 columns, got {len(cols)}")
        path, old_sha, new_sha, size, payload, diff_sha = cols
        _validate_path(path)
        if old_sha != "-" and not _SHA256_RE.match(old_sha):
            raise ValueError(f"line {lineno}: invalid original SHA256: {old_sha!r}")
        if not _SHA256_RE.match(new_sha):
            raise ValueError(f"line {lineno}: invalid new SHA256: {new_sha!r}")
        if not _INT_RE.match(size):
            raise ValueError(f"line {lineno}: invalid byte count: {size!r}")
        value = int(size)
        if value < 0 or value > 2147483647:
            raise ValueError(f"line {lineno}: byte count must be a non-negative 32-bit signed integer: {size!r}")
        if not _PAYLOAD_RE.match(payload):
            raise ValueError(f"line {lineno}: invalid payload reference: {payload!r}")
        if not _SHA256_RE.match(diff_sha):
            raise ValueError(f"line {lineno}: invalid differential SHA256: {diff_sha!r}")
        key = path.lower()
        if key in seen:
            raise ValueError(f"line {lineno}: duplicate target path (case-insensitive): {path!r}")
        seen.add(key)
        rows.append(tuple(cols))
    if not rows:
        raise ValueError("manifest has no target rows")
    return rows