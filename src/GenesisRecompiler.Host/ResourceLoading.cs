using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Host;

public sealed record ResourceLoading(PatternArtwork Artwork, int Graphics, int ComposedTiles, IReadOnlyList<string> Refusals)
{
    public string Report(string folder)
    {
        return $"resources in {folder}: {Graphics} graphics, {ComposedTiles} composed tiles loaded; {Refusals.Count} files refused";
    }
}
