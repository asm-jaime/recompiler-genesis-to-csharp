namespace GenesisRecompiler.Runtime.Video;

public enum VideoAccess
{
    VramRead = 0x00,
    VramWrite = 0x01,
    CramWrite = 0x03,
    VsramRead = 0x04,
    VsramWrite = 0x05,
    CramRead = 0x08,
    VramByteRead = 0x0C,
    VramDma = 0x21,
    CramDma = 0x23,
    VsramDma = 0x25,
    VramCopy = 0x30
}
