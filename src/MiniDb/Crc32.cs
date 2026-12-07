namespace MiniDb;

/// <summary>
/// CRC-32 checksum (the common one used by zip and Ethernet), computed bit by bit.
/// Not from the course: the spec asks for a checksum, so this is the smallest standard one.
/// If even one bit of a log record changes, its CRC almost certainly changes too.
/// </summary>
internal static class Crc32
{
    private const uint Polynomial = 0xEDB88320;

    public static uint Compute(byte[] data, int offset, int count)
    {
        uint crc = 0xFFFFFFFF;
        for (int i = offset; i < offset + count; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
            {
                if ((crc & 1) != 0)
                    crc = (crc >> 1) ^ Polynomial;
                else
                    crc >>= 1;
            }
        }
        return ~crc;
    }
}
