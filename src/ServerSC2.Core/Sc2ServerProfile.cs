namespace ServerSC2.Core;

/// <summary>Trusted deployment configuration for one SC2 host role.</summary>
public sealed record Sc2ServerProfile(
    string ProfileId,
    string AdapterVersion,
    string GameVersion,
    string MapId,
    int GamePortFirst,
    int GamePortLast,
    int StartPortFirst,
    int StartPortLast,
    int MaximumConcurrentMatches,
    int MaximumParticipantsPerMatch = 2)
{
    // The target topology has one independent observer SC2 client plus one SC2 client
    // per entrant. The coordinator footprint is one shared port plus two ports per
    // SC2 client. This is reservation planning only, not live topology proof; the 64-participant ceiling is a defensive planning bound, not a claim that SC2 or the production supervisor supports that many players.
    public int Sc2ClientCountPerMatch => checked(MaximumParticipantsPerMatch + 1);

    /// <summary>Occupied multiplayer ports per match; the StartPort base itself is not occupied.</summary>
    public int MultiplayerPortCount => checked(2 * Sc2ClientCountPerMatch + 1);

    /// <summary>Base-to-base stride: one anchor plus the occupied multiplayer port count.</summary>
    public int MultiplayerPortStride => checked(MultiplayerPortCount + 1);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ProfileId)) errors.Add("profile.id.required");
        if (string.IsNullOrWhiteSpace(AdapterVersion)) errors.Add("profile.adapter-version.required");
        if (string.IsNullOrWhiteSpace(GameVersion)) errors.Add("profile.game-version.required");
        if (string.IsNullOrWhiteSpace(MapId)) errors.Add("profile.map.required");

        ValidateRange(GamePortFirst, GamePortLast, "game", errors);
        ValidateRange(StartPortFirst, StartPortLast, "start", errors);

        if (MaximumParticipantsPerMatch is < 2 or > 64)
            errors.Add("profile.participant-capacity.invalid");

        if (MaximumParticipantsPerMatch is >= 2 and <= 64 &&
            StartPortLast is >= 1 and <= 65535 &&
            StartPortLast > 65535 - MultiplayerPortCount)
            errors.Add("profile.start-port-footprint.exceeds-range");

        if (GamePortFirst is >= 1 and <= 65535 &&
            StartPortFirst is >= 1 and <= 65535 &&
            StartPortLast >= StartPortFirst && StartPortLast <= 65535 &&
            MaximumParticipantsPerMatch is >= 2 and <= 64)
        {
            var multiplayerFirst = StartPortFirst + 1;
            var multiplayerLast = Math.Min(65535, StartPortLast + MultiplayerPortCount);
            if (GamePortFirst <= multiplayerLast && multiplayerFirst <= GamePortLast)
                errors.Add("profile.port-ranges.overlap");
        }

        if (MaximumConcurrentMatches <= 0)
            errors.Add("profile.concurrency.invalid");
        else if (MaximumParticipantsPerMatch is >= 2 and <= 64)
        {
            var gameCapacity = (long)GamePortLast - GamePortFirst + 1;
            var startCapacity = StartPortFirst <= StartPortLast
                ? ((long)StartPortLast - StartPortFirst) / MultiplayerPortStride + 1
                : 0;
            if (gameCapacity < (long)MaximumConcurrentMatches * (MaximumParticipantsPerMatch + 1))
                errors.Add("profile.game-port-capacity.insufficient");
            if (startCapacity < MaximumConcurrentMatches)
                errors.Add("profile.start-port-capacity.insufficient");
        }

        return Array.AsReadOnly(errors.ToArray());
    }

    private static void ValidateRange(int first, int last, string name, ICollection<string> errors)
    {
        if (first is < 1 or > 65535 || last is < 1 or > 65535 || first > last)
            errors.Add($"profile.{name}-port-range.invalid");
    }
}
