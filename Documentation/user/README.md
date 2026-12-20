# NexusUO user documentation

This tree is written for the people who *use* the shard and its tools: players, GMs, event
staff, content authors and shard operators. It describes what a thing does, what you type,
which page you open and what can go wrong at the keyboard.

It is not the place for how the code works. Every page here, except this index and
`commands.md`, has an engineering counterpart in `../Engineering/` with the same file name,
holding the architecture, the decisions, the rejected alternatives and the verification status.
Each user page ends with a pointer to it. `commands.md` is the master command list, so it has no
engineering page of its own: the code behind each command is described in that system's
engineering page.

| If you want to | Read |
| --- | --- |
| know every command added to the shard | [commands.md](commands.md) |
| donate to the Moonglow Zoo or the Vesper Museum | [community-collections.md](community-collections.md) |
| build, tune or audit spawn nodes | [spawn-engine.md](spawn-engine.md) |
| make creatures march a route | [invasion-spawners.md](invasion-spawners.md) |
| plan spawns by area and export regions | [spawn-regions.md](spawn-regions.md) |
| run a timed event with phases and rewards | [event-engine.md](event-engine.md) |
| author a quest and hand it to a player | [quest-engine.md](quest-engine.md) |
| write a creature or item definition | [prototyping-framework.md](prototyping-framework.md) |
| add or change an opposition pairing | [tribes.md](tribes.md) |
| edit tribe data from the browser safely | [tribe-tools.md](tribe-tools.md) |
| place a door or gate exactly | [door-placer.md](door-placer.md) |
| fight or staff a champion spawn | [champion-system.md](champion-system.md) |
| fight the TerMur void creatures or check their cleanup | [void-creatures.md](void-creatures.md) |
| know what the Death Knight does and drops | [death-knight.md](death-knight.md) |
| fight the Echo of Mondain | echo-of-mondain.md (local only) |
| send a fire wall across the field | moving-fire-wall.md (local only) |
| price and stock the Ultima Store | [ultima-store.md](ultima-store.md) |
| see who changed a definition and roll it back | [content-audit.md](content-audit.md) |
| read the world map and the density overlay | [map-rendering.md](map-rendering.md) |
| change a setting without silently breaking it | [config.md](config.md) |
| know how account passwords are stored and changed | [accounts.md](accounts.md) |
| ban an account, block an address, or get back in after doing it to yourself | [bans-and-firewall.md](bans-and-firewall.md) |
| sign in to the web panel as a Seer guest, and know what that opens | [web-access.md](web-access.md) |
| run the old faction war instead of Vice vs Virtue | [factions.md](factions.md) |
| join a Hero or Evil ethic, or align a creature to a faction | [ethics.md](ethics.md) |
| let a Discord bot read shard status | [discord-status.md](discord-status.md) |
| read live shard state or run an event/quest command from a tool on the shard machine | [agent-bridge.md](agent-bridge.md) |
| watch the shard's console in a browser tab | [shard-feed.md](shard-feed.md) |
| run an event or quest command from the browser and read the reply | [command-box.md](command-box.md) |
| read a player's build on the web, or hide your own | [my-characters.md](my-characters.md) |
| take, verify or restore a backup, or keep one forever | [content-backups.md](content-backups.md) |
| know why the panel cannot be framed or signed out by a restart | [web-security.md](web-security.md) |
| find out who signed in, ran a command or changed a setting | [panel-audit.md](panel-audit.md) |
| understand a "World lock" line, or start after a crash | [world-lock.md](world-lock.md) |
| stop the shard safely before a rebuild, without its console | [shutdown-request.md](shutdown-request.md) |
| restart the shard on a schedule, or by hand | [auto-restart.md](auto-restart.md) |
| fill a chest with stock goods and keep it refilling | [fillable-containers.md](fillable-containers.md) |
| watch a house decay, break open its barrels, or win its plot in a raffle | [idoc.md](idoc.md) |
| build a raidable camp and let it clean itself up | [camps.md](camps.md) |
| spell NEXUSUO in pillars of flame | [flame-text.md](flame-text.md) |
| check a command, a window or an effect without logging in by hand | [headless-client.md](headless-client.md) |
| install the Wanda plugin, build a scene, upload it, place it in the world, or remove it | [wanda.md](wanda.md) |

`commands.md` is the master command list and the copy served at `/commands`. The other pages
describe a system's workflow and only repeat a command where the flow needs it; when the two
disagree, `commands.md` is the one to correct.

## The web UI

The shard serves a small site on its web port (`5000` in this install, which sends you
to HTTPS on `5001`). Most pages are visible only
to a signed-in account of sufficient access level; `/login` and `/register` are public. Signing in uses the same account name and
password as the game client.

| Route | Page | Lowest access |
| --- | --- | --- |
| `/login` (alias `/signin`) | Sign in | Public |
| `/` | Home | Player |
| `/status` | Shard status | Player |
| `/commands` | Command reference | GameMaster |
| `/documentation` | In-browser help articles | GameMaster |
| `/my-characters` | Your characters and the player directory | Player |
| `/register` | Create a new game account (when `Kestrel.WebAccountCreation` is on) | Public |
| `/account` | Change your own password | Player |
| `/event-engine` | Event builder and runner | Seer |
| `/tribe-tools` | Tribe pairing editor | Seer |
| `/prototyping-lab` | Definition editor | Seer |
| `/quest-engine` | Quest builder | Seer |
| `/wanda` | Wanda decoration scenes: upload, place, remove | Seer |
| `/journal` | Content change audit | GameMaster |
| `/feed` | Live shard console feed | GameMaster |
| `/console` | Command box | GameMaster |
| `/config` | Settings editor for `Config/*.cfg` | Owner |
| `/accounts` | Account list and sign out everywhere | Owner |
| `/spawn-manager` (alias `/spawn`) | Spawn map, node list and editor | GameMaster |

`/commands` and `/documentation` are hand-kept copies of markdown in this tree, not rendered
from it. An edit to `commands.md` wants the same edit in
`Server/Crucible/Pages/commands.html`; the help articles are in
`Server/Crucible/Pages/documentation.html`.

## Systems without a user page

These have engineering documents only, because there is nothing an end user does with them:

| System | Why there is no user page |
| --- | --- |
| `../Engineering/licensing.md` | License inventory and provenance; no in-game or web surface |
| `../Engineering/sector-activation.md` | World wake-up behaviour; nothing to configure at the keyboard |
| `../Engineering/loot-fidelity.md` | How loot totals were matched to upstream data; no user action |
| `../Engineering/script-index.md` | A read-only search over compiled script types inside the Lab, plus the duplicate-name warning there; nothing to set up or run |
| `../Engineering/hello-world-webux.md` | How to add a web page or API; developer work |
| `../Engineering/crucible-content-registry.md` | How definitions are discovered and resolved |
| `../Engineering/node-survey.md` | Inventory of the behaviour graph; planning material |
| `../Engineering/game-loop.md` | The loop's inside: one pass, its pacing and its CPU cost; nothing an operator sets or runs |
| `../Engineering/creature-spawn-proof.md` | The first end-to-end definition spawn proof: author a creature, place it, fight it; a diagnostic |
| `../Engineering/linux-portability.md` | Porting rules for the engine; the run steps it needs are in `config.md` and this index |
| `../Engineering/divergence-audit.md` | The method for measuring how far the tree is from TrueUO; developer work, nothing a player, GM or operator runs |
| `../Engineering/quest-themes-and-event-gaps.md` | Survey of stock quest themes and what the Event Engine cannot express yet; planning material, nothing to run. Its user-facing summary sits on [quest-engine.md](quest-engine.md) |
| `../Engineering/seer-plugin.md` | The ClassicUO staging plugin for Wanda scenes: hook and packet reference, panel and build notes. The scene workflow is on [wanda.md](wanda.md) |
| `../Engineering/upstream-review.md` | A read-only survey of ServUO, ModernUO and UOJS and what might be worth taking; planning material with nothing to run. Kept on the author's machine and not part of the repository, so a clone has no copy |
| `../Engineering/ghost-site.md` | A local Ghost website client and notes; kept on the author's machine and not part of the repository, so a clone has no copy |

## How these pages are written

- Second person, task first: what you do, in order, then what it should look like.
- Real names only - the exact command, gump label, button, field or file path you will see.
  If a page names a button, it was read out of the shipped page, not remembered.
- Access levels match `commands.md`. Every command table states the level it needs.
- No class names, no line numbers, no build or test chatter. That belongs in `../Engineering/`.
- Limitations are stated plainly, in the section where they matter, rather than omitted.

When you change a system's behaviour, update both pages in the same change: the engineering
page for what was built and verified, the user page for what the user now does differently.
