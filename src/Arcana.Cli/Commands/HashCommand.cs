using System.CommandLine;
using System.CommandLine.Parsing;
using Arcana.Core.Tools;
using Serilog;
using Spectre.Console;

namespace Arcana.Cli.Commands;

public static class HashCommand
{
    private static readonly ILogger Log = Serilog.Log.ForContext(typeof(HashCommand));

    public static Command Create()
    {
        var command = new Command("hash", "Compute file checksums");

        var fileArg = new Argument<string[]>("file") { Description = "Files to hash" };
        var algorithmOpt = new Option<string>("--algorithm", "-a") { Description = "MD5, SHA1, SHA256 (default), SHA512" };
        var verifyOpt = new Option<string>("--verify") { Description = "Expected hash, or a checksum file to verify against" };

        command.Add(fileArg);
        command.Add(algorithmOpt);
        command.Add(verifyOpt);

        command.SetAction(async (ParseResult r) =>
        {
            var files = r.GetValue(fileArg);
            var algoName = r.GetValue(algorithmOpt) ?? "SHA256";
            var verify = r.GetValue(verifyOpt);

            var algorithm = ParseAlgorithm(algoName);
            var calc = new HashCalculator();

            if (verify != null)
            {
                if (File.Exists(verify))
                    return VerifyFromFile(calc, verify, files ?? [], algorithm);
                if (files is not [var single])
                {
                    Output.Error($"Checksum file not found: {verify}. To verify a hash value, pass exactly one file.");
                    return 1;
                }
                if (verify.Length != HexLength(algorithm) || !verify.All(char.IsAsciiHexDigit))
                {
                    Output.Error($"Not a checksum file or a valid {algoName} hash: {verify}");
                    return 1;
                }
                return VerifyFile(calc, single, verify, algorithm) ? 0 : 1;
            }

            var failed = false;

            foreach (var file in files!)
            {
                if (!File.Exists(file))
                {
                    Log.Warning("File not found: {File}", file);
                    Output.Error($"File not found: {file}");
                    failed = true;
                    continue;
                }

                Log.Information("Hashing {File} with {Algorithm}", file, algoName);
                async Task<string> ComputeAsync()
                {
                    await using var stream = File.OpenRead(file);
                    return await calc.ComputeHashAsync(stream, algorithm);
                }
                // Redirected output must stay a valid checksum file, so no status line there.
                var hash = Console.IsOutputRedirected
                    ? await ComputeAsync()
                    : await Output.StartStatusAsync($"Hashing [cyan]{Markup.Escape(Path.GetFileName(file))}[/]",
                        _ => ComputeAsync());

                Output.MarkupLine($"[green]{hash}[/]  [dim]{Markup.Escape(file)}[/]");
            }

            return failed ? 1 : 0;
        });

        return command;
    }

    private static int VerifyFromFile(HashCalculator calc, string checksumFile, string[] files,
        Core.Tools.HashAlgorithm algorithm)
    {
        var verified = 0;
        var failed = 0;
        foreach (var line in File.ReadLines(checksumFile))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            var parts = trimmed.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
            // A bare hash applies to the single file given on the command line; '*' marks binary mode in sha256sum output.
            var filePath = parts.Length == 2 ? parts[1].TrimStart(' ', '*') : files is [var single] ? single : null;
            if (filePath == null) continue;

            if (VerifyFile(calc, filePath, parts[0], algorithm)) verified++;
            else failed++;
        }

        if (verified + failed == 0)
            Output.Error($"No checksums found in {checksumFile}");
        Log.Information("Verified {Verified} file(s), {Failed} failed", verified, failed);
        return failed == 0 && verified > 0 ? 0 : 1;
    }

    private static bool VerifyFile(HashCalculator calc, string filePath, string expected,
        Core.Tools.HashAlgorithm algorithm)
    {
        if (!File.Exists(filePath))
        {
            Log.Warning("File not found: {File}", filePath);
            Output.Error($"File not found: {filePath}");
            return false;
        }

        var ok = calc.VerifyHash(filePath, expected, algorithm);
        Log.Information(ok ? "{File} verified OK" : "{File} verification FAILED", filePath);
        Output.MarkupLine(ok
            ? $"[green]✓[/] {Markup.Escape(filePath)}"
            : $"[red]✗[/] {Markup.Escape(filePath)} [dim](expected {Markup.Escape(expected)})[/]");
        return ok;
    }

    private static int HexLength(Core.Tools.HashAlgorithm algorithm) => algorithm switch
    {
        Core.Tools.HashAlgorithm.Md5 => 32,
        Core.Tools.HashAlgorithm.Sha1 => 40,
        Core.Tools.HashAlgorithm.Sha512 => 128,
        _ => 64,
    };

    private static Core.Tools.HashAlgorithm ParseAlgorithm(string name) => name.ToLowerInvariant() switch
    {
        "md5" => Core.Tools.HashAlgorithm.Md5,
        "sha1" => Core.Tools.HashAlgorithm.Sha1,
        "sha256" => Core.Tools.HashAlgorithm.Sha256,
        "sha512" => Core.Tools.HashAlgorithm.Sha512,
        _ => throw new ArgumentException($"Unknown hash algorithm: {name}. Use MD5, SHA1, SHA256 or SHA512."),
    };
}
