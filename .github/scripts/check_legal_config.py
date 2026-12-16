#!/usr/bin/env python3
"""Refuses to publish the web image while the terms still hold [bracketed] placeholders.

Usage: check_legal_config.py [path-to-legal-config.ts]
Exit code 0: the operator data is filled in. Exit code 1: a placeholder or an empty value is left (or the object is missing).
"""
import re
import sys
from pathlib import Path

DEFAULT_PATH = "frontend/libs/marketing/feature-legal/src/lib/legal-config.ts"
PLACEHOLDER = re.compile(r"\[[^\]]*\]")


def problems(source: str) -> list[str]:
    start = source.find("export const LEGAL_CONFIG")
    if start < 0:
        return ["LEGAL_CONFIG was not found"]
    body = source[source.find("{", start): source.find("};", start)]
    found = []
    values = re.findall(r"^\s*(\w+):\s*(?:'([^']*)'|\"([^\"]*)\")", body, flags=re.M)
    for key, single, double in values:
        value = single or double
        if not value.strip():
            found.append(f"{key} is empty")
        elif PLACEHOLDER.search(value):
            found.append(f"{key} is still a placeholder")
    if not values:
        found.append("LEGAL_CONFIG has no values")
    return found


def main() -> int:
    path = Path(sys.argv[1] if len(sys.argv) > 1 else DEFAULT_PATH)
    errors = problems(path.read_text(encoding="utf-8"))
    for error in errors:
        print(f"{path}: {error}", file=sys.stderr)
    if errors:
        print("Fill in the operator data in legal-config.ts before publishing the web image.", file=sys.stderr)
        return 1
    print("legal-config.ts holds no placeholders")
    return 0


if __name__ == "__main__":
    sys.exit(main())
