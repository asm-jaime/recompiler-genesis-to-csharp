using GenesisRecompiler.Runtime.Hardware;

namespace GenesisRecompiler.Comparator;

public sealed class FrameExchange(int participants, Action frameCompleted)
{
    private readonly Barrier barrier = new(participants, _ => frameCompleted());

    public bool Stopping { get; set; }

    public GenesisButtons Held { get; set; }

    public void Arrive()
    {
        barrier.SignalAndWait();
    }

    public void Leave()
    {
        barrier.RemoveParticipant();
    }
}
