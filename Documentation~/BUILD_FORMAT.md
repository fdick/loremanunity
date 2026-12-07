# The `.lorebuild` file

What a game needs from a Loreman project, packed once by the **Build** button (project list → the hammer on a project card, or right click →
“Build for the game”). The Unity package `com.loreman.unity` reads it. Server code: `src/Services/Maps/Application/Build/`, endpoint
`GET /api/build?projectId=…&name=…` (and `/api/build/manifest` for the manifest alone).

The file holds **dialogues** (graphs, texts in every language, speakers, **voice-overs**), the **items** of the project (names, descriptions, numbers, text parameters, pictures, folders) and its
**quest chains** ([Quests](#quests)).

## Principles

- **A ZIP of small parts**, so a person can open it and look. The parts the game reads are binary and compact.
- **Texts are apart from graphs.** A graph holds only the *numbers* of its texts; the words are in string tables, one per dialogue and language.
  That is what lets the game load a dialogue and its words only when it needs them, and only in the language being played.
- **Deterministic.** The same project gives the same bytes (entries are sorted, the ZIP time is fixed). `contentHash` and every dialogue's `hash`
  tell the Unity importer what changed, so it remakes only that.
- **Only what the game can show.** A line that cannot be reached from Start is left out, with its texts and voice-over. Notes are kept as they were typed. Positions on the canvas
  and photos of speakers are not in the file.

## Layout

```
manifest.json                      what is inside (JSON, read first)
dialogues/{id}.bin                 the graph of one dialogue (id: 32 hex digits, no dashes)
texts/{language}/{id}.bin          the texts of one dialogue in one language (only when it has any)
texts/{language}/speakers.bin      the names and descriptions of the speakers in one language
items/items.bin                    the catalog of the items: folders, items, number parameters (only when the project has items)
items/icons/{hash}.{png|jpg}       the pictures of the items (identical pictures are one file)
texts/{language}/items.bin         the names, descriptions and text parameters of all the items in one language
quests/quests.bin                  the quest chains: quests and links (only when the project has chains)
texts/{language}/quests.bin        the names and descriptions of all the chains and quests in one language
npc/npc.bin                        the NPCs: what the game implements, the expanded programs, the NPCs that run them (only when the project has NPCs that go in)
texts/{language}/npc.bin           the names, descriptions and lines of all the NPCs in one language
npc/layout.bin                     where the states of the NPCs' brains are drawn, for the tools of the game (only when NPCs go in)
audio/{language}/{dialogueId}/{id}.{ext}   the voice-over of a line or an answer in one language (id: 32 hex digits; ext: mp3, wav, ogg, m4a)
```

### manifest.json

camelCase, indented.

| field | meaning |
|---|---|
| `format`, `formatVersion` | `"loreman.build"`, `2` (version 2 added voice-overs and the `audio` fields of the graph). A reader refuses a newer `formatVersion`; adding a part does not raise it. |
| `projectId`, `projectName`, `builtAt` | where it came from; `builtAt` is **not** part of the hash |
| `contentHash` | 32 hex digits: the SHA-256 (cut) of the manifest without time and hash, then every part in path order (path, bytes; for a voice-over: path, size, upload time) |
| `baseLanguage`, `languages[]` | `{code, total, translated, stale}` for the base language and every target language. `stale` = translated from an original that has changed since |
| `speakers[]` | `{id, color, nameKey, noteKey}`; the speakers who talk in the build, sorted by id. Nodes refer to them by index. `noteKey` 0 = no description |
| `groups[]` | `{id, name}` of the dialogue groups |
| `items` | absent when the project has no items (or the build leaves them out). `{catalog, hash, count, folders, texts, icons[], skippedIcons}`: `hash` covers the catalog, all the item texts and all the pictures; `icons[]` the paths of the pictures; `skippedIcons` pictures that are not in the file because Unity cannot import their format (webp; the web client only makes png and jpeg) |
| `quests` | absent when the project has no quest chains (or the build leaves them out). `{catalog, hash, chains, count, texts}`: `catalog` the path `quests/quests.bin`; `hash` covers the catalog and all the quest texts; `chains` and `count` the number of chains and of quests; `texts` how many texts they have in the language of the project |
| `npc` | absent when the project has no NPCs and no declarations that go in (or the build leaves them out). `{catalog, hash, programs, npcs, declarations, texts}`: `catalog` the path `npc/npc.bin`; `hash` covers the catalog and all the NPC texts; `programs` how many programs (NPCs whose brains come out the same share one); `npcs` how many NPCs are in the file (drafts and broken ones are not); `declarations` how many actions, queries, events, markers and shared variables the catalog declares; `texts` how many texts they have in the language of the project. `layout` (the path `npc/layout.bin`) and `layoutHash` (a code of that part alone) are there when at least one NPC goes in ([NPC layout](#npc-layout)); `hash` does not cover the layout |
| `dialogues[]` | `{id, name, groupId?, graph, hash, nodes, texts, audio[]}`; `hash` covers the graph, all its tables and all its voice-overs (a recording by its path, size and the time it was uploaded: the file is streamed, so the bytes are not read for the hash). `audio[]` is `{id, key, language, path}`: `id` the line or answer, `key` the key id of its voice-over (`audio:{guid}`, the number the graph holds in its `audio` field) |

Language codes are Loreman's (`en`, `pt-br`); the Unity importer turns them into locale codes (`pt-BR`).

### Text keys

Every text has a Loreman key (`node:{guid}`, `option:{guid}`, `link:{guid}`, `speaker:{guid}:name`, `speaker:{guid}:note`, the keys of the items and of the [quests](#quests); guids lower case with dashes) and a
**number**: `KeyId(key)` = the first 8 bytes of SHA-256(UTF-8 key) as a little-endian `int64`, with the sign bit cleared, and 1 instead of 0.
It never changes, so tables keep their ids between builds. `0` in a graph means “no text”.

### `dialogues/{id}.bin`

Little-endian. `varint` = 7 bits per byte, high bit = another byte follows. A *ref* is an index plus one (0 = nothing). `guid` = 16 bytes
(.NET `Guid.ToByteArray()`). `string` = varint length + UTF-8.

```
"LDLG" · u8 version=2 · guid dialogueId · varint entry(ref) · varint nodeCount · nodeCount × node

node  = u8 kind (0 line, 1 choice) · guid id · varint speaker(ref into manifest.speakers) · i64 text · i64 audio · string note · then
  line   : varint next(ref) · i64 nextLabel
  choice : varint answerSpeaker(ref) · varint optionCount · optionCount × ( guid id · i64 text · i64 audio · varint next(ref) · i64 label )
```

Nodes are in reading order (breadth first from Start); `entry` is where Start leads. A line has one way on; every answer of a choice has its own.
`nextLabel` / `label` are the words on the arrow, if any. `audio` is the key id of the voice-over (0: none in any language); a reader of version 1 files treats it as 0.

### Voice-overs

A voice-over belongs to a line or to an answer and to a language; the one recorded for the language of the project is written under that language's code. A recording is put into
the file **as it was uploaded** (stored, not compressed again), except when the build asks to compress: then a **wav** recording is made into **Ogg Vorbis** (quality 3, channels and
sample rate as they were) and its path ends in `.ogg` (mp3, ogg and m4a are never re-encoded). A build can also leave the voice-overs out, and take only some of the project's languages (the language of the
project is always in). A recording is left out if its line is not reachable, its language is not one of the project's, or its format is
not mp3, wav, ogg or m4a. Two recordings of the same thing in the same language: the last one counts. The game gets a voice-over only in its own language: there is no fallback
to the base language (a translated line read in the original voice is wrong more often than it helps).

### `texts/…/*.bin` (string tables)

```
"LSTR" · u8 version=1 · varint count · count × ( i64 id · string key · string text )
```

Sorted by key. A target language holds only the texts that are translated; the game falls back to the base language for the rest.

## Compatibility test

`LoreBuildTests.The_sample_build_for_the_unity_package_can_be_written` writes `sample.lorebuild` when `LOREMAN_FIXTURE_DIR` is set (`DemoBuildTests` writes `CityGate.lorebuild`, the demo of the
package's samples). Both hold the quest chain “Enter the city” (`QuestBuildTests.EnterTheCity`, translated into Russian) with ids that never change: the chain
`01a1a892-d77e-7fc1-9e67-000000000c01`; the quests `…000000000a01` reach the gate, `…a02` find the letter and `…a03` learn the password (parallel), `…a04` pass through the gate (joins both, “all”),
`…a05` the sewers (after `a04` **failed**, manual start), `…a06` bread for the guard (optional). The package keeps a copy in
`Tests/Fixtures/`; its tests read it with the package's own readers. When the format changes, regenerate the file and copy it, so both sides are tested
against the same bytes:

```bash
LOREMAN_FIXTURE_DIR=/path/to/fixture dotnet run --project tests/Loreman.Tests -- --treenode-filter "/*/*/LoreBuildTests/*"
```


### Items

The items are small, and a game wants the name and picture of every one of them at hand (an inventory lists them), so unlike the dialogues they are **not split up**: one catalog, one table of
texts per language, and the pictures. Each item is the `Item` of the Items tool: a name, a description, a picture, **number parameters** and **text parameters**, in a folder or at the top level.

**`items/items.bin`** (little-endian, `varint` and `string` as in the graph, a *ref* is an index plus one, 0 = nothing):

```
"LITM" · u8 version=1
varint statCount   · statCount × ( string name · string unit )       the number parameters in use, each once (“Damage” “pt”); an item refers to one by its index
varint nameCount   · nameCount × string                              the names of the text parameters in use, each once (“Lore”)
varint folderCount · folderCount × ( guid id · varint parent(ref) · string name )     a parent comes before its children
varint iconCount   · iconCount × string path                         the pictures
varint itemCount   · itemCount × item

item = guid id · varint folder(ref) · i64 name · i64 description · varint icon(ref) · varint statCount · statCount × ( varint stat · number )
       · varint fieldCount · fieldCount × ( varint nameIndex · i64 text )
number = u8 0 · zigzag varint        a whole number: 15 is one byte, −30 is one byte
       | u8 1 · f64                  anything else
```

Items are sorted by id and folders by tree and name, so the same project gives the same bytes. `i64 name` and `i64 text` are key ids of `texts/{language}/items.bin`
(`item:{guid}:name`, `item:{guid}:description`, `item:{guid}:field:{name}`; `description` is 0 when the item has none, and a text parameter with no text is left out). The table of a
language other than the base holds only what is translated: the game falls back to the language of the project, as it does for dialogues.

A **number parameter** is one of the Progression tool, in the group named like the item (“Sword: Damage”). In the file it is its **name and unit** (“Damage”, “pt”), so the sword's and
the potion's Damage are one entry of `stat`. Names are not translated. The unit and the name are what a game shows next to the number; the name is also how code asks for it.

**Pictures** are the files the web client made (png, or jpeg when a png was too heavy; at most 192 px on the longest side). They are stored as they are in `items/icons/`, under a code of
their bytes, so two items with the same picture take one file. A webp picture (only an import can make one) is left out and counted in `skippedIcons`.

Size: 2000 items with three small numbers each are about 50 bytes apiece in the catalog; the pictures are the bulk, and the file keeps them once.

### Quests

The quest chains of the Quests tool ([QUESTS.md](QUESTS.md), which also says what the states mean when a game runs them). Like the items they are small and wanted at hand, so they are **not split up**:
one catalog and one table of texts per language. The part is new in files of `formatVersion` 2 and **does not raise it**: a reader that does not know it ignores it. A build takes the quests unless it is
asked not to (`quests=all|none`, default `all`).

**`quests/quests.bin`** (little-endian, `varint`, `guid` and `string` as in the graph):

```
"LQST" · u8 version=1 · varint chainCount · chainCount × chain

chain = guid id · i64 name · i64 description · varint questCount · questCount × quest · varint linkCount · linkCount × link
quest = varint byteLength · [ guid id · i64 name · i64 description · u8 flags · string note ]
link  = varint from · varint to · u8 when (0 completed, 1 failed)
flags : 1 optional · 2 join “any” (else “all”) · 4 manual start (else automatic)
```

- Every quest is **prefixed by its length** in bytes (the bracket, without the prefix itself): a later version may add fields at the end of a quest, and a reader of version 1 skips them.
- `from` and `to` are the **index of a quest in this chain's list** (from 0, not a ref). The ids of the links and the places on the canvas are not in the file. The graph has no cycles.
- `i64 name` and `i64 description` are key ids of `texts/{language}/quests.bin`, from the keys `questchain:{guid}:name`, `questchain:{guid}:description`, `quest:{guid}:name` and
  `quest:{guid}:description` (`KeyId`, as above). **0 = no text**: a chain without a description, a quest without a name or a description.
- `note` is the designer's note of the quest, as it is stored; it is not translated.

**Deterministic:** chains are ordered by the time they were made, then by id; the quests of a chain **topologically** (a quest comes after every quest that leads to it), and among the quests that
could come next the one with the smallest id first (ids compare as their text does); links by `from`, then `to`. Every chain is written, also an empty one. Server code: `QuestsWriter`.

A project with quest chains and no dialogues or items can be built. With `quests=none` the file is the one of a project without quests. `GET /api/build/estimate` says in `quests` how many quests
would go in (0 when they are left out).

**`texts/{language}/quests.bin`** is a string table (`LSTR`, see above) with the texts of all chains and quests. The table of a language other than the base holds only what is translated, and there is
no table when there is nothing to put in it. These texts are counted in `languages[]` like all others.

### NPCs

The brains and NPCs of the NPC tool (Loreman's docs/NPC.ru.md; the game runs them with the NPC core of the Unity package, `Loreman.Npc`). Like the quests they are small and wanted at hand, so they are **not split up**: one
catalog and one table of texts per language. The part is new in files of `formatVersion` 2 and **does not raise it**: a reader that does not know it ignores it. A build takes the NPCs unless it is asked not to
(`npc=all|none`, default `all`).

**What goes in.** An NPC goes in when it has a brain the game can run. Left out, and named in the estimate: an NPC without a brain (a draft; a *template* without a brain is only a profile to inherit from and
is not mentioned), and every NPC the problems list marks as an error: a base that is gone or goes round in a circle, a brain that is gone or is a sub-brain, a graph over the limits (150 states and 400 transitions, six
levels), a program of more than **1000 states** once the sub-brains are put in, a reachable state whose action or sent event has been deleted, a level whose start is disabled. What is only unfinished (a layer that
no longer fits its base, a reference to something deleted, a state nothing leads to) does not keep an NPC out: a child with overrides that no longer apply builds, with a warning. States nothing leads to are
drafts and are not in the file; the states an heir copies or adds are counted in its graph like any other (the copy of a composite replaces the original, an added state is one more).

**A program** is the brain of an NPC worked out: the server takes the brain of the nearest base that has one, lays the layers of the bases and of the NPC itself over it (overrides, disabled and added states, starts),
leaves out what is not active, puts every sub-brain in where its state stands, and makes everything an index. Inside a sub-brain a parameter is **replaced by what the state passed**: a constant, a parameter of the
brain, a variable (an `InOut` parameter is that variable, so writing to it writes there); a parameter that was not given its default (else the empty value of its type). So the arguments of a sub-brain are positional
by the parameters of the sub-brain and cost nothing at run time. NPCs whose programs come out equal (for instance NPCs that differ only in the values of parameters) share one program; an heir with a changed graph has
its own. The core of the Unity package refuses a program that breaks its rules, so what the server's rules only mark as unfinished is made fit here, and told in the estimate: a transition with neither event nor
condition, a condition with a leaf that is not finished or whose values do not fit, a transition to a state that is not there, an effect that does not fit, a state without a name (it is called after its kind and
id), an argument that is missing or of the wrong type (the default of the parameter, else the empty value of its type; an action that needs a value of any type and has none makes the state wait), an action or a
sub-brain that is gone (the state waits), a container that cannot be entered, an arrow that leaves a state which is an exit now (nothing leaves an exit). A brain that has more than 64 variables once the layers are laid over it is left out (an error). The numbers a game gives back (a reputation, the time of day) are **queries**; the data of the Progression tool is never in a build.

**`npc/npc.bin`** (little-endian, `varint`, `guid`, `string` and `i64` as above; a *ref* is an index plus one, 0 = nothing):

```
"LNPC" · u8 version=1 · declarations · shared · programs · npcs
declarations, shared, programs, npcs = varint count · count × record
record = varint byteLength · [ fields ]          (a later version may add fields at the end of a record: a reader skips them)

declaration = guid id · u8 kind · string codeName · i64 signature · varint paramCount · paramCount × param · varint outcomeCount · outcomeCount × (guid id · string name) · u8 result · f32 keepFor
param       = guid id · string name · u8 type · u8 hasDefault · [value]          (no default: the argument is required)
shared      = guid id · i64 key · string name · u8 type · value
program     = i64 key · string name · states · transitions · conditions · operands · constants · effects · actions · queries · events · variables
npc         = guid id · i64 name · i64 description · guid speaker · i64 speakerName · varint program(ref) · u8 flags · u8 tickClass · varint valueCount · valueCount × (i64 key · value)
```

- **Declarations** are what the game implements: `kind` 0 action, 1 query, 2 event, 4 marker (the project's declarations, by id; the built-in actions and events are not listed: programs name them by the ids made of
  their names, `NpcKeys.IdFromName("builtin", "Wait")`). `signature` is the shape of the declaration (its id, its parameters and outcomes by id and type, the type of the result: **not** the names, so a rename keeps it) as the
  key id of `npc:signature:{shape}`; never 0 (0 means “not checked”). `result` is the type a query returns, `keepFor` the seconds an event that no transition took stays in the queue. A parameter that is not required and has
  no default in Loreman has the empty value of its type as its default here. Types are the numbers of Loreman's `NpcValueType`. **Shared** variables are the project's `Variable` declarations; `key` is `KeyId("npc:shared:{id}")` and
  names the variable in every program that reads it.
- **value** = `u8 type` and then: bool `u8`; int and enum zigzag varint; float and duration `f32`; text `string`; line `i64` (the key id of its text in `texts/{language}/npc.bin`, 0 = none); the references
  (npc, item, quest, chain, dialogue, speaker, marker) `guid`; an object of the game and a position nothing (only the game gives one).
- **A program** has its arrays written one after another. `states`, `transitions`, `conditions`, `operands`, `constants`, `effects` are `varint count` and the records; `actions`, `queries`, `events` are `varint count` and
  the `guid`s of the declarations (built-in ones too) the program uses; `variables` the same with `i64 key · string name · u8 type · u8 scope · value default · u8 keep · varint owner`
  (`scope` 0 parameter of the brain, 1 local, 2 of the NPC, 3 shared; `owner` the state of the root or of the sub-brain that declares a local variable, 0 for the others).
  - `state` (with its length) = `i64 key · u8 kind · varint parent(ref) · varint firstChild · varint childCount · varint start(ref) · varint action(ref into actions) · range args · range locals · range globals · range finishes ·
    u8 flags · u8 exit · varint exitIndex(ref) · string name · varint exitCount · exitCount × string`. A `range` is `varint start · varint count`. State 0 is the root (the graph of the brain itself, a composite). States are
    in breadth first order, so **the children of a state follow each other** and a parent always comes before its children. `kind` is 0 action, 1 composite, 2 parallel, 3 sub-brain (a composite with local memory and the named
    exits it lists), 4 exit. `flags`: 1 uninterruptible, 2 resume. `exit` is 0 success, 1 failure; `exitIndex` the named exit of the sub-brain it leaves by. The `args` of an action state are its operands, **one for each
    parameter of the action in the order of the declaration** (`SendEvent`: the index of the event in `events` as an int constant, the kind of the target as an enum constant, the target, then one for each field of the event).
  - `transition` (with its length) = `i64 key · u8 kind · varint level · varint from(ref) · varint to(ref; 0 = Back) · varint event(ref into events) · range condition · range effects · zigzag priority · f32 cooldown ·
    u8 cooldownFrom · varint maxFires · u8 firesScope · u8 flags · u8 on · varint onIndex`. `kind` 0 local, 1 global, 2 finish; `level` the state whose graph the transition belongs to. **A state's transitions are grouped by its
    owner and sorted in the order they are tried** (finish: a named result first, then success or failure, then “any”; each by priority, highest first, then the order of the list). `flags`: 1 interrupt, 2 force, 4 re-enter.
    `on` 0 success, 1 failure, 2 any, 3 outcome, 4 exit with `onIndex` the outcome of the action or the named exit of the sub-brain.
  - `condition` = `u8 kind · u8 compare · operand a · operand b · zigzag value · range args`: a flat array of **postfix** steps; a leaf pushes, `all` / `any` (`value` = how many) and `not` take. `kind` 0 compare, 1 quest,
    2 chain, 3 item count, 4 time in state, 5 chance, 6 query, 7 all, 8 any, 9 not; `value` is the state of the quest or chain, the owner of the items (0 NPC, 1 player) or the index of the query in `queries`, whose
    arguments are the `args` range of `operands` (one for each parameter).
  - `operand` = `u8 kind · varint index`: 0 nothing, 1 a constant, 2 a variable, 3 a field of the event of the transition (all by index). `effect` = `u8 kind (0 set, 1 add) · varint variable · operand value`.
- **NPCs** are by id. `speaker` is the speaker of the NPC (or the empty guid) and `speakerName` its name in the table of the NPCs; speakers of NPCs are **not** added to `manifest.speakers` (dialogues refer to those by
  index). `flags`: 1 template. `tickClass` 0 active, 1 near, 2 far, 3 asleep, 255 none given (its bases' are used when it has none). The `values` are the values of the NPC and its bases that differ from the defaults of
  the program, by the key of the variable. Only parameters and the memory of the NPC are written so: the core sets a **local** variable of the brain back to its default whenever the brain is entered, so what an NPC gives to one
  is the default of its program (such an NPC has a program of its own); a value the program has no variable for, or of another type, is refused by the reader.
- **Keys** do not depend on the order of anything and survive renames and overrides (they are what a save holds): a state `KeyId("npc:state:{chain}/{id}")`, the root `KeyId("npc:state:")`, a transition
  `KeyId("npc:transition:{chain}/{id}")`, a variable `KeyId("npc:var:{chain}/{id}")` (the parameters and the memory of the NPC have the empty chain), a program `KeyId("npc:program:{brain}")` and, for an heir whose graph is its own,
  `…/{npc}`. `{chain}` is the ids of the sub-brain *states* the state stands in, each with a slash in front (`/{id}/{id}`), so two uses of one sub-brain differ. An override keeps the ids of the state and its
  transitions, so its keys are the base's; if the base moved a state out of an overridden composite and the id is in the graph twice, the copy's key is that of its own place with `@{id of the override}`; the same goes for the transitions it leaves and for the chain of a sub-brain that stands in a copy.
  Guids are written as 32 digits with dashes in lower case.

**Deterministic:** NPCs are ordered by id, programs by the brain and then the NPC that owns them (an NPC that does not change the graph before one that does), declarations by id, constants by first use.

**`texts/{language}/npc.bin`** is a string table (`LSTR`, see above) with `npc:{guid}:name`, `npc:{guid}:description`, `npctext:{guid}` (a line of a brain, of the values of an NPC or of its layer) and
`speaker:{guid}:name` of the speakers of the NPCs. The table of a language other than the base holds only what is translated, and there is none when there is nothing to put in it. The name of a speaker is counted once in
`languages[]` though two tables may hold it.

#### NPC layout

**`npc/layout.bin`** says where each state of an NPC's program is drawn in Loreman's graph editor, so that a tool of the game (the Brain Monitor of the Unity package) can show the graph the way it was drawn. The game does not run
on it, and it is a part of its own: `npc/npc.bin` does not change when somebody moves a card (nor does `npc.hash`; `npc.layoutHash` and `contentHash` do), and a reader that does not know the part loses nothing (package 0.18.0 and
older ignore it and the two manifest fields).

```
"LNPL" · u8 version=1 · layouts · npcs
layouts, npcs = varint count · count × record          a record = varint length · that many bytes
layout        = varint stateCount · stateCount × (i64 stateKey · f32 x · f32 y)
npc           = guid npcId · varint layout(ref)
```

- **Places** are those of the canvas the state is drawn on. Every level of a brain (the brain itself, a composite, the flows of a parallel) is a canvas of its own in Loreman, so a place is relative to its level, not to the parent state.
  Inside a sub-brain state they are the places of the sub-brain's own graph. For an NPC with a base they are what its graph editor shows: an inherited state lies where the base has it, a state the NPC (or a base on the way) overrode
  or added lies where that layer has it. A state nobody ever moved is at (0, 0); a reader arranges a level whose states are all in one spot by itself.
- **States** are named by their [keys](#npcs) of `npc/npc.bin`, in the order of the program; the root (state 0) has no place. The places of “any state”, “Back” and the start are not stored: Loreman works them out from the states.
- **Per NPC, not per program:** heirs whose programs come out equal share a program and may still have moved their copies. Every NPC of the catalog has an entry, and equal layouts are written once.
- **Deterministic:** NPCs in the order of the catalog, layouts by first use. A reader takes a record by its length and skips what it does not know at its end.

`GET /api/build/estimate` says in `npcs`, `npcPrograms` and `npcBytes` what would go in (the catalog and the tables, as written, before the ZIP), in `npcExcluded` how many NPCs are left out, and in `npcNotes`
`{npcId, name, excluded, message}` which and why (and, with `excluded` false, what was changed in an NPC that goes in: a warning of its problems, a transition left out, a default put in, the states that are drafts);
the first 200 are listed, `npcNotesOmitted` more are not. All are 0 or empty with `npc=none`. The desktop app builds on the files of the project with the same code and the same endpoints.

**Compatibility test:** Loreman's `NpcBuildTests.The_fixture_for_the_unity_package_is_the_build_of_the_sample_project` compares the build of the “NPC Basics” sample (`NpcBuildSample`: a guard that patrols by a sub-brain with
parameters, sleeps at night, answers an alarm and a player who wants to talk; an heir that sleeps longer and yawns; one that only has another gate; a beggar; two drafts) with `tests/Loreman.Tests/Fixtures/npc.lorebuild`
byte for byte. `LOREMAN_WRITE_NPC_FIXTURES=1` writes it again, `LOREMAN_FIXTURE_DIR` also copies it to a folder; this package keeps a copy in `Tests/Fixtures/npc.lorebuild`, which `NpcBuildReaderTests` reads with `NpcBuildReader` and runs for a few ticks. Loreman's tests also read the sample with a second reader of the format, written from this document.
