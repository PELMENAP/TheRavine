import json
import os
import sys

LIMIT = 32 * 1024 * 1024
SCRIPTS = "/Assets/Scripts/"
AI = "/Assets/Scripts/EntitySystem/AI/"
TIME_TOKENS = ("Time.time", "Time.deltaTime", "UniTask.Delay")
LONGER = {"Time.time": ("Time.timeScale", "Time.timeSinceLevelLoad", "Time.timeAsDouble")}


def count(text, token):
    return text.count(token) - sum(text.count(x) for x in LONGER.get(token, ()))


def texts(name, tool_input, path):
    if name == "Edit":
        return tool_input.get("old_string"), tool_input.get("new_string")
    old = ""
    if os.path.isfile(path):
        if os.path.getsize(path) > LIMIT:
            return None, None
        with open(path, encoding="utf-8", errors="replace") as f:
            old = f.read()
    return old, tool_input.get("content")


def verdict(name, tool_input):
    path = tool_input.get("file_path")
    if not isinstance(path, str):
        return None
    full = "/" + path.replace("\\", "/").lstrip("/")
    if SCRIPTS not in full:
        return None
    if full.endswith(".g.cs"):
        return "Generated file: change the source and run python3 tools/rulesframe.py gen."
    if not full.endswith(".cs"):
        return None
    old, new = texts(name, tool_input, path)
    if not isinstance(old, str) or not isinstance(new, str):
        return None
    if "#region" in new and new.count("#region") > old.count("#region"):
        return "Adds #region: forbidden by AGENTS.md (Project constraints)."
    if AI in full:
        for token in TIME_TOKENS:
            if count(new, token) > count(old, token):
                return "Adds %s in the agent folder: forbidden by AGENTS.md (Project constraints)." % token
    return None


def main():
    raw = sys.stdin.read(LIMIT + 1)
    if len(raw) > LIMIT:
        return 0
    data = json.loads(raw)
    tool_input = data.get("tool_input")
    name = data.get("tool_name")
    if name not in ("Edit", "Write") or not isinstance(tool_input, dict):
        return 0
    message = verdict(name, tool_input)
    if message is None:
        return 0
    sys.stderr.write(message + "\n")
    return 2


try:
    code = main()
except Exception:
    code = 0
sys.exit(code)
