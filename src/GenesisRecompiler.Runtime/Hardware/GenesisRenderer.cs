using GenesisRecompiler.Runtime.Video;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisRenderer : ILineRenderer
{
    private readonly VideoMemory memory;
    private readonly VideoRegisters registers;
    private readonly VideoClock clock;
    private readonly int[] spritePixels = new int[320];
    private bool spriteMaskPending;
    private readonly Sprite[] preparedSprites = new Sprite[20];
    private int preparedLine = -1;
    private int preparedCount;
    private bool limitSpritesDuringBlanking;

    public GenesisRenderer(VideoMemory memory, VideoClock clock)
    {
        this.memory = memory;
        registers = memory.Registers;
        this.clock = clock;
        memory.RegisterWritten += RegisterWritten;
        memory.RegisterWriting += RegisterWriting;
        memory.ColorWriting += ColorWriting;
    }

    public bool PlayMode { get; set; }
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

    public void RenderFrame()
    {
        BeginFrame();
        PrepareSprites(0);
        for (var line = 0; line < Height; line++)
        {
            RenderLine(line);
        }
    }

    private void ColorWriting(int address, ushort packed)
    {
        if (PlayMode is false && clock.Line < clock.ActiveHeight && ReadWord(memory.Cram, address) != packed)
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
        if (register == 7 && ReadWord(memory.Cram, registers.Backdrop * 2) == ReadWord(memory.Cram, (value & 0x3F) * 2))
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
            if ((value & 0x40) != 0 && offset > 360 || (value & 0x40) == 0 && offset >= 0 && offset <= 860)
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
        if (offset <= 860)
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
        var firstVisibleColumn = (int)((offset - 860) / clocksPerPixel) + 16;
        if (firstVisibleColumn < Width)
        {
            RenderLine(clock.Line);
            var backdrop = ReadColor(registers.Backdrop);
            for (var column = 0; column < firstVisibleColumn; column++)
            {
                StoreColor(clock.Line, column, backdrop);
            }
        }
    }

    public void RenderLine(int line)
    {
        if (registers.DisplayEnabled)
        {
            ValidateMode();
            ValidateWindowScroll(line);
            if (preparedLine != line)
            {
                PrepareSprites(line);
            }
            RenderSprites();
        }
        var backdrop = ReadColor(registers.Backdrop);
        if (registers.ShadowHighlight)
        {
            RenderShadowHighlightLine(line);
            return;
        }
        for (var column = 0; column < Width; column++)
        {
            var color = backdrop;
            if (registers.DisplayEnabled)
            {
                var back = ReadPlanePixel(1, column, line);
                var front = ReadPlanePixel(0, column, line);
                if (InsideWindow(column, line))
                {
                    front = ReadWindowPixel(column, line);
                }
                var pixel = back;
                if ((front & 15) != 0 && ((front & 0x40) != 0 || (back & 0x40) == 0 || (back & 15) == 0))
                {
                    pixel = front;
                }
                var sprite = spritePixels[column];
                if ((sprite & 15) != 0 && ((sprite & 0x40) != 0 || (pixel & 0x40) == 0 || (pixel & 15) == 0))
                {
                    pixel = sprite;
                }
                if ((pixel & 15) != 0)
                {
                    color = ReadColor(pixel & 0x3F);
                }
            }
            StoreColor(line, column, color);
        }
        if (registers.DisplayEnabled && line < Height - 1)
        {
            PrepareSprites(line + 1);
        }
    }

    private void RenderShadowHighlightLine(int line)
    {
        var displayEnabled = registers.DisplayEnabled;
        for (var column = 0; column < Width; column++)
        {
            var pixel = registers.Backdrop;
            var intensity = 1;
            if (displayEnabled)
            {
                var back = ReadPlanePixel(1, column, line);
                var front = ReadPlanePixel(0, column, line);
                if (InsideWindow(column, line))
                {
                    front = ReadWindowPixel(column, line);
                }
                if (PlayMode is false)
                {
                    ValidateShadowHighlightPixel(back, front, spritePixels[column]);
                }
                if ((back & 0x40) == 0 && (front & 0x40) == 0)
                {
                    intensity = 0;
                }
                var plane = back;
                if ((front & 15) != 0 && ((front & 0x40) != 0 || (back & 0x40) == 0 || (back & 15) == 0))
                {
                    plane = front;
                }
                if ((plane & 15) != 0)
                {
                    pixel = plane & 0x7F;
                }
                var sprite = spritePixels[column];
                var spriteVisible = (sprite & 15) != 0 && ((sprite & 0x40) != 0 || (plane & 0x40) == 0 || (plane & 15) == 0);
                if (spriteVisible)
                {
                    switch (sprite & 0x3F)
                    {
                        case 0x3E:
                            intensity = Math.Min(intensity + 1, 2);
                            break;
                        case 0x3F:
                            intensity = 0;
                            break;
                        default:
                            pixel = sprite;
                            if ((sprite & 0x40) != 0 || (sprite & 15) == 14)
                            {
                                intensity = 1;
                            }
                            break;
                    }
                }
            }
            StoreColor(line, column, ReadColor(pixel & 0x3F, intensity));
        }
        if (displayEnabled && line < Height - 1)
        {
            PrepareSprites(line + 1);
        }
    }

    public void PrepareSprites(int line)
    {
        preparedLine = line;
        preparedCount = 0;
        var displayWidth = registers.DisplayWidth;
        var table = registers.SpriteTable;
        var spriteLimit = displayWidth / 16;
        var linkLimit = displayWidth / 4;
        var parseLimit = linkLimit;
        if (limitSpritesDuringBlanking)
        {
            parseLimit = 32;
        }
        var link = 0;
        for (var visited = 0; visited < parseLimit; visited++)
        {
            var address = table + link * 8;
            var vertical = (ReadWord(memory.SpriteCache, link * 8) & 0x1FF) - 128;
            var sizeLink = ReadWord(memory.SpriteCache, link * 8 + 2);
            var height = (((sizeLink >> 8) & 3) + 1) * 8;
            var width = (((sizeLink >> 10) & 3) + 1) * 8;
            if (line >= vertical && line < vertical + height)
            {
                if (preparedCount == spriteLimit)
                {
                    break;
                }
                var horizontal = ReadWord(memory.Vram, address + 6) & 0x1FF;
                var attribute = ReadWord(memory.Vram, address + 4);
                preparedSprites[preparedCount++] = new Sprite(horizontal, line - vertical, width, height, attribute);
            }
            link = sizeLink & 0x7F;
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
            pixelLimit = 128;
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
            var sourceLine = sprite.Vertical;
            if ((sprite.Attribute & 0x1000) != 0)
            {
                sourceLine = sprite.Height - 1 - sourceLine;
            }
            var visibleWidth = Math.Min(sprite.Width, remainingPixels);
            if (masked is false)
            {
                for (var offset = 0; offset < visibleWidth; offset++)
                {
                    var column = sprite.Horizontal - 128 + offset;
                    if (column < 0 || column >= displayWidth || (spritePixels[column] & 15) != 0)
                    {
                        continue;
                    }
                    var sourceColumn = offset;
                    if ((sprite.Attribute & 0x800) != 0)
                    {
                        sourceColumn = sprite.Width - 1 - sourceColumn;
                    }
                    var tile = ((sprite.Attribute & 0x7FF) + (sourceColumn >> 3) * (sprite.Height >> 3) + (sourceLine >> 3)) & 0x7FF;
                    spritePixels[column] = ReadTilePixel((sprite.Attribute & 0xE000) | tile, sourceColumn & 7, sourceLine & 7);
                }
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

    private readonly record struct Sprite(int Horizontal, int Vertical, int Width, int Height, int Attribute);

    private void ValidateShadowHighlightPixel(int back, int front, int sprite)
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

    private int ShadowHighlightPlaneKind(int pixel)
    {
        var kind = (pixel >> 5) & 2;
        if ((pixel & 15) != 0)
        {
            kind++;
        }
        return kind;
    }

    private int ShadowHighlightSpriteKind(int pixel)
    {
        if ((pixel & 15) == 0)
        {
            return 0;
        }
        var kind = (pixel & 0x3F) switch
        {
            0x3E => 3,
            0x3F => 4,
            _ => (pixel & 15) switch { 14 => 2, _ => 1 }
        };
        if ((pixel & 0x40) != 0)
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
        var horizontalMask = registers.HorizontalScrollMode switch { 0 => 0, 1 => 7, 2 => 0xF8, _ => 0xFF };
        var scrollAddress = registers.HorizontalScrollTable + (line & horizontalMask) * 4;
        if ((ReadWord(memory.Vram, scrollAddress) & 15) != 0)
        {
            throw new NotSupportedException("Partial window with plane A fine horizontal scroll is not supported yet");
        }
    }

    private int ReadPlanePixel(int plane, int column, int line)
    {
        var horizontalMask = registers.HorizontalScrollMode switch { 0 => 0, 1 => 7, 2 => 0xF8, _ => 0xFF };
        var scrollAddress = registers.HorizontalScrollTable + (line & horizontalMask) * 4 + plane * 2;
        var horizontal = ReadWord(memory.Vram, scrollAddress) & 0x3FF;
        var vertical = ReadWord(memory.Vsram, plane * 2);
        if (registers.ColumnVerticalScroll)
        {
            var scrollColumn = (column - (horizontal & 15)) >> 4;
            if (scrollColumn < 0)
            {
                vertical = 0;
                if (registers.WideMode)
                {
                    vertical = ReadWord(memory.Vsram, 76) & ReadWord(memory.Vsram, 78);
                }
            }
            else
            {
                vertical = ReadWord(memory.Vsram, scrollColumn * 4 + plane * 2);
            }
        }
        var columns = registers.PlaneColumns;
        var rows = registers.PlaneRows;
        var sourceColumn = (column - horizontal) & (columns * 8 - 1);
        var sourceLine = (line + vertical) & (rows * 8 - 1);
        var table = plane switch
        {
            0 => registers.PlaneATable,
            _ => registers.PlaneBTable
        };
        var rowAddress = ((sourceLine >> 3) * columns * 2) & 0x1FC0;
        var attribute = ReadWord(memory.Vram, table + rowAddress + (sourceColumn >> 3) * 2);
        return ReadTilePixel(attribute, sourceColumn & 7, sourceLine & 7);
    }

    private bool InsideWindow(int column, int line)
    {
        return (column >= registers.WindowColumn * 16) == registers.WindowRight
            || (line >= registers.WindowRow * 8) == registers.WindowDown;
    }

    private int ReadWindowPixel(int column, int line)
    {
        var columns = registers.WindowColumns;
        var table = registers.WindowTable;
        var attribute = ReadWord(memory.Vram, table + (line >> 3) * columns * 2 + (column >> 3) * 2);
        return ReadTilePixel(attribute, column & 7, line & 7);
    }

    private int ReadTilePixel(int attribute, int column, int line)
    {
        if ((attribute & 0x800) != 0)
        {
            column = 7 - column;
        }
        if ((attribute & 0x1000) != 0)
        {
            line = 7 - line;
        }
        var address = (attribute & 0x7FF) * 32 + line * 4 + column / 2;
        var pixel = memory.Vram[address];
        var shift = (column & 1) switch { 0 => 4, _ => 0 };
        return ((attribute >> 9) & 0x70) | ((pixel >> shift) & 15);
    }

    private int ReadColor(int index)
    {
        var packed = ReadWord(memory.Cram, index * 2);
        if (registers.FullPalette is false)
        {
            packed &= 0x49;
        }
        return (((packed & 7) * 34) << 16) | ((((packed >> 3) & 7) * 34) << 8) | (((packed >> 6) & 7) * 34);
    }

    private int ReadColor(int index, int intensity)
    {
        var packed = ReadWord(memory.Cram, index * 2);
        if (registers.FullPalette is false)
        {
            packed &= 0x49;
        }
        return (Level(packed & 7, intensity) << 16) | (Level((packed >> 3) & 7, intensity) << 8) | Level((packed >> 6) & 7, intensity);
    }

    private int Level(int component, int intensity)
    {
        return intensity switch
        {
            0 => component * 17,
            2 => (component + 7) * 17,
            _ => component * 34
        };
    }

    private void StoreColor(int line, int column, int color)
    {
        var offset = (line * Width + column) * 3;
        Rgb[offset] = (byte)(color >> 16);
        Rgb[offset + 1] = (byte)(color >> 8);
        Rgb[offset + 2] = (byte)color;
    }

    private int ReadWord(byte[] memory, int address)
    {
        return (memory[address & (memory.Length - 1)] << 8) | memory[(address + 1) & (memory.Length - 1)];
    }
}
