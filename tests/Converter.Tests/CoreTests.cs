using System.IO;
using Converter.Core;

namespace Converter.Tests;

internal static class CoreTests
{
    public static void Run(TestContext t)
    {
        var root = t.Root;
        var stagingRoot = t.StagingRoot;

        // Discovery basics.
        var source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
        var dest = Path.Combine(root, "destination");
        var file = t.W(Path.Combine(source, "Demo.pbix"), "synthetic bytes, not a real PBIX");
        t.W(Path.Combine(source, "nested", "Another.pbix"), "synthetic");
        var req = new Request(source, dest, Direction.PbixToPbip);
        t.Assert(ProjectFiles.Discover(req).Count == 1, "nonrecursive discovery");
        t.Assert(ProjectFiles.Discover(req with { Recursive = true }).Count == 2, "recursive discovery");
        t.Reject(() => ProjectFiles.Discover(req with { Destination = Path.Combine(source, "output") }),
            "reject nested destination", "DESTINATION_MUST_BE_OUTSIDE_SOURCE_FOLDER");
        t.Reject(() => ProjectFiles.Discover(req with { Direction = (Direction)99 }),
            "reject invalid direction", "INVALID_DIRECTION");
        t.Reject(() => ProjectFiles.Discover(new Request(Path.Combine(root, "missing"), dest, Direction.PbixToPbip)),
            "reject missing source", "SOURCE_NOT_FOUND");
        var wrongExt = t.W(Path.Combine(root, "wrong.txt"), "not a pbix");
        t.Reject(() => ProjectFiles.Discover(new Request(wrongExt, dest, Direction.PbixToPbip)),
            "reject wrong single-file extension", "WRONG_SOURCE_EXTENSION");

        // Forward batch: staging isolation, validation, publish, cleanup, skip and overwrite protection.
        var original = ProjectFiles.Fingerprint(file);
        var fake = new Fake();
        string? capturedStaged = null;
        fake.OnConvert = (staged, _) =>
        {
            capturedStaged = staged;
            t.Assert(File.Exists(staged), "Desktop opens a staged copy that exists");
            t.Assert(ProjectFiles.Within(staged, stagingRoot), "Desktop receives a copy under private local staging");
            t.Assert(!string.Equals(Path.GetFullPath(staged), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase),
                "Desktop never receives the original source path");
            File.WriteAllText(staged, "desktop working copy edits stay in staging");
        };
        var engine = new Engine(fake);
        var stagingBefore = t.ListWorkDirs();
        var result = engine.Run(req, _ => { }, default);
        var output = result.Entries[0].Output!;
        t.Assert(result.ExitCode == 0 && result.Entries[0].Status == Status.Completed && result.Entries[0].Code == "OK",
            "forward mocked batch completes");
        t.Assert(ProjectFiles.Fingerprint(file) == original && File.ReadAllText(file) == "synthetic bytes, not a real PBIX",
            "source unchanged after staging and working-copy edits");
        t.Assert(!string.IsNullOrEmpty(capturedStaged), "fake Desktop was invoked");
        var work = Path.GetDirectoryName(Path.GetDirectoryName(capturedStaged!)!)!;
        t.Assert(ProjectFiles.IsOwnedStagingPath(work, stagingRoot, out _), "work folder is app-owned under private staging root");
        t.Assert(!work.StartsWith(Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase), "staging is outside the destination");
        t.Assert(!Directory.Exists(work) && result.Entries[0].StagingPath == null && t.NoNewStaging(stagingBefore),
            "successful conversion deletes its owned staging");
        t.Assert(File.Exists(output) && ProjectFiles.ValidateOutput(output) == result.Entries[0].OutputHash,
            "published output exists with recorded valid hash");

        var skip = engine.Run(req, _ => { }, default);
        t.Assert(skip.ExitCode == 0 && skip.Entries[0].Status == Status.Skipped && skip.Entries[0].Code == "UNCHANGED" && skip.Entries[0].Output == output,
            "repeat run skips unchanged validated output");
        t.Assert(fake.OutputPaths.Count == 1, "skip does not invoke Desktop again");

        var reportJson = Path.Combine(Path.GetDirectoryName(output)!, "Demo.Report", "report.json");
        File.WriteAllText(reportJson, "{\"changed\":true}");
        var changed = engine.Run(req, _ => { }, default);
        t.Assert(changed.ExitCode == 0 && changed.Entries[0].Status == Status.Completed && changed.Entries[0].Output != output,
            "changed prior output is not skipped and never overwritten");
        t.Assert(File.ReadAllText(reportJson) == "{\"changed\":true}" && File.Exists(changed.Entries[0].Output),
            "prior output remains intact and new output is separate");
        var secondOutput = changed.Entries[0].Output!;

        var again = engine.Run(req with { SkipValid = false }, _ => { }, default);
        t.Assert(again.ExitCode == 0 && again.Entries[0].Status == Status.Completed, "SkipValid false converts again");
        var thirdOutput = again.Entries[0].Output!;
        t.Assert(new[] { output, secondOutput, thirdOutput }.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3 &&
                 File.Exists(output) && File.Exists(secondOutput) && File.Exists(thirdOutput),
            "each conversion gets a unique output folder and preserves earlier outputs");
        t.Assert(fake.OutputPaths.Count == 3, "three conversions invoked Desktop exactly three times");

        // Reverse with an enhanced PBIR + TMDL source project.
        var reverseInput = t.MakePbip(Path.Combine(root, "pbip-input"), "Reverse Report", enhanced: true, tmdl: true);
        var reverseFake = new Fake();
        var reverseDest = Path.Combine(root, "reverse");
        string? revStaged = null;
        var revStagedHash = "";
        reverseFake.OnConvert = (staged, _) =>
        {
            revStaged = staged;
            revStagedHash = ProjectFiles.Fingerprint(staged);
        };
        var reverse = new Engine(reverseFake).Run(new Request(reverseInput, reverseDest, Direction.PbipToPbix), _ => { }, default);
        t.Assert(reverse.ExitCode == 0 && reverse.Entries[0].Status == Status.Completed &&
                 File.Exists(reverse.Entries[0].Output) && reverse.Entries[0].Output!.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase),
            "reverse mocked batch converts enhanced PBIP/TMDL to PBIX");
        t.Assert(revStaged != null && revStaged.EndsWith("Reverse Report.pbip", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(revStaged, reverseInput, StringComparison.OrdinalIgnoreCase) &&
                 revStagedHash == ProjectFiles.Fingerprint(reverseInput),
            "reverse staging preserves relative PBIP project layout and content");
        t.Assert(!Directory.Exists(Path.GetDirectoryName(revStaged)) &&
                 ProjectFiles.Fingerprint(reverseInput) == reverse.Entries[0].InputHash, "reverse source unchanged and staging cleaned");

        // Enhanced PBIR/TMDL output pipeline.
        var enhSrc = Directory.CreateDirectory(Path.Combine(root, "enhanced-src")).FullName;
        t.W(Path.Combine(enhSrc, "Enhanced.pbix"), "synthetic enhanced source");
        var enhDest = Path.Combine(root, "enhanced-dest");
        var enhancedFake = new Fake { Enhanced = true, UseTmdl = true };
        var enhancedRes = new Engine(enhancedFake).Run(new Request(enhSrc, enhDest, Direction.PbixToPbip), _ => { }, default);
        var enhOutFile = enhancedRes.Entries[0].Output!;
        var enhOutDir = Path.GetDirectoryName(enhOutFile)!;
        t.Assert(enhancedRes.ExitCode == 0 && enhancedRes.Entries[0].Status == Status.Completed, "enhanced PBIR/TMDL mocked output completes");
        t.Assert(File.Exists(Path.Combine(enhOutDir, "Enhanced.Report", "definition", "report.json")) &&
                 File.Exists(Path.Combine(enhOutDir, "Enhanced.Report", "definition", "version.json")) &&
                 File.Exists(Path.Combine(enhOutDir, "Enhanced.Report", "definition", "pages", "pages.json")) &&
                 File.Exists(Path.Combine(enhOutDir, "Enhanced.Report", "definition", "pages", "p1", "page.json")) &&
                 File.Exists(Path.Combine(enhOutDir, "Enhanced.SemanticModel", "definition", "database.tmdl")) &&
                 File.Exists(Path.Combine(enhOutDir, "Enhanced.SemanticModel", "definition", "model.tmdl")),
            "enhanced PBIR and TMDL output validated and published");

        // Invalid outputs never report success or publish.
        var badSrc = Directory.CreateDirectory(Path.Combine(root, "bad-output-src")).FullName;
        t.W(Path.Combine(badSrc, "Bad.pbix"), "synthetic bad output source");
        var badDest = Path.Combine(root, "bad-output-dest");
        var badRes = new Engine(new Fake { OmitReportJson = true }).Run(new Request(badSrc, badDest, Direction.PbixToPbip), _ => { }, default);
        t.Assert(badRes.ExitCode == 3 && badRes.Entries[0].Status == Status.Failed &&
                 badRes.Entries[0].Code.StartsWith("REPORT_DEFINITION_MISSING", StringComparison.Ordinal),
            "structurally invalid output is failed and not reported successful");
        t.Assert(!Directory.Exists(Path.Combine(badDest, "Bad")) && Directory.Exists(badRes.Entries[0].StagingPath),
            "invalid output is not published and staging is retained");
        t.Assert(ProjectFiles.TryDeleteOwnedStaging(badRes.Entries[0].StagingPath, stagingRoot),
            "retained staging from invalid output can be cleaned");

        var pbipSrc = t.MakePbip(Path.Combine(root, "pbip-to-pbix-src"), "SourceProject", enhanced: false, tmdl: false);
        var revDest = Path.Combine(root, "empty-pbix-dest");
        var emptyRes = new Engine(new Fake { EmptyPbix = true }).Run(new Request(pbipSrc, revDest, Direction.PbipToPbix), _ => { }, default);
        t.Assert(emptyRes.ExitCode == 3 && emptyRes.Entries[0].Status == Status.Failed &&
                 emptyRes.Entries[0].Code.StartsWith("EMPTY_OR_MISSING_SOURCE", StringComparison.Ordinal),
            "empty PBIX output fails validation");
        t.Assert(!Directory.Exists(Path.Combine(revDest, "SourceProject")) && emptyRes.Entries[0].StagingPath != null,
            "empty PBIX output is not published and staging is retained");
        t.Assert(ProjectFiles.TryDeleteOwnedStaging(emptyRes.Entries[0].StagingPath, stagingRoot),
            "retained empty-output staging can be cleaned");

        // Blocked adapter stops the queue and preserves staging.
        var failSrc = Directory.CreateDirectory(Path.Combine(root, "fail-src")).FullName;
        var failFile = t.W(Path.Combine(failSrc, "FailA.pbix"), "fail a");
        t.W(Path.Combine(failSrc, "FailB.pbix"), "fail b");
        var failFingerprint = ProjectFiles.Fingerprint(failFile);
        var failRes = new Engine(new Fake { FailBlocks = true }).Run(new Request(failSrc, Path.Combine(root, "fail-dest"), Direction.PbixToPbip), _ => { }, default);
        t.Assert(failRes.ExitCode == 3 && failRes.Entries.Count == 2, "blocked adapter stops queue with failure exit code");
        t.Assert(failRes.Entries[0].Status == Status.Blocked && failRes.Entries[0].Code == "TEST_BLOCKED_STAGING_RETAINED",
            "blocked item reports diagnostic and retained staging suffix");
        t.Assert(failRes.Entries[1].Status == Status.Pending && failRes.Entries[1].Code == "BATCH_STOPPED",
            "remaining items are recorded as pending batch stopped");
        var retained = failRes.Entries[0].StagingPath!;
        t.Assert(Directory.Exists(retained) && ProjectFiles.IsOwnedStagingPath(retained, stagingRoot, out _),
            "blocked item staging is retained in app-owned private staging");
        t.Assert(ProjectFiles.Fingerprint(failFile) == failFingerprint, "source unchanged after blocked batch");
        t.Assert(ProjectFiles.TryDeleteOwnedStaging(retained, stagingRoot) && !Directory.Exists(retained),
            "retained blocked staging can be deleted after review");

        // Source changing mid-conversion fails closed.
        var changeSrc = Directory.CreateDirectory(Path.Combine(root, "change-src")).FullName;
        var changeFile = t.W(Path.Combine(changeSrc, "Change.pbix"), "before");
        var changeFake = new Fake();
        changeFake.OnConvert = (_, _) => File.WriteAllText(changeFile, "changed during conversion");
        var changeRes = new Engine(changeFake).Run(new Request(changeSrc, Path.Combine(root, "change-dest"), Direction.PbixToPbip), _ => { }, default);
        t.Assert(changeRes.ExitCode == 3 && changeRes.Entries[0].Status == Status.Failed && changeRes.Entries[0].Code == "SOURCE_CHANGED_STAGING_RETAINED",
            "source changed mid-conversion fails closed");
        t.Assert(File.ReadAllText(changeFile) == "changed during conversion" && !Directory.Exists(Path.Combine(root, "change-dest", "Change")),
            "changed source output is not published");
        t.Assert(changeRes.Entries[0].StagingPath != null && ProjectFiles.TryDeleteOwnedStaging(changeRes.Entries[0].StagingPath, stagingRoot),
            "changed-source staging is retained then cleanable");

        // Pre-cancelled batch has no destination side effects.
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            var cancelDest = Path.Combine(root, "cancel-dest");
            var cancelRes = new Engine(new Fake()).Run(new Request(failSrc, cancelDest, Direction.PbixToPbip), _ => { }, cts.Token);
            t.Assert(cancelRes.ExitCode == 4 && cancelRes.Cancelled && cancelRes.Entries.Count == 2 &&
                     cancelRes.Entries.All(e => e.Status == Status.Cancelled),
                "pre-cancelled batch returns cancelled result exit 4");
            t.Assert(!Directory.Exists(cancelDest), "pre-cancelled batch creates no destination");
        }

        // Timeout bounds.
        t.Reject(() => new Engine(new Fake()).Run(new Request(failSrc, Path.Combine(root, "t0"), Direction.PbixToPbip, TimeoutMinutes: 0), _ => { }, default),
            "timeout below 1 minute rejected", "ArgumentOutOfRangeException");
        t.Reject(() => new Engine(new Fake()).Run(new Request(failSrc, Path.Combine(root, "t121"), Direction.PbixToPbip, TimeoutMinutes: 121), _ => { }, default),
            "timeout above 120 minutes rejected", "ArgumentOutOfRangeException");

        // Cancellation inside chunked copy/hash and integrity of chunked copy.
        var big = Path.Combine(root, "big-copy.bin");
        var bytes = new byte[2_500_000];
        new Random(42).NextBytes(bytes);
        File.WriteAllBytes(big, bytes);
        var integrityDest = Path.Combine(root, "big-copy-out.bin");
        var chunks = 0;
        ProjectFiles.CopyFileForTest(big, integrityDest, default, () => chunks++);
        t.Assert(chunks >= 3 && File.ReadAllBytes(integrityDest).AsSpan().SequenceEqual(bytes), "chunked copy preserves large file bytes");
        using (var cts = new CancellationTokenSource())
        {
            var partial = Path.Combine(root, "big-copy-cancel.bin");
            t.Cancelled(() => ProjectFiles.CopyFileForTest(big, partial, cts.Token, () => cts.Cancel()),
                "cancellation during chunked copy aborts with OperationCanceledException");
            t.Assert(!File.Exists(partial), "cancelled copy deletes its partial destination");
        }
        var bigPbix = Path.Combine(root, "big-hash-source.pbix");
        File.WriteAllBytes(bigPbix, bytes);
        using (var cts = new CancellationTokenSource())
        {
            t.Cancelled(() => ProjectFiles.FingerprintForTest(bigPbix, cts.Token, () => cts.Cancel()),
                "cancellation during chunked hashing aborts with OperationCanceledException");
        }
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            var stageOut = Path.Combine(root, "stage-cancel-out");
            t.Cancelled(() => ProjectFiles.Stage(bigPbix, stageOut, cts.Token), "staging refuses a pre-cancelled token");
            t.Assert(!File.Exists(Path.Combine(stageOut, "big-hash-source.pbix")), "cancelled staging leaves no copied source");
        }
    }
}
