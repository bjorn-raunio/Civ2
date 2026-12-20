# Dawn of Ages – status

A turn-based 4X game in C#, inspired by the Civilization IV mods *Caveman2Cosmos* (prehistoric start, huge tech tree,
hunting and taming) and *Realism Invictus* (production chains, knowledge diffusion, crowding).

**Implemented: the Prehistoric and Ancient ages**, playable from 50 000 BC to about 200 BC.

## Running it

Needs Windows and the .NET 10 SDK. There are no other dependencies for the game itself (the tests use xUnit from NuGet).

```
dotnet run --project src/Civ2.App -c Release          # play
dotnet test tests/Civ2.Tests -c Release               # rules tests and full AI games
dotnet run --project tools/Civ2.Sim -c Release -- 6 320   # six AI-only games, balance statistics
dotnet run --project src/Civ2.App -- --shots C:\temp\shots   # drive the UI and save a picture of every screen
```

Saves are in `%LOCALAPPDATA%\DawnOfAges\saves`; there is an autosave every five turns. Crashes are logged next to that folder.

### Controls

| Input | Action |
|---|---|
| Left click / double click | Select (again: cycle the stack) / open city |
| Right click, numpad | Move or attack. Hover over an enemy to see the odds |
| Drag, wheel, arrows, minimap | Move and zoom the map |
| Enter / Shift+Enter | Go to what needs attention, then end turn / end turn regardless |
| Tab, Space, F, H, E, A | Next unit, skip, fortify, heal, explore, automate worker |
| B, 1–9, R | Main action of the unit (found, spread, deliver...), build improvements, build route |
| Y, G, C | Tile yields, grid, centre |
| F1–F6 | Techs, society, diplomacy, resources, empire, pedia |
| F9 / F10, Esc | Quick save / quick load, menu or close |

## Code layout

| Path | Content |
|---|---|
| `src/Civ2.Core/Data/*.json` | **All content.** Cross references are validated at start-up, and unknown fields are errors |
| `src/Civ2.Core/Defs.cs`, `Rules.cs` | Content types, loading, validation and cost curve |
| `src/Civ2.Core/TechLayout.cs` | Places the tech tree and routes its lines, so that no line runs along another or behind a box |
| `src/Civ2.Core/State.cs` | Everything that is saved |
| `src/Civ2.Core/Game*.cs` | Rules: economy, units, combat, diplomacy, turn, wildlife |
| `src/Civ2.Core/AiPlayer.cs` | AI opponents; also automated workers and city governors |
| `src/Civ2.Core/MapGenerator.cs` | World generation |
| `src/Civ2.App` | WPF client. Contains no rules |

Adding a technology, resource, building, unit, civic or improvement normally needs only JSON.
A new *kind* of effect needs an entry in `Fx`; a new gated system needs an entry in `Mechanic`.

## Done

### Content

- 107 technologies: 47 Prehistoric, 59 Ancient, and one closing "Dawn of the Classical Age"
- 99 resources: 61 on the map and 38 manufactured
- 119 buildings, including 17 world wonders and 5 national ones
- 61 units: 32 trainable, 20 animals, 3 raiders, 5 great people and captive animals
- 27 civics in 5 categories, 7 religions, 12 peoples with 10 traits, 20 promotions, 14 tile improvements

### Mechanics that unlock through the tech tree

| Mechanic | Technology | Effect |
|---|---|---|
| Hunting | Persistence Hunting | Killing animals feeds the nearest settlement |
| Diplomacy | Language | Talk to other peoples, make peace |
| Culture and borders | Oral Tradition | Settlements produce culture and claim land |
| World wonders | Cave Painting | |
| War | Tribal Warfare | |
| Resource trading | Barter | Resources for resources, later for gold |
| Capturing animals | Animal Taming | Beaten animals can be released as a permanent herd resource |
| Civics | Chiefdom | |
| Religion | Shamanism | First to certain techs founds a faith; state religion, missionaries |
| Happiness | Tribalism | Crowded people must be kept content |
| Unlimited settlement size | Mudbrick | Until then shelter, food storage, farming and herding raise the limit step by step |
| Specialists, great people | Division of Labour | |
| Gold and upkeep | Trade | Before this, surplus units cost research |
| Open borders | Treaties | |
| Free science/gold slider | Taxation | Also hurrying production with gold |

Further unlocks include trails and roads, clearing forest, ocean travel, and slavery (population for production).

### From the Prehistoric to the Ancient Age

There is no single gateway technology. Besides `requires` (all of them) a technology can have `anyOf` (at least one of them),
drawn as dashed lines in the tech tree. Farming grows out of seeds, herding out of taming, mining out of polished stone, pottery out
of cooking and storage, ancestor worship out of burial. Both ages overlap in the tree, and costs rise smoothly. A people counts as
Ancient once it knows three Ancient technologies. Planning research picks the cheapest of the alternatives.

In the tech tree, pointing at a technology lights up what it needs (white) and what it leads to (green). Drag the background to move,
wheel to scroll sideways, Shift+wheel up and down.

### Resources

- Map resources are revealed by technology and connected by the right improvement inside your borders.
- They can give yields, health, happiness or percentages, be required by buildings or units (all of / any of), speed up
  wonders, or strengthen a building.
- Workshops turn resources into goods that other workshops and units need. Examples:
  - copper + tin + charcoal → bronze → khopesh swordsmen
  - hides + bone tools → clothing
  - olives + pottery → oil, oil + incense → perfume
- A workshop that loses its inputs stands idle until they return.

### Buildings as choices

Plain "+1" buildings are avoided; what is worth building depends on the city:

- **Tile bonuses** (`tiles`): the Hunters' Lodge feeds citizens on animal tiles, the Iron Forge strengthens mines.
- **Exclusive groups** (`group`): a city has room for one Livelihood, one Sacred site, one Institution and so on (16 groups).
  Building another one tears down the first, unless an ordinary building depends on it.
- **City size** (`perPop`): the Tally Keeper suits large cities, the Sky Stones small ones.
- **Goods**: most workshops give little locally; their product serves every city, so a second one is mainly for trade.

### Other systems

- Three map types with climate, rivers and fair starting positions; fog of war
- City management with citizens on tiles, focus, specialists, build queue and optional governor
- Health, crowding and culture pressure; growing hamlets; chopping wood
- Combat with promotions, terrain, fortification, first strikes, withdrawal, siege and exact win chances
- Animals that avoid settled land, and raiders that pillage and sack
- Ships that carry units; fishing grounds
- Knowledge diffusion: techs known by peoples you have met are cheaper
- AI that expands, specialises, trades, changes civics, wages war and makes peace; four difficulty levels
- Victory by conquest, domination (55% of the land) or score at the turn limit; three game paces
- Save, load, autosave; pedia with usage lists for every resource

### Checked

33 automated tests cover the rules above, including whole AI games with consistency checks every turn and
identical continuation after loading. In simulated AI games on normal pace, the first peoples become Ancient around turn 100–118
and the end of the Ancient tree around turn 260–300, with the limit at turn 320.
**The balance has only been tuned with AI players. It still needs human playtesting.**

## Known limitations

- The AI does not settle or attack across the sea; it only explores and fishes.
- The AI is uninventive: in the last six simulated games it never adopted 11 of the 27 civics and never trained war dogs,
  horse raiders, battering rams or war galleys. They all work for the player.
- The AI rarely or never picks some building alternatives (Tax Office, Guild Quarters, House of Prayer, Slave Pens).
- A resource inside your borders is available to every city; road connections are not required.
- The map does not wrap around.
- A captured capital's national wonders are lost.
- Save files have no migration: changing content ids can break old saves.
- Graphics are simple vector shapes and symbols. There is no sound and there are no animations.

## To do

### Next ages

- [ ] Classical (start from `classical_dawn`): currency, philosophy, aqueducts, siege engines, legions, drama, roads with trade income
- [ ] Medieval: feudalism and vassals, guilds, castles, heavy cavalry, universities
- [ ] Renaissance: exploration, colonies, gunpowder, banking, printing
- [ ] Industrial: factories, railways, coal and oil chains, nationalism, corporations
- [ ] Modern and later: electricity, air power, pollution, space, ideology
- [ ] New turn limit, calendar and tech cost curve for a longer game

### Mechanics worth adding

- [ ] Connected trade network (roads, rivers, harbours) and trade route income
- [ ] Consumption of goods by quantity, not only by access
- [ ] City properties as in Caveman2Cosmos: crime, disease, education, pollution
- [ ] Random events, natural disasters, seasons and the retreating ice
- [ ] Barbarian settlements and minor peoples
- [ ] Unique units and buildings per people; several leaders each
- [ ] Revolutions and separatism, war weariness
- [ ] Espionage, defensive pacts, technology trading, world congress
- [ ] Stack limits and logistics, as in Realism Invictus
- [ ] Cultural, religious and scientific victories
- [ ] Golden ages, great generals

### AI

- [ ] Naval settling, transport and invasion
- [ ] Planning towards chains (claim tin because bronze needs it)
- [ ] Combined arms, retreat, defence of threatened borders
- [ ] Broader choice of civics and units; personalities per leader

### Interface

- [ ] Sound and music, movement and combat animation, better tile and unit art
- [ ] Tutorial or advisor for the first turns
- [ ] Combat report and filterable event log
- [ ] Group movement, rally points, worker route orders
- [ ] Tech tree search; resource and religion map layers
- [ ] Options screen, rebindable keys, hotseat or network play
