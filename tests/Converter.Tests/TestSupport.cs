using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Converter.Core;
using Converter.Windows;

namespace Converter.Tests;

internal sealed class TestContext
{
    public string Root { get; }
    public string StagingRoot { get; }
    public int Count { get; private set; }
    public List<string> CreatedJunctions { get; } = new();
    readonly HashSet<string> initialStaging;

    public TestContext()
    {
        Root = Path.Combine(Path.GetTempPath(), "converter-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        StagingRoot = ProjectFiles.StagingRoot();
        initialStaging = ListWorkDirs();
    }

    public HashSet<string> ListWorkDirs()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(StagingRoot)) return set;
        foreach (var d in Directory.GetDirectories(StagingRoot))
        {
            var name = Path.GetFileName(d);
            if (name.StartsWith("work-", StringComparison.Ordinal)) set.Add(name);
        }
        return set;
    }

    public bool NoNewStaging(HashSet<string> before) => ListWorkDirs().All(n => before.Contains(n));

    public void Assert(bool ok, string name)
    {
        if (!ok) throw new Exception("Assertion failed: " + name);
        Console.WriteLine("PASS " + name);
        Count++;
    }

    public void Reject(Action action, string name, string? expectedCode = null)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            var code = Engine.ErrorCode(e);
            if (expectedCode != null && code != expectedCode)
                throw new Exception($"{name}: expected {expectedCode}, got {code} ({e.GetType().Name}: {e.Message})");
            Assert(true, name + (expectedCode != null ? $" [{expectedCode}]" : ""));
            return;
        }
        throw new Exception("Expected rejection: " + name);
    }

    public void Cancelled(Action action, string name)
    {
        try
        {
            action();
        }
        catch (OperationCanceledException)
        {
            Assert(true, name);
            return;
        }
        catch (Exception e)
        {
            throw new Exception($"{name}: expected OperationCanceledException, got {e.GetType().Name}: {e.Message}");
        }
        throw new Exception("Expected cancellation: " + name);
    }

    public string ErrorOf(Action action)
    {
        try { action(); }
        catch (Exception e) { return Engine.ErrorCode(e); }
        return "(no error)";
    }

    public string W(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    public string MakePbip(string parent, string name, bool enhanced, bool tmdl, Action<string>? mutate = null)
    {
        var project = Path.Combine(parent, name);
        var report = Path.Combine(project, name + ".Report");
        var model = Path.Combine(project, name + ".SemanticModel");
        var pbip = Path.Combine(project, name + ".pbip");
        W(pbip, "{\"artifacts\":[{\"report\":{\"path\":\"" + name + ".Report\"}}]}");
        W(Path.Combine(report, "definition.pbir"),
            "{\"datasetReference\":{\"byPath\":{\"path\":\"../" + name + ".SemanticModel\"}}}");
        if (enhanced)
        {
            W(Path.Combine(report, "definition", "report.json"), "{}");
            W(Path.Combine(report, "definition", "version.json"), "{\"version\":\"2.0.0\"}");
            W(Path.Combine(report, "definition", "pages", "pages.json"),
                "{\"pageOrder\":[\"p1\"],\"activePageName\":\"p1\"}");
            W(Path.Combine(report, "definition", "pages", "p1", "page.json"), "{}");
        }
        else
        {
            W(Path.Combine(report, "report.json"), "{}");
        }
        W(Path.Combine(model, "definition.pbism"), "{}");
        if (tmdl)
        {
            W(Path.Combine(model, "definition", "database.tmdl"), "database\n\tcompatibilityLevel: 1606\n");
            W(Path.Combine(model, "definition", "model.tmdl"), "model Model\n\tculture: en-US\n");
        }
        else
        {
            W(Path.Combine(model, "model.bim"), "{\"model\":{}}");
        }
        mutate?.Invoke(project);
        return pbip;
    }

    public void SaveManifest(string path, List<Entry> entries)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(entries, Engine.Json));
        File.Move(temp, path, true);
    }

    public DialogControlInfo Ctl(string type, string name, string id = "", bool enabled = true, bool password = false) =>
        new(type, name, id, enabled, password);

    public LegacyAccessibleChild Node(string? name, int role, int? state) => new(true, name, role, state, null);

    public bool TryCreateJunction(string link, string target)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (p == null) return false;
            p.WaitForExit(10000);
            return p.HasExited && p.ExitCode == 0 && Directory.Exists(link);
        }
        catch
        {
            return false;
        }
    }

    public void Cleanup()
    {
        foreach (var link in CreatedJunctions)
        {
            try { if (Directory.Exists(link)) Directory.Delete(link, false); } catch { }
        }
        foreach (var name in ListWorkDirs())
        {
            if (initialStaging.Contains(name)) continue;
            var full = Path.Combine(StagingRoot, name);
            if (!ProjectFiles.TryDeleteOwnedStaging(full, StagingRoot))
                try { Directory.Delete(full, true); } catch { }
        }
        try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch { }
    }
}

internal sealed class Fake : INativeDesktop
{
    public bool FailBlocks { get; init; }
    public string FailCode { get; init; } = "TEST_BLOCKED";
    public bool Enhanced { get; init; }
    public bool UseTmdl { get; init; }
    public bool OmitReportJson { get; init; }
    public bool EmptyPbix { get; init; }
    public Action<string, string>? OnConvert { get; set; }
    public List<string> StagedInputs { get; } = new();
    public List<string> OutputPaths { get; } = new();
    public string Version => "fake-0.9";

    public void Preflight() { }

    public void Convert(string input, string output, TimeSpan timeout, CancellationToken token, Action<string> stage)
    {
        StagedInputs.Add(input);
        OutputPaths.Add(output);
        OnConvert?.Invoke(input, output);
        stage("Saving native project");
        if (FailBlocks) throw new BlockedException(FailCode);
        token.ThrowIfCancellationRequested();
        if (output.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase))
        {
            if (EmptyPbix) File.WriteAllBytes(output, []);
            else File.WriteAllText(output, "fake native pbix output");
            return;
        }
        var folder = Path.GetDirectoryName(output)!;
        var name = Path.GetFileNameWithoutExtension(output);
        var report = Path.Combine(folder, name + ".Report");
        var model = Path.Combine(folder, name + ".SemanticModel");
        Directory.CreateDirectory(report);
        Directory.CreateDirectory(model);
        File.WriteAllText(output, "{\"artifacts\":[{\"report\":{\"path\":\"" + name + ".Report\"}}]}");
        File.WriteAllText(Path.Combine(report, "definition.pbir"),
            "{\"datasetReference\":{\"byPath\":{\"path\":\"../" + name + ".SemanticModel\"}}}");
        if (Enhanced)
        {
            Directory.CreateDirectory(Path.Combine(report, "definition", "pages", "p1"));
            File.WriteAllText(Path.Combine(report, "definition", "report.json"), "{}");
            File.WriteAllText(Path.Combine(report, "definition", "version.json"), "{\"version\":\"2.0.0\"}");
            File.WriteAllText(Path.Combine(report, "definition", "pages", "pages.json"),
                "{\"pageOrder\":[\"p1\"],\"activePageName\":\"p1\"}");
            File.WriteAllText(Path.Combine(report, "definition", "pages", "p1", "page.json"), "{}");
        }
        else if (!OmitReportJson)
        {
            File.WriteAllText(Path.Combine(report, "report.json"), "{}");
        }
        File.WriteAllText(Path.Combine(model, "definition.pbism"), "{}");
        if (UseTmdl)
        {
            Directory.CreateDirectory(Path.Combine(model, "definition"));
            File.WriteAllText(Path.Combine(model, "definition", "database.tmdl"),
                "database\n\tcompatibilityLevel: 1606\n");
            File.WriteAllText(Path.Combine(model, "definition", "model.tmdl"),
                "model Model\n\tculture: en-US\n");
        }
        else
        {
            File.WriteAllText(Path.Combine(model, "model.bim"), "{\"model\":{}}");
        }
    }
}

internal sealed class FakeNode : ILegacyAccessibleNode
{
    public int? Count { get; set; }
    public List<LegacyAccessibleChild> Kids { get; } = new();
    public List<int> Invoked { get; } = new();
    public int? ChildCount => Count;
    public LegacyAccessibleChild ReadChild(int childId) =>
        childId >= 1 && childId <= Kids.Count ? Kids[childId - 1] : new LegacyAccessibleChild(false, null, null, null, null);
    public bool Invoke(int childId) { Invoked.Add(childId); return true; }
}
