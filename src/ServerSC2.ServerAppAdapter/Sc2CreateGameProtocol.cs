using System.Text;

namespace ServerSC2.ServerAppAdapter;

/// <summary>
/// Minimal, bounded SC2API protobuf support for the host-owned CreateGame preamble.
/// This deliberately implements only the stable request/response fields required here;
/// participant JoinGame traffic remains opaque and is relayed unchanged.
/// </summary>
internal static class Sc2CreateGameProtocol
{
    public static byte[] CreateRequest(string mapPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapPath);
        if (mapPath.Length > 260)
            throw new ArgumentException("SC2 local map paths are limited to 260 characters.", nameof(mapPath));

        var localMap = new List<byte>();
        WriteStringField(localMap, 1, mapPath);

        // PlayerSetup.type = Participant (1). Race is selected by each runner's
        // subsequent JoinGame request, so CreateGame leaves the race unspecified.
        var participant = new byte[] { 0x08, 0x01 };
        var createGame = new List<byte>();
        WriteBytesField(createGame, 1, localMap); // RequestCreateGame.local_map
        WriteBytesField(createGame, 3, participant); // participant A
        WriteBytesField(createGame, 3, participant); // participant B

        var request = new List<byte>();
        WriteBytesField(request, 1, createGame); // Request.create_game
        return request.ToArray();
    }

    public static void ValidateCreateGameResponse(ReadOnlySpan<byte> payload)
    {
        var response = new ProtoReader(payload);
        ReadOnlySpan<byte> createGameResponse = default;
        var foundCreateGame = false;
        var globalErrors = new List<string>();

        while (response.TryReadField(out var fieldNumber, out var wireType))
        {
            if (fieldNumber == 1 && wireType == 2)
            {
                if (foundCreateGame)
                    throw new InvalidDataException("SC2 returned duplicate CreateGame response payloads.");
                createGameResponse = response.ReadBytes();
                foundCreateGame = true;
            }
            else if (fieldNumber == 98 && wireType == 2)
            {
                globalErrors.Add(response.ReadString());
            }
            else
            {
                response.Skip(wireType);
            }
        }

        if (!foundCreateGame)
        {
            var detail = globalErrors.Count == 0 ? string.Empty : $" SC2 errors: {string.Join("; ", globalErrors)}";
            throw new InvalidDataException($"SC2 did not acknowledge the CreateGame request.{detail}");
        }

        var create = new ProtoReader(createGameResponse);
        var error = 0UL;
        var errorDetails = string.Empty;
        while (create.TryReadField(out var fieldNumber, out var wireType))
        {
            if (fieldNumber == 1 && wireType == 0)
                error = create.ReadVarint();
            else if (fieldNumber == 2 && wireType == 2)
                errorDetails = create.ReadString();
            else
                create.Skip(wireType);
        }

        if (error != 0)
            throw new InvalidDataException(
                $"SC2 rejected CreateGame with protocol error {error}. {errorDetails}".Trim());
    }

    private static void WriteStringField(List<byte> destination, int fieldNumber, string value) =>
        WriteBytesField(destination, fieldNumber, Encoding.UTF8.GetBytes(value));

    private static void WriteBytesField(List<byte> destination, int fieldNumber, IReadOnlyCollection<byte> value)
    {
        WriteVarint(destination, checked((ulong)((fieldNumber << 3) | 2)));
        WriteVarint(destination, checked((ulong)value.Count));
        foreach (var item in value)
            destination.Add(item);
    }

    private static void WriteVarint(List<byte> destination, ulong value)
    {
        while (value >= 0x80)
        {
            destination.Add((byte)((value & 0x7f) | 0x80));
            value >>= 7;
        }
        destination.Add((byte)value);
    }

    private ref struct ProtoReader(ReadOnlySpan<byte> payload)
    {
        private readonly ReadOnlySpan<byte> _payload = payload;
        private int _offset;

        public bool TryReadField(out int fieldNumber, out int wireType)
        {
            if (_offset >= _payload.Length)
            {
                fieldNumber = 0;
                wireType = 0;
                return false;
            }

            var tag = ReadVarint();
            fieldNumber = checked((int)(tag >> 3));
            wireType = (int)(tag & 7);
            if (fieldNumber == 0 || wireType is 3 or 4 or > 5)
                throw new InvalidDataException("SC2 returned an invalid protobuf field tag.");
            return true;
        }

        public ulong ReadVarint()
        {
            ulong value = 0;
            for (var shift = 0; shift < 70; shift += 7)
            {
                if (_offset >= _payload.Length)
                    throw new InvalidDataException("SC2 returned a truncated protobuf varint.");

                var current = _payload[_offset++];
                if (shift == 63 && (current & 0xfe) != 0)
                    throw new InvalidDataException("SC2 returned an overflowing protobuf varint.");
                value |= (ulong)(current & 0x7f) << shift;
                if ((current & 0x80) == 0)
                    return value;
            }

            throw new InvalidDataException("SC2 returned an invalid protobuf varint.");
        }

        public ReadOnlySpan<byte> ReadBytes()
        {
            var length = ReadVarint();
            if (length > (ulong)(_payload.Length - _offset))
                throw new InvalidDataException("SC2 returned a truncated protobuf length-delimited field.");
            var bytes = _payload.Slice(_offset, checked((int)length));
            _offset += checked((int)length);
            return bytes;
        }

        public string ReadString() => Encoding.UTF8.GetString(ReadBytes());

        public void Skip(int wireType)
        {
            switch (wireType)
            {
                case 0:
                    _ = ReadVarint();
                    break;
                case 1:
                    Advance(8);
                    break;
                case 2:
                    _ = ReadBytes();
                    break;
                case 5:
                    Advance(4);
                    break;
                default:
                    throw new InvalidDataException($"SC2 returned unsupported protobuf wire type {wireType}.");
            }
        }

        private void Advance(int count)
        {
            if (count > _payload.Length - _offset)
                throw new InvalidDataException("SC2 returned a truncated protobuf fixed-width field.");
            _offset += count;
        }
    }
}
