# Rive: the script language of TheRavine

Rive is the small language of the in-game terminal. A script is a text saved in the game. It computes with whole numbers, reads what the player's body senses,
runs terminal commands, repeats on a timer and answers events. A script has no more rights than its author typing the same commands.

Contents: [first script](#first-script) · [syntax](#syntax) · [functions](#functions) · [sensors](#sensors) · [waiting and input](#waiting-and-input) ·
[terminal commands](#terminal-commands-from-a-script) · [repeating](#repeating) · [events](#events) · [gestures](#gestures) · [ready-made scripts](#ready-made-scripts) · [recipes](#recipes) ·
[errors](#errors) · [limits](#limits) · [world commands](#world-commands)

## First script

1. `~new hello` creates a script and opens the editor.
2. Type the text below.
3. `~save` stores and checks it. A mistake is reported with its line.
4. `~execute hello 3` runs it.

```rive
(times)
& Say hello several times.
for i = 1 to times
~print hello {i}
end
>> times
```

| Command | Action |
|---|---|
| `~new <name>`, `~edit <name>`, `~close` | Create, open, close a script in the editor |
| `~editor on`, `~editor off` | Show or hide the editor |
| `~save` | Save the open script and load it; with a mistake in it the previous version keeps working |
| `~execute <name> [numbers]` | Run once and print the result |
| `~file list`, `~file info <name>`, `~file builtin` | Saved scripts, one script, functions and sensors |
| `~file samples`, `~file restore <name>` | Ready-made scripts; bring one back to its original text |
| `~delete file <name>` | Delete the script, its repeat and its event handlers |
| `~help [name]` | All commands or the matching ones |

A name that other scripts call must look like a variable: letters, digits and `_`, not starting with a digit. Names of functions, `get`, `send` and `sense` are taken.

## Syntax

One statement per line. Spaces at the ends of a line and empty lines do not matter. Upper and lower case differ.
A line that starts with `&` is a comment; a comment cannot follow a statement on the same line.

### Values and variables

A value is a whole number (32 bits, overflow wraps around) or an array of whole numbers. There are no fractions and no strings.
Sensors therefore give shares in percent.

```rive
int health = sense(health)
health = health - 10
int list = [3, 1, 2]
list[0] = 5
log list
```

- `int` declares a variable; without it a new name cannot be assigned. A name that was never declared reads as 0.
- A variable declared inside `for` disappears after its `end`. One declared inside `if` or `while` stays.
- Reading past the end of an array gives 0, writing past the end is an error. Array indices start at 0.
- Assigning an array to another variable gives a second name to the same array.
- `log` prints an expression with its value, for example `list = [5, 1, 2]`.

### Operators

From the strongest to the weakest:

| Operators | Meaning |
|---|---|
| `-x`, `!x` | Negation; "not" gives 1 for 0 and 0 for anything else |
| `*`, `/`, `%` | Division drops the fraction; division and remainder by 0 give 0 |
| `+`, `-` | |
| `>`, `<`, `>=`, `<=`, `==`, `!=` | 1 when true, 0 when false; one comparison per pair of brackets |
| `&&` | "And"; the right side is skipped when the left one is 0 |
| `\|\|` | "Or"; the right side is skipped when the left one is not 0 |

Any number except 0 counts as true. An array inside arithmetic counts as 0.

### Conditions

```rive
int food = sense(food)
if food < 0
~print nothing to eat here
elif food < 5
~print food is right here
else
~print food in {food} metres
end
```

### Loops

```rive
int total = 0
for i = 1 to 10
if i % 2 == 0
continue
end
total = total + i
end

while total > 0
total = total / 2
if total == 3
break
end
end
```

`for` counts up by one and includes both ends; when the start is larger than the end the body does not run.

### Parameters, result, calls

Parameters stand in brackets on the first line. `>>` returns a value and ends the script; without it the result is 0.
A saved script is called like a function. This one is saved as `square`:

```rive
(x)
>> x * x
```

and another one uses it:

```rive
int area = square(12)
log area
```

The number of arguments must match. A parameter is always a number: an array passed to a script arrives as 0, but a script may return an array.
A script sees only its own variables. A script may call itself.

## Functions

| Function | Result |
|---|---|
| `abs(x)`, `sign(x)` | Absolute value; -1, 0 or 1 |
| `min(a, b, ...)`, `max(a, b, ...)` | Smallest, largest; also of one array |
| `sum(a, ...)`, `avg(a, ...)` | Sum, mean without the fraction; also of one array |
| `clamp(x, low, high)` | `x` kept between two bounds |
| `pow(x, n)`, `sqrt(x)` | Power with `n` not negative; root without the fraction |
| `dist(x1, z1, x2, z2)` | Distance between two points of the map |
| `rand()`, `rand(n)`, `rand(a, b)` | Random number; from 0 to `n` - 1; from `a` to `b` - 1 |
| `len(list)`, `array(n)`, `array(n, x)` | Length; a new array of `n` zeros or of `n` times `x` |

## Sensors

`sense(name)` reads the world at the place of the player's body and the body itself. Nothing is read from afar: a script knows no more than a creature standing there.

| Name | Value |
|---|---|
| `x`, `y`, `z` | Position in metres; `y` is the height |
| `rain`, `cloud`, `charge`, `wet` | Rain, cloud cover, storm charge, wetness of the ground, 0..100 |
| `fire` | Metres to the nearest fire, -1 when none is in sight |
| `day` | Phase of the day, 0..100 |
| `season` | Warmth of the season, -100 in midwinter to 100 in midsummer |
| `winter` | 1 in winter |
| `time` | Seconds of simulation time |
| `health`, `energy`, `stamina` | Share of the maximum, 0..100 |
| `stress`, `age` | Stress; share of the longest possible life, 0..100 |
| `hungry`, `cold`, `sick`, `rest` | 1 while the body starves, freezes, is ill, rests |
| `colony` | Number of the player's colony, -1 without one |
| `nest` | 100 in the centre of the own nest, 0 outside it |
| `food` | Metres to the nearest food within the detection radius of the body, -1 when there is none |
| `foodx`, `foodz` | Where that food is; 0 when `food` is -1 |

Outside a world every sensor gives its empty value. On a client connected to another host only the position, `health`, `energy`, `stamina`, the time and the season are reliable:
weather, stress, hunger, illness and the colony live on the host and read as empty.

## Waiting and input

- `wait 500` pauses the script for that many milliseconds.
- `get` waits for a number and is used as a value. The number comes from `~input 5`, from the input panel or from a gesture whose name is a number.
- `send(name, value)` passes a number to a device and gives its answer. `~interactors` lists the devices, `~reset <name>` resets one.

```rive
~print guess the number from 1 to 9
int secret = rand(1, 10)
int guess = get
while guess != secret
if guess < secret
~print more
else
~print less
end
guess = get
end
~print yes, {secret}
```

## Terminal commands from a script

A line that starts with `~` is a terminal command up to the end of the line. `{name}` is replaced by the value of the variable.
An unknown or refused command stops the script. A command that runs and only prints a complaint about its arguments does not.
The `~` may be left out when the line starts with a command name, but then the text is taken apart into words and signs, so prefer the full form.

## Repeating

`~every <ms> <script> [numbers]` runs a script now and then again after each pause. `~every` lists the repeats, `~stop <script>` ends one, `~stop all` ends every running script.

- The interval is 250 ms to one hour. A script has one repeat: a new one replaces the old.
- The script is found by name each time, so a saved edit works from the next run.
- An error ends the repeat and is printed.
- Leaving the world ends all repeats. To have one in every world, start it from the `start` event.

## Events

`~on <event> <script> [numbers]` runs a script when something happens. The choice is remembered between launches of the game and holds for every world.
`~on` lists events and handlers, `~off <event or script>` and `~off all` remove them.

| Event | Happens when |
|---|---|
| `start` | The player enters a world |
| `day`, `night` | Day or night begins |
| `winter` | Winter begins |
| `rain`, `storm` | Rain reaches the player; a charged cloud stands over the player |
| `fire` | A fire comes into sight |
| `wound` | The body is hurt |
| `weak` | Little health is left |
| `hungry`, `cold`, `sick` | The body begins to starve, to freeze, falls ill |
| `death` | The body died and the player is in a new one |

- An event happens when a state begins, not while it lasts. On entering a world the states that already hold count as beginning.
- A handler added in the middle of a storm waits for the next storm.
- One handler starts at most once a second and never while its previous run still works; what is missed shows as skipped in `~on`.
- An error is printed and the handler stays.
- On a client connected to another host the events of the weather and of hunger, cold and illness do not happen.

A script for the autostart is among the ready-made ones: put into `boot` what every world should begin with and switch it on with `~on start boot`.

## Gestures

Tap left Alt to edit the library. Hold left Alt to open the pad, draw, then tap to recognize. Use **Add missing defaults** to add the starter drawings to an existing library.

| Name | Drawing | Request |
|---|---|---|
| `circle` | Closed circle | Ask for fuel at your feet when the hearth needs it |
| `cross` | Two diagonal strokes forming an X | Warn the colony of danger at your feet |
| `arrow` | Rightward shaft and an angled head | Work on the nearest eligible site of your colony, as with N |
| `wave` | One crest then one trough | Guard once |

Both marks require a living member inside its civil nest and share the same cooldown. Drawing a gesture uses the same server checks as other inputs.

Rename a drawing to `rive:hello` to run the loaded player script `hello`. For arguments, use the terminal line `~execute hello 3`. A gesture named by a number answers `get`.

- Draw, type the name, add. The name stays in the field, so the next drawing becomes the next sample of the same gesture. A gesture holds up to 5 samples.
- The library shows a drawing of a sample and its number. A click on the row shows the next sample and puts the name into the field; the cross deletes the sample on show.
- Three samples drawn the way you really draw are a good number: more of them also make strangers' scribbles easier to accept.

## Ready-made scripts

The game brings a few scripts. They are ordinary files of yours: open one with `~edit`, change its numbers and texts, save, or delete it.
Nothing starts by itself. An update never touches an edited copy and does not return a deleted one; `~file restore <name>` does, and discards the edits.
If you already had a script of that name, yours is kept.

| Script | What it does | Start |
|---|---|---|
| `watch` | Warns about fire, wounds and hunger, points to food | `~every 10000 watch` |
| `way` | Distance and direction to a point | `~execute way 120 -45` |
| `forecast` | Whether a storm grows or leaves | `~on storm forecast` |
| `mark` | Prints where the body was hurt | `~on wound mark` |
| `patron` | Puts spare energy of the body into a law of the world | `~every 60000 patron 3 5` |
| `boot` | What to switch on in every world | `~on start boot` |
| `census` | State of a colony; developer builds only | `~every 60000 census 1` |
| `trial` | Tries a colony with winter and illness; developer builds only | `~execute trial 1` |

## Recipes

Point to the nearest food; save as `food_way`, start by a gesture named `~execute food_way`:

```rive
if sense(food) < 0
~print no food in sight
>> 0
end
int east = sense(foodx) - sense(x)
int north = sense(foodz) - sense(z)
~print food: x {east}, z {north}
>> sense(food)
```

A storm on demand in a developer build; save as `storm`, run with `~every 60000 storm`:

```rive
if sense(charge) < 20 && sense(day) > 70
~weather storm
end
```

Collect readings and average them:

```rive
int samples = array(10)
for i = 0 to 9
samples[i] = sense(energy)
wait 1000
end
>> avg(samples)
```

## Errors

An error reads `script:line: message`, with lines counted as in the editor. Frequent ones:

| Message | Cause |
|---|---|
| `Variable 'a' not declared` | Assignment without `int` before the first use |
| `Argument count mismatch` | The number of arguments differs from the first line of the script |
| `File a not found` | No script or function of that name, or it was saved with a mistake |
| `Command failed` | The command is unknown, refused in this session, or absent from a release build |
| `Operation limit exceeded` | Too much work in one run: usually a loop that never ends |
| `Too many running scripts` | Others are still waiting in `wait` or `get` |

## Limits

| What | Limit |
|---|---|
| Statements and loop turns in one run, called scripts included | 10000 |
| Scripts working at the same time | 4 |
| Nested script calls | 32 |
| One `wait`; one `get` | 60 seconds each |
| All waiting in one run | 5 minutes |
| Source text | 65536 characters, 128 nested blocks |
| Array literal, `array` | 256 elements |
| Arguments of a call | 16 |
| Repeats; event handlers | 8; 16 |

A long computation is spread over several frames. A command that starts another script with `~execute` gives it a run of its own.

## World commands

These change the world for free, so they exist only in developer builds and only while no other player is connected.
`~help <name>` prints the full form.

| Command | Action |
|---|---|
| `~tp x z`, `~tp x y z` | Move the body; `~` and `~10` count from where it stands |
| `~weather rain`, `storm`, `dry`, `strike`, `clear` | Clouds over the player, lightning, clear sky |
| `~ignite [radius]` | Set fire to what burns nearby |
| `~time noon`, `~time 70`, `~time speed 2` | Phase of the day, speed of the simulation |
| `~season winter`, `~season 40` | Phase of the year, until the world is left |
| `~spawn <count>`, `~give <item> [count]`, `~set` | Agents, items, values of the body |
| `~infect <count> [length]`, `~infect me` | A random strain for the nearest agents or for the player's body |
| `~seed <species> [count] [radius]`, `~seed refill` | Cells around the player; a new sowing everywhere |
| `~kill <species>`, `~kill all` | End a species of cells in the loaded chunks |
| `~colony`, `~colony <number>` | All colonies; one of them |
| `~rules find`, `get`, `set`, `reset` | Rules of the running world; the asset is not touched, only fractional rules change |
