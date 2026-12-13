namespace GenesisRecompiler.Writing;

public sealed class RoutineTransfer(IReadOnlySet<uint> routineAddresses, IReadOnlySet<uint> entries, SortedSet<uint> labels,
    Func<uint, string>? method = null, string prefix = "") : IControlTransfer
{
    public uint? Following { get; set; }

    public IEnumerable<string> Jump(uint target)
    {
        if (routineAddresses.Contains(target))
        {
            labels.Add(target);
            return [$"goto {Label(target)};"];
        }

        return [TailCall(target), "return;"];
    }

    public IEnumerable<string> JumpTo(string targetExpression)
    {
        var statements = new List<string> { "{", $"    var target = {targetExpression};", "    switch (target & 0xFFFFFF)", "    {" };
        foreach (var label in labels)
        {
            statements.Add($"        case 0x{label:X}:");
            statements.Add($"            goto {Label(label)};");
        }

        statements.AddRange(["    }", "", $"    {prefix}Call(target);", "    return;", "}"]);
        return statements;
    }

    public IEnumerable<string> Call(uint target, uint returnAddress)
    {
        return [$"machine.PushLong(0x{returnAddress:X});", TailCall(target), $"machine.RequireReturn(0x{returnAddress:X});"];
    }

    public IEnumerable<string> CallTo(string targetExpression, uint returnAddress)
    {
        return ["{", $"    var target = {targetExpression};", $"    machine.PushLong(0x{returnAddress:X});", $"    {prefix}Call(target);",
            $"    machine.RequireReturn(0x{returnAddress:X});", "}"];
    }

    public IEnumerable<string> HandleException(string targetExpression, uint returnAddress)
    {
        return [$"{prefix}Call({targetExpression});", $"machine.RequireReturn(0x{returnAddress:X});"];
    }

    public IEnumerable<string> Return(string machineStatement)
    {
        return [machineStatement, "return;"];
    }

    public IEnumerable<string> FallThrough(uint next)
    {
        if (Following == next)
        {
            return [];
        }

        return Jump(next);
    }

    public string Label(uint address)
    {
        return $"Address{address:X6}";
    }

    private string TailCall(uint target)
    {
        if (entries.Contains(target))
        {
            var name = method?.Invoke(target) ?? $"Routine{target:X6}";
            return $"{prefix}{name}();";
        }

        return $"{prefix}Call(0x{target:X});";
    }
}
