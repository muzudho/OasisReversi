using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using GameOasis.Shared.LocalApplications;

namespace OasisReversi;

internal sealed record LeagueRuleRecord(string Mode, string StockMode, string EffectiveMode, string? EffectiveStockMode,
    int PairNumber, int? RuleSeed, int? BluePercentage, int? AmberPercentage);

/// <summary>対局ルールを抽選し、同じ組の先後交換では同じ設定を送る。</summary>
internal static class LeagueRules
{
    internal static (LeaguePlayer First, LeaguePlayer Second, LeagueRuleRecord? Record) Resolve(LeagueGameRequest request)
    {
        var first = request.First;
        var second = request.Second;
        if (!first.Options.ContainsKey(LeagueRuleSelection.ModeOption) && !second.Options.ContainsKey(LeagueRuleSelection.ModeOption))
            return (first, second, null);

        LeagueRuleSelection Selection(LeaguePlayer player) => new(
            player.Options.GetValueOrDefault(LeagueRuleSelection.ModeOption, "fixed"),
            player.Options.GetValueOrDefault(LeagueRuleSelection.StockModeOption, "random"));
        var settings = Selection(first);
        string reverse = first.Options.GetValueOrDefault(LeagueRuleSelection.ReverseOption, "false");
        if (!settings.IsValid() || settings != Selection(second) ||
            reverse != second.Options.GetValueOrDefault(LeagueRuleSelection.ReverseOption, "false") ||
            !bool.TryParse(reverse, out bool paired))
            throw new InvalidDataException("両対局者のリーグルール設定が一致していません。");

        var directory = new DirectoryInfo(request.RecordDirectory);
        string[] nameParts = directory.Name.Split('-');
        if (nameParts.Length < 3 || nameParts[0] != "game" ||
            !int.TryParse(nameParts[1], out int gameNumber) || gameNumber < 1)
            throw new InvalidDataException("対局ルールを決めるためのリーグ対局番号がありません。");

        int pairNumber = paired ? (gameNumber + 1) / 2 : gameNumber;
        bool randomize = settings.Mode == "random" || settings.Mode == "mixed" && pairNumber % 2 == 0;
        first = WithoutLeagueOptions(first);
        second = WithoutLeagueOptions(second);
        if (!randomize)
            return (first, second, new(settings.Mode, settings.StockMode, "fixed", null, pairNumber, null, null, null));

        // The archive name is unique for each league cycle and stable across worker restarts.
        // The pair number deliberately excludes player order.
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{directory.Parent!.Name}/{pairNumber}"));
        int seed = BinaryPrimitives.ReadInt32LittleEndian(hash) & int.MaxValue;
        var random = new Random(seed);
        int width = random.Next(5, 14);
        int height = random.Next(5, 14);
        int area = width * height;

        string stockMode = settings.StockMode == "random"
            ? (random.Next(2) == 0 ? "integer" : "percentage") : settings.StockMode;
        int? bluePercentage = null;
        int? amberPercentage = null;
        int blue, amber;
        // Both supplies are finite, so their sum must fit on the board.
        // Reject invalid pairs so both colors have the same distribution.
        do
        {
            if (stockMode == "percentage")
            {
                bluePercentage = random.Next(25, 76);
                amberPercentage = random.Next(25, 76);
                blue = (area * bluePercentage.Value + 99) / 100;
                amber = (area * amberPercentage.Value + 99) / 100;
            }
            else
            {
                blue = random.Next(10, Math.Min(30, area) + 1);
                amber = random.Next(10, Math.Min(30, area) + 1);
            }
        } while (blue + amber > area);

        LeaguePlayer SetRules(LeaguePlayer player)
        {
            var options = new Dictionary<string, string>(player.Options, StringComparer.Ordinal)
            {
                ["BoardWidth"] = width.ToString(),
                ["BoardHeight"] = height.ToString(),
                ["BlueStock"] = blue.ToString(),
                ["AmberStock"] = amber.ToString(),
            };
            return player with { Options = options };
        }

        return (SetRules(first), SetRules(second),
            new(settings.Mode, settings.StockMode, "random", stockMode, pairNumber, seed, bluePercentage, amberPercentage));
    }

    private static LeaguePlayer WithoutLeagueOptions(LeaguePlayer player)
    {
        var options = new Dictionary<string, string>(player.Options, StringComparer.Ordinal);
        options.Remove(LeagueRuleSelection.ModeOption);
        options.Remove(LeagueRuleSelection.StockModeOption);
        options.Remove(LeagueRuleSelection.ReverseOption);
        return player with { Options = options };
    }
}