# ArchPillar.Extensions.Commands — Internals

Developer-facing documentation for contributors to the `Commands` library. For user
documentation (install, features, recommendations) see [`docs/commands/`](../).

- [SPEC.md](SPEC.md) — the design contract: goals, non-goals, conceptual model, and API surface.
- [feature-tests.md](feature-tests.md) — every behaviour the feature guide promises, with the test that proves it and the NativeAOT sample check that exercises it; `FeatureMapTests` keeps it current.
- [llm-skill-testing.md](llm-skill-testing.md) — how the library's LLM Agent Skill is validated against the packages, and how to re-run the oracle when the skill or package changes.
