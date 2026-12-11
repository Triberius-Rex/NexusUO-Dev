# Config file formatting

Lines starting with `#` will be read as the option description.
Blank lines will terminate the current option or description.

The syntax for setting an option is `Key=Value`.
An empty key will result in a null value where the option type is nullable, otherwise, it will use the default value.

To force an option to use its default setting, prefix it with an `@`, ex:

```
@Key=Value
```

This will ignore the current value setting and suppress config warnings about options using their default values.

## Where a key's name comes from

Every entry is stored as `<FileName>.<Key>`, so the file a setting lives in is part
of its name:

| File | How code reads it |
| --- | --- |
| `Config/Server.cfg` | `Config.Get("Server.Port", 2595)` |
| `Config/AutoSave.cfg` | `Config.Get("AutoSave.Enabled", true)` |
| `Config/Accounts.cfg` | `Config.Get("Accounts.RestrictDeletion", true)` |

A bare key is never found: the lookup misses, the caller falls back to its own
default, and the shard prints `Config: Warning, using default value for <key>` at
startup. That warning means **the file is being ignored**, not that the value is
wrong.

The `@` prefix above is the other way to make a value inert, and the opposite
trap: it suppresses that warning, so a dead setting looks healthy. A key that is
meant to apply must carry neither a missing scope nor an `@`.

## Files that are not settings

`Config/Discord.token` holds the shared token for the Discord status address, one
line. The config loader reads only `.cfg` files, so this file is not a setting,
and `.gitignore` keeps it out of the repository. `Documentation/user/discord-status.md`
says how to make one.

## Every file and every key

`Documentation/user/config.md` lists all 32 files in this folder, every key in
each one, its built-in default, what it does, and the keys that nothing reads.
Start there before changing a value.

