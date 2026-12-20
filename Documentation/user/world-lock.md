# World lock

**Who this is for:** the operator who starts the shard, and anyone who sees a
"World lock" line in the console.

## One shard per folder

The shard writes a small file called `world.lock` beside `NexusUO.exe` when it
starts. That file says which process owns the folder, on which machine, and since
when. A second copy of the shard in the same folder reads it, refuses to start, and
says why:

```
World lock: world.lock is held by pid=20520, host=DESKTOP, started=2026-12-14T05:52:52Z.
World lock: this process (40416) will not load the world. Stop that shard first.
```

The second copy stops before it reads anything, so it cannot touch `Saves/`. This
is the guard against two shards writing the same world.

## After a crash or a kill

A shard that crashed, or was stopped with its console closed, leaves the file
behind. The next start notices that the process is gone, takes the file over, and
says so:

```
World lock: taking over world.lock left by a shard that is no longer running (pid=999999, host=ghost, ...).
```

You do not have to delete anything.

## A normal restart

A scheduled restart and `[Restart` release the file before the new process starts,
so the replacement is never refused. Nothing extra to do.

## When to delete the file by hand

Rarely. Do it only when the console names a process you know is gone, and the
start refuses anyway:

1. Stop any shard that is running.
2. Delete `world.lock` beside `NexusUO.exe`.
3. Start the shard.

## What it protects, and what it does not

- It stops two shards in **one folder**. Two shards in two different folders, with
  two different `Saves/`, are allowed.
- It does not protect a `Saves/` folder shared over a network between two
  machines: each machine reads its own process list. On Windows, a lock on a
  mapped network drive prints a warning at start; on Linux that check does not
  run.
- A process id that the system later gives to another program does not lock you
  out: the lock also records when its writer started, so a different process
  with the same id is treated as gone and the lock is taken over.

Need the internals? See
[../Engineering/world-lock.md](../Engineering/world-lock.md).
