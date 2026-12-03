using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServerSC2.ServerAppAdapter;

/// <summary>
/// Immutable host-owned observer worker package. The executable is a self-contained,
/// single-file Windows x64 publish; its digest is pinned by trusted host configuration.
/// </summary>
public sealed record Sc2ObserverHostArtifact(
    string PackageRootPath,
    string ExecutablePath,
    string Sha256)
{
    public void ValidateFor(string expectedSha256)
    {
        if (!IsSha256(expectedSha256) ||
            !IsSha256(Sha256) ||
            !string.Equals(Sha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The observer host executable digest does not match trusted host configuration.");

        var root = Path.GetFullPath(PackageRootPath);
        var executable = Path.GetFullPath(ExecutablePath);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException("The immutable observer host package directory does not exist.");
        RejectReparsePoint(root, "observer host package root");

        var relative = Path.GetRelativePath(root, executable);
        if (relative != "SingularityBot.ObserverHost.exe" ||
            Path.IsPathRooted(relative) ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("The observer host executable must be the pinned package-local executable.");

        if (!File.Exists(executable))
            throw new FileNotFoundException("The immutable observer host executable does not exist.", executable);
        RejectReparsePoint(executable, "observer host executable");

        using var stream = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1024 * 1024, FileOptions.SequentialScan);
        var actual = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The observer host executable failed SHA-256 verification.");
    }

    private static void RejectReparsePoint(string path, string description)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"The {description} cannot be a reparse point.");
    }

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);
}

/// <summary>Resolves only the observer worker executable registered by trusted host configuration.</summary>
public interface ISc2ObserverHostResolver
{
    Sc2ObserverHostArtifact ResolveObserverHost();
}

/// <summary>
/// Resolves a self-contained observer worker from {store}/{sha256}/. The host configuration
/// pins the executable digest; the package manifest is checked as descriptive metadata and
/// never supplies the trust anchor.
/// </summary>
public sealed class FileSystemSc2ObserverHostResolver : ISc2ObserverHostResolver
{
    private const string ManifestFileName = "observer-host-package.json";
    private const string ExecutableFileName = "SingularityBot.ObserverHost.exe";
    private const string ExpectedSchema = "singularitybot.observer-host-package.v1";

    private sealed record PackageManifest(
        string Schema,
        string SourceCommit,
        string Runtime,
        string Executable,
        long SizeBytes,
        string Sha256);

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };

    private readonly string _storeRoot;
    private readonly string _expectedSha256;

    public FileSystemSc2ObserverHostResolver(string storeRoot, string expectedSha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeRoot);
        if (!IsSha256(expectedSha256))
            throw new ArgumentException("A trusted observer executable SHA-256 is required.", nameof(expectedSha256));

        _storeRoot = Path.GetFullPath(storeRoot);
        if (!Directory.Exists(_storeRoot))
            throw new DirectoryNotFoundException("The configured immutable observer host package store does not exist.");
        if ((File.GetAttributes(_storeRoot) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The immutable observer host package store cannot be a reparse point.");

        _expectedSha256 = expectedSha256.ToLowerInvariant();
    }

    public Sc2ObserverHostArtifact ResolveObserverHost()
    {
        var packageRoot = Path.GetFullPath(Path.Combine(_storeRoot, _expectedSha256));
        EnsureInsideStore(packageRoot);
        if (!Directory.Exists(packageRoot))
            throw new DirectoryNotFoundException("The exact pinned observer host package was not found.");
        if ((File.GetAttributes(packageRoot) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The observer host package directory cannot be a reparse point.");

        var manifestPath = Path.Combine(packageRoot, ManifestFileName);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("The observer host package manifest is missing.", manifestPath);
        if ((File.GetAttributes(manifestPath) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The observer host package manifest cannot be a reparse point.");

        PackageManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<PackageManifest>(
                File.ReadAllText(manifestPath), ManifestJsonOptions)
                ?? throw new InvalidOperationException("The observer host package manifest is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("The observer host package manifest is invalid JSON.", exception);
        }

        if (!string.Equals(manifest.Schema, ExpectedSchema, StringComparison.Ordinal) ||
            !string.Equals(manifest.Runtime, "win-x64", StringComparison.Ordinal) ||
            !string.Equals(manifest.Executable, ExecutableFileName, StringComparison.Ordinal) ||
            manifest.SourceCommit is not { Length: 40 } ||
            !manifest.SourceCommit.All(Uri.IsHexDigit) ||
            manifest.SizeBytes <= 0 ||
            !IsSha256(manifest.Sha256) ||
            !string.Equals(manifest.Sha256, _expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The observer host package manifest does not match the pinned Windows x64 package contract.");

        var artifact = new Sc2ObserverHostArtifact(
            packageRoot, Path.Combine(packageRoot, ExecutableFileName), _expectedSha256);
        artifact.ValidateFor(_expectedSha256);
        var actualSize = new FileInfo(artifact.ExecutablePath).Length;
        if (actualSize != manifest.SizeBytes)
            throw new InvalidOperationException("The observer host executable size does not match its package manifest.");

        return artifact;
    }

    private void EnsureInsideStore(string packageRoot)
    {
        var relative = Path.GetRelativePath(_storeRoot, packageRoot);
        if (relative == "." || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
            throw new InvalidOperationException("The observer host package path escaped the configured store.");
    }

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
