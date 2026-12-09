# Configuration

**Who this is for:** shard operators changing how NexusUO behaves - the shard name and
port, how often it saves, account rules, loot budgets, stat and skill caps.

## Where the settings live

Every setting is a plain text file in `Config/` at the shard root, one file per area:
`Server.cfg`, `AutoSave.cfg`, `Accounts.cfg`, `Loot.cfg`, `PlayerCaps.cfg`,
`Champions.cfg` and so on. Nothing else overrides them; there is no database table and
no web page that changes them.

The format, also described in `Config/README.md`:

| Line | Meaning |
| --- | --- |
| `# text` | describes the option below it; read as a description, not a setting |
| `Key=Value` | one setting |
| blank line | ends the current option or description |
| `@Key=Value` | value kept on disk, built-in default in force |

Values are typed: a number, `True` or `False`, or `dd:hh:mm:ss` for a time span such as
`AutoSave.Frequency`.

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
most useful line in the startup console.

## The `@` prefix

`@Key=Value` means "keep this value on disk for reference, but use the built-in default".
The line is read and thrown away, and unlike a missing key it does **not** print a
warning. A dead setting looks healthy.

To make a value live, remove the `@`. To park a value you want to remember without
applying it, add one.

## Changing a setting safely

1. Save and stop the shard: `[save` then `[shutdown`. Settings are read once, the first
   time something asks for them, so editing a file under a running shard changes nothing.
2. Edit the `.cfg` file for that area. Keep the `Key=Value` form and no leading `@`.
3. Start the shard.
4. Watch the startup console for `Config: Warning, using default value for ...`. Each line
   names a setting the shard could not find and is running on its fallback.
5. Confirm the effect: the shard name appears in the client's server list, a new `Port`
   shows in `netstat`, and so on.

## Traps worth knowing

| Trap | What happens |
| --- | --- |
| Deleting the `Port=` line in `Config/Server.cfg` | The file's comment says the default is 2593, but the built-in fallback is **2595**. Keep the line. |
| A value that looks configured and does nothing | It carries `@`, or it sits outside the file's scope. Both failures are silent apart from the missing-key warning. |
| Adding a key the shard never asks for | Nothing at all. A typo in a key name is indistinguishable from an unused option. |
| `@RestrictDeletion=True` in `Config/Accounts.cfg` | Inert today. Character deletion runs on the built-in default rather than this line; removing the `@` is an owner decision, not an oversight to fix casually. |
| Removing `@` from `@Address=` in `Config/Server.cfg` | An empty address with `AutoDetect=True` is the normal setup. Set a real address only if automatic detection cannot find the public IP. |

## Keys by area

Grouped as the files are. Every file's own comments carry the accepted values and the
default.

| File | Covers | Examples |
| --- | --- | --- |
| `Server.cfg` | shard name, address, port, active-sector range | `Server.Name`, `Server.Port`, `Server.SectorActiveRange` |
| `AutoSave.cfg` | save interval and player warning | `AutoSave.Enabled`, `AutoSave.Frequency`, `AutoSave.WarningTime` |
| `AutoRestart.cfg` | scheduled restarts | `AutoRestart.Enabled`, `AutoRestart.Frequency`, `AutoRestart.LegacySaveBackup` |
| `Accounts.cfg` | account creation, password rules, deletion | `Accounts.AutoCreateAccounts`, `Accounts.AccountsPerIp`, `Accounts.DeleteDelay` |
| `Client.cfg` | which clients may connect | `Client.AllowEC`, `Client.AllowRegular`, `Client.KickDelay` |
| `General.cfg` | shard-wide behaviour and support text | `General.DefaultItemDecayTime`, `General.RestrictRedsToFel`, `General.SupportEmail` |
| `Loot.cfg` | loot budget limits | `Loot.MaxBaseBudget`, `Loot.MinBaseBudget`, `Loot.MaxProps` |
| `PlayerCaps.cfg` | stat and skill caps | `PlayerCaps.SkillCap`, `PlayerCaps.TotalStatCap`, `PlayerCaps.StrCap` |
| `Champions.cfg` | champion spawn pacing and rewards | `Champions.Enabled`, `Champions.Rank1MaxKills`, `Champions.ScrollChance` |
| `Store.cfg` | the Ultima Store | `Store.Enabled`, `Store.CurrencyName`, `Store.CostMultiplier` |
| `Staff.cfg` | staff bodies, hair and access | `Staff.GameMaster`, `Staff.UseColoring`, `Staff.GiveBoots` |
| `Kestrel.cfg` | web UI port, TLS certificate, reverse proxy | `Kestrel.HttpsPort`, `Kestrel.CertificatePath`, `Kestrel.TrustForwardedProto` |
| `TestCenter.cfg` | test-centre mode | `TestCenter.Enabled` |

The tree also holds `CityLoyalty.cfg`, `CityTrading.cfg`, `Chat.cfg`, `DailyRares.cfg`,
`DataPath.cfg`, `Email.cfg`, `Honesty.cfg`, `Housing.cfg`, `Links.cfg`, `Shadowguard.cfg`,
`Siege.cfg`, `Tracking.cfg`, `TreasureMaps.cfg`, `Vendors.cfg`, `VetRewards.cfg` and
`VvV.cfg`, plus `ChampionSpawns.xml`, which is world data rather than settings.

A key being present in a file is not proof the shard reads it. `Config/AutoSave.cfg`, for
example, still carries the old `Archives*` block. Treat a setting as unread until you have
seen its effect change.

## Need the internals?

`../Engineering/config.md` describes the reader, the scope rule, both incidents that
produced this page, and the one setting left deliberately inert.
