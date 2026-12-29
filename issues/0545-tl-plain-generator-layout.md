# 0545 Resolve the pinned TL test generator in either Unity layout

Status: closed

[SV #202](https://github.com/IAFahim/sv/issues/202) tracks the Studio #77 dependency check.

Reproduce from SV `7d76676c`. With a clean TL checkout at `d9b2c52e97ac45d7d1c84f7598b8df161cc3c9c8`, run `TL_UNITY_ROOT=/path/to/tl bash eng/tl-plain-sync.sh check`. The old vendored analyzer differs. Repeat with an archive of TL's projected layout tree `dfdd03d4f389030ac21f3a7003b911a545ae0c48`. The old script reports the generator missing at the legacy path.

Run `TL_UNITY_ROOT=/path/to/tl bash eng/tl-plain-sync.sh sync` using the accepted TL checkout and repeat both checks. Both layouts and the engine and columns probe resolvers now pass. The stock sync refreshed the analyzer to Git blob `9568eb86acbb195d1f9c4fd43788a4b20a7b5a16` without changing its Unity asset identity.

`bash eng/tl-plain-sync-test.sh` verifies both folder layouts, missing or ambiguous inputs, the pinned checkout path, stale source fingerprints or analyzer bytes, and independent SHA256 validation. The mirror and hygiene checks pass. Studio integration and Unity gate execution belong to the release manager.

The Unity jobs on [SV #203](https://github.com/IAFahim/sv/pull/203) compiled with and without TL and passed both benchmarks. The updated analyzer then found missing rewind witnesses. The Editor tests now supply nonzero ECS outbox witnesses for Fire, Healing, Bleeding and Poison. The [adapter rerun](https://github.com/IAFahim/sv/actions/runs/52546574325) passed all 175 cases. The [columns rerun](https://github.com/IAFahim/sv/actions/runs/52546574331) passed all 124, including the recorded PoisonCard proof in [0548](0548-tl-poison-card-backward-play.md). Both no-TL builds also compiled.
