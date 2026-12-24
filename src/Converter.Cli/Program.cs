using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Converter.Core;
using Converter.Windows;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var json = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        void Emit(object x) => Console.WriteLine(JsonSerializer.Serialize(x, json));
        if (args.Length == 1 && args[0] == "capabilities")
        {
            Emit(new
            {
                contractVersion = 1,
                directions = new[] { "PbixToPbip", "PbipToPbix" },
                platform = "Windows",
                desktopRequired = true,
                validation = "preview; structural PBIP validation; limited live Desktop validation"
            });
            return 0;
        }
        if (args.Length != 3 || args[0] != "convert" || args[2] != "--accept")
        {
            Console.Error.WriteLine("Usage: pbix-converter capabilities | convert request.json --accept");
            Console.Error.WriteLine("Close Desktop first. Do not interact while running.");
            Console.Error.WriteLine("Staging is local under %LOCALAPPDATA%\\PowerBIProjectConverter\\staging; outputs and staging may contain sensitive report or cached data.");
            return 3;
        }
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        try
        {
            var request = JsonSerializer.Deserialize<Request>(File.ReadAllText(args[1]), json) ?? throw new ArgumentException("Invalid request");
            if (!Enum.IsDefined(request.Direction)) throw new ArgumentException("Invalid direction");
            using var native = new NativeDesktop();
            var result = new Engine(native).Run(request, x => Emit(new { type = "progress", data = x }), cancellation.Token);
            Emit(new { type = "summary", result.ExitCode, counts = result.Entries.GroupBy(x => x.Status).ToDictionary(g => g.Key.ToString(), g => g.Count()) });
            foreach (var entry in result.Entries.Where(x => !string.IsNullOrWhiteSpace(x.StagingPath)))
                Console.Error.WriteLine($"Retained staging for manual review ({entry.Code}): {entry.StagingPath}");
            return result.ExitCode;
        }
        catch (OperationCanceledException) { Emit(new { type = "error", code = "CANCELLED" }); return 4; }
        catch (Exception e) { Emit(new { type = "error", code = Engine.ErrorCode(e) }); return 3; }
    }
}
