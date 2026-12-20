# ArchPillar.Extensions.Commands — LLM Skill Testing

How the **Agent Skill** for this library is validated and kept honest over time.

The repository ships an LLM Agent Skill at [`.claude/skills/archpillar-commands/`](../../../.claude/skills/archpillar-commands/): a guide that teaches an AI coding assistant to write the write side of an app with this library (commands, handlers that validate and return `OperationResult`, explicit registration, pipeline middlewares, batch handlers) instead of falling back to MediatR habits. This page is for contributors maintaining that skill. The methodology mirrors [the Mapper skill's](../../mapper/internals/llm-skill-testing.md); see that page for the shared rationale and the isolation protocol for agent-generated candidates.

## What the oracle checks

The harness lives at [`tools/skill-oracle/commands/`](../../../tools/skill-oracle/commands/). It references the library as **packages**, as a consumer does (`ArchPillar.Extensions.Commands`, `…Commands.Testing`; Pipelines and Primitives come in as their dependencies), and runs the skill-generated code for the three scenarios in [`scenarios.md`](../../../tools/skill-oracle/commands/scenarios.md) through four gates:

1. **Compile** — the candidates compile against the packages: the command and handler shapes, the validation helpers, the middleware contract, the registration extensions.
2. **Build-time validation** — the Orders host is a plain generic host (Development, so `ValidateOnBuild` is on) given only the candidate's module, so a module that forgets `AddCommands()` fails; `ValidateCommandRegistrations()` passes; and a decoy handler that sits in the same assembly but is never registered must stay unregistered, so assembly scanning fails.
3. **Behaviour** — dispatches return what the scenario asks for: a created id, a 400 with one error per invalid field, a 404 for an unknown order, and a batch whose invalid items' errors are keyed by their index.
4. **Integration** — the dispatch is traced (a `CreateOrder` span); the candidate's middleware begins and commits a unit of work around a successful dispatch and rolls back one that failed, whether the handler returned the failure or threw; and the batch handler stores a valid batch in one call and rejects a batch with an invalid item without storing anything.

Not covered: a bare `ServiceCollection` without `AddLogging()`/`AddMetrics()` (the scenarios run on hosts, which register both), and where a candidate puts its state checks (a not-found found in `ValidateAsync` or in `HandleAsync` returns the same 404).

The runner prints `[PASS]`/`[FAIL]` per check and exits non-zero on any failure. The provided interfaces (`IOrderStore`, `IUnitOfWork`, `IProductStore`) and their recording fakes live in the harness's `Fakes/`, not in the candidates.

## Prerequisites and running

```bash
# Pack the four packages into the harness's local feed (see "Local-feed mode" below).
dotnet pack src/Primitives        -c Release -p:Version=0.1.0-oracle-local -o tools/skill-oracle/commands/local-feed
dotnet pack src/Pipelines         -c Release -p:Version=0.1.0-oracle-local -o tools/skill-oracle/commands/local-feed
dotnet pack src/Commands          -c Release -p:Version=0.1.0-oracle-local -o tools/skill-oracle/commands/local-feed
dotnet pack src/Commands.Testing  -c Release -p:Version=0.1.0-oracle-local -o tools/skill-oracle/commands/local-feed

cd tools/skill-oracle/commands && dotnet run
```

The project shadows the repo root `Directory.Build.props`/`Directory.Build.targets`, is **not** in `ArchPillar.Extensions.slnx`, and gitignores `bin/`, `obj/` and `local-feed/`, so it never affects the normal build or CI.

## Re-test modes

- **Regression** (package changed) — repack the feed (or, once published, bump the versions in `Commands.SkillOracle.csproj`), delete `obj/`, then `dotnet run`. Recompiling the committed `candidates/` against the new package catches API drift. The harness restores into `obj/packages/`, not the machine-wide cache, because a repack keeps the same version and NuGet never re-extracts a version it already holds.
- **Skill validation** (skill changed) — give a fresh agent `scenarios.md` and a copy of the skill in an **isolated folder outside the repository**, with the instruction not to read anything under it, take the three files it writes into `candidates/`, and `dotnet run`. A failure is a skill defect: fix the skill and regenerate, never hand-edit a candidate.
- **Local-feed mode (temporary)** — Commands is not on nuget.org yet, so `nuget.config` lists `local-feed/` before nuget.org and the harness pins `0.1.0-oracle-local`. Pass `-p:Version=` (not just `-p:PackageVersion=`) on every pack, so the dependencies between the four packages resolve to the same local version.

  > **TODO (revert once Commands publishes):** switch `Commands.SkillOracle.csproj` to the published version, then delete `tools/skill-oracle/commands/nuget.config` and `local-feed/`, so the harness tests the real published packages (its whole purpose). Do not let this detour become silent, permanent drift.

## Baseline contrast

Without the skill, an agent writes MediatR-shaped code against an API it guesses, and it does not compile: in the first run, 34 errors (`OperationResult` imported from a non-existent `ArchPillar.Extensions.Primitives` namespace, an invented `CommandDelegate` middleware contract and `ValidationContext` parameter, handlers returning the wrong types). With the skill, the first run compiled except for one method name the skill did not show (`HandleBatchAsync`, now in the skill's batch rule); with that fixed, every gate passes.

The gates were checked against deliberately broken candidates: removing `AddCommands()` from a module, a middleware that does not roll back when the handler throws, and batch validation without index keys each fail their gate.
