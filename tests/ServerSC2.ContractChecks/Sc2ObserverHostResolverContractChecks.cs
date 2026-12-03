using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ServerSC2.ServerAppAdapter;

namespace ServerSC2.ContractChecks;

internal static class Sc2ObserverHostResolverContractChecks
{
    public static void Run()
    {
        var store = Path.Combine(Path.GetTempPath(), "ServerSC2.ObserverHostResolverChecks", Guid.NewGuid().ToString("N"));
        var executableBytes = Encoding.UTF8.GetBytes("self-contained-observer-executable-fixture");
        var digest = Hash(executableBytes);
        var packageRoot = Path.Combine(store, digest.ToLowerInvariant());
        Directory.CreateDirectory(packageRoot);

        try
        {
            var executablePath = Path.Combine(packageRoot, "SingularityBot.ObserverHost.exe");
            File.WriteAllBytes(executablePath, executableBytes);
            WriteManifest(packageRoot, digest, executableBytes.LongLength);

            var resolver = new FileSystemSc2ObserverHostResolver(store, digest);
            var artifact = resolver.ResolveObserverHost();
            artifact.ValidateFor(digest);
            if (!string.Equals(Path.GetFullPath(artifact.ExecutablePath), executablePath, StringComparison.Ordinal))
                throw new InvalidOperationException("Observer resolver returned an unexpected executable path.");

            ExpectRejected(() => new FileSystemSc2ObserverHostResolver(store, new string('0', 64))
                .ResolveObserverHost(), "wrong host-pinned digest");

            File.WriteAllText(executablePath, "tampered");
            ExpectRejected(() => resolver.ResolveObserverHost(), "modified observer executable");

            Console.WriteLine("PASS host-pinned observer executable resolver checks");
        }
        finally
        {
            try { Directory.Delete(store, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void WriteManifest(string packageRoot, string digest, long sizeBytes)
    {
        var manifest = new
        {
            schema = "singularitybot.observer-host-package.v1",
            sourceCommit = new string('a', 40),
            runtime = "win-x64",
            executable = "SingularityBot.ObserverHost.exe",
            sizeBytes,
            sha256 = digest
        };
        File.WriteAllText(
            Path.Combine(packageRoot, "observer-host-package.json"),
            JsonSerializer.Serialize(manifest));
    }

    private static string Hash(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes));

    private static void ExpectRejected(Action action, string scenario)
    {
        try
        {
            action();
            throw new InvalidOperationException("Resolver unexpectedly accepted the substituted package.");
        }
        catch (IOException)
        {
            // A wrong digest cannot resolve to the registered package directory.
        }
        catch (InvalidOperationException exception) when (
            exception.Message.Contains("digest", StringComparison.OrdinalIgnoreCase) ||
            exception.Message.Contains("SHA-256", StringComparison.OrdinalIgnoreCase))
        {
            // The host-pinned resolver rejected the substituted package.
        }
    }
}
