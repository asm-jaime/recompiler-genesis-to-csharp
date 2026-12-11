namespace GenesisRecompiler.Runtime.Video;

public interface IVideoTiming
{
    bool MainBusDmaActive { get; }
    long MainBusDmaEnd { get; }
    long WaitForProcessor(long cycles);
    long WaitForMainBus(long cycles);
}
