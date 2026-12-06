# A legal v4 flow can wrap before the final lane clamp

Status: closed

Fixed in the council review worktree based on `819f56d7`. The row fold accumulates flows and evaluates lane bounds in a signed two-word value, then saturates at the int32 store. The Vector256 fold keeps its int64 path when the compiler's conservative bound proves that every prefix fits. The reference interpreter uses `BigInteger` for flow and bounds.

Reproduce with `dotnet test tests/Sv.Columns.Tests -c Release -p:NuGetAudit=false --filter FullyQualifiedName~FlowOverflowTests`. The pack makes a gain of 2^55 and adds it 256 times to a lane. All five regression cases returned `-2147483648` at the baseline. They now return `2147483647`, preserve cancellation after a prefix wider than 64 bits, apply lane-to-lane bounds before storage, match the reference digest, and allocate 0 B over 32 warm frames. The five cases passed on the default, AVX2-off and hardware-intrinsics-off legs using in-process xUnit because the sandbox blocks VSTest's loopback socket.

The Unity EditMode cases exercise both fused kernels through `ColumnsBurstHost`. They compiled with the Unity 7000.0.0a22 Roslyn probe. EditMode execution and Burst compilation remain pending.

The full `Sv.Columns.Tests` suite passed 262 cases at baseline and 267 with the fix in each of the three ISA configurations. The v4 canon pins `77EC257ECB72B2CF` and `143EFA56C94222D1` matched, as did the five v3 Lego benchmark pins at `--ms 1000`. The v4 mixed benchmark reported 0 B and equality with its scalar twin on each ISA configuration.
