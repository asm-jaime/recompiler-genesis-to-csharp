namespace GenesisRecompiler.Runtime.Video;

public sealed class SceneRenderer
{
    private const int MaximumWidth = 320;
    private const int MaximumSpritesPerLine = 20;
    private const int CellSize = 8;
    private const int ScrollColumnWidth = 16;
    private const int TileMask = 0x7FF;
    private const int BlankingSpriteParseLimit = 32;
    private const int BlankingSpritePixelLimit = 128;
    private const int DisplayEnableLatestCycle = 360;
    private const int ActiveDisplayStartCycle = 860;
    private const int HiddenLeftColumns = 16;
    private const int ShadowOperator = 0x3F;
    private const int HighlightOperator = 0x3E;
    private const int ShadowedColor = 14;
    private readonly VideoScene scene;
    private readonly VideoRegisters registers;
    private readonly VideoClock clock;
    private readonly ScenePixel[] backPixels = new ScenePixel[MaximumWidth];
    private readonly ScenePixel[] frontPixels = new ScenePixel[MaximumWidth];
    private readonly ScenePixel[] spritePixels = new ScenePixel[MaximumWidth];
    private readonly PreparedSprite[] preparedSprites = new PreparedSprite[MaximumSpritesPerLine];
    private bool spriteMaskPending;
    private int preparedLine = -1;
    private int preparedCount;
    private bool limitSpritesDuringBlanking;

    public SceneRenderer(VideoScene scene, VideoMemory changes, VideoClock clock)
    {
        this.scene = scene;
        registers = scene.Registers;
        this.clock = clock;
        Patterns = scene.Patterns;
        changes.RegisterWritten += RegisterWritten;
        changes.RegisterWriting += RegisterWriting;
        changes.ColorWriting += ColorWriting;
    }

    public bool PlayMode { get; set; }
    public IPatternPixels Patterns { get; set; }
    public Func<int, int, int, int>? SpriteColor { get; set; }
    public int Width { get; private set; } = 292;
    public int Height => 224;
    public byte[] Rgb { get; private set; } = new byte[292 * 224 * 3];

    public void BeginFrame()
    {
        var width = registers.DisplayWidth;
        if (Width != width)
        {
            Width = width;
            Rgb = new byte[Width * Height * 3];
        }
    }

    private void ColorWriting(int address, ushort packed)
    {
        var index = address / 2;
        if (PlayMode is false && clock.Line < clock.ActiveHeight && PackedColor(index) != packed)
        {
            throw new NotSupportedException("Active-display CRAM change is not supported yet");
        }
    }

    private void RegisterWriting(int register, byte value)
    {
        if (clock.Line >= clock.ActiveHeight || PlayMode)
        {
            return;
        }
        if (register == 7 && PackedColor(registers.Backdrop) == PackedColor(value & 0x3F))
        {
            return;
        }
        var mask = register switch
        {
            0 => 0x24,
            1 => 0x4C,
            2 => 0x38,
            3 => 0x3E,
            4 or 11 => 7,
            5 => 0x7F,
            7 or 13 => 0x3F,
            12 => 0x0E,
            16 => 0x33,
            17 or 18 => 0x9F,
            _ => 0
        };
        var changed = (registers[register] ^ value) & mask;
        if (register == 11 && (changed & 4) == 0)
        {
            return;
        }
        if (register == 1 && changed == 0x40)
        {
            var offset = clock.MasterCycles - clock.LineStart;
            if ((value & 0x40) != 0 && offset > DisplayEnableLatestCycle || (value & 0x40) == 0 && offset >= 0 && offset <= ActiveDisplayStartCycle)
            {
                return;
            }
        }
        var displayEnabled = registers.DisplayEnabled;
        if (register == 1 && (value & 0x40) != 0)
        {
            displayEnabled = true;
        }
        var affectsBackdrop = register == 7 || (register is 0 or 12 && registers.Mode5);
        if (changed != 0 && (displayEnabled || affectsBackdrop))
        {
            throw new NotSupportedException($"Mid-line VDP register {register} change is not supported yet");
        }
    }

    private void RegisterWritten(int register, byte previous)
    {
        if (register == 1 && ((previous ^ registers[1]) & 0x40) != 0 && clock.Line < clock.ActiveHeight)
        {
            RedrawDisplayChange();
        }
        if (register == 12 && ((previous ^ registers[12]) & 1) != 0 && clock.Line >= clock.ActiveHeight)
        {
            BeginFrame();
        }
    }

    private void RedrawDisplayChange()
    {
        var offset = clock.MasterCycles - clock.LineStart;
        if (offset <= ActiveDisplayStartCycle)
        {
            limitSpritesDuringBlanking = registers.DisplayEnabled;
            try
            {
                RenderLine(clock.Line);
            }
            finally
            {
                limitSpritesDuringBlanking = false;
            }
            return;
        }
        var clocksPerPixel = registers.WideMode switch { false => 10, true => 8 };
        var firstVisibleColumn = (int)((offset - ActiveDisplayStartCycle) / clocksPerPixel) + HiddenLeftColumns;
        if (firstVisibleColumn < Width)
        {
            RenderLine(clock.Line);
            var backdrop = Color(registers.Backdrop, ColorIntensity.Normal);
            for (var column = 0; column < firstVisibleColumn; column++)
            {
                StoreColor(clock.Line, column, backdrop);
            }
        }
    }

    public void RenderLine(int line)
    {
        var displayEnabled = registers.DisplayEnabled;
        if (displayEnabled)
        {
            ValidateMode();
            ValidateWindowScroll(line);
            if (preparedLine != line)
            {
                PrepareSprites(line);
            }
            RenderSprites();
            DrawPlanes(line);
        }
        if (registers.ShadowHighlight)
        {
            RenderShadowHighlightLine(line, displayEnabled);
        }
        else
        {
            RenderNormalLine(line, displayEnabled);
        }
        if (displayEnabled && line < Height - 1)
        {
            PrepareSprites(line + 1);
        }
    }

    private void RenderNormalLine(int line, bool displayEnabled)
    {
        var backdrop = Color(registers.Backdrop, ColorIntensity.Normal);
        for (var column = 0; column < Width; column++)
        {
            var color = backdrop;
            if (displayEnabled)
            {
                var pixel = Visible(frontPixels[column], backPixels[column]);
                var sprite = spritePixels[column];
                if (Covers(sprite, pixel))
                {
                    color = SpriteRgb(sprite, ColorIntensity.Normal);
                }
                else if (pixel.Opaque)
                {
                    color = Color(pixel.PaletteIndex, ColorIntensity.Normal);
                }
            }
            StoreColor(line, column, color);
        }
    }

    private void RenderShadowHighlightLine(int line, bool displayEnabled)
    {
        for (var column = 0; column < Width; column++)
        {
            var paletteIndex = registers.Backdrop;
            var intensity = ColorIntensity.Normal;
            if (displayEnabled)
            {
                var back = backPixels[column];
                var front = frontPixels[column];
                var sprite = spritePixels[column];
                if (PlayMode is false)
                {
                    ValidateShadowHighlightPixel(back, front, sprite);
                }
                if (back.Priority is false && front.Priority is false)
                {
                    intensity = ColorIntensity.Shadow;
                }
                var plane = Visible(front, back);
                if (plane.Opaque)
                {
                    paletteIndex = plane.PaletteIndex;
                }
                if (Covers(sprite, plane))
                {
                    switch (sprite.PaletteIndex)
                    {
                        case HighlightOperator:
                            intensity = Brighter(intensity);
                            break;
                        case ShadowOperator:
                            intensity = ColorIntensity.Shadow;
                            break;
                        default:
                            if (sprite.Priority || sprite.Color == ShadowedColor)
                            {
                                intensity = ColorIntensity.Normal;
                            }
                            StoreColor(line, column, SpriteRgb(sprite, intensity));
                            continue;
                    }
                }
            }
            StoreColor(line, column, Color(paletteIndex, intensity));
        }
    }

    private ColorIntensity Brighter(ColorIntensity intensity)
    {
        return intensity switch
        {
            ColorIntensity.Shadow => ColorIntensity.Normal,
            _ => ColorIntensity.Highlight
        };
    }

    private ScenePixel Visible(ScenePixel front, ScenePixel back)
    {
        if (Covers(front, back))
        {
            return front;
        }
        return back;
    }

    private bool Covers(ScenePixel front, ScenePixel back)
    {
        return front.Opaque && (front.Priority || back.Priority is false || back.Opaque is false);
    }

    public void PrepareSprites(int line)
    {
        preparedLine = line;
        preparedCount = 0;
        var displayWidth = registers.DisplayWidth;
        var spriteLimit = displayWidth / 16;
        var linkLimit = displayWidth / 4;
        var parseLimit = linkLimit;
        if (limitSpritesDuringBlanking)
        {
            parseLimit = BlankingSpriteParseLimit;
        }
        var link = 0;
        for (var visited = 0; visited < parseLimit; visited++)
        {
            var entry = scene.Sprites.Entry(link);
            var top = entry.ScreenY;
            var height = entry.HeightCells * CellSize;
            if (line >= top && line < top + height)
            {
                if (preparedCount == spriteLimit)
                {
                    break;
                }
                preparedSprites[preparedCount++] = new PreparedSprite(entry.Horizontal, line - top, entry.WidthCells * CellSize, height, entry.Attribute);
            }
            link = entry.Link;
            if (link == 0 || link >= linkLimit)
            {
                break;
            }
        }
    }

    private void RenderSprites()
    {
        Array.Clear(spritePixels);
        var displayWidth = registers.DisplayWidth;
        var pixelLimit = displayWidth;
        if (limitSpritesDuringBlanking)
        {
            pixelLimit = BlankingSpritePixelLimit;
        }
        var remainingPixels = pixelLimit;
        var masked = false;
        for (var index = 0; index < preparedCount; index++)
        {
            var sprite = preparedSprites[index];
            if (sprite.Horizontal == 0 && spriteMaskPending)
            {
                masked = true;
            }
            if (sprite.Horizontal != 0)
            {
                spriteMaskPending = true;
            }
            var sourceLine = sprite.Row;
            if (sprite.Attribute.VerticalFlip)
            {
                sourceLine = sprite.Height - 1 - sourceLine;
            }
            var visibleWidth = Math.Min(sprite.Width, remainingPixels);
            if (masked is false)
            {
                DrawSpriteLine(sprite, sourceLine, visibleWidth, displayWidth);
            }
            remainingPixels -= sprite.Width;
            if (remainingPixels <= 0)
            {
                spriteMaskPending = pixelLimit - remainingPixels >= displayWidth;
                return;
            }
        }
        spriteMaskPending = false;
    }

    private void DrawSpriteLine(PreparedSprite sprite, int sourceLine, int visibleWidth, int displayWidth)
    {
        var attribute = sprite.Attribute;
        var heightCells = sprite.Height / CellSize;
        for (var offset = 0; offset < visibleWidth; offset++)
        {
            var column = sprite.Horizontal - 128 + offset;
            if (column < 0 || column >= displayWidth || spritePixels[column].Opaque)
            {
                continue;
            }
            var sourceColumn = offset;
            if (attribute.HorizontalFlip)
            {
                sourceColumn = sprite.Width - 1 - sourceColumn;
            }
            var tile = (attribute.Tile + sourceColumn / CellSize * heightCells + sourceLine / CellSize) & TileMask;
            var color = Patterns.Pixel(tile, sourceColumn % CellSize, sourceLine % CellSize);
            spritePixels[column] = ScenePixel.Of(attribute, color, tile);
        }
    }

    private void DrawPlanes(int line)
    {
        var scroll = scene.HorizontalScroll.Line(line);
        var vertical = scene.VerticalScroll.Column(0);
        DrawPlaneLine(scene.PlaneB, line, scroll.PlaneB, vertical.PlaneB, backPixels);
        DrawPlaneLine(scene.PlaneA, line, scroll.PlaneA, vertical.PlaneA, frontPixels);
        DrawWindowLine(line);
    }

    private void DrawPlaneLine(NameTable table, int line, int horizontal, int fullVertical, ScenePixel[] target)
    {
        var columnMask = registers.PlaneColumns * CellSize - 1;
        var lineMask = registers.PlaneRows * CellSize - 1;
        var columnScroll = registers.ColumnVerticalScroll;
        var planeA = table.Kind is NameTableKind.PlaneA;
        var cellColumn = -1;
        var cellLine = -1;
        var cell = default(CellAttribute);
        var pixels = 0u;
        for (var column = 0; column < Width; column++)
        {
            var vertical = fullVertical;
            if (columnScroll)
            {
                vertical = ColumnVertical(column, horizontal, planeA);
            }
            var sourceColumn = (column - horizontal) & columnMask;
            var sourceLine = (line + vertical) & lineMask;
            if (sourceColumn / CellSize != cellColumn || sourceLine != cellLine)
            {
                cellColumn = sourceColumn / CellSize;
                cellLine = sourceLine;
                cell = table.Cell(cellColumn, sourceLine / CellSize);
                pixels = TileRow(cell, sourceLine % CellSize);
            }
            target[column] = RowPixel(cell, pixels, sourceColumn % CellSize);
        }
    }

    private int ColumnVertical(int column, int horizontal, bool planeA)
    {
        var scrollColumn = (column - (horizontal & 15)) >> 4;
        if (scrollColumn < 0)
        {
            if (registers.WideMode)
            {
                return scene.VerticalScroll.WideModeLeftColumn;
            }
            return 0;
        }
        var scroll = scene.VerticalScroll.Column(scrollColumn);
        if (planeA)
        {
            return scroll.PlaneA;
        }
        return scroll.PlaneB;
    }

    private void DrawWindowLine(int line)
    {
        var wholeLine = (line >= registers.WindowRow * CellSize) == registers.WindowDown;
        var start = registers.WindowColumn * ScrollColumnWidth;
        var right = registers.WindowRight;
        var cellColumn = -1;
        var cell = default(CellAttribute);
        var pixels = 0u;
        for (var column = 0; column < Width; column++)
        {
            if (wholeLine || (column >= start) == right)
            {
                if (column / CellSize != cellColumn)
                {
                    cellColumn = column / CellSize;
                    cell = scene.Window.Cell(cellColumn, line / CellSize);
                    pixels = TileRow(cell, line % CellSize);
                }
                frontPixels[column] = RowPixel(cell, pixels, column % CellSize);
            }
        }
    }

    private uint TileRow(CellAttribute cell, int row)
    {
        if (cell.VerticalFlip)
        {
            row = CellSize - 1 - row;
        }
        return Patterns.Row(cell.Tile, row);
    }

    private ScenePixel RowPixel(CellAttribute cell, uint pixels, int column)
    {
        if (cell.HorizontalFlip)
        {
            column = CellSize - 1 - column;
        }
        return ScenePixel.Of(cell, (int)(pixels >> ((CellSize - 1 - column) * 4)) & 15);
    }

    private bool InsideWindow(int column, int line)
    {
        return (column >= registers.WindowColumn * ScrollColumnWidth) == registers.WindowRight
            || (line >= registers.WindowRow * CellSize) == registers.WindowDown;
    }

    private void ValidateShadowHighlightPixel(ScenePixel back, ScenePixel front, ScenePixel sprite)
    {
        var backKind = ShadowHighlightPlaneKind(back);
        var frontKind = ShadowHighlightPlaneKind(front);
        var spriteKind = ShadowHighlightSpriteKind(sprite);
        var observed = (backKind, frontKind, spriteKind) switch
        {
            (1, 2, 0 or 1 or 2 or 4 or 5 or 6 or 8) => true,
            (1, 3, 0 or 1 or 4 or 5 or 6 or 8) => true,
            _ => false
        };
        if (observed is false)
        {
            throw new NotSupportedException($"Shadow/highlight combination back={backKind} front={frontKind} sprite={spriteKind} is not supported yet");
        }
    }

    private int ShadowHighlightPlaneKind(ScenePixel pixel)
    {
        var kind = 0;
        if (pixel.Priority)
        {
            kind = 2;
        }
        if (pixel.Opaque)
        {
            kind++;
        }
        return kind;
    }

    private int ShadowHighlightSpriteKind(ScenePixel pixel)
    {
        if (pixel.Opaque is false)
        {
            return 0;
        }
        var kind = pixel.PaletteIndex switch
        {
            HighlightOperator => 3,
            ShadowOperator => 4,
            _ => pixel.Color switch { ShadowedColor => 2, _ => 1 }
        };
        if (pixel.Priority)
        {
            kind += 4;
        }
        return kind;
    }

    private void ValidateMode()
    {
        if (registers.Mode5 is false)
        {
            throw new NotSupportedException("Enabled Mode 4 rendering is not supported yet");
        }
        if (registers.LeftColumnBlanked)
        {
            throw new NotSupportedException("Mode 5 left-column blanking is not supported yet");
        }
        if (registers.TallDisplay)
        {
            throw new NotSupportedException("240-line rendering is not supported yet");
        }
        if (registers.InterlaceMode != 0)
        {
            throw new NotSupportedException("Interlaced rendering is not supported yet");
        }
        if (registers.ShadowHighlight && PlayMode is false
            && (registers[12] != 8 || registers.FullPalette is false))
        {
            throw new NotSupportedException("Shadow/highlight rendering with unobserved video mode is not supported yet");
        }
    }

    private void ValidateWindowScroll(int line)
    {
        if (PlayMode || InsideWindow(0, line) == InsideWindow(Width - 1, line))
        {
            return;
        }
        if ((scene.HorizontalScroll.Line(line).PlaneA & 15) != 0)
        {
            throw new NotSupportedException("Partial window with plane A fine horizontal scroll is not supported yet");
        }
    }

    private int PackedColor(int paletteIndex)
    {
        return scene.Palettes.Packed(paletteIndex / 16, paletteIndex % 16);
    }

    private int Color(int paletteIndex, ColorIntensity intensity)
    {
        return scene.Palettes.Rgb(paletteIndex / 16, paletteIndex % 16, intensity);
    }

    private int SpriteRgb(ScenePixel sprite, ColorIntensity intensity)
    {
        var rgb = Color(sprite.PaletteIndex, intensity);
        return SpriteColor?.Invoke(sprite.Tile, sprite.PaletteIndex, rgb) ?? rgb;
    }

    private void StoreColor(int line, int column, int color)
    {
        var offset = (line * Width + column) * 3;
        Rgb[offset] = (byte)(color >> 16);
        Rgb[offset + 1] = (byte)(color >> 8);
        Rgb[offset + 2] = (byte)color;
    }

    private readonly record struct PreparedSprite(int Horizontal, int Row, int Width, int Height, CellAttribute Attribute);

    private readonly record struct ScenePixel(int Value)
    {
        public int Tile => Value >> 7;
        public int Color => Value & 15;
        public int PaletteIndex => Value & 0x3F;
        public bool Opaque => (Value & 15) != 0;
        public bool Priority => (Value & 0x40) != 0;

        public static ScenePixel Of(CellAttribute attribute, int color, int tile = 0)
        {
            return new ScenePixel((tile << 7) | ((attribute.Value >> 9) & 0x70) | color);
        }
    }
}
