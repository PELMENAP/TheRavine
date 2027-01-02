"""Locate Git Bash for the shared simulation wrapper on Windows."""
import os
import shutil


def find_windows_bash():
    for candidate in (r"C:\Program Files\Git\bin\bash.exe", r"C:\Program Files (x86)\Git\bin\bash.exe"):
        if os.path.isfile(candidate):
            return candidate
    found = shutil.which("bash")
    if found and "\\system32\\bash.exe" not in found.lower():
        return found
    return None


def bash_command():
    if os.name != "nt":
        return "bash"
    shell = find_windows_bash()
    if not shell:
        raise FileNotFoundError("Install Git Bash for Windows to run tools/headless_run.sh")
    return shell
