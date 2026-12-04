# Repair request (optional; send only when the validator reports errors, and send it in the same conversation as the original request)

The validator rejected your JSON. These are the only problems:

{ERROR_LIST}

Fix exactly those phrases and nothing else.

- Return the complete JSON object again.
- Every phrase not named above stays exactly as it was, character for character.
- For each named phrase, change only what the error says. If a phrase must be rewritten, keep its image and its voice; do not replace it with a safer, plainer or more generic one. If you cannot repair it without losing its spark, write a fresh phrase with a different odd image instead of deleting it.
- Do not add or remove facets, and do not change `itemId`, `names`, or any facet `id`, `kind` or `salience`.
- In a group file, a phrase that names a member (the error says it contains a name or head noun) must be reworded so that it is true of every member and names none of them. Do not turn it into a phrase about one member.
- A named impression is fixed the same way: change only its text and keep its `lens`.
- Output only the JSON.

---

Notes for whoever runs the loop (delete before sending):

- `{ERROR_LIST}` is the validator output, one line per error in the form: facet id | level | exact phrase | reason. Warnings are not sent.
- The coverage check reports name leaks for the merged lore of each member in the form `ItemId: facet | level | phrase | reason`. The phrase belongs to the file that supplies that facet: an item file, a species group or a genus group. Send the repair request for that file only, and drop the `ItemId:` prefix from the line.
- If a leak comes from a group phrase that names one member, reword the group phrase. Do not add a facet to the item to hide it.
- Run this at most twice per file. If errors remain, fix the phrases by hand: a stubborn phrase is usually a good phrase with a mechanical problem.
- Never use this prompt to fix style, closeness to the truth, or "feel". Those are judged by a human reading the file. A creature's misunderstanding is not an error.
