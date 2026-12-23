using System.Text.Json.Nodes;
using GameOasis.Shared.EngineSelector;
using GameOasis.Shared.LocalApplications;

namespace OasisReversi;

internal static class Registration
{
    private const string EngineId = "io.github.muzudho.kifuwarabe-reversi-ebonite";

    public static async Task RegisterPackage(CancellationToken cancellation)
    {
        var spec = EngineSpec.Default();
        var launch = new EngineLaunchConfiguration(spec.Executable, Path.GetDirectoryName(spec.Executable), spec.Arguments);
        var check = await EngineClient.Check(launch, TimeSpan.FromSeconds(10), cancellation);
        if (!check.Confirmed) throw new InvalidOperationException(check.Message);
        string fingerprint = launch.GetFingerprint() ?? throw new InvalidOperationException("エンジンを特定できません");
        string root = Program.LobbyRoot;
        Update(Path.Combine(root, "GtpEngines", "gtp-engine-list.json"), "engines", rows =>
        {
            var existing = Find(rows, EngineId);
            if (existing is not null && existing["executablePath"]?.GetValue<string>() != spec.Executable)
                throw new InvalidOperationException("既存登録の配布先を保護しました。");
            var engine = existing ?? new JsonObject { ["id"] = EngineId };
            engine["displayName"] = "Kifuwarabe Reversi Ebonite";
            engine["executablePath"] = spec.Executable;
            engine["workingDirectory"] = launch.Directory;
            engine["arguments"] = spec.Arguments;
            var protocols = engine["verifiedEngineProtocols"] as JsonObject ?? new JsonObject();
            protocols[EngineClient.Protocol] = fingerprint;
            if (engine["verifiedEngineProtocols"] is null) engine["verifiedEngineProtocols"] = protocols;
            if (existing is null) rows.Add(engine);
        });
        Update(Path.Combine(root, "Players", "player-list.json"), "players", rows =>
        {
            AddEntry(rows, "ebonite-baseline", "Ebonite 基準", false);
            AddEntry(rows, "ebonite-corner", "Ebonite 角優先", true);
        });
        new LocalApplicationCatalog(Path.Combine(root, "local-applications.local.json")).Register(Path.Combine(AppContext.BaseDirectory, "local-app.json"));
    }

    private static JsonObject? Find(JsonArray rows, string id) =>
        rows.OfType<JsonObject>().SingleOrDefault(row => row["id"]?.GetValue<string>() == id);

    private static void AddEntry(JsonArray rows, string id, string displayName, bool preferCorners)
    {
        string entryId = "io.github.muzudho." + id;
        if (Find(rows, entryId) is not null) return;
        rows.Add(new JsonObject
        {
            ["id"] = entryId, ["displayName"] = displayName, ["identifier"] = displayName,
            ["kind"] = "computer", ["engineProfileId"] = EngineId,
            ["engineOptionOverrides"] = new JsonObject { ["PreferCorners"] = preferCorners ? "true" : "false", ["Seed"] = "-1" },
            ["targetProfileIds"] = new JsonArray()
        });
    }

    private static void Update(string path, string property, Action<JsonArray> update)
    {
        string? original = File.Exists(path) ? File.ReadAllText(path) : null;
        var document = original is null ? new JsonObject { [property] = new JsonArray() } :
            JsonNode.Parse(original) as JsonObject ?? throw new FormatException("登録ファイル形式が不正です。");
        var entries = document[property] as JsonArray ?? throw new FormatException("登録一覧がありません。");
        update(entries);
        string changed = document.ToJsonString(LocalApplicationRequest.Json);
        if (changed == original) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (original is not null)
        {
            string backup = path + ".before-ebonite-" + Guid.NewGuid().ToString("N") + ".bak";
            File.WriteAllText(backup, original);
        }
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, changed);
            if ((File.Exists(path) ? File.ReadAllText(path) : null) != original)
                throw new IOException("他の操作によって登録一覧が変更されました。");
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }
}
