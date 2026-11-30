namespace ServerSC2.ServerAppAdapter;

/// <summary>
/// Creates an isolated, host-owned evidence directory for one admitted match session.
/// The directory name is opaque and never derived from caller-controlled identifiers.
/// Evidence is retained after session shutdown; deletion belongs to an explicit host
/// retention job, not ordinary process cleanup.
/// </summary>
public sealed class Sc2EvidenceWorkspace
{
    private Sc2EvidenceWorkspace(string matchId, string sessionId, string rootPath)
    {
        MatchId = matchId;
        SessionId = sessionId;
        RootPath = rootPath;
    }

    public string MatchId { get; }
    public string SessionId { get; }
    public string RootPath { get; }

    /// <summary>
    /// Creates a fresh workspace beneath a trusted host-configured root. Existing
    /// workspace paths and reparse-point roots are rejected rather than reused.
    /// </summary>
    public static Sc2EvidenceWorkspace Create(
        string evidenceStoreRoot,
        string matchId,
        string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceStoreRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(matchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var storeRoot = Path.GetFullPath(evidenceStoreRoot);
        Directory.CreateDirectory(storeRoot);
        RejectReparsePoint(storeRoot, "evidence workspace store root");

        var workspacePath = Path.Combine(storeRoot, $"session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workspacePath);
        try
        {
            RejectReparsePoint(workspacePath, "evidence workspace");
            var markerPath = Path.Combine(workspacePath, ".sc2-evidence-workspace");
            using (new FileStream(markerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
            }

            return new Sc2EvidenceWorkspace(matchId, sessionId, workspacePath);
        }
        catch
        {
            // Do not recursively delete a path that may have been substituted.
            // An empty directory may remain for operator inspection.
            throw;
        }
    }

    private static void RejectReparsePoint(string path, string description)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"The {description} cannot be a reparse point.");
    }
}
