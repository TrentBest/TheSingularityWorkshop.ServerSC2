namespace ServerSC2.ServerAppAdapter;

/// <summary>
/// Extracts the player ID from Blizzard's SC2API Response.join_game envelope.
/// This parser is intended for a host-owned protocol bridge; it does not inspect
/// participant stdout or infer IDs from join order.
/// </summary>
public static class Sc2ApiJoinGameResponseParser
{
    /// <summary>
    /// Returns the server-reported player ID when the payload contains Response.join_game.
    /// Returns null for every other SC2API response. A malformed or rejected JoinGame
    /// response throws InvalidDataException rather than manufacturing an identity.
    /// </summary>
    public static uint? ReadPlayerId(ReadOnlySpan<byte> responsePayload)
    {
        var offset = 0;
        uint? playerId = null;
        var joinResponseSeen = false;

        while (offset < responsePayload.Length)
        {
            var key = ReadVarint(responsePayload, ref offset);
            var rawFieldNumber = key >> 3;
            if (rawFieldNumber is 0 or > 0x1FFFFFFF)
                throw new InvalidDataException("SC2API response contains an invalid protobuf field number.");
            var fieldNumber = (int)rawFieldNumber;
            var wireType = (int)(key & 7);

            if (fieldNumber == 2 && wireType == 2)
            {
                if (joinResponseSeen)
                    throw new InvalidDataException("SC2API response contains duplicate Response.join_game fields.");

                joinResponseSeen = true;
                var length = ReadLength(responsePayload, ref offset);
                var joinPayload = responsePayload.Slice(offset, length);
                offset += length;
                playerId = ReadJoinGamePlayerId(joinPayload);
            }
            else
            {
                SkipField(responsePayload, ref offset, wireType);
            }
        }

        return playerId;
    }

    private static uint ReadJoinGamePlayerId(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        uint? playerId = null;
        var errorSeen = false;

        while (offset < payload.Length)
        {
            var key = ReadVarint(payload, ref offset);
            var rawFieldNumber = key >> 3;
            if (rawFieldNumber is 0 or > 0x1FFFFFFF)
                throw new InvalidDataException("Response.join_game contains an invalid protobuf field number.");
            var fieldNumber = (int)rawFieldNumber;
            var wireType = (int)(key & 7);

            if (fieldNumber == 1 && wireType == 0)
            {
                if (playerId is not null)
                    throw new InvalidDataException("Response.join_game contains duplicate player_id fields.");
                var value = ReadVarint(payload, ref offset);
                if (value is 0 or > uint.MaxValue)
                    throw new InvalidDataException("Response.join_game returned an invalid player_id.");
                playerId = (uint)value;
            }
            else if (fieldNumber == 2 && wireType == 0)
            {
                if (errorSeen)
                    throw new InvalidDataException("Response.join_game contains duplicate error fields.");
                errorSeen = true;
                _ = ReadVarint(payload, ref offset);
            }
            else
            {
                SkipField(payload, ref offset, wireType);
            }
        }

        if (errorSeen)
            throw new InvalidDataException("SC2 rejected the participant JoinGame request.");
        return playerId ?? throw new InvalidDataException("Response.join_game omitted player_id.");
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> payload, ref int offset)
    {
        ulong value = 0;
        for (var shift = 0; shift < 70; shift += 7)
        {
            if (offset >= payload.Length)
                throw new InvalidDataException("SC2API protobuf payload ended inside a varint.");

            var current = payload[offset++];
            if (shift == 63 && (current & 0xFE) != 0)
                throw new InvalidDataException("SC2API protobuf varint exceeds 64 bits.");

            value |= (ulong)(current & 0x7F) << shift;
            if ((current & 0x80) == 0)
                return value;
        }

        throw new InvalidDataException("SC2API protobuf varint is too long.");
    }

    private static int ReadLength(ReadOnlySpan<byte> payload, ref int offset)
    {
        var length = ReadVarint(payload, ref offset);
        if (length > int.MaxValue || length > (ulong)(payload.Length - offset))
            throw new InvalidDataException("SC2API protobuf field length exceeds the remaining response payload.");
        return (int)length;
    }

    private static void SkipField(ReadOnlySpan<byte> payload, ref int offset, int wireType)
    {
        switch (wireType)
        {
            case 0:
                _ = ReadVarint(payload, ref offset);
                break;
            case 1:
                SkipBytes(payload, ref offset, 8);
                break;
            case 2:
                SkipBytes(payload, ref offset, ReadLength(payload, ref offset));
                break;
            case 5:
                SkipBytes(payload, ref offset, 4);
                break;
            default:
                throw new InvalidDataException($"SC2API protobuf uses unsupported wire type {wireType}.");
        }
    }

    private static void SkipBytes(ReadOnlySpan<byte> payload, ref int offset, int count)
    {
        if (count < 0 || count > payload.Length - offset)
            throw new InvalidDataException("SC2API protobuf field extends beyond the response payload.");
        offset += count;
    }
}
