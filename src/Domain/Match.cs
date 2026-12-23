using System.Text;
using Ebonite.Rules;
using GameOasis.Shared.LocalApplications;

namespace OasisReversi;

internal sealed record RecordedMove(int Number, string Color, string Square, double ElapsedMilliseconds);
internal sealed record MatchRecord(int SchemaVersion, string Game, string Rules, DateTimeOffset StartedAt, DateTimeOffset FinishedAt,
    Participant Black, Participant White, IReadOnlyList<RecordedMove> Moves, int BlackCount, int WhiteCount, string Result);

internal static class Match
{
    public static string Color(Disc color) => color == Disc.Black ? "black" : "white";
    public static string Move(int square) => square == -1 ? "pass" : Position.Coordinate(square);

    public static string Save(string directory, DateTimeOffset started, Participant black, Participant white,
        IReadOnlyList<RecordedMove> transcript, Position final)
    {
        if (!final.IsFinished) throw new InvalidOperationException("対局が終局していません。");
        Directory.CreateDirectory(directory);
        string result = final.BlackCount == final.WhiteCount ? "draw" : final.BlackCount > final.WhiteCount ? "black-win" : "white-win";
        string ggf = GameRecord.ToGgf(transcript.Select(m => Position.ParseCoordinate(m.Square)).ToList(), black.Name, white.Name);
        string path = Path.Combine(directory, "record.ggf");
        string json = Path.Combine(directory, "record.json");
        if (File.Exists(path) || File.Exists(json)) throw new IOException("既存の棋譜を保護しました。");
        File.WriteAllText(path, ggf + "\r\n", new UTF8Encoding(false));
        LocalLeague.Write(json, new MatchRecord(1, "Reversi", "classical-center-placement-v1", started, DateTimeOffset.UtcNow,
            black, white, transcript, final.BlackCount, final.WhiteCount, result));
        return path;
    }

    public static async Task<LeagueGameResult> Play(LeagueGameRequest request, CancellationToken cancellation)
    {
        var started = DateTimeOffset.UtcNow;
        await using var black = await EngineClient.Start(EngineSpec.From(request.First), cancellation);
        await using var white = await EngineClient.Start(EngineSpec.From(request.Second), cancellation);
        Position position = Position.Empty;
        var moves = new List<RecordedMove>();
        while (!position.IsFinished)
        {
            cancellation.ThrowIfCancellationRequested();
            Disc color = position.Turn;
            var current = color == Disc.Black ? black : white;
            var opponent = color == Disc.Black ? white : black;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            int square = Position.ParseCoordinate(await current.Command("genmove " + Color(color), cancellation));
            position = position.Play(square);
            await opponent.Command($"play {Color(color)} {Move(square)}", cancellation);
            moves.Add(new(moves.Count + 1, Color(color), Move(square), timer.Elapsed.TotalMilliseconds));
            LocalLeague.ReportProgress(request, new(null, null, moves.Count));
        }
        string record = Save(request.RecordDirectory, started, black.Participant, white.Participant, moves, position);
        var outcome = position.BlackCount == position.WhiteCount ? LeagueOutcome.Draw :
            position.BlackCount > position.WhiteCount ? LeagueOutcome.FirstWin : LeagueOutcome.SecondWin;
        return new(outcome, record, null);
    }
}
