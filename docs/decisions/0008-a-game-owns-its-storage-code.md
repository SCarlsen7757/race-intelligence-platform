# 0008 — A game owns its storage code

**Status:** Accepted
**Replaces:** the shared entities and repositories of [0001 — per-simulator storage](0001-per-sim-storage.md), and what
[0004](0004-shared-code-and-per-game-services.md) says about where storage code belongs. The rest of both stands.

## Context

Each game has a database of its own, but the code for it was in two projects. `Persistence.Core` had the entities and
repositories for "every simulator", and RaceRoom's project mapped them to tables. There is only one simulator, so nobody
knew what a second one would share. What was meant to be shared had already followed what one game does:

- Three tables held names of cars, classes and makers, which RaceRoom never sends.
- RaceRoom's own values about a session were hidden columns or JSON, because the shared entity couldn't name them.
- SQL in the shared project used names of tables that the other project decided.

## Decision

**A game's project has all of its storage code:** entities, tables, migrations, repositories and the rules for joining
sessions. For RaceRoom that is `Persistence.RaceRoom`.

**The interfaces and records in `Core.Storage` stay shared.** The shared endpoints use them, and a game's project is
behind them. A shared project never uses Entity Framework or Npgsql.

**When a second simulator comes, move what turns out to be the same into a shared project.** Then there are two examples
to compare, and what is the same can be seen instead of guessed.

`Identity` is one service with a database of its own. It is not a part that games share, and keeps its database code.

## Not chosen

- **Keep the shared project and give RaceRoom more hidden columns.** The tables would keep following a shape that was
  made for no game.
- **An interface or type parameter for everything that can differ.** That is more code to read today, for a guess about
  later.

## Consequences

- A table can follow what RaceRoom reports.
- A second simulator starts by copying some of this code, or by moving it. Joining sessions, the session lock and the
  bulk writer are the likely parts.
- The test `Shared_projects_know_no_database` keeps database code out of shared projects.
