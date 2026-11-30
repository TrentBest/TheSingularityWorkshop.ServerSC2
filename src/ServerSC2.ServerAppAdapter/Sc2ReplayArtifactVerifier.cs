using System.Security.Cryptography;

namespace ServerSC2.ServerAppAdapter;

/// <summary>
/// Result of independently reading the replay artifact from the host-owned evidence store.
/// This check is intentionally separate from metadata validation: a producer-supplied
/// "verified hash" is not proof that the bytes at the recorded location still match.
/// </summary>
public sealed record Sc2ReplayArtifactValidation(
    IReadOnlyList<string> Diagnostics,
    string? ActualSha256,
    long? ActualSizeBytes)
{
    public bool IsValid => Diagnostics.Count == 0;
}

/// <summary>
/// Reopens and hashes replay bytes inside a trusted host-owned evidence directory. Replay
/// locations are relative paths; rooted paths, traversal, reparse points, missing files,
/// size mismatches, and digest mismatches fail closed.
/// </summary>
public static class Sc2ReplayArtifactVerifier
{
    public static Sc2ReplayArtifactValidation Verify(
        Sc2ReplayEvidence replay,
        string evidenceRoot,
        long maximumReplayBytes = Sc2MatchEvidenceValidator.DefaultMaximumReplayBytes)
    {
        ArgumentNullException.ThrowIfNull(replay);
        var errors = new List<string>();

        if (maximumReplayBytes <= 0)
            errors.Add("replay-artifact.maximum-size.invalid");
        if (replay.SizeBytes <= 0 || replay.SizeBytes > maximumReplayBytes)
            errors.Add("replay-artifact.declared-size.invalid");
        if (replay.Sha256 is not { Length: 64 } || !replay.Sha256.All(Uri.IsHexDigit))
            errors.Add("replay-artifact.declared-digest.invalid");
        if (string.IsNullOrWhiteSpace(evidenceRoot) || !Directory.Exists(evidenceRoot))
            errors.Add("replay-artifact.root.missing");
        if (string.IsNullOrWhiteSpace(replay.Location) || Path.IsPathRooted(replay.Location))
            errors.Add("replay-artifact.location.invalid");

        if (errors.Count != 0)
            return new Sc2ReplayArtifactValidation(Array.AsReadOnly(errors.ToArray()), null, null);

        try
        {
            var root = Path.GetFullPath(evidenceRoot);
            var rootAttributes = File.GetAttributes(root);
            if ((rootAttributes & FileAttributes.ReparsePoint) != 0)
                return Invalid("replay-artifact.root.reparse-point");

            var fullPath = Path.GetFullPath(Path.Combine(root, replay.Location));
            var relative = Path.GetRelativePath(root, fullPath);
            if (relative == "." || relative == ".." ||
                relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                Path.IsPathRooted(relative))
                return Invalid("replay-artifact.location.outside-root");

            var current = root;
            var segments = relative.Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);
            for (var index = 0; index < segments.Length; index++)
            {
                current = Path.Combine(current, segments[index]);
                if (!File.Exists(current) && !Directory.Exists(current))
                    return Invalid("replay-artifact.file.missing");

                var attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    return Invalid("replay-artifact.path.reparse-point");
                if (index < segments.Length - 1 && (attributes & FileAttributes.Directory) == 0)
                    return Invalid("replay-artifact.path.parent-not-directory");
            }

            using var stream = new FileStream(
                fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 1024 * 1024, FileOptions.SequentialScan);
            var size = stream.Length;
            if (size <= 0 || size > maximumReplayBytes)
                return new Sc2ReplayArtifactValidation(
                    ["replay-artifact.actual-size.invalid"], null, size);
            if (size != replay.SizeBytes)
                return new Sc2ReplayArtifactValidation(
                    ["replay-artifact.size-mismatch"], null, size);

            var digest = Convert.ToHexString(SHA256.HashData(stream));
            if (!string.Equals(digest, replay.Sha256, StringComparison.OrdinalIgnoreCase))
                return new Sc2ReplayArtifactValidation(
                    ["replay-artifact.digest-mismatch"], digest, size);

            return new Sc2ReplayArtifactValidation(Array.Empty<string>(), digest, size);
        }
        catch (FileNotFoundException)
        {
            return Invalid("replay-artifact.file.missing");
        }
        catch (DirectoryNotFoundException)
        {
            return Invalid("replay-artifact.file.missing");
        }
        catch (UnauthorizedAccessException)
        {
            return Invalid("replay-artifact.file.access-denied");
        }
        catch (IOException)
        {
            return Invalid("replay-artifact.file.read-failed");
        }
        catch (ArgumentException)
        {
            return Invalid("replay-artifact.location.invalid");
        }
        catch (NotSupportedException)
        {
            return Invalid("replay-artifact.location.invalid");
        }
    }

    private static Sc2ReplayArtifactValidation Invalid(string diagnostic) =>
        new([diagnostic], null, null);
}
