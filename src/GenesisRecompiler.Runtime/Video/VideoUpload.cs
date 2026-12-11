namespace GenesisRecompiler.Runtime.Video;

public sealed class VideoUpload(VideoUploadKind kind, VideoTarget target, int destination, int increment, int source)
{
    public VideoUploadKind Kind => kind;
    public VideoTarget Target => target;
    public int Destination => destination;
    public int Increment => increment;
    public int Source => source;
}
