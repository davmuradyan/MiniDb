namespace MiniDb;

/// <summary>
/// One log record = all the writes of one committed transaction.
///
/// On disk ("length first" framing, Day 6):
///   [payload length: 4 bytes][payload][CRC-32 of the payload: 4 bytes]
/// Payload:
///   [number of writes] then, for each write: [op][key] and, for a put, [value]
///
/// A write whose value is null means "delete this key".
/// </summary>
internal static class LogRecord
{
    private const byte OpPut = 1;
    private const byte OpDelete = 2;

    public static byte[] Encode(Dictionary<string, string?> writes)
    {
        var payloadStream = new MemoryStream();
        var payload = new BinaryWriter(payloadStream);
        payload.Write(writes.Count);
        foreach (var write in writes)
        {
            if (write.Value == null)
            {
                payload.Write(OpDelete);
                payload.Write(write.Key);
            }
            else
            {
                payload.Write(OpPut);
                payload.Write(write.Key);
                payload.Write(write.Value);
            }
        }
        payload.Flush();
        byte[] body = payloadStream.ToArray();

        var recordStream = new MemoryStream();
        var record = new BinaryWriter(recordStream);
        record.Write(body.Length);
        record.Write(body);
        record.Write(Crc32.Compute(body, 0, body.Length));
        record.Flush();
        return recordStream.ToArray();
    }

    /// <summary>
    /// Reads the record that starts at offset. Returns false if the bytes there are not
    /// one whole, valid record: cut short by a crash, or damaged (the checksum doesn't match).
    /// </summary>
    public static bool TryDecode(byte[] log, int offset, out Dictionary<string, string?> writes, out int recordLength)
    {
        writes = new Dictionary<string, string?>();
        recordLength = 0;

        int left = log.Length - offset;
        if (left < 4)
            return false;                                       // not even a whole length field

        int bodyLength = BitConverter.ToInt32(log, offset);
        if (bodyLength < 0 || bodyLength > left - 8)
            return false;                                       // the record runs past the end of the file

        int bodyStart = offset + 4;
        uint storedCrc = BitConverter.ToUInt32(log, bodyStart + bodyLength);
        if (Crc32.Compute(log, bodyStart, bodyLength) != storedCrc)
            return false;                                       // damaged

        var payload = new BinaryReader(new MemoryStream(log, bodyStart, bodyLength));
        int count = payload.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            byte op = payload.ReadByte();
            string key = payload.ReadString();
            writes[key] = op == OpPut ? payload.ReadString() : null;
        }

        recordLength = 4 + bodyLength + 4;
        return true;
    }
}
