namespace GenesisRecompiler.Discovery;

public sealed class RoutineDiscovery
{
    public RoutineMap Discover(byte[] rom)
    {
        return new DiscoveryRun(new RomImage(rom)).Run();
    }
}
