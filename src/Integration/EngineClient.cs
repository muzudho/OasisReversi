using System.Diagnostics;
using System.Security.Cryptography;
using GameOasis.Shared.EngineSelector;
using GameOasis.Shared.LocalApplications;
using GameOasis.Shared.UniversalForms;

namespace OasisReversi;

internal sealed record EngineSpec(string Name, string Executable, string Arguments = "", string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string>? Options = null, string EntryId = "ebonite")
{
    public static EngineSpec From(LeaguePlayer player) =>
        new(player.Name, player.Executable, player.Arguments, player.WorkingDirectory, player.Options, player.EntryId);

    public static EngineSpec Default()
    {
        string[] paths = [
            Path.Combine(AppContext.BaseDirectory, "engines", "Ebonite", "KifuwarabeReversiEbonite.dll"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "KifuwarabeReversiEbonite", "bin", "Release", "net10.0", "KifuwarabeReversiEbonite.dll"))
        ];
        return new("Kifuwarabe Ebonite", paths.FirstOrDefault(File.Exists) ?? paths[0]);
    }
}

internal sealed record Participant(string Name, string EntryId, string? Version, string? BinarySha256,
    IReadOnlyDictionary<string, string> Options);

/// <summary>標準入出力のReversi-GTP接続。GUIとリーグで同じ処理を使う。</summary>
internal sealed class EngineClient : IAsyncDisposable
{
    public const string Protocol = "reversi-gtp-v1";
    private readonly Process process;
    private readonly Task stderr;
    public Participant Participant { get; private set; } = null!;

    private EngineClient(Process process)
    {
        this.process = process;
        stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
    }

    public static async Task<EngineClient> Start(EngineSpec spec, CancellationToken cancellation)
    {
        var launch = new EngineLaunchConfiguration(spec.Executable, spec.WorkingDirectory, spec.Arguments);
        string path = launch.ResolveExecutable() ?? throw new FileNotFoundException("エンジンがありません。", spec.Executable);
        string binary = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.ChangeExtension(path, ".dll"))
            ? Path.ChangeExtension(path, ".dll") : path;
        string hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(binary, cancellation)));
        var start = new ProcessStartInfo
        {
            FileName = path, Arguments = spec.Arguments, WorkingDirectory = launch.GetWorkingDirectory(path),
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            start.FileName = "dotnet";
            start.Arguments = $"\"{path}\" {spec.Arguments}";
        }
        var child = EngineLaunchNotifications.Start(start, path) ?? throw new InvalidOperationException("エンジンを起動できません。");
        var client = new EngineClient(child);
        try
        {
            string name = await client.Command("name", cancellation);
            string version = await client.Command("version", cancellation);
            string definition = await client.Command("get_options", cancellation);
            var session = new FormSession(FormDefinition.Parse(definition));
            foreach (var option in spec.Options ?? new Dictionary<string, string>())
                if (!session.SetValue(option.Key, option.Value, out string? error)) throw new FormatException(error);
            if (session.Definition.Fields.Any(f => f.Id == "Seed") && session.GetValue("Seed") == "-1")
                session.SetValue("Seed", RandomNumberGenerator.GetInt32(int.MaxValue).ToString(), out _);
            var options = session.Definition.Fields.Where(f => f.Type != "action" && !f.Secret)
                .ToDictionary(f => f.Id, f => session.GetValue(f.Id));
            foreach (var option in options)
            {
                if (option.Key.Any(char.IsWhiteSpace) || option.Value.Any(char.IsWhiteSpace))
                    throw new FormatException("Reversi-GTP option tokens must not contain spaces");
                await client.Command($"setoption {option.Key} {option.Value}", cancellation);
            }
            int width = int.Parse(options.GetValueOrDefault("BoardWidth", "8"));
            int height = int.Parse(options.GetValueOrDefault("BoardHeight", "8"));
            await client.Command(width == height ? $"boardsize {width}" : $"boardsize {width} {height}", cancellation);
            await client.Command("clear_board", cancellation);
            client.Participant = new Participant(string.IsNullOrWhiteSpace(spec.Name) ? name : spec.Name, spec.EntryId, version, hash, options);
            return client;
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    public async Task<string> Command(string command, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        await process.StandardInput.WriteLineAsync(command.AsMemory(), timeout.Token);
        await process.StandardInput.FlushAsync(timeout.Token);
        string first = await process.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new IOException("エンジンが終了しました。");
        if (first.Length == 0 || first[0] is not ('=' or '?')) throw new IOException("不正なGTP応答");
        var result = new List<string> { first[1..].TrimStart() };
        while (true)
        {
            string line = await process.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new IOException("エンジン応答が途中で終了しました。");
            if (line.Length == 0) break;
            result.Add(line);
        }
        string value = string.Join('\n', result).Trim();
        if (first[0] == '?') throw new InvalidOperationException(value);
        return value;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!process.HasExited)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                try { await Command("quit", timeout.Token); await process.WaitForExitAsync(timeout.Token); }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                }
            }
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
            await stderr.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally { process.Dispose(); }
    }

    public static Task<EngineProtocolCheckResult> Check(EngineLaunchConfiguration launch, TimeSpan? maximumWait, CancellationToken cancellation) =>
        EngineProtocolCheck.RunAsync(launch, "known_command get_options", line => line.Trim() == "= true",
            maximumWait ?? TimeSpan.FromSeconds(10), cancellation);
}
