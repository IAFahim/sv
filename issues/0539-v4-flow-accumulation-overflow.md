# A legal v4 flow can wrap before the final lane clamp

Status: open

Finding `sv-10` needs owner approval. The proposed compiler check would reject packs accepted under the limits in `docs/v4-spec.md` sections 1.1 and 3.

On `5d01ccd`, set lane `X` to `int.MinValue`. Use one `Hit` channel with scale 16 and a template with 32 `-32767 × X` ops and one `-32 × X` op. The absolute template op budget is exactly `2^20`. The channel gain is `2^55`. Apply 256 `add: [Hit]` flows to the same zero-initialized `Result` lane. Its exact value before the final store is `2^63`. All three .NET choices, `Scalar`, `Vector` and `Best`, stored `-2147483648` in the repro. The exact sum saturates to `2147483647`.

After approval, add a compile-time flow check in `PackCompiler.cs`. Walk the flow terms in pack order and track each lane's cumulative signed coefficient for every channel. At each prefix, include zero in the gain coefficient interval for every absorbed channel. Then process converts in reverse order, bounding each source coefficient by the two endpoints of moving none or all of its gain. Loss coefficients are taken directly from the prefix. Bound one scaled record by multiplying `Record.AmountMax` by the largest channel-scale and absolute-coefficient product. Multiply that bound by the global record limit once. For each template, also sum the scaled bounds of its ops and all card ops over the full signed lane range. Extend the destination's full int32 range, which includes any post-absorb budget value, by the resulting magnitude on both sides. Use `BigInteger` for the proof and reject the first prefix whose interval can exceed int64. The `PackException` should name the template, lane and flow rule. Document the conservative compiler limit in sections 1.1 and 3 of `docs/v4-spec.md`.

Move the reproduction below into `PackCheckTests` as a compiler-rejection test after approval. Change its expected result to a diagnostic naming `unit`, `Result` and the offending flow. Add safe flow cases with cancellation and distinct channels, and compare their lanes and digests across the reference, scalar, Vector, Vector256 and fused paths. Run `eng/v3-verify.sh`, the columns canon and the Sv.Bench digest gate against the existing pins.

To reproduce, save the following as `tests/Sv.Columns.Tests/FlowOverflowReproduction.cs` in a temporary checkout, then run `dotnet test tests/Sv.Columns.Tests -c Release -p:NuGetAudit=false --filter FullyQualifiedName~FlowOverflowReproduction`. The three cases were run in-process with xUnit because the sandbox blocks VSTest's loopback socket.

```csharp
namespace Sv.Columns.Tests;

public sealed class FlowOverflowReproduction
{
    [Theory]
    [InlineData(KernelChoice.Scalar)]
    [InlineData(KernelChoice.Vector)]
    [InlineData(KernelChoice.Best)]
    public void Repeated_flows_do_not_wrap_before_saturating(KernelChoice kernel)
    {
        var ops = string.Join(",", Enumerable.Repeat("{\"channel\":\"Hit\",\"amount\":-32767,\"times\":\"X\"}", 32)
            .Append("{\"channel\":\"Hit\",\"amount\":-32,\"times\":\"X\"}"));
        var flows = string.Join(",", Enumerable.Repeat("{\"flow\":{\"lane\":\"Result\",\"add\":[\"Hit\"]}}", 256));
        var json = """
            {"lanes":[{"name":"X","default":-2147483648},{"name":"Result"}],"channels":["Hit"],
            "templates":[{"name":"unit","ops":[OPS]}],
            "rules":[{"scale":{"channels":["Hit"],"times":16}},FLOWS]}
            """.Replace("OPS", ops).Replace("FLOWS", flows);
        using var pack = PackJson.Read(json).Compile();
        using var world = new ColumnWorld(pack, 64, kernels: kernel);
        var slot = world.Spawn(pack.Template("unit"));
        world.Step();
        Assert.Equal(int.MaxValue, world.Get(slot, pack.Lane("Result")));
    }
}
```
