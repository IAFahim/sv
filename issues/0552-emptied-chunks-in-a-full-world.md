# 0552 A full world must give an emptied chunk to another template

Status: closed

[SV #232](https://github.com/IAFahim/sv/issues/232) reproduces on `e0a8867`. A chunk kept the template of its first unit for good. `World.Acquire` looked for a free row in chunks of its own template and then for a chunk that had never been used, so once every chunk had been used, a template without a free row got "sv: the world is full" although everyone in the world was dead. A wave game with four kinds of unit, never more than 300 of them alive, stopped spawning in wave 4 of a world with room for 1,024.

When no chunk is unused, `Acquire` now takes the lowest chunk in which no row is live and no death is still inside the ring, and gives it the new template. Contract v3.0.0 clause 26 still holds: no slot is reused while its death epoch is inside the ring. The choice depends only on the world's state, so a replay picks the same slot, and the journal gives the chunk back when the world rewinds. Until a world has used its last chunk nothing changes, so every digest and slot number of a world that did not throw stays the same. A spawn that is refused searches the chunks once per epoch. The v4 world has the same rule in `FindEmptyChunk`.

Run `dotnet test tests/Sv.Laws.Tests -c Release --filter FullyQualifiedName~EmptiedChunkLaws` and `dotnet test tests/Sv.Host.Tests -c Release --filter FullyQualifiedName~EmptiedChunkHost`. Without the change in `src/Sv.Core/World.cs`, 26 of the 34 laws and all 7 host cases fail. The laws compare random waves, deaths and rewinds with a plain model of the slots in both storage policies. The host cases run sessions of waves with late inputs and stat changes, in which more than 100 chunks change their template, against a run that had every input on time.

A chunk with one live unit still belongs to its template, so the margin of one chunk per template in `docs/PRODUCTION-CHECKLIST.md` stays. Units that died within the rewind window still hold their slots.
