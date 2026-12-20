# <Stage name: what we change and in which area>

Filling rules (delete before sending):
- Text in <angle brackets> is replaced with the content of the specific task.
- Blocks in [square brackets] are included only if the task touches them.
- The number of items in TASK is as many as needed; each item is self-contained: files, actions, and a readiness criterion.
- The prompt is written in English. The explanation to the user after the work is written in Russian.
- The rules are not copied here, and neither is the list of documents to read: rules, the routing table to maps and guides,
  verification and response format live in [AGENTS.md](../AGENTS.md). Tools that read `AGENTS.md` natively load it directly;
  Claude Code and Gemini load it through the import line of `CLAUDE.md` and `GEMINI.md`. The single source is that file.
- Describe the contract, not the implementation: what must hold and how it is checked. A reference file to imitate and a test
  say more than a paragraph of steps.
- For a tool that does not load `AGENTS.md`: paste its sections from "Language" to "Response format" after TASK, unchanged.

## CONTEXT

Task: <1–3 sentences: what to do and why>.

[If already known] Facts about the problem (from the code, with files and lines; line numbers are approximate, verify against the file):
1. <symptom> — <file:line>, <cause in the code>.
2. <...>

[Files outside the map of the area — list only what the map does not already name]
<path>   <role in one line>

## TASK

One stage.

### Item 1. <Short name>
Files: <paths>.
- <What must hold after the change: behaviour, public signatures, where values come from>.
[If an existing file shows the pattern] Follow: <path of the reference file>.
[Only if a nearby change is tempting and wrong] Leave as is: <what and why>.
- Done when: <a test, a command or another observable result that shows the item works>.

### Item 2. <...>
Files: <...>.
- <...>

## BRANCH

Follow the branch rule in [AGENTS.md](../AGENTS.md).
