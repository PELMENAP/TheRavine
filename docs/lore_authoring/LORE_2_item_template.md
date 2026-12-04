# Per-request template (the only part that changes; send as the user message, with LORE_1 as the system prompt)

Pick one of the two forms. Replace every `{PLACEHOLDER}`. Delete the notes at the bottom before sending.

## Form A: an item

Write the lore for this item.

- mode: item
- id: {ITEM_ID}
- name: {ITEM_NAME}
- number: {sg | pl | mass}
- material: {MATERIAL}
- tags: {TAGS}
- species: {SPECIES_ID or none}
- genus: {GENUS_ID or none}
- impressions: {write | omit}

Own facet truths (write phrases for these only; id | kind | salience 1-5 | truth):

{OWN_FACET_LINES}

Inherited facets (context only; do not repeat them, never contradict them; id | kind | truth):

{INHERITED_FACET_LINES}

Other items that exist (id | name). Only these ids may go in `confusedWith`, and at most one mix-up in the whole item:

{OTHER_ITEMS}

## Form B: a group

Write the lore for this group.

- mode: group
- id: {GROUP_ID}
- level: {genus | species}
- name: {GROUP_NAME}
- number: {sg | pl | mass}
- parent genus: {GENUS_ID or none}
- impressions: {write | omit}

Facet truths, each true of EVERY member (id | kind | salience 1-5 | truth):

{FACET_LINES}

Members (id | name). Never use these names or their last words in any phrase:

{MEMBERS}

Inherited facets of the parent genus (context only; do not repeat them; id | kind | truth):

{INHERITED_FACET_LINES}

---

Notes for whoever fills this in (delete before sending):

- Work from the broad to the narrow: write the genus, then its species, then the items. A species or item request then lists what is already written above it as inherited facets.
- `{OWN_FACET_LINES}` and `{FACET_LINES}` come from a table you keep outside the game: owner id, facet id, kind, salience, truth. Write each truth as one plain sentence.
- Reusing an inherited facet id in an item overrides that facet for the item. Use a new id to add a facet instead.
- `impressions: write` for the group that first supplies impressions (normally the genus); `omit` below it unless a narrower group or item really feels different. A nearer layer wins, lens by lens.
- `{OTHER_ITEMS}`: five to eight items with overlapping tags or material, plus two unrelated ones. Do not send the whole catalogue. Leave it empty when no mix-up feels natural.
- For a minor item send only the facets that matter. Fewer facets means less output and a faster check.
- A group truth must fit every member, including kinds not written yet. If members differ, write the common part or the difference itself.
- Save the result as `<id>.json` in the folder for items, or in its `groups` subfolder for groups. Add one entry per item to the index file, for example:

  { "itemId": "Toadstool", "name": "toadstool", "number": "sg", "species": "", "genus": "mushroom" }

  Group ids go in `species` and `genus`; use an empty string for none. An item that has an index entry but no file of its own is described from its groups under the index name.

## Example A: a group request

Write the lore for this group.

- mode: group
- id: mushroom
- level: genus
- name: mushroom
- number: sg
- parent genus: none
- impressions: write

Facet truths:

mycelium | material | 3 | The cap is only the fruit of a living net of mycelium spread unseen through the soil.
edible | danger | 2 | Some kinds feed and some kill, and the look of the cap seldom says which.

Members:

AspenBolete | aspen bolete
BirchBolete | birch bolete
Porchini | porchini
Saffron | saffron mushroom
Toadstool | toadstool

Inherited facets of the parent genus:

none

## Example B: an item inside that group

Write the lore for this item.

- mode: item
- id: Toadstool
- name: toadstool
- number: sg
- material: living mycelium
- tags: fungus, small, poison
- species: none
- genus: mushroom
- impressions: omit

Own facet truths:

danger | danger | 5 | Deadly poison that no fire, drying or soaking will take out.
look | look | 4 | Small and smooth-capped, giving off a sickly sweet smell.
origin | origin | 2 | Prefers rich, fertile soil, dark with humus.

Inherited facets:

mycelium | material | The cap is only the fruit of a living net of mycelium spread unseen through the soil.
edible | danger | Some kinds feed and some kill, and the look of the cap seldom says which.

Other items that exist:

Porchini | porchini
Saffron | saffron mushroom
