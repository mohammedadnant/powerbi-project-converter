using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Converter.Core;

public enum Direction { PbixToPbip, PbipToPbix }
public enum Status { Completed, Skipped, Failed, Blocked, Cancelled, Pending }
public sealed record Request(string Source, string Destination, Direction Direction, bool Recursive = false, bool SkipValid = true, int TimeoutMinutes = 15);
public sealed record Entry(
    string Source,
    Direction Direction,
    string InputHash,
    string? Output,
    string? OutputHash,
    Status Status,
    string Code,
    string DesktopVersion,
    DateTimeOffset At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StagingPath = null);
public sealed record Update(int Index, int Total, string File, string Stage, string Code = "");
public sealed record Result(IReadOnlyList<Entry> Entries, bool Cancelled)
{
    public int ExitCode => Cancelled ? 4 : Entries.Count == 0 ? 3 :
        Entries.All(x => x.Status is Status.Completed or Status.Skipped) ? 0 :
        Entries.Any(x => x.Status is Status.Completed or Status.Skipped) ? 2 : 3;
}
public interface INativeDesktop
{
    string Version { get; }
    void Preflight();
    // Return only after owned Desktop has closed and native save completed. Throw on uncertainty.
    void Convert(string stagedInput, string outputFile, TimeSpan timeout, CancellationToken token, Action<string> stage);
}
public sealed class BlockedException(string code) : Exception(code);

public sealed class Engine
{
    readonly INativeDesktop desktop;
    readonly Action<string, List<Entry>> saveManifest;

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public Engine(INativeDesktop desktop) : this(desktop, SaveManifestFile) { }

    internal Engine(INativeDesktop desktop, Action<string, List<Entry>> saveManifest)
    {
        this.desktop = desktop ?? throw new ArgumentNullException(nameof(desktop));
        this.saveManifest = saveManifest ?? throw new ArgumentNullException(nameof(saveManifest));
    }

    public static string ErrorCode(Exception e) => e is BlockedException ? e.Message :
        e is OperationCanceledException ? "CANCELLED" :
        e is IOException && Regex.IsMatch(e.Message, "^[A-Z0-9_]+$") ? e.Message : e.GetType().Name;

    static void SaveManifestFile(string path, List<Entry> entries)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(entries, Json));
            File.Move(temp, path, true);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }

    static List<Entry> LoadManifest(string path)
    {
        if (!File.Exists(path)) return new List<Entry>();
        try
        {
            return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path), Json)
                ?? throw new IOException("INVALID_MANIFEST");
        }
        catch (IOException e) when (e.Message == "INVALID_MANIFEST") { throw; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("INVALID_MANIFEST", e);
        }
    }

    static FileStream AcquireLock(string path)
    {
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new IOException("DESTINATION_LOCKED", e);
        }
    }

    void Persist(string manifest, List<Entry> entries)
    {
        try { saveManifest(manifest, entries); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            throw new IOException("MANIFEST_WRITE_FAILED", e);
        }
    }

    static bool TryRollbackPublished(string finalDir, string outputDir)
    {
        try
        {
            if (!Directory.Exists(finalDir)) return true;
            if (!Directory.Exists(outputDir))
            {
                // Same-volume move: restore the output to app-owned staging for inspection/retry.
                var parent = Path.GetDirectoryName(outputDir);
                if (parent != null) Directory.CreateDirectory(parent);
                Directory.Move(finalDir, outputDir);
                return true;
            }
            // Cross-volume copy: staging still owns its output; remove the new app-owned copy.
            return ProjectFiles.TryDeleteNewDirectory(finalDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public Result Run(Request request, Action<Update> progress, CancellationToken token)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (request.TimeoutMinutes is < 1 or > 120) throw new ArgumentOutOfRangeException(nameof(request.TimeoutMinutes));
        if (!Enum.IsDefined(request.Direction)) throw new ArgumentException("Invalid direction", nameof(request));
        progress ??= _ => { };

        var inputs = ProjectFiles.Discover(request);
        if (inputs.Count == 0) return new Result([], false);
        var dest = ProjectFiles.Full(request.Destination);
        var stagingRoot = ProjectFiles.EnsureStagingRoot();

        // Disk-space preflight before creating the destination or touching any manifest.
        // A cancellation during preflight returns a cancelled result without side effects.
        DiskSpacePlan spacePlan;
        try
        {
            var sizes = new List<long>(inputs.Count);
            foreach (var input in inputs)
            {
                token.ThrowIfCancellationRequested();
                sizes.Add(ProjectFiles.ItemBytes(input, token));
            }
            spacePlan = ProjectFiles.PlanDiskSpace(sizes, ProjectFiles.SameVolume(stagingRoot, dest));
            ProjectFiles.EnsureDiskSpace(stagingRoot, dest, spacePlan);
        }
        catch (OperationCanceledException)
        {
            var cancelledEntries = inputs.Select(input => new Entry(input, request.Direction, "", null, null,
                Status.Cancelled, "CANCELLED", desktop.Version, DateTimeOffset.UtcNow)).ToList();
            return new Result(cancelledEntries, true);
        }

        Directory.CreateDirectory(dest);
        ProjectFiles.NoLinks(dest);
        var history = Path.Combine(dest, ".pbi-converter");
        ProjectFiles.NoLinks(history);
        Directory.CreateDirectory(history);
        ProjectFiles.NoLinks(history);
        var manifest = Path.Combine(history, "history.json");
        ProjectFiles.NoLinks(manifest);

        // Exclusive cross-process destination lock; disposed even if an operation fails.
        using var mutex = AcquireLock(Path.Combine(history, "lock"));
        var prior = LoadManifest(manifest);
        var results = new List<Entry>();
        desktop.Preflight();
        bool stop = false, cancelled = false, manifestBroken = false;

        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            string hash = "";
            string? work = null;
            Entry entry;
            Entry? pendingEntry = null;
            bool stagingDeleted = false;

            void Report(string stage, string code = "") =>
                progress(new Update(i + 1, inputs.Count, Path.GetFileName(input), stage, code));

            if (stop || token.IsCancellationRequested)
            {
                cancelled |= token.IsCancellationRequested;
                entry = new Entry(input, request.Direction, "", null, null,
                    cancelled ? Status.Cancelled : Status.Pending,
                    cancelled ? "CANCELLED" : "BATCH_STOPPED",
                    desktop.Version, DateTimeOffset.UtcNow);
                if (!manifestBroken)
                {
                    prior.Add(entry);
                    try { Persist(manifest, prior); }
                    catch (IOException)
                    {
                        prior.Remove(entry);
                        manifestBroken = true;
                        entry = entry with { Code = entry.Code + "_MANIFEST_NOT_SAVED" };
                    }
                }
            }
            else
            {
                try
                {
                    Report("Checking source");
                    hash = ProjectFiles.Fingerprint(input, token);

                    Entry? match = null;
                    if (request.SkipValid)
                    {
                        match = prior.LastOrDefault(x => x.Source == input && x.Direction == request.Direction &&
                            x.InputHash == hash && (x.Status is Status.Completed or Status.Skipped) &&
                            x.Output != null && x.OutputHash != null);
                    }
                    var validMatch = false;
                    if (match?.Output is string existing && ProjectFiles.Within(existing, dest) &&
                        !ProjectFiles.Within(existing, history))
                    {
                        try { validMatch = ProjectFiles.ValidateOutput(existing, token) == match.OutputHash; }
                        catch (Exception e) when (e is not OperationCanceledException) { validMatch = false; }
                    }

                    if (validMatch)
                    {
                        entry = match! with { Status = Status.Skipped, Code = "UNCHANGED", At = DateTimeOffset.UtcNow };
                        prior.Add(entry);
                        try { Persist(manifest, prior); }
                        catch (IOException)
                        {
                            prior.Remove(entry);
                            manifestBroken = true;
                            throw;
                        }
                    }
                    else
                    {
                        // A completed output whose final manifest commit failed is journaled as
                        // Pending with its planned output path/hash. If that source/output pair is
                        // still valid and unchanged, adopt it instead of creating a duplicate output.
                        Entry? recovered = null;
                        if (request.SkipValid)
                        {
                            var pending = prior.LastOrDefault(x => x.Source == input &&
                                x.Direction == request.Direction && x.InputHash == hash &&
                                x.Status == Status.Pending && x.Output != null && x.OutputHash != null);
                            if (pending?.Output is string recoveredOutput &&
                                ProjectFiles.Within(recoveredOutput, dest) &&
                                !ProjectFiles.Within(recoveredOutput, history))
                            {
                                try
                                {
                                    if (ProjectFiles.ValidateOutput(recoveredOutput, token) == pending.OutputHash)
                                        recovered = pending;
                                }
                                catch (Exception e) when (e is not OperationCanceledException) { }
                            }
                        }

                        if (recovered != null)
                        {
                            var pendingIndex = prior.IndexOf(recovered);
                            var oldStaging = recovered.StagingPath;
                            var cleaned = string.IsNullOrWhiteSpace(oldStaging) ||
                                ProjectFiles.TryDeleteOwnedStaging(oldStaging, stagingRoot);
                            var recoveredEntry = recovered with
                            {
                                Status = Status.Completed,
                                Code = cleaned ? "RECOVERED_FROM_PENDING" : "RECOVERED_FROM_PENDING_STAGING_RETAINED",
                                At = DateTimeOffset.UtcNow,
                                StagingPath = cleaned ? null : oldStaging
                            };
                            prior[pendingIndex] = recoveredEntry;
                            try
                            {
                                Persist(manifest, prior);
                                entry = recoveredEntry;
                            }
                            catch (IOException)
                            {
                                prior[pendingIndex] = recovered;
                                manifestBroken = true;
                                if (!cleaned) work = oldStaging;
                                throw;
                            }
                        }
                        else
                        {
                            work = Path.Combine(stagingRoot, "work-" + Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(work);
                            ProjectFiles.NoLinks(work);
                            var staged = ProjectFiles.Stage(input, Path.Combine(work, "input"), token);
                            if (ProjectFiles.Fingerprint(staged, token) != hash)
                                throw new IOException("SOURCE_CHANGED_DURING_COPY");

                            var outputDir = Path.Combine(work, "output");
                            Directory.CreateDirectory(outputDir);
                            var name = Path.GetFileNameWithoutExtension(input);
                            // Preserve project name. New output directories prevent overwrites.
                            var output = Path.Combine(outputDir, name +
                                (request.Direction == Direction.PbixToPbip ? ".pbip" : ".pbix"));
                            Report("Converting");
                            desktop.Convert(staged, output, TimeSpan.FromMinutes(request.TimeoutMinutes), token,
                                s => Report(s));
                            var outputHash = ProjectFiles.ValidateOutput(output, token);
                            if (ProjectFiles.Fingerprint(input, token) != hash)
                                throw new IOException("SOURCE_CHANGED");

                            var finalDir = ProjectFiles.UniqueFolder(dest, name);
                            var final = Path.Combine(finalDir, Path.GetFileName(output));

                            // Journal the planned publication before touching the destination.
                            var pending = new Entry(input, request.Direction, hash, final, outputHash,
                                Status.Pending, "PUBLISH_PENDING", desktop.Version, DateTimeOffset.UtcNow, work);
                            prior.Add(pending);
                            try { Persist(manifest, prior); }
                            catch (IOException)
                            {
                                prior.Remove(pending);
                                manifestBroken = true;
                                throw;
                            }
                            pendingEntry = pending;

                            ProjectFiles.PublishOutput(outputDir, finalDir, Path.GetFileName(output), outputHash, token);
                            try
                            {
                                if (ProjectFiles.ValidateOutput(final, token) != outputHash)
                                    throw new IOException("PUBLISH_VERIFICATION_FAILED");
                            }
                            catch (Exception e) when (e is not OutOfMemoryException)
                            {
                                // A failed post-publish validation/cancellation must not leave an
                                // unrecorded or invalid output in the destination.
                                TryRollbackPublished(finalDir, outputDir);
                                throw;
                            }

                            var cleaned = ProjectFiles.TryDeleteOwnedStaging(work, stagingRoot);
                            if (cleaned) stagingDeleted = true;
                            var completed = new Entry(input, request.Direction, hash, final, outputHash,
                                Status.Completed, cleaned ? "OK" : "OK_STAGING_RETAINED", desktop.Version,
                                DateTimeOffset.UtcNow, cleaned ? null : work);
                            var pendingIndex = prior.IndexOf(pending);
                            prior[pendingIndex] = completed;
                            try { Persist(manifest, prior); }
                            catch (IOException)
                            {
                                // Keep the already-valid published output and the on-disk Pending
                                // journal so the next run can adopt it instead of duplicating it.
                                prior[pendingIndex] = pending;
                                pendingEntry = null;
                                manifestBroken = true;
                                throw;
                            }
                            pendingEntry = null;
                            entry = completed;
                        }
                    }
                }
                catch (Exception e)
                {
                    cancelled = e is OperationCanceledException;
                    stop = true; // Fail closed; an owned Desktop may remain open.
                    var retained = work != null && !stagingDeleted && Directory.Exists(work);
                    entry = new Entry(input, request.Direction, hash, null, null,
                        cancelled ? Status.Cancelled : e is BlockedException ? Status.Blocked : Status.Failed,
                        ErrorCode(e) + (retained ? "_STAGING_RETAINED" : ""),
                        desktop.Version, DateTimeOffset.UtcNow, retained ? work : null);
                    if (pendingEntry != null)
                    {
                        // Publish failed before commit: remove the in-memory journal, then persist
                        // the failure result (disk currently still has the Pending journal).
                        prior.Remove(pendingEntry);
                        pendingEntry = null;
                    }
                    if (!manifestBroken)
                    {
                        prior.Add(entry);
                        try { Persist(manifest, prior); }
                        catch (IOException)
                        {
                            prior.Remove(entry);
                            manifestBroken = true;
                            entry = entry with { Code = entry.Code + "_MANIFEST_NOT_SAVED" };
                        }
                    }
                }
            }

            results.Add(entry);
            Report(entry.Status.ToString(), entry.Code);
        }
        return new Result(results, cancelled);
    }
}
