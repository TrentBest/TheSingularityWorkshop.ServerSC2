namespace ServerSC2.ServerAppAdapter;

/// <summary>SC2 process roles in the independent-observer match topology.</summary>
public enum Sc2ProcessRole
{
    Observer,
    Participant
}

/// <summary>
/// One SC2 client in a match process plan. The observer is not a participant and has no bot
/// runner. Participant clients are paired with exactly one admitted bot runner.
/// </summary>
public sealed record Sc2ClientProcessPlan(
    Sc2ProcessRole Role,
    int ClientOrdinal,
    string? ParticipantId,
    int? GamePort,
    bool HasCreateGameAuthority);

/// <summary>
/// A validated, data-driven process topology for one match. The 64-participant
/// ceiling is a defensive planning bound only; this plan does not establish SC2
/// participant limits, runner compatibility, or live observer/client port behavior.
/// </summary>
public sealed record Sc2MatchProcessPlan(
    string MatchId,
    string SessionId,
    int StartPort,
    IReadOnlyList<Sc2ClientProcessPlan> Sc2Clients,
    IReadOnlyList<Sc2ParticipantLaunch> BotRunners)
{
    public static Sc2MatchProcessPlan Create(Sc2SessionLaunchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.MatchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AdapterVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.GameVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.MapId);

        if (request.Participants is null)
            throw new InvalidOperationException("An observer-hosted SC2 match requires a participant collection.");

        // Snapshot caller-owned input before validating or constructing the launch plan.
        // A mutable collection must not be able to change topology after admission.
        var participants = request.Participants.ToArray();
        if (participants.Length is < 2 or > 64)
            throw new InvalidOperationException("An observer-hosted SC2 match requires between 2 and 64 participants.");
        if (participants.Any(p => p is null))
            throw new InvalidOperationException("An observer-hosted SC2 match cannot contain a null participant.");
        if (participants.Any(p => string.IsNullOrWhiteSpace(p.ParticipantId) ||
            string.IsNullOrWhiteSpace(p.TeamId) || p.BotBuild is null ||
            string.IsNullOrWhiteSpace(p.BotBuild.BuildId) ||
            p.BotBuild.ContentSha256 is null ||
            p.BotBuild.ContentSha256.Length != 64 ||
            !p.BotBuild.ContentSha256.All(Uri.IsHexDigit) ||
            p.GamePort is < 1 or > 65535))
            throw new InvalidOperationException("Every participant requires an identity, team, SHA-256 build reference, and valid listener port.");
        if (participants.Select(p => p.ParticipantId).Distinct(StringComparer.Ordinal).Count() != participants.Length)
            throw new InvalidOperationException("SC2 participant IDs must be unique.");
        if (participants.Select(p => p.GamePort).Distinct().Count() != participants.Length)
            throw new InvalidOperationException("Every participant SC2 client requires a distinct listener port.");
        // The current cross-repository runner contract assigns game creation to
        // Participant A, who remains an ordinary player. The independent observer
        // joins last and owns observation/evidence only; it never creates the game.
        if (!participants[0].IsGameHost || participants.Skip(1).Any(p => p.IsGameHost))
            throw new InvalidOperationException("Only Participant A (the first assigned participant) may own CreateGame authority.");

        // One observer plus N player clients each consume two ports, with one shared port.
        var multiplayerPortCount = (2 * (participants.Length + 1)) + 1;
        if (request.StartPort < 1 || request.StartPort > 65535 - multiplayerPortCount)
            throw new InvalidOperationException("The match-level StartPort cannot reserve the observer and participant multiplayer port block.");

        // StartPort is the base/anchor value. The actual SC2 PortSet occupies
        // StartPort + 1 through StartPort + multiplayerPortCount, inclusive.
        var multiplayerPortFirst = request.StartPort + 1;
        var multiplayerPortLast = request.StartPort + multiplayerPortCount;
        if (participants.Any(p => p.GamePort >= multiplayerPortFirst && p.GamePort <= multiplayerPortLast))
            throw new InvalidOperationException("Participant listener ports cannot overlap the match multiplayer port block.");

        if (request.ObserverGamePort is < 1 or > 65535 ||
            participants.Any(p => p.GamePort == request.ObserverGamePort) ||
            (request.ObserverGamePort >= multiplayerPortFirst && request.ObserverGamePort <= multiplayerPortLast))
            throw new InvalidOperationException("The observer requires a distinct listener port outside the multiplayer port block.");

        var clients = new List<Sc2ClientProcessPlan>(participants.Length + 1)
        {
            new(Sc2ProcessRole.Observer, 0, null, request.ObserverGamePort, false)
        };

        for (var index = 0; index < participants.Length; index++)
        {
            var participant = participants[index];
            clients.Add(new Sc2ClientProcessPlan(
                Sc2ProcessRole.Participant,
                index + 1,
                participant.ParticipantId,
                participant.GamePort,
                participant.IsGameHost));
        }

        return new Sc2MatchProcessPlan(
            request.MatchId,
            request.SessionId,
            request.StartPort,
            Array.AsReadOnly(clients.ToArray()),
            Array.AsReadOnly(participants));
    }
}
