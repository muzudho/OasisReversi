using Ebonite.Rules;
using GameOasis.Shared.LocalApplications;

namespace OasisReversi;

internal static class LeagueRuleChecks
{
    internal static void Run()
    {
        var first = new LeaguePlayer("first", "first", "engine", "", null,
            new Dictionary<string, string> { ["BoardWidth"] = "9", ["BoardHeight"] = "7", ["BlueStock"] = "25", ["AmberStock"] = "25", ["PreferCorners"] = "true" });
        var second = first with { EntryId = "second", Name = "second" };
        string DirectoryFor(int game) => Path.Combine(Path.GetTempPath(), "league-rules-check", $"game-{game:D4}-example");
        var original = new LeagueGameRequest(1, Environment.ProcessId, first, second, DirectoryFor(1));
        Check(LeagueRules.Resolve(original).Record is null, "legacy request remains unchanged");

        foreach (string mode in new[] { "fixed", "random", "mixed" })
        foreach (string stock in new[] { "integer", "percentage", "random" })
        {
            var config = new LeagueRuleSelection(mode, stock);
            for (int pair = 1; pair <= 100; pair++)
            {
                var a = config.Apply(first, true);
                var b = config.Apply(second, true);
                var left = LeagueRules.Resolve(original with { First = a, Second = b, RecordDirectory = DirectoryFor(pair * 2 - 1) });
                var right = LeagueRules.Resolve(original with { First = b, Second = a, RecordDirectory = DirectoryFor(pair * 2) });
                Check(left.Record == right.Record, "reverse pair must have identical rule metadata");
                foreach (string key in new[] { "BoardWidth", "BoardHeight", "BlueStock", "AmberStock" })
                    Check(left.First.Options[key] == left.Second.Options[key] && left.First.Options[key] == right.First.Options[key], "rule settings must be the same for both sides and reverse pair");
                Check(!left.First.Options.ContainsKey(LeagueRuleSelection.ModeOption) && left.First.Options["PreferCorners"] == "true",
                    "strip only league option keys");
                int width = int.Parse(left.First.Options["BoardWidth"]);
                int height = int.Parse(left.First.Options["BoardHeight"]);
                int blue = int.Parse(left.First.Options["BlueStock"]);
                int amber = int.Parse(left.First.Options["AmberStock"]);
                _ = Position.Create(width, height, blue, amber);
                bool randomized = mode == "random" || mode == "mixed" && pair % 2 == 0;
                Check(left.Record!.EffectiveMode == (randomized ? "random" : "fixed"), "mixed alternates by pair");
                if (!randomized)
                    Check(width == 9 && height == 7 && blue == 25 && amber == 25, "fixed rules preserved");
                else
                {
                    Check(width is >= 5 and <= 13 && height is >= 5 and <= 13 && blue + amber <= width * height, "valid random board and supplies");
                    if (left.Record.EffectiveStockMode == "integer")
                        Check(blue is >= 10 and <= 30 && amber is >= 10 and <= 30, "integer bounds");
                    else
                        Check(left.Record.BluePercentage is >= 25 and <= 75 && left.Record.AmberPercentage is >= 25 and <= 75, "percentage bounds");
                }
            }
        }
        Console.WriteLine("League rule checks passed.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}