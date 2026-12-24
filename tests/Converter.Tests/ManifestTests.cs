using System.IO;
using System.Text.Json;
using Converter.Core;

namespace Converter.Tests;

internal static class ManifestTests
{
    public static void Run(TestContext t)
    {
        var root = t.Root;
        var stagingRoot = t.StagingRoot;
        var mRoot = Directory.CreateDirectory(Path.Combine(root, "manifest")).FullName;
        var mSrcDir = Directory.CreateDirectory(Path.Combine(mRoot, "src")).FullName;
        t.W(Path.Combine(mSrcDir, "Manifest.pbix"), "synthetic manifest source");
        var mReq = new Request(mSrcDir, Path.Combine(mRoot, "dest1"), Direction.PbixToPbip);

        // Two-phase journaling: Pending with planned output/hash before publish, Completed after.
        var snapshots = new List<List<Entry>>();
        var mFake = new Fake();
        var mEngine = new Engine(mFake, (p, e) =>
        {
            snapshots.Add(e.ToList());
            t.SaveManifest(p, e);
        });
        var mr1 = mEngine.Run(mReq, _ => { }, default);
        t.Assert(mr1.ExitCode == 0 && mr1.Entries[0].Status == Status.Completed, "baseline manifest run completes");
        t.Assert(snapshots.Count == 2 && snapshots[0].Count == 1 &&
                 snapshots[0][0].Status == Status.Pending && snapshots[0][0].Code == "PUBLISH_PENDING" &&
                 snapshots[0][0].Output != null && snapshots[0][0].OutputHash != null,
            "publication is journaled as Pending with planned output and hash before publishing");
        t.Assert(snapshots[1].Count == 1 && snapshots[1][0].Status == Status.Completed &&
                 snapshots[1][0].Code == "OK" && snapshots[1][0].Output == snapshots[0][0].Output,
            "Completed entry is committed after publish and validation");

        // Final manifest commit failure after publish: not success; recovery adopts the output.
        var flakyCalls = 0;
        var flakyFake = new Fake();
        var flakyEngine = new Engine(flakyFake, (p, e) =>
        {
            flakyCalls++;
            if (flakyCalls == 2) throw new IOException("simulated manifest commit failure");
            t.SaveManifest(p, e);
        });
        var dest2 = Path.Combine(mRoot, "dest2");
        var beforeFlaky = t.ListWorkDirs();
        var fr = flakyEngine.Run(mReq with { Destination = dest2 }, _ => { }, default);
        var published = Path.Combine(dest2, "Manifest", "Manifest.pbip");
        var manifestFile2 = Path.Combine(dest2, ".pbi-converter", "history.json");
        t.Assert(fr.ExitCode == 3 && fr.Entries[0].Status == Status.Failed && fr.Entries[0].Code == "MANIFEST_WRITE_FAILED",
            "post-publish manifest failure is reported failed, never success");
        t.Assert(File.Exists(published) && t.NoNewStaging(beforeFlaky),
            "valid published output is preserved and cleaned staging stays deleted after manifest failure");
        var disk2 = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(manifestFile2), Engine.Json)!;
        t.Assert(disk2.Count == 1 && disk2[0].Status == Status.Pending && disk2[0].Code == "PUBLISH_PENDING" &&
                 disk2[0].Output == published && disk2[0].OutputHash != null,
            "disk manifest keeps Pending journal after final commit failure");
        t.Assert(ProjectFiles.ValidateOutput(published) == disk2[0].OutputHash,
            "pending journal hash matches preserved valid output");

        var retryFake = new Fake();
        var retryEngine = new Engine(retryFake, t.SaveManifest);
        var rr = retryEngine.Run(mReq with { Destination = dest2 }, _ => { }, default);
        t.Assert(rr.ExitCode == 0 && rr.Entries[0].Status == Status.Completed &&
                 rr.Entries[0].Code == "RECOVERED_FROM_PENDING" && rr.Entries[0].Output == published,
            "retry adopts validated pending output after final commit failure");
        t.Assert(retryFake.OutputPaths.Count == 0, "recovery does not invoke Desktop or duplicate output");
        t.Assert(Directory.GetDirectories(dest2, "Manifest*").Length == 1, "recovery leaves exactly one output folder");
        var skipAfter = retryEngine.Run(mReq with { Destination = dest2 }, _ => { }, default);
        t.Assert(skipAfter.ExitCode == 0 && skipAfter.Entries[0].Status == Status.Skipped && skipAfter.Entries[0].Code == "UNCHANGED",
            "recovered output skips as unchanged on later runs");

        // Pending output tampered before retry: it is not adopted and conversion reruns safely.
        var tamperCalls = 0;
        var tamperFake = new Fake();
        var tamperEngine = new Engine(tamperFake, (p, e) =>
        {
            tamperCalls++;
            if (tamperCalls == 2) throw new IOException("simulated commit failure");
            t.SaveManifest(p, e);
        });
        var dest6 = Path.Combine(mRoot, "dest6");
        var tr = tamperEngine.Run(mReq with { Destination = dest6 }, _ => { }, default);
        var tampered = Path.Combine(dest6, "Manifest", "Manifest.pbip");
        t.Assert(tr.ExitCode == 3 && File.Exists(tampered), "pending-output tamper baseline leaves valid output on disk");
        File.AppendAllText(Path.Combine(dest6, "Manifest", "Manifest.Report", "report.json"), " ");
        var tamperRetryFake = new Fake();
        var tamperRetry = new Engine(tamperRetryFake, t.SaveManifest).Run(mReq with { Destination = dest6 }, _ => { }, default);
        t.Assert(tamperRetry.ExitCode == 0 && tamperRetry.Entries[0].Status == Status.Completed &&
                 tamperRetry.Entries[0].Code == "OK" && tamperRetry.Entries[0].Output != tampered,
            "tampered pending output is not adopted; conversion reruns safely");
        t.Assert(tamperRetryFake.OutputPaths.Count == 1 && File.Exists(tamperRetry.Entries[0].Output),
            "rerun after tampered pending output creates a new unique valid output");

        // Pre-publish manifest failure: nothing published, staging retained, retry succeeds.
        var preFake = new Fake();
        var preEngine = new Engine(preFake, (p, e) => throw new IOException("simulated disk full before publish"));
        var dest3 = Path.Combine(mRoot, "dest3");
        var beforePre = t.ListWorkDirs();
        var pr = preEngine.Run(mReq with { Destination = dest3 }, _ => { }, default);
        var retained = pr.Entries[0].StagingPath;
        t.Assert(pr.ExitCode == 3 && pr.Entries[0].Status == Status.Failed &&
                 pr.Entries[0].Code == "MANIFEST_WRITE_FAILED_STAGING_RETAINED",
            "pre-publish manifest failure fails closed and retains staging");
        t.Assert(!string.IsNullOrEmpty(retained) && Directory.Exists(retained) &&
                 ProjectFiles.IsOwnedStagingPath(retained, stagingRoot, out _),
            "retained staging path is app-owned and exists");
        t.Assert(!Directory.Exists(Path.Combine(dest3, "Manifest")), "no output is published when journaling fails");
        t.Assert(!File.Exists(Path.Combine(dest3, ".pbi-converter", "history.json")),
            "no partial manifest is written on failed journal persistence");
        t.Assert(preFake.OutputPaths.Count == 1 && File.Exists(Path.Combine(retained!, "output", "Manifest.pbip")),
            "retained staging keeps the converted output for inspection");

        var retryPreFake = new Fake();
        var prr = new Engine(retryPreFake, t.SaveManifest).Run(mReq with { Destination = dest3 }, _ => { }, default);
        t.Assert(prr.ExitCode == 0 && prr.Entries[0].Status == Status.Completed &&
                 File.Exists(Path.Combine(dest3, "Manifest", "Manifest.pbip")),
            "retry after pre-publish manifest failure succeeds");
        t.Assert(retryPreFake.OutputPaths.Count == 1, "retry after pre-publish failure reruns conversion because nothing was published");
        t.Assert(Directory.Exists(retained), "failed pre-publish staging remains preserved for manual review/cleanup");
        t.Assert(ProjectFiles.TryDeleteOwnedStaging(retained, stagingRoot) && !Directory.Exists(retained),
            "retained failed staging can be removed with the owned cleanup helper");
        t.Assert(t.NoNewStaging(beforePre), "successful retry cleans its own staging without touching retained staging");

        // Skip manifest persistence failure: prior manifest intact, not reported skipped.
        var skipSrc = Directory.CreateDirectory(Path.Combine(mRoot, "skip-src")).FullName;
        t.W(Path.Combine(skipSrc, "Skip.pbix"), "skip source");
        var skipReq = new Request(skipSrc, Path.Combine(mRoot, "dest4"), Direction.PbixToPbip);
        var one = new Engine(new Fake(), t.SaveManifest).Run(skipReq, _ => { }, default);
        t.Assert(one.ExitCode == 0 && one.Entries[0].Status == Status.Completed, "skip-manifest baseline succeeds");
        var manifest4 = Path.Combine(mRoot, "dest4", ".pbi-converter", "history.json");
        var beforeText = File.ReadAllText(manifest4);
        var failSkip = new Engine(new Fake(), (p, e) => throw new IOException("read only manifest")).Run(skipReq, _ => { }, default);
        t.Assert(failSkip.ExitCode == 3 && failSkip.Entries[0].Status == Status.Failed &&
                 failSkip.Entries[0].Code == "MANIFEST_WRITE_FAILED",
            "failed skip manifest persistence is not reported as skipped");
        t.Assert(File.ReadAllText(manifest4) == beforeText, "failed skip manifest persistence leaves prior manifest intact");
        var after = new Engine(new Fake(), t.SaveManifest).Run(skipReq, _ => { }, default);
        t.Assert(after.ExitCode == 0 && after.Entries[0].Status == Status.Skipped && after.Entries[0].Code == "UNCHANGED",
            "unchanged skip works after manifest write failure");

        // Malformed manifests.
        var badDir = Directory.CreateDirectory(Path.Combine(mRoot, "dest5", ".pbi-converter")).FullName;
        File.WriteAllText(Path.Combine(badDir, "history.json"), "{ broken");
        var code = t.ErrorOf(() => new Engine(new Fake()).Run(mReq with { Destination = Path.Combine(mRoot, "dest5") }, _ => { }, default));
        t.Assert(code == "INVALID_MANIFEST", "malformed manifest fails closed with INVALID_MANIFEST");
        t.Assert(!Directory.Exists(Path.Combine(mRoot, "dest5", "Manifest")), "malformed manifest creates no output");
        var nullDir = Directory.CreateDirectory(Path.Combine(mRoot, "dest7", ".pbi-converter")).FullName;
        File.WriteAllText(Path.Combine(nullDir, "history.json"), "null");
        var nullCode = t.ErrorOf(() => new Engine(new Fake()).Run(mReq with { Destination = Path.Combine(mRoot, "dest7") }, _ => { }, default));
        t.Assert(nullCode == "INVALID_MANIFEST", "JSON null manifest fails closed with INVALID_MANIFEST");
    }
}
