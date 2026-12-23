using System.Text;
using Ebonite.Rules;
using GameOasis.Shared.LocalApplications;

namespace OasisReversi;

internal sealed record RecordedMove(int Number, string Color, string Square, double ElapsedMilliseconds);
internal sealed record MatchRecord(int SchemaVersion, string Game, string Rules, int Width, int Height, int BlueStock, int AmberStock, int BlueRemaining, int AmberRemaining, DateTimeOffset StartedAt, DateTimeOffset FinishedAt,
    Participant Black, Participant White, IReadOnlyList<RecordedMove> Moves, int BlackCount, int WhiteCount, string Result)
{
    public LeagueRuleRecord? LeagueRules { get; init; }
}

internal static class Match
{
    public static string Color(Disc color) => color == Disc.Black ? "black" : "white";
    public static string Move(int square, Position position) => square == -1 ? "pass" : Position.Coordinate(square, position.Width, position.Height);

    public static string Save(string directory, DateTimeOffset started, Participant black, Participant white,
        IReadOnlyList<RecordedMove> transcript, Position final, LeagueRuleRecord? leagueRules = null)
    {
        if (!final.IsFinished) throw new InvalidOperationException("対局が終局していません。");
        Directory.CreateDirectory(directory);
        string result = final.BlackCount == final.WhiteCount ? "draw" : final.BlackCount > final.WhiteCount ? "black-win" : "white-win";
        int blueStock = int.Parse(white.Options.GetValueOrDefault("BlueStock", "-1"));
        int amberStock = int.Parse(white.Options.GetValueOrDefault("AmberStock", "-1"));
        string ggf = GameRecord.ToGgf(transcript.Select(m => Position.ParseCoordinate(m.Square, final.Width, final.Height)).ToList(),
            black.Name, white.Name, final.Width, final.Height, blueStock, amberStock);
        string path = Path.Combine(directory, "record.ggf");
        string json = Path.Combine(directory, "record.json");
        if (File.Exists(path) || File.Exists(json)) throw new IOException("既存の棋譜を保護しました。");
        File.WriteAllText(path, ggf + "\r\n", new UTF8Encoding(false));
        LocalLeague.Write(json, new MatchRecord(1, "Reversi", "classical-center-placement-v1", final.Width, final.Height, blueStock, amberStock, final.BlueRemaining, final.AmberRemaining, started, DateTimeOffset.UtcNow,
            black, white, transcript, final.BlackCount, final.WhiteCount, result) { LeagueRules = leagueRules });
        return path;
    }

    public static async Task<LeagueGameResult> Play(LeagueGameRequest request, CancellationToken cancellation)
    {
        var started = DateTimeOffset.UtcNow;
        var (first, second, leagueRules) = LeagueRules.Resolve(request);
        await using var black = await EngineClient.Start(EngineSpec.From(first), cancellation);
        await using var white = await EngineClient.Start(EngineSpec.From(second), cancellation);
        int width = int.Parse(black.Participant.Options.GetValueOrDefault("BoardWidth", "8"));
        int height = int.Parse(black.Participant.Options.GetValueOrDefault("BoardHeight", "8"));
        if (width != int.Parse(white.Participant.Options.GetValueOrDefault("BoardWidth", "8")) || height != int.Parse(white.Participant.Options.GetValueOrDefault("BoardHeight", "8")))
            throw new InvalidOperationException("両対局者の盤サイズを合わせてください。");
        int blueStock = int.Parse(black.Participant.Options.GetValueOrDefault("BlueStock", "-1"));
        int amberStock = int.Parse(black.Participant.Options.GetValueOrDefault("AmberStock", "-1"));
        if (blueStock != int.Parse(white.Participant.Options.GetValueOrDefault("BlueStock", "-1")) ||
            amberStock != int.Parse(white.Participant.Options.GetValueOrDefault("AmberStock", "-1")))
            throw new InvalidOperationException("両対局者の持ち石数設定を合わせてください。");
        Position position = Position.Create(width, height, blueStock, amberStock);
        var moves = new List<RecordedMove>();
        while (!position.IsFinished)
        {
            cancellation.ThrowIfCancellationRequested();
            Disc color = position.Turn;
            var current = color == Disc.Black ? black : white;
            var opponent = color == Disc.Black ? white : black;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            int square = Position.ParseCoordinate(await current.Command("genmove " + Color(color), cancellation), width, height);
            position = position.Play(square);
            await opponent.Command($"play {Color(color)} {Move(square, position)}", cancellation);
            moves.Add(new(moves.Count + 1, Color(color), Move(square, position), timer.Elapsed.TotalMilliseconds));
            LocalLeague.ReportProgress(request, new(null, null, moves.Count));
        }
        string record = Save(request.RecordDirectory, started, black.Participant, white.Participant, moves, position, leagueRules);
        var outcome = position.BlackCount == position.WhiteCount ? LeagueOutcome.Draw :
            position.BlackCount > position.WhiteCount ? LeagueOutcome.FirstWin : LeagueOutcome.SecondWin;
        return new(outcome, record, null);
    }
}
