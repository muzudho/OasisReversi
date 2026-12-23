using GameOasis.Shared.LocalApplications;
using OasisReversi;

internal static class Program
{
    internal static string RecordRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OasisReversi", "LocalMatch", "Records");
    internal static string LobbyRoot => Environment.GetEnvironmentVariable("GAMEOASIS_DATA_DIRECTORY") is { Length: > 0 } root
        ? Path.GetFullPath(root) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KifuwarabeGo2026");

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is [EngineProtocolServiceRequest.Command, var protocolRequest])
                return LocalApplicationEngineProtocolService.RunAsync(protocolRequest, EngineClient.Protocol, EngineClient.Check).GetAwaiter().GetResult();
            if (args is [LeagueGameRequest.Command, var leagueRequest])
                return LocalLeague.RunMatch(leagueRequest, Match.Play).GetAwaiter().GetResult();
            if (args is ["--register-package"])
            {
                Registration.RegisterPackage(CancellationToken.None).GetAwaiter().GetResult();
                ReportFolders();
                return 0;
            }
            if (args is ["--register-with-game-oasis"])
            {
                new LocalApplicationCatalog(Path.Combine(LobbyRoot, "local-applications.local.json")).Register(Path.Combine(AppContext.BaseDirectory, "local-app.json"));
                ReportFolders();
                return 0;
            }
            if (args is ["--report-record-folders"])
            {
                ReportFolders();
                return 0;
            }
            if (args is ["--self-play", var output])
            {
                var spec = EngineSpec.Default();
                var black = new LeaguePlayer("base", "Ebonite baseline", spec.Executable, "", null, new Dictionary<string, string> { ["Seed"] = "2026" });
                var white = new LeaguePlayer("corner", "Ebonite corner", spec.Executable, "", null, new Dictionary<string, string> { ["Seed"] = "2026", ["PreferCorners"] = "true" });
                var result = Match.Play(new(1, Environment.ProcessId, black, white, Path.GetFullPath(output)), CancellationToken.None).GetAwaiter().GetResult();
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result, LocalApplicationRequest.Json));
                return result.Outcome.HasValue ? 0 : 1;
            }
            string? smokeImage = args is ["--smoke", var image] ? Path.GetFullPath(image) : null;
            if (smokeImage is not null) args = [];
            var chosen = EngineSpec.Default();
            if (args is ["--game-oasis-launch", var request])
            {
                var launch = LocalApplicationRequest.Read(request);
                var entry = launch.Entries.FirstOrDefault(e => launch.Engines.Any(x => x.Id == e.EngineId && x.ConfirmedProtocols.Contains(EngineClient.Protocol)));
                if (entry is not null)
                {
                    var engine = launch.Engines.Single(x => x.Id == entry.EngineId);
                    chosen = new(entry.Name, engine.Executable, engine.Arguments, engine.WorkingDirectory, entry.Options, entry.Id);
                }
            }
            else if (args is ["--engine", var path]) chosen = new("Ebonite", Path.GetFullPath(path));
            else if (args.Length != 0) throw new ArgumentException("未知の起動引数");
            if (smokeImage is null) ReportFolders();
            using var game = new ReversiGame(chosen, smokeImage);
            game.Run();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static void ReportFolders()
    {
        var path = Path.Combine(LobbyRoot, "reports", "oasisreversi-local", "record-folders.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        LocalLeague.Write(path, new { schemaVersion = 1, folders = new[] { new { id = "default", label = "ローカル対局", directory = RecordRoot } } });
    }
}
