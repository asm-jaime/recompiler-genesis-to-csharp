using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests.Vectors;

public sealed class VectorTransfer : IControlTransfer
{
    public IEnumerable<string> Jump(uint target)
    {
        return [$"return 0x{target:X};"];
    }

    public IEnumerable<string> JumpTo(string targetExpression)
    {
        return [$"return {targetExpression};"];
    }

    public IEnumerable<string> Call(uint target, uint returnAddress)
    {
        return [$"machine.PushLong(0x{returnAddress:X});", $"return 0x{target:X};"];
    }

    public IEnumerable<string> CallTo(string targetExpression, uint returnAddress)
    {
        return ["{", $"    var target = {targetExpression};", $"    machine.PushLong(0x{returnAddress:X});", "    return target;", "}"];
    }

    public IEnumerable<string> HandleException(string targetExpression, uint returnAddress)
    {
        return [$"return {targetExpression};"];
    }

    public IEnumerable<string> Return(string machineStatement)
    {
        return [machineStatement, "return machine.ReturnedTo;"];
    }

    public IEnumerable<string> FallThrough(uint next)
    {
        return [$"return 0x{next:X};"];
    }
}
