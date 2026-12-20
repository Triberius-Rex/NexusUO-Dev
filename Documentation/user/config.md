# Configuration

**Who this is for:** shard operators changing how NexusUO behaves - the shard name and
port, how often it saves, account rules, loot budgets, stat and skill caps.

This page has two parts. The first tells you how a setting file works and how to change
one safely. The second lists every file and every key in it.

## Where the settings live

Every setting is a plain text file in `Config/` at the shard root, one file per area:
`Server.cfg`, `AutoSave.cfg`, `Accounts.cfg`, `Loot.cfg`, `PlayerCaps.cfg`,
`Champions.cfg` and so on. Nothing else overrides them; there is no database table. An
Owner account can change most of them in the web panel, at `/config`; some are file-only,
as the page says. The rest of this page covers the files themselves.

The format, also described in `Config/README.md`:

| Line | Meaning |
| --- | --- |
| `# text` | describes the option below it; read as a description, not a setting |
| `Key=Value` | one setting |
| blank line | ends the current option or description |
| `@Key=Value` | value kept on disk, built-in default in force |

Values are typed: a number, `True` or `False`, or `dd:hh:mm:ss` for a time span such as
`AutoSave.Frequency`. Spaces around `=` are accepted.

## The file name is part of the key

Every entry is stored as `<FileName>.<Key>`. The port in `Config/Server.cfg` is
`Server.Port`; the save interval in `Config/AutoSave.cfg` is `AutoSave.Frequency`. A file
in a subdirectory extends it, so `Config/Server/Network.cfg` gives `Server.Network.Key`.

Nothing reads a bare key. A key in the wrong file, or with the scope left off, is simply
not found: the shard falls back to its built-in default and prints this on startup:

```
Config: Warning, using default value for Server.Port
```

That line means **the file is being ignored**, not that the value is wrong. It is the
most useful line in the startup console. A key that nothing reads at all prints nothing,
which is why the reference below marks those keys.

## The `@` prefix

`@Key=Value` means "keep this value on disk for reference, but use the built-in default".
The line is read and thrown away, and unlike a missing key it does **not** print a
warning. A dead setting looks healthy.

To make a value live, remove the `@`. To park a value you want to remember without
applying it, add one. In game, the `[ConfigAudit` command (Administrator) lists the
keys ignored by `@` and the keys no code has read since the shard started.

**Every setting is read once, near start up.** Editing any file under a running shard
changes nothing. Stop the shard, edit, start it again.

## Changing a setting safely

1. Save and stop the shard: `[save` then `[shutdown`.
2. Copy the file first, for example `Server.cfg` to `Server.cfg.bak`. Some files carry
   advice in their comments that is easy to lose.
3. Edit the `.cfg` file for that area. Keep the `Key=Value` form and no leading `@`.
4. Start the shard.
5. Watch the startup console for `Config: Warning, using default value for ...`. Each line
   names a setting the shard could not find and is running on its fallback.
6. Confirm the effect: the shard name appears in the client's server list, a new `Port`
   shows in `netstat`, and so on.

A value the shard cannot parse is not reported by name. If a system behaves as if the key
were missing, check the type first: `True` and `False`, a whole number, a decimal, or
`dd:hh:mm:ss`.

## Changing a setting on the web panel

The panel has a settings page at `/config`. It needs an **Owner** account: it is the one
page above Seer, because a wrong value there can stop the next start.

1. Sign in, then open **Config** in the Operations group of the menu.
2. Pick a file on the left. Each row is one setting, with the comment from the file as
   its help text.
3. Type the new value and press **Save**, or press Enter in the field. A saved line shows
   `Saved. Restart the shard to apply it.`
4. Restart the shard. Nothing changes before that, because every setting is read once at
   start up.

The `use the built-in default` tick adds or removes the `@` in front of the key. Leave it
ticked to keep the value on disk and run the default instead.

Only the value changes. Comments, blank lines and the order of the keys stay as they were,
so the file still reads the same in an editor.

Before each save, the page copies the file to `Config/Backups`, named with the file and the
UTC time. If a change must be undone, copy the backup back and restart.

Some rows are marked **by hand** and have no field. Those keys are not offered because a
wrong value can stop the shard, stop the panel or lock every account out:
`Kestrel.cfg`, `AutoRestart.cfg` and `DataPath.cfg` whole, and `Server.Port`,
`Accounts.ProtectPasswords`, `AutoSave.Frequency` and the four `Client.Allow*` switches.
Edit those in the file, as described above.

## Files at a glance

| File | What it controls | Keys |
| --- | --- | --- |
| `Server.cfg` | Shard name, published address, game port, awake sector range | 5 |
| `Client.cfg` | Which game clients may connect, and the disconnect delay | 5 |
| `DataPath.cfg` | Where the Ultima Online client files are | 0 |
| `Links.cfg` | Addresses of the Website and Community sidebar entries | 2 |
| `Kestrel.cfg` | The web panel's HTTPS port, certificate, proxy support and registration switch | 6 |
| `Discord.cfg` | The status address a Discord bot polls | 1 |
| `Agent.cfg` | The local tool bridge (live state and allowlisted event/quest commands) | 1 |
| `MyRunUO.cfg` | Character profiles on the web panel | 1 |
| `Accounts.cfg` | Account creation, character deletion, password storage, sign-in and registration limits | 10 |
| `Staff.cfg` | What `[GMbody` does to a staff character, and each level's hue | 11 |
| `PlayerCaps.cfg` | Stat and skill caps for players and pets | 11 |
| `TestCenter.cfg` | Test-centre mode for a development shard | 1 |
| `General.cfg` | Help-page text, item decay, where murderers may travel | 5 |
| `AutoSave.cfg` | The periodic world save, its warning, and how much backup is kept | 9 |
| `AutoRestart.cfg` | The daily restart | 4 |
| `Housing.cfg` | How many houses one account may own | 1 |
| `Idoc.cfg` | Condemned houses, the loot barrels, the barrel fence and the plot raffle | 23 |
| `Loot.cfg` | Random loot budgets and property limits | 8 |
| `Vendors.cfg` | Vendor restocking, prices and bribe decay | 7 |
| `DailyRares.cfg` | The daily rare item spawner | 1 |
| `TreasureMaps.cfg` | Treasure map drop chance and reset time | 2 |
| `Honesty.cfg` | The Honesty virtue and its hidden items | 4 |
| `Champions.cfg` | Champion spawn ranks, gold showers and scrolls | 19 |
| `CityLoyalty.cfg` | Citizenship, governors, elections, trade deals, banners | 10 |
| `CityTrading.cfg` | Trade orders, crates and ambushes | 4 |
| `Factions.cfg` | The classic faction war | 2 |
| `VvV.cfg` | Vice vs Virtue, the alternative to factions | 3 |
| `Siege.cfg` | The Siege Perilous ruleset | 2 |
| `Shadowguard.cfg` | The Shadowguard rooms | 2 |
| `Store.cfg` | The Ultima Store and its currency | 9 |
| `VetRewards.cfg` | Veteran rewards and the skill-cap bonus | 5 |
| `Tracking.cfg` | The Tracking skill's range, targets and messages | 9 |
| `Chat.cfg` | The in-game chat system and its logs | 3 |
| `Email.cfg` | SMTP settings for crash and page mail | 8 |

`Config/` also holds `ChampionSpawns.xml`, which is champion spawn data, not a setting.

## HTTPS on the web panel

This install serves the panel over HTTPS on port 5001. Port 5000 still answers,
but only sends you to the HTTPS address, so an old bookmark works. A sign in
stays encrypted, and nobody on your network can read the password.

Open `https://localhost:5001`. The browser warns that the certificate is not
trusted, because it is self-signed. Accept it once. The traffic is encrypted
either way; the warning only says the browser cannot prove who made it.

### Trust the certificate on your own computer

You can stop the warning on a computer you own. This adds the certificate to
the trusted roots of your Windows account. It needs no administrator rights.
In the shard folder, in PowerShell:

```powershell
$cert = Get-PfxCertificate -FilePath 'Config\crucible.pfx'
$store = New-Object System.Security.Cryptography.X509Certificates.X509Store('Root', 'CurrentUser')
$store.Open('ReadWrite')
$store.Add($cert)
$store.Close()
```

Close every browser window, then open `https://localhost:5001` again. The
warning is gone. To check that it is in the list:

```powershell
dir Cert:\CurrentUser\Root | Where-Object { $_.Subject -like '*YOUR-PC*' }
```

To undo it, remove the certificate by its thumbprint:

```powershell
Remove-Item 'Cert:\CurrentUser\Root\<thumbprint>'
```

Trust it only on your own computer. A new certificate file needs this step
again, because it has its own thumbprint.

The certificate is `Config/crucible.pfx`. `*.pfx` is in `.gitignore`, so the
key is not committed: a fresh checkout has no certificate file. Without it the
shard prints a warning that the certificate was not found, says HTTPS is off,
and serves plain HTTP on port 5000 only.

### Make or replace the certificate

In the shard folder, with OpenSSL installed:

```
openssl req -x509 -newkey rsa:2048 -nodes -days 825 -subj "/CN=YOUR-PC" \
  -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" \
  -keyout key.pem -out cert.pem
openssl pkcs12 -export -out Config/crucible.pfx -inkey key.pem -in cert.pem -passout pass:
rm key.pem cert.pem
```

A certificate is tied to the names it was made for. Put each name you will
type in the browser in a `DNS:` entry, and each address in an `IP:` entry,
separated by commas.

Then check that `Config/Kestrel.cfg` holds these two lines:

```
HttpsPort=5001
CertificatePath=Config/crucible.pfx
```

Leave `CertificatePassword=` empty when the PFX file has no password. Restart
the shard; the console prints `Listening on https://0.0.0.0:5001`.

Keep a copy of the file: when it expires, make a new one and restart. To go
back to plain HTTP, set `HttpsPort=0` and restart.

If the panel sits behind a reverse proxy that already ends HTTPS, do not use
this. Follow the proxy section below instead.

### Behind Nginx Proxy Manager

A reverse proxy is the better choice when the panel has a name and other
people's browsers must trust it. Nginx Proxy Manager holds the certificate and
forwards the requests to the shard as plain HTTP.

Set these three lines in `Config/Kestrel.cfg`:

```
HttpsPort=0
TrustForwardedProto=True
RedirectHttpToHttps=False
```

`HttpsPort=0` turns off the shard's own TLS port, because the proxy ends TLS.
`Config/crucible.pfx` is then not used and can be deleted.

In Nginx Proxy Manager, add a proxy host:

| Field | Value |
| --- | --- |
| Domain Names | `<PANEL-HOSTNAME>`, the name that points at you |
| Scheme | `http` |
| Forward Hostname / IP | `<SHARD-IP>`, the machine that runs the shard |
| Forward Port | `5000` |
| Websockets Support | off |
| Block Common Exploits | on |
| SSL tab | request a new Let's Encrypt certificate, then turn on Force SSL |

Replace `<PANEL-HOSTNAME>` with your own name and `<SHARD-IP>` with the address
of the shard machine, for example `192.168.1.10`. A name is needed: Let's
Encrypt does not issue certificates for a bare IP address.

`TrustForwardedProto=True` is the setting that matters here. The request reaches
the shard as plain HTTP, so the shard cannot see the browser's HTTPS itself.
The proxy adds an `X-Forwarded-Proto: https` header, and the shard reads it to
mark the session cookie `Secure`. Without the setting the sign-in still works,
but the cookie can travel over a plain request.

Keep port `5000` private. Put the shard on the local network, or close the port
at the firewall and in Docker, so the proxy is the only way in.

After the first sign-in through the proxy, look at the browser's stored cookie
for the panel. It must be marked `Secure`. If it is not, the header is not
reaching the shard: check `TrustForwardedProto=True` and restart.

## The setting reference

Each table lists the key as the shard reads it, the built-in default that applies when
the key is missing or ignored, and what the key does. Where the file and the built-in
default differ, the file wins and the row says so.

The Notes column means:

- `live` - the shard reads this key.
- `ignored (@)` - the line is on disk but the built-in default is in force.

### Shard and connections

#### `Server.cfg`

The shard's identity, the address it publishes, the game port, and how far the world
stays awake around a player.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Server.Name` | `My Shard` | Name in the client's server list, and on the status page | live; the status page falls back to `NexusUO`, so a missing key gives two names |
| `Server.AutoDetect` | `True` | Finds a public address to publish when `Address` is empty and every local address is private | live |
| `Server.Address` | empty | Fixed address or host name to publish instead of detecting one | ignored (@) |
| `Server.Port` | `2593` | TCP port the game listener binds | live; the file sets the same value, so a deleted line keeps port 2593 |
| `Server.SectorActiveRange` | `2` | How many 16x16 sectors out from a player stay awake: 2 is 80x80 tiles, 3 is 112x112, 4 is 144x144 | live; cost grows with the square of (2 x value + 1) |

`Port` is the one setting a client must know before it can connect. The file and the
built-in fallback both say 2593 now, so a deleted line is no longer a trap. A changed
port is: players connect to whatever the listener binds, and every client's server
entry must name the same number.

#### `Client.cfg`

Which game clients may connect, and how long a refused client is warned before it is
dropped.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Client.AllowRegular` | `True` | Allows the classic 2D client | live; `False` warns, then disconnects it |
| `Client.AllowUOTD` | `True` | Allows the Third Dawn client | live |
| `Client.AllowGod` | `False` | Allows the god client | live; staff characters skip the whole check |
| `Client.AllowEC` | `True` | Allows the Enhanced Client | live; `False` disconnects it at once |
| `Client.KickDelay` | `20` | Seconds between the "you will be disconnected" message and the drop | live |

#### `DataPath.cfg`

Where the Ultima Online client files are. Required on Linux; on Windows the shard looks
in the usual install folders by itself.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `DataPath.CustomPath` | empty | Folder that holds the client data files | live; the shipped file has both example lines commented out |

#### `Links.cfg`

The address behind the `Website` and `Community` entries in the web panel's sidebar.
Those two have no page of their own. The key names stay `Links.Roadmap` and
`Links.Community` so existing files keep working.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Links.Roadmap` | empty | Address for the **Website** entry | live; a full `http(s)://` address opens in a new tab, `/news` opens in place, empty removes the entry |
| `Links.Community` | empty | Address for the Community entry | live; same rules |

#### `Kestrel.cfg`

The web panel's TLS and reverse-proxy support. See "HTTPS on the web panel" above for
the full steps.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Kestrel.HttpsPort` | `0` | TLS port for the panel; `0` serves plain HTTP only | live; the TLS listener starts only when the certificate file also exists |
| `Kestrel.CertificatePath` | empty | PFX file with the certificate and key | live; a relative path is read from the shard folder |
| `Kestrel.CertificatePassword` | empty | Password of that PFX file | live; leave empty for a PFX with no password |
| `Kestrel.TrustForwardedProto` | `False` | Reads `X-Forwarded-Proto` and marks the session cookie `Secure` when a proxy ended TLS | live; turn on only behind a reverse proxy |
| `Kestrel.RedirectHttpToHttps` | `True` | Answers a plain HTTP request with a redirect to the TLS port | live; the redirect runs only when the TLS listener is up |
| `Kestrel.WebAccountCreation` | `True` | Lets visitors create a game account on the web panel at `/register` and stops the game client from creating accounts at login | live; `False` closes `/register` and restores the old method: game login creates an account when `Accounts.AutoCreateAccounts` is `True` |

#### `Discord.cfg`

The status address a Discord bot polls. The bot has no game account, so this address
skips the sign in and checks a shared token instead. See
[discord-status.md](discord-status.md) for the setup steps.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Discord.Enabled` | `False` | Turns the status address on | live; with `False` the address answers nothing |

The token is **not** in this file. It would be committed, because `Config/Discord.cfg`
is tracked by Git. Put one long random line in `Config/Discord.token`, which
`.gitignore` keeps out of the repository, or set the environment variable
`NEXUSUO_DISCORD_TOKEN`. The environment variable wins. Restart after a change.
[discord-status.md](discord-status.md) has the steps to make the line, check that
Git ignores it, and test it.

#### `Agent.cfg`

The local tool bridge a tool on the shard machine calls: `/api/agent/*`. It serves
live state and the allowlisted `run` route for event and quest commands. It needs no
game account, because it checks that the caller is the machine itself and a shared
token. See [agent-bridge.md](agent-bridge.md) for the addresses and the token steps.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Agent.Enabled` | `False` | Turns the bridge on | live; the file sets `True`; with no token the addresses still answer nothing |

The token is **not** in this file. It would be committed, because `Config/Agent.cfg`
is tracked by Git. Put one long random line in `Config/Agent.token`, which
`.gitignore` keeps out of the repository, or set the environment variable
`NEXUSUO_AGENT_TOKEN`. The environment variable wins. Restart after a change.

#### `MyRunUO.cfg`

Character profiles on the web panel. A player sees the characters on their own
account at `/my-characters`, and every player character appears in the directory
other players see unless its owner types `[PrivateChar`. See
[my-characters.md](my-characters.md) for the page and the two commands.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `MyRunUO.Enabled` | `True` | Turns the page, its data and the two commands on | live; with `False` the page still opens but both lists stay empty, and the two commands are not registered |

### Accounts and access

#### `Accounts.cfg`

Account creation, character deletion, password storage, the sign-in limit that the
game client and the web panel share, and the web registration limit.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Accounts.AccountsPerIp` | `1` | How many accounts one address may create, in the game client or on the web panel | live; the file sets 999 |
| `Accounts.AutoCreateAccounts` | `True` | Makes an account on the first game sign in with a name that does not exist | live; used only when `Kestrel.WebAccountCreation=False`; with the default `True` on that switch, new accounts come from the web panel at `/register` |
| `Accounts.RestrictDeletion` | `True` (off in test-centre mode) | Keeps a character younger than `DeleteDelay` from being deleted | ignored (@); the value on disk does nothing |
| `Accounts.DeleteDelay` | `7 days` | Minimum character age before deletion is allowed | live; format `dd:hh:mm:ss` |
| `Accounts.PasswordCommandEnabled` | `False` | Turns the in-game `[password` command on | live |
| `Accounts.ProtectPasswords` | `NewSecureCrypt` | Password storage: `None`, `Crypt`, `NewCrypt`, `NewSecureCrypt`, `Pbkdf2` | live; the file sets `Pbkdf2`; an existing account is rewritten in the new mode at its next good sign in |
| `Accounts.LoginFailureLimit` | `5` | Failed sign-ins from one address before it is refused | live; `0` turns the limit off |
| `Accounts.LoginFailureCooldown` | `10 minutes` | How long a refused address waits | live; format `dd:hh:mm:ss`, `0` turns the limit off |
| `Accounts.RegistrationLimit` | `3` | Account creation attempts from one address in the web panel per cooldown window; a successful creation also counts | live; `0` turns the limit off |
| `Accounts.RegistrationCooldown` | `1 hour` | How long a locked address waits before it may create an account again | live; format `dd:hh:mm:ss`, `0` turns the limit off |

`Accounts.RestrictDeletion` is one of the two settings parked behind `@`; the other is
`Server.Address`. Its built-in default is right for both a normal shard and a test-centre
shard, so nothing breaks today. Remove the `@` only if you want the file to decide.

#### `Staff.cfg`

What the `[GMbody` command does to a staff character's body, hair, boots and colour.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Staff.Staffbody` | `True` | Gives the staff body graphic | live; the file sets it `False` |
| `Staff.UseColoring` | `True` | Colours the body and the boots by staff level | live; without it the boots stay uncoloured |
| `Staff.GiveBoots` | `True` | Gives fur boots | live |
| `Staff.CutHair` | `True` | Clears the hair | live; the file sets it `False` |
| `Staff.CutFacialHair` | `True` | Clears the facial hair | live; the file sets it `False` |
| `Staff.Owner` | `1001` | Hue for the Owner level | live |
| `Staff.Developer` | `1001` | Hue for the Developer level | live |
| `Staff.Administrator` | `1001` | Hue for the Administrator level | live |
| `Staff.Seer` | `467` | Hue for the Seer level | live |
| `Staff.GameMaster` | `39` | Hue for the GameMaster level | live |
| `Staff.Counselor` | `3` | Hue for the Counselor level | live |

#### `PlayerCaps.cfg`

The stat and skill caps a character holds. Skill values are in tenths, so `1000` is
`100.0` skill. These are read when a character is built, so a new value applies to a new
character.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `PlayerCaps.SkillCap` | `1000.0` | Cap for one skill | live; tenths |
| `PlayerCaps.TotalSkillCap` | `7000` | Cap for the sum of all skills | live; tenths, so 700.0 |
| `PlayerCaps.TotalStatCap` | `225` | Cap for strength, dexterity and intelligence together | live |
| `PlayerCaps.StrCap` | `125` | Cap for strength | live |
| `PlayerCaps.DexCap` | `125` | Cap for dexterity | live |
| `PlayerCaps.IntCap` | `125` | Cap for intelligence | live |
| `PlayerCaps.StrMaxCap` | `150` | Highest strength a bonus may raise the stat to | live |
| `PlayerCaps.DexMaxCap` | `150` | Highest dexterity a bonus may raise the stat to | live |
| `PlayerCaps.IntMaxCap` | `150` | Highest intelligence a bonus may raise the stat to | live |
| `PlayerCaps.PlayerChanceToGainStats` | `5` | Percent chance for a player to gain a stat on a gain check | live |
| `PlayerCaps.PetChanceToGainStats` | `5` | Percent chance for a pet to gain a stat | live |

#### `TestCenter.cfg`

Test-centre mode for a development shard.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `TestCenter.Enabled` | `False` | Turns on the test commands, free custom house plots, instant logout, a fuller status gump and a full bank box for a new character | live; also changes the default of `Accounts.RestrictDeletion` |

### World and items

#### `General.cfg`

Help-page text and two world rules: how long a dropped item lasts, and where a murderer
may travel.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `General.ShowStaffOffline` | `True` | Tells a player who pages that no staff are online | live |
| `General.SupportEmail` | empty | Support address put into the help message | live; empty keeps the stock uo.com text |
| `General.SupportWebsite` | empty | Support website put into the help message and gump | live; empty keeps the stock uo.com text |
| `General.DefaultItemDecayTime` | `60` | Minutes a generic item on the ground lasts before it decays | live |
| `General.RestrictRedsToFel` | `False` | Stops a murderer from travelling to a facet other than Felucca | live; the file sets it `True` |

#### `AutoSave.cfg`

The timer that saves the world, and the warning players get first.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `AutoSave.Enabled` | `True` | Turns the periodic save on | live |
| `AutoSave.Frequency` | `5 minutes` | Time between saves | live; `dd:hh:mm:ss`, the file and its comment say 15 minutes |
| `AutoSave.WarningTime` | `0` | Warning given to players before the save | live; `dd:hh:mm:ss`, the file says 15 seconds |
| `AutoSave.BackupsEnabled` | `True` | Takes a backup snapshot on each save | live; `False` saves the world without copying it |
| `AutoSave.BackupFrequency` | `0` | Smallest gap between two snapshots | live; `dd:hh:mm:ss`, `0` means every save |
| `AutoSave.BackupMaxMB` | `1024` | Largest one backup folder may grow, in megabytes | live; removes old crash and failed-restore copies only, never a world save; `0` turns the cap off |
| `AutoSave.ContentDaysKept` | `30` | Dated definition snapshots kept in `DailyBackups` | live; each holds `Encyclopedia/` and `Data/` |
| `AutoSave.KeepCrashedCopies` | `3` | Crash copies kept in `Backups/Crashed` | live; each is about 55 MB |
| `AutoSave.KeepRecoveredCopies` | `3` | Failed-restore copies kept in `Backups/Recovered` | live |
The old `Archives*` block was removed from this file, because no code read it. Backups
are covered by the `AutoSave.*` keys above and by the copy of `Saves/` you should keep yourself;
see [content-backups.md](content-backups.md).

#### `AutoRestart.cfg`

A restart on a clock. It saves the world before restarting; it does not make a separate backup copy.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `AutoRestart.Enabled` | `False` | Turns the scheduled restart on | live |
| `AutoRestart.Hour` | `12` | Hour of the first restart, 0 to 23 | live |
| `AutoRestart.Minute` | `0` | Minute of the restart | live |
| `AutoRestart.Frequency` | `24` | Hours between restarts after the first | live; 24 is once a day |

#### `Housing.cfg`

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Housing.AccountHouseLimit` | `1` | How many houses one account may own | live; only the newest house refreshes itself |

#### `Idoc.cfg`

A condemned house, its collapse and the raffle for the empty plot. The workflow
is in [idoc.md](idoc.md).

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Idoc.Enabled` | `True` | Turns the system on | `False` keeps the old behaviour: the house is deleted and its contents fall on the ground |
| `Idoc.Delete.AccountBound` | `True` | Removes account-bound items instead of packing them | live |
| `Idoc.Delete.HouseOnly` | `True` | Removes house-only items such as addons, doors, signs and teleporters | live |
| `Idoc.Delete.CommodityDeeds` | `True` | Removes commodity deeds | live |
| `Idoc.Delete.Stackable` | `True` | Removes stackable items | live |
| `Idoc.Delete.GozaMats` | `True` | Removes goza mats and their deeds | live |
| `Idoc.Delete.BankChecks` | `True` | Removes bank checks | live |
| `Idoc.Delete.HeavyItems` | `True` | Removes items at or above `Idoc.HeavyItemStones` | live |
| `Idoc.Delete.LinkedAttendants` | `True` | Removes an attendant that is linked to a removed item | live |
| `Idoc.Delete.VetRewards` | `True` | Removes veteran reward items | live |
| `Idoc.Delete.WaterContainers` | `True` | Removes water barrels and water containers at or above the stone limit | live |
| `Idoc.HeavyItemStones` | `255` | Weight, in stones, at which an item counts as heavy | live; 255 matches the live shard |
| `Idoc.BarrelHits` | `300` | Hits a loot barrel or fence barrel takes | live; hits divided by `BarrelDamagePerHit` is the number of hits to break it |
| `Idoc.BarrelDamagePerHit` | `10` | Damage one hit does to a barrel | live |
| `Idoc.FenceHours` | `1` | Hours the barrel fence stays around the plot | live |
| `Idoc.FenceArmMinutes` | `1` | Minutes before a fence barrel can be broken | live |
| `Idoc.Raffle.MinHours` | `24` | Shortest raffle | live |
| `Idoc.Raffle.MaxHours` | `48` | Longest raffle | live; never below `MinHours` |
| `Idoc.Raffle.CloseMinutes` | `30` | Minutes before the draw when ticket sales close | live |
| `Idoc.Raffle.ClaimDays` | `3` | Days from the draw for the winner to claim the plot and place a house | live |
| `Idoc.Raffle.NoEntryHours` | `24` | Hours before an unsold or unclaimed plot opens to normal placement | live |
| `Idoc.Raffle.StartingTicketPrice` | `5000` | Gold for the first ticket an account buys | live; bank gold and platinum both pay |
| `Idoc.Raffle.TicketPriceMultiplier` | `1.15` | Factor added for each ticket the account already bought | live; the next ticket costs the starting price times this, once per ticket held in any open raffle |

#### `Loot.cfg`

The budget and property limits of random loot.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Loot.FeluccaLuckBonus` | `1000` | Luck added to loot rolls in Felucca | live |
| `Loot.FeluccaBudgetBonus` | `100` | Budget added to loot rolls in Felucca | live |
| `Loot.MaxBaseBudget` | `700` | Top of the base budget range for item properties | live |
| `Loot.MinBaseBudget` | `150` | Bottom of the base budget range | live |
| `Loot.MaxAdjustedBudget` | `1450` | Top of the budget after the bonuses | live |
| `Loot.MinAdjustedBudget` | `150` | Bottom of the adjusted budget | live |
| `Loot.MaxProps` | `8` | Most properties one item may roll | live |
| `Loot.CanPOFJewelry` | `False` | Allows Powder of Temperament on jewelry | live |

#### `Vendors.cfg`

Vendor restocking, the buy and sell economy, and bribe decay. The economy keys are off
on a Siege shard.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Vendors.RestockDelay` | `60` | Minutes between vendor restocks | live |
| `Vendors.MaxSell` | `500` | Most items a vendor takes from one player at once | live; the refusal message names this number |
| `Vendors.BuyItemChange` | `1000` | How many of one item must be bought before its price rises one step | live |
| `Vendors.SellItemChange` | `1000` | How many must be sold before its price falls one step | live |
| `Vendors.EconomyStockAmount` | `500` | Stock amount for stacked economy items | live |
| `Vendors.BribeDecayMinTime` | `25` | Shortest decay, in days, for a vendor's bribe multiplier | live |
| `Vendors.BribeDecayMaxTime` | `30` | Longest decay, in days; the delay is picked between this and the minimum | live; the shipped file has a trailing space after `30`, which is harmless |

#### `DailyRares.cfg`

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `DailyRares.Enabled` | `True` | Places the fixed rare items on Felucca and Trammel at start up | live; it runs once and only fills an empty spot, so nothing repeats during the day |

#### `TreasureMaps.cfg`

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `TreasureMaps.LootChance` | `.01` | Base chance that a creature's loot holds a treasure map | live; a creature can override it for itself |
| `TreasureMaps.ResetTime` | `30.0` | Days before a map's location resets | live; decimal days, not minutes |

#### `Honesty.cfg`

The Honesty virtue, which hides items for players to find and return.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Honesty.Enabled` | `True` | Turns the virtue and its item generation on | live |
| `Honesty.MaxGeneration` | `1000` | Caps how many honesty items exist at one time | live |
| `Honesty.TrammelGeneration` | `True` | Also places items in Trammel | live; forced off on a Siege shard |
| `Honesty.UseSpawnArea` | `True` | Builds the spawn areas at start up instead of checking a point when it is used | live; the file sets `False`, which is the lighter start up |

### Systems

#### `Champions.cfg`

Champion spawns: how many kills and red skulls each rank needs, the gold shower, and the
scroll rewards.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Champions.Enabled` | `True` | Turns the champion system on | live; with `False`, champion spawns are removed at start up |
| `Champions.RotateDelay` | `1 day` | Time between rotations of the Felucca and T2A champions | live |
| `Champions.GoldPiles` | `50` | Number of gold piles in a champion's gold shower | live |
| `Champions.GoldMin` | `4000` | Least gold in one pile | live |
| `Champions.GoldMax` | `5500` | Most gold in one pile | live |
| `Champions.HarrowerGoldPiles` | `75` | Number of gold piles in the Harrower's shower | live |
| `Champions.HarrowerGoldMin` | `5000` | Least gold in one Harrower pile | live |
| `Champions.HarrowerGoldMax` | `10000` | Most gold in one Harrower pile | live |
| `Champions.PowerScrolls` | `6` | Power scrolls given after a champion falls, plus one protective scroll each | live |
| `Champions.StatScrolls` | `16` | Stat scrolls given after the Harrower falls | live |
| `Champions.ScrollChance` | `0.1` | Percent chance per spawn kill that a scroll drops | live; `0.1` is one tenth of one percent |
| `Champions.TranscendenceChance` | `50.0` | Percent of those scrolls that are a Scroll of Transcendence instead of a +5 Scroll of Power | live |
| `Champions.Rank2RedSkulls` | `5` | Red skulls needed to reach rank 2 | live |
| `Champions.Rank3RedSkulls` | `10` | Red skulls needed to reach rank 3 | live |
| `Champions.Rank4RedSkulls` | `10` | Red skulls needed to reach rank 4 | live; the file asks for 13 |
| `Champions.Rank1MaxKills` | `256` | Kills per level in rank 1 | live |
| `Champions.Rank2MaxKills` | `128` | Kills per level in rank 2 | live |
| `Champions.Rank3MaxKills` | `64` | Kills per level in rank 3 | live |
| `Champions.Rank4MaxKills` | `32` | Kills per level in rank 4 | live |

#### `CityLoyalty.cfg`

Citizenship, governors, elections, trade deals and city banners.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `CityLoyalty.Enabled` | `True` | Turns the system on for city stones, message boards, rope boxes and its gumps | live; turning it off later does not remove stones already placed |
| `CityLoyalty.JoinWait` | `7` | Days a player waits after renouncing citizenship | live |
| `CityLoyalty.BannerCost` | `250000` | Gold a guard captain charges for a city banner | live |
| `CityLoyalty.BannerCooldown` | `24` | Hours before a player may buy another banner | live |
| `CityLoyalty.TradeDealPeriod` | `7` | Days between payments of the trade deal upkeep | live |
| `CityLoyalty.TradeDealCooldown` | `7` | Days before the same city may pick another trade deal | live |
| `CityLoyalty.TradeDealCost` | `2000000` | Gold a treasury pays for upkeep each period | live |
| `CityLoyalty.TradeDealUtilizationPeriod` | `24` | Hours a used trade deal stays active | live |
| `CityLoyalty.MaxBallotBoxes` | `10` | Most ballot boxes a governor may place in a city | live |
| `CityLoyalty.AnnouncementPeriod` | `48` | Hours a herald announcement stays up | live |

#### `CityTrading.cfg`

Trade orders: the crate a player carries between towns, its reward, and the ambushes on
the way.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `CityTrading.TurnInGold` | `10000` | Smallest gold reward a completed trade order pays | live; the reward is the larger of this and the distance and kill bonus |
| `CityTrading.CrateDuration` | `24` | Hours a trade crate lives before it deletes itself | live; the file's comment says minutes, the code uses hours |
| `CityTrading.AmbushWaitDuration` | `5` | Minutes before the same crate can be ambushed again | live |
| `CityTrading.AmbusherDelete` | `10` | Minutes an ambusher stays before it is removed | live |

#### `Factions.cfg`

The classic faction war: Council of Mages, Minax, Shadowlords and True Britannians.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Factions.Enabled` | the opposite of `VvV.Enabled` | Turns the faction war on; `False` runs neither faction war nor Vice vs Virtue | live; while `VvV.Enabled=True` the faction war stays off |
| `Factions.NewCoMLocation` | `True` | Uses the new Council of Mages stronghold south of Moonglow Island instead of the old Magincia rooms | live |

Factions and Vice vs Virtue own the same kill, skill-loss and sigil rules, so only one
runs. The shard prints which one at start up. See [factions.md](factions.md) for the
operator steps.

#### `VvV.cfg`

Vice vs Virtue, the alternative to the faction war.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `VvV.Enabled` | `True` | Turns Vice vs Virtue on, and keeps the faction war off | live; the shipped file sets `False` |
| `VvV.StartSilver` | `2000` | Silver a player starts with when they join | live |
| `VvV.EnhancedRules` | `False` | Applies the VvV rules on every facet, not only Felucca, with stricter aggression rules | live; turning it on shows a notice gump and is written to the save |

#### `Siege.cfg`

The Siege Perilous ruleset, where Felucca is the only facet and travel is restricted.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Siege.IsSiege` | `False` | Turns the siege ruleset on | live; it changes travel, blessed items, house cost, vendor prices and many spell rules |
| `Siege.CharacterSlots` | `1` | Character slots per account while siege is on | live; the shipped file sets `7`, which removes the one-character siege limit |

#### `Shadowguard.cfg`

The Shadowguard rooms.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Shadowguard.ReadyDuration` | `30` | Seconds a player waits before being moved into a room | live |
| `Shadowguard.RandomizeInstances` | `False` | Picks a random free room instead of taking them in a fixed order | live |

#### `Store.cfg`

The Ultima Store: on or off, which currency it charges, and how much.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Store.Enabled` | `True` | Turns the Ultima Store on | live |
| `Store.Website` | `https://uo.com/ultima-store/` | Address shown for more information | live |
| `Store.CurrencyImpl` | `Sovereigns` | Currency charged: `None`, `Sovereigns`, `Gold`, `PointsSystem`, `Custom` | live; an unknown word warns and falls back to `Sovereigns` |
| `Store.ResolveCurrency` | empty | Handler used when the currency is `Custom`, given as `Namespace.Class.Method` | live |
| `Store.CurrencyName` | `Sovereigns` | Name printed for the currency | live |
| `Store.CurrencyDisplay` | `True` | Shows the currency name in the store gump | live |
| `Store.PointsImpl` | `None` | Which points system is charged when the currency is `PointsSystem` | live |
| `Store.CostMultiplier` | `1.0` | Multiplies the base cost of every store item | live |
| `Store.CartCapacity` | `10` | Most items the cart holds | live |

#### `VetRewards.cfg`

Veteran rewards: how account age earns levels, and the skill-cap bonus.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `VetRewards.Enabled` | `True` | Turns veteran rewards on | live; with `False` no rewards are given at sign in |
| `VetRewards.SkillCapBonus` | `200` | Skill-cap bonus in tenths, so 200 is +20.0 skill | live |
| `VetRewards.SkillCapBonusLevels` | `4` | Highest reward level used in the age calculation | live; the bonus is added once, not once per level |
| `VetRewards.RewardInterval` | `30 days` | Account age that earns one reward level | live |
| `VetRewards.StartingLevel` | `0` | Reward levels every account starts with | live |

#### `Tracking.cfg`

The Tracking skill: what a track shows, how far it reaches, and what the quarry is told.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Tracking.NecroTransformsShowAsMonsters` | `False` | Shows a necromancer's transform form as a monster | live |
| `Tracking.ThiefDisguiseShowsAsNPC` | `False` | Shows a disguised thief under the NPC name | live |
| `Tracking.BaseTrackingDetectionRange` | `10` | Base range before the skill scales it | live |
| `Tracking.TrackDistanceMultiplier` | `5` | Multiplies the detectable distance | live |
| `Tracking.NonPlayerRangeMultiplier` | `1` | Extends detection of creatures beyond the screen range | live |
| `Tracking.RegionTracking` | `False` | Tracks across the whole region instead of a fixed distance | live |
| `Tracking.CustomTargetNumbers` | `False` | Sets the number of targets from the skill instead of a fixed count | live |
| `Tracking.KeepMarkerOnRangeLost` | `True` | Keeps the arrow at the last known spot when the quarry is lost | live; the file sets `False` |
| `Tracking.NotifyPlayer` | `False` | Tells a player that someone is tracking them | live |

#### `Chat.cfg`

The in-game chat system and its logs.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Chat.Enabled` | `True` | Turns the chat system on | live; with `False` the chat packets are refused |
| `Chat.AllowCreateChannels` | `True` | Lets players make their own channels | live; with `False` only the built-in channels exist |
| `Chat.Logging` | `False` | Writes chat to `Logs/Chat/<date>.log` and one file per channel | live; the log file and header are created even when this is `False` |

#### `Email.cfg`

The SMTP settings for crash reports and page-help mail.

| Key | Default | What it does | Notes |
| --- | --- | --- | --- |
| `Email.EmailServer` | empty | Host name of the SMTP server | live |
| `Email.EmailPort` | `25` | Port on the SMTP server | live; use 465 or 587 with `EmailSsl` |
| `Email.EmailSsl` | `False` | Turns on TLS for the SMTP connection | live |
| `Email.FromAddress` | empty | Sender address on every mail the shard sends | live |
| `Email.CrashAddresses` | empty | Recipients of crash reports, comma separated | live; an empty value is an empty string, not null, so the "is it set" test passes |
| `Email.SpeechLogPageAddresses` | empty | Recipients of the page-help mail with the speech log, comma separated | live; same empty-string caveat |
| `Email.EmailUsername` | empty | SMTP user name | live; empty means no sign in |
| `Email.EmailPassword` | empty | SMTP password for that user | live |

The shard builds the mail connection at start. With `Email.EmailServer` and a sender
set, crash reports and page-help mail can send; with no server set, a send prints one
warning and does nothing.

## Traps worth knowing

| Trap | What happens |
| --- | --- |
| A value that looks configured and does nothing | It carries `@`, or it sits outside the file's scope. Both failures are silent apart from the missing-key warning. |
| Adding a key the shard never asks for | Nothing at all. A typo in a key name is indistinguishable from an unused option. |
| `@RestrictDeletion=True` in `Config/Accounts.cfg` | The `@` makes the shard use its built-in default (`True` on a normal shard, so the shown value matches). Remove `@` only to take the file value instead. |
| Removing `@` from `@Address=` in `Config/Server.cfg` | An empty address with `AutoDetect=True` is the normal setup. Set a real address only if automatic detection cannot find the public IP. |
| Editing a file while the shard runs | Nothing changes until the next start. Every setting is read once, near start up. |

## Need the internals?

`../Engineering/config.md` describes the reader, the scope rule, the keys that no code
reads, and the verification status of this reference.
