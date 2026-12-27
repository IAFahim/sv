# 0543 Both scene exporters reject spawns in the partial final chunk

Status: closed

Reproduce at 262d28e in EditMode with CapacityRoundsUpToWholeChunksPerTemplate in ColumnsJsonExportTests and SvJsonExportTests. Set capacity to 65. Three templates need three chunks and must fail before files are created. With one template, 66 unique names fit into two chunks.

At fd0a662 both Write methods rejected the 66 entities because the roster was larger than the requested capacity. a6619a1 counts per-template chunks against the rounded allocation. v3 checks the final template in ordinal spawn order because Slot.None reserves the last row of the address space. Columns already bounds capacity at Record.SlotLimit.

Managed reproduction on the editor source with stand-ins for scene objects, before and after the fix: both rejected the fitting case, then wrote capacity 65 and 66 entities each. ScenarioRunner.Reference passed the exported v3 scenario. ColumnWorld allocated 128 slots and stepped all 66 spawns. The three-template control still produced a capacity diagnostic and zero files on both paths. The manager owns the Unity EditMode run.
