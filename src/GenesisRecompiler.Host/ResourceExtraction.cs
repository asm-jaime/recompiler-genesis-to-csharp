namespace GenesisRecompiler.Host;

public sealed record ResourceExtraction(
    int GraphicsWritten, int GraphicsPresent, int ComposedTilesWritten, int ComposedSheetsWritten,
    int PalettesWritten, int PalettesPresent, int UploadsNotTiles,
    long MixedTileDraws, long UnknownTileDraws, long FilledTileDraws)
{
    public string Report(string folder)
    {
        return $"resources in {folder}: {GraphicsWritten} graphics written, {GraphicsPresent} already present; "
            + $"{ComposedTilesWritten} new composed tiles in {ComposedSheetsWritten} sheets; "
            + $"{PalettesWritten} palettes written, {PalettesPresent} already present; "
            + $"{UploadsNotTiles} drawn uploads not in tile order skipped; "
            + $"tile draws: {MixedTileDraws} composed from several uploads, {UnknownTileDraws} of unknown origin, {FilledTileDraws} filled by a VRAM fill";
    }
}
