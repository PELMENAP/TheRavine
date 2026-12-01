#!/usr/bin/env bash
root="${CLAUDE_PROJECT_DIR:-$(cd "$(dirname "$0")/../.." && pwd)}"
cd "$root" 2>/dev/null || exit 0
changes="$(git status --porcelain -uall 2>/dev/null)"
if printf '%s\n' "$changes" | grep -Eq '(^.. |-> )"?(Assets/Scripts/.*\.cs|docs/map/.*)"?$'; then
  python3 tools/docmap.py check >&2 || true
fi
exit 0
