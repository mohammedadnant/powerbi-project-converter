using System.Buffers;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Converter.Core;

public sealed record DiskSpacePlan(long StagingBytes, long DestinationBytes, bool SameVolume);

public static class ProjectFiles
{
    static readonly StringComparison Comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    static readonly StringComparer Comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    const long SpaceOverheadBytes = 64L * 1024 * 1024;
    static readonly Regex OwnedStagingName = new("^work-[0-9a-f]{32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Full(string path) => Path.GetFullPath(path);

    public static bool Within(string child, string parent)
    {
        var relative = Path.GetRelativePath(Full(parent), Full(child));
        return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, Comparison));
    }

    // Returns a stable diagnostic code when the path carries symlink/junction or cloud-placeholder
    // attributes. Both must fail closed: reparse traversal can escape the selected tree, and
    // Files On-Demand placeholders may hydrate/dehydrate outside the converter's control.
    public static string? UnsafePathCode(FileAttributes attributes)
    {
        const int recallOnOpen = 0x00040000;
        const int recallOnDataAccess = 0x00400000;
        var raw = (int)attributes;
        if ((raw & (recallOnOpen | recallOnDataAccess)) != 0 || (attributes & FileAttributes.Offline) != 0)
            return "CLOUD_PLACEHOLDER_NOT_SUPPORTED";
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            return "REPARSE_POINT_NOT_SUPPORTED";
        return null;
    }

    public static void NoLinks(string path)
    {
        var p = Full(path);
        while (true)
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(p); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                attributes = default;
            }
            if (attributes != default)
            {
                var unsafeCode = UnsafePathCode(attributes);
                if (unsafeCode != null) throw new IOException(unsafeCode);
            }
            var parent = Path.GetDirectoryName(p);
            if (parent == null || parent == p) break;
            p = parent;
        }
    }

    public static IEnumerable<string> Tree(string directory, bool recurse = true)
    {
        NoLinks(directory);
        foreach (var item in Directory.EnumerateFileSystemEntries(directory).OrderBy(x => x, StringComparer.Ordinal))
        {
            NoLinks(item);
            if (Directory.Exists(item))
            {
                if (recurse)
                    foreach (var f in Tree(item)) yield return f;
            }
            else yield return item;
        }
    }

    public static IReadOnlyList<string> Discover(Request r)
    {
        if (r == null) throw new ArgumentNullException(nameof(r));
        if (string.IsNullOrWhiteSpace(r.Source)) throw new IOException("SOURCE_REQUIRED");
        if (string.IsNullOrWhiteSpace(r.Destination)) throw new IOException("DESTINATION_REQUIRED");
        if (!Enum.IsDefined(r.Direction)) throw new IOException("INVALID_DIRECTION");
        var source = Full(r.Source);
        var target = Full(r.Destination);
        NoLinks(source);
        NoLinks(target);
        var ext = r.Direction == Direction.PbixToPbip ? ".pbix" : ".pbip";
        var root = Directory.Exists(source) ? source : Path.GetDirectoryName(source)!;
        if (!Directory.Exists(source) && !File.Exists(source)) throw new IOException("SOURCE_NOT_FOUND");
        if (File.Exists(source) && !source.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            throw new IOException("WRONG_SOURCE_EXTENSION");
        if (Within(target, root)) throw new IOException("DESTINATION_MUST_BE_OUTSIDE_SOURCE_FOLDER");
        if (File.Exists(source)) return [source];
        // Tree validates every visited entry; a link/placeholder anywhere fails discovery rather
        // than silently omitting a branch of the selected source tree.
        return Tree(source, r.Recursive).Where(x => x.EndsWith(ext, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    static string Sibling(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
            throw new IOException("ABSOLUTE_PROJECT_REFERENCE");
        var p = Full(Path.Combine(root, relative));
        if (!Within(p, root) || !string.Equals(Path.GetDirectoryName(p), root, Comparison) || !Directory.Exists(p))
            throw new IOException("UNSUPPORTED_PROJECT_REFERENCE");
        NoLinks(p);
        return p;
    }

    static JsonDocument ParseJson(string path, string errorCode, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return JsonDocument.Parse(stream);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new IOException(errorCode, e);
        }
    }

    static string RequireString(JsonElement parent, string property, string errorCode)
    {
        if (!parent.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
            throw new IOException(errorCode);
        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text)) throw new IOException(errorCode);
        return text;
    }

    static void ValidateObjectJson(string path, string errorCode, CancellationToken token)
    {
        using var document = ParseJson(path, errorCode, token);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new IOException(errorCode);
    }

    static void ValidateLegacyPbir(string report, CancellationToken token)
    {
        ValidateObjectJson(Path.Combine(report, "report.json"), "INVALID_LEGACY_PBIR", token);
    }

    static void ValidateEnhancedPbir(string report, CancellationToken token)
    {
        var definition = Path.Combine(report, "definition");
        var reportJson = Path.Combine(definition, "report.json");
        var versionJson = Path.Combine(definition, "version.json");
        var pagesJson = Path.Combine(definition, "pages", "pages.json");
        if (!File.Exists(reportJson) || !File.Exists(versionJson) || !File.Exists(pagesJson))
            throw new IOException("ENHANCED_PBIR_INCOMPLETE");
        ValidateObjectJson(reportJson, "INVALID_ENHANCED_PBIR", token);
        ValidateObjectJson(versionJson, "INVALID_ENHANCED_PBIR", token);
        using var pages = ParseJson(pagesJson, "INVALID_ENHANCED_PBIR", token);
        if (pages.RootElement.ValueKind != JsonValueKind.Object ||
            !pages.RootElement.TryGetProperty("pageOrder", out var order) || order.ValueKind != JsonValueKind.Array)
            throw new IOException("INVALID_ENHANCED_PBIR");
        var pageRoot = Path.Combine(definition, "pages");
        foreach (var item in order.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            if (item.ValueKind != JsonValueKind.String) throw new IOException("INVALID_ENHANCED_PBIR");
            var pageName = item.GetString()!;
            if (string.IsNullOrWhiteSpace(pageName) || pageName is "." or ".." ||
                pageName.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0 ||
                !string.Equals(Path.GetFileName(pageName), pageName, Comparison))
                throw new IOException("INVALID_ENHANCED_PBIR_PAGE");
            var pageFile = Path.Combine(pageRoot, pageName, "page.json");
            if (!File.Exists(pageFile)) throw new IOException("ENHANCED_PBIR_PAGE_MISSING");
            ValidateObjectJson(pageFile, "INVALID_ENHANCED_PBIR", token);
        }
    }

    static void ValidateReport(string report, CancellationToken token)
    {
        var legacy = File.Exists(Path.Combine(report, "report.json"));
        var enhanced = File.Exists(Path.Combine(report, "definition", "report.json"));
        if (!legacy && !enhanced) throw new IOException("REPORT_DEFINITION_MISSING");
        if (legacy) ValidateLegacyPbir(report, token);
        if (enhanced) ValidateEnhancedPbir(report, token);
    }

    static void ValidateSemanticModel(string model, CancellationToken token)
    {
        var pbism = Path.Combine(model, "definition.pbism");
        if (!File.Exists(pbism)) throw new IOException("MODEL_DEFINITION_MISSING");
        ValidateObjectJson(pbism, "INVALID_MODEL_DEFINITION", token);

        var tmsl = Path.Combine(model, "model.bim");
        var tmdlModel = Path.Combine(model, "definition", "model.tmdl");
        var hasTmsl = File.Exists(tmsl);
        var hasTmdl = File.Exists(tmdlModel);
        if (!hasTmsl && !hasTmdl) throw new IOException("MODEL_DEFINITION_MISSING");

        if (hasTmsl)
        {
            using var document = ParseJson(tmsl, "INVALID_TMSL_MODEL", token);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("model", out var body) || body.ValueKind != JsonValueKind.Object)
                throw new IOException("INVALID_TMSL_MODEL");
        }

        if (hasTmdl)
        {
            var tmdlDatabase = Path.Combine(model, "definition", "database.tmdl");
            if (!File.Exists(tmdlDatabase)) throw new IOException("TMDL_STRUCTURE_INVALID");
            var strictUtf8 = new UTF8Encoding(false, true);
            foreach (var file in Tree(model).Where(x => x.EndsWith(".tmdl", StringComparison.OrdinalIgnoreCase)))
            {
                token.ThrowIfCancellationRequested();
                string text;
                try
                {
                    var bytes = File.ReadAllBytes(file);
                    if (bytes.Length == 0) throw new IOException("TMDL_STRUCTURE_INVALID");
                    text = strictUtf8.GetString(bytes).TrimStart('\uFEFF');
                }
                catch (DecoderFallbackException e) { throw new IOException("TMDL_STRUCTURE_INVALID", e); }
                if (string.IsNullOrWhiteSpace(text) || text.IndexOf('\0') >= 0) throw new IOException("TMDL_STRUCTURE_INVALID");
            }
            ValidateTmdlDeclaration(tmdlModel, "model", token);
            ValidateTmdlDeclaration(tmdlDatabase, "database", token);
        }
    }

    static void ValidateTmdlDeclaration(string path, string keyword, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string text;
        try { text = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)).TrimStart('\uFEFF'); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            throw new IOException("TMDL_STRUCTURE_INVALID", e);
        }
        var trimmed = text.TrimStart();
        if (!trimmed.StartsWith(keyword, StringComparison.Ordinal) ||
            (trimmed.Length > keyword.Length && !char.IsWhiteSpace(trimmed[keyword.Length])))
            throw new IOException("TMDL_STRUCTURE_INVALID");
    }

    public static IReadOnlyList<string> Members(string input, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        NoLinks(input);
        var file = Full(input);
        if (!File.Exists(file) || new FileInfo(file).Length == 0) throw new IOException("EMPTY_OR_MISSING_SOURCE");
        if (file.EndsWith(".pbix", StringComparison.OrdinalIgnoreCase)) return [file];
        if (!file.EndsWith(".pbip", StringComparison.OrdinalIgnoreCase)) throw new IOException("WRONG_SOURCE_EXTENSION");

        var root = Path.GetDirectoryName(file)!;
        var set = new HashSet<string>(Comparer) { file };
        using var project = ParseJson(file, "INVALID_PBIP", token);
        if (project.RootElement.ValueKind != JsonValueKind.Object ||
            !project.RootElement.TryGetProperty("artifacts", out var artifacts) ||
            artifacts.ValueKind != JsonValueKind.Array || artifacts.GetArrayLength() == 0)
            throw new IOException("NO_REPORT_ARTIFACT");

        foreach (var artifact in artifacts.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            if (artifact.ValueKind != JsonValueKind.Object ||
                !artifact.TryGetProperty("report", out var reportInfo) || reportInfo.ValueKind != JsonValueKind.Object)
                throw new IOException("UNSUPPORTED_PROJECT_REFERENCE");
            var reportPath = RequireString(reportInfo, "path", "UNSUPPORTED_PROJECT_REFERENCE");
            var report = Sibling(root, reportPath);
            foreach (var f in Tree(report)) set.Add(f);
            ValidateReport(report, token);

            var definition = Path.Combine(report, "definition.pbir");
            if (!File.Exists(definition)) throw new IOException("REPORT_DEFINITION_MISSING");
            using var def = ParseJson(definition, "INVALID_REPORT_DEFINITION", token);
            if (def.RootElement.ValueKind != JsonValueKind.Object) throw new IOException("INVALID_REPORT_DEFINITION");
            if (!def.RootElement.TryGetProperty("datasetReference", out var reference) ||
                reference.ValueKind != JsonValueKind.Object)
                throw new IOException("MODEL_REFERENCE_MISSING");

            var byPath = reference.TryGetProperty("byPath", out var pathRef) && pathRef.ValueKind == JsonValueKind.Object;
            var byConnection = reference.TryGetProperty("byConnection", out var connection) && connection.ValueKind == JsonValueKind.Object;
            if (byPath && byConnection) throw new IOException("AMBIGUOUS_MODEL_REFERENCE");
            if (byPath)
            {
                var relativeModel = RequireString(pathRef, "path", "MODEL_REFERENCE_MISSING");
                if (Path.IsPathRooted(relativeModel)) throw new IOException("ABSOLUTE_MODEL_REFERENCE");
                var resolved = Full(Path.Combine(report, relativeModel));
                var model = Sibling(root, Path.GetRelativePath(root, resolved));
                foreach (var f in Tree(model)) set.Add(f);
                ValidateSemanticModel(model, token);
            }
            else if (byConnection)
            {
                if (!connection.EnumerateObject().Any()) throw new IOException("UNSUPPORTED_MODEL_REFERENCE");
            }
            else throw new IOException("UNSUPPORTED_MODEL_REFERENCE");
        }

        // Every JSON document shipped in the project must at least be structurally valid JSON.
        foreach (var f in set)
        {
            token.ThrowIfCancellationRequested();
            if (f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                using var _ = ParseJson(f, "INVALID_PROJECT_JSON", token);
            }
        }
        return set.OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }

    public static string Fingerprint(string input, CancellationToken token = default) =>
        Fingerprint(input, token, null);

    // Test seam for deterministic mid-hash cancellation coverage.
    internal static string FingerprintForTest(string input, CancellationToken token, Action afterChunk) =>
        Fingerprint(input, token, afterChunk);

    static string Fingerprint(string input, CancellationToken token, Action? afterChunk)
    {
        var root = Path.GetDirectoryName(Full(input))!;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024);
        try
        {
            foreach (var file in Members(input, token))
            {
                token.ThrowIfCancellationRequested();
                hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root, file) + "\0"));
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                    buffer.Length, FileOptions.SequentialScan);
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    var read = stream.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    hash.AppendData(buffer, 0, read);
                    afterChunk?.Invoke();
                }
            }
            token.ThrowIfCancellationRequested();
            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    static void CopyFileCancellable(string source, string destination, CancellationToken token, Action? afterChunk = null)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024);
        var copied = false;
        try
        {
            using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
                       buffer.Length, FileOptions.SequentialScan))
            using (var to = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       buffer.Length, FileOptions.SequentialScan))
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    var read = from.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    to.Write(buffer, 0, read);
                    afterChunk?.Invoke();
                }
                token.ThrowIfCancellationRequested();
                to.Flush(flushToDisk: false);
            }
            copied = true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            if (!copied)
            {
                // The destination is an app-owned partial copy; never leave a truncated file.
                try { if (File.Exists(destination)) File.Delete(destination); } catch { }
            }
        }
    }

    // Test seam for deterministic mid-copy cancellation coverage; production callers use the
    // same chunk loop without a hook.
    internal static void CopyFileForTest(string source, string destination, CancellationToken token, Action afterChunk) =>
        CopyFileCancellable(source, destination, token, afterChunk);

    public static string Stage(string input, string folder, CancellationToken token)
    {
        var root = Path.GetDirectoryName(Full(input))!;
        NoLinks(folder);
        foreach (var file in Members(input, token))
        {
            token.ThrowIfCancellationRequested();
            var to = Path.Combine(folder, Path.GetRelativePath(root, file));
            if (!Within(to, folder)) throw new IOException("PATH_ESCAPE");
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            CopyFileCancellable(file, to, token);
            // The working copy may be edited by Desktop, never the original.
            var attributes = File.GetAttributes(to);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(to, attributes & ~FileAttributes.ReadOnly);
        }
        return Path.Combine(folder, Path.GetFileName(input));
    }

    public static string UniqueFolder(string root, string name)
    {
        for (var i = 1; i < 10000; i++)
        {
            var p = Path.Combine(root, i == 1 ? name : name + "-" + i);
            if (!Directory.Exists(p) && !File.Exists(p)) return p;
        }
        throw new IOException("OUTPUT_NAME_EXHAUSTED");
    }

    // Structural validation only. For PBIX this validates a non-empty native file (no ZIP/binary
    // parsing is performed); for PBIP it validates references, PBIR anchors and TMDL/TMSL anchors,
    // then returns the content fingerprint. It does not prove semantic/data equivalence.
    public static string ValidateOutput(string input, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var hash = Fingerprint(input, token);
        token.ThrowIfCancellationRequested();
        return hash;
    }

    public static long ItemBytes(string input, CancellationToken token = default)
    {
        long total = 0;
        foreach (var file in Members(input, token))
        {
            token.ThrowIfCancellationRequested();
            total = SaturatingAdd(total, new FileInfo(file).Length);
        }
        return total;
    }

    static long SaturatingAdd(long a, long b) => a > long.MaxValue - b ? long.MaxValue : a + b;
    static long SaturatingMultiply(long a, long b)
    {
        if (a <= 0 || b <= 0) return 0;
        return a > long.MaxValue / b ? long.MaxValue : a * b;
    }

    public static DiskSpacePlan PlanDiskSpace(IReadOnlyList<long> itemBytes, bool sameVolume)
    {
        long largest = 0;
        long total = 0;
        foreach (var bytes in itemBytes)
        {
            if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(itemBytes));
            if (bytes > largest) largest = bytes;
            total = SaturatingAdd(total, bytes);
        }
        // Sequential runs keep one input copy and one output copy in private local staging.
        var staging = SaturatingAdd(SaturatingMultiply(largest, 2), SpaceOverheadBytes);
        // Published outputs accumulate in the destination; a 2x allowance covers text/model
        // expansion and the temporary publish copy on cross-volume publication.
        var destination = SaturatingAdd(SaturatingMultiply(total, 2), SpaceOverheadBytes);
        return new DiskSpacePlan(staging, destination, sameVolume);
    }

    public static void VerifyDiskSpace(DiskSpacePlan plan, long stagingAvailableBytes, long destinationAvailableBytes)
    {
        if (stagingAvailableBytes < 0 || destinationAvailableBytes < 0) throw new IOException("DISK_SPACE_CHECK_FAILED");
        if (plan.SameVolume)
        {
            var required = SaturatingAdd(plan.StagingBytes, plan.DestinationBytes);
            if (stagingAvailableBytes < required) throw new IOException("INSUFFICIENT_DISK_SPACE");
        }
        else
        {
            if (stagingAvailableBytes < plan.StagingBytes) throw new IOException("INSUFFICIENT_DISK_SPACE_STAGING");
            if (destinationAvailableBytes < plan.DestinationBytes) throw new IOException("INSUFFICIENT_DISK_SPACE_DESTINATION");
        }
    }

    public static bool SameVolumeRoots(string? rootA, string? rootB)
    {
        if (string.IsNullOrWhiteSpace(rootA) || string.IsNullOrWhiteSpace(rootB)) return false;
        static string Trim(string value) => value.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(Trim(rootA), Trim(rootB), Comparison);
    }

    public static bool SameVolume(string pathA, string pathB) =>
        SameVolumeRoots(Path.GetPathRoot(Full(pathA)), Path.GetPathRoot(Full(pathB)));

    static long AvailableFreeSpace(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Full(path));
            if (string.IsNullOrWhiteSpace(root)) throw new IOException("DISK_SPACE_CHECK_FAILED");
            var drive = new DriveInfo(root);
            if (!drive.IsReady) throw new IOException("DISK_SPACE_CHECK_FAILED");
            return drive.AvailableFreeSpace;
        }
        catch (IOException) { throw; }
        catch (Exception e) when (e is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("DISK_SPACE_CHECK_FAILED", e);
        }
    }

    public static void EnsureDiskSpace(string stagingRoot, string destination, DiskSpacePlan plan)
    {
        var stagingFree = AvailableFreeSpace(stagingRoot);
        var destinationFree = plan.SameVolume ? stagingFree : AvailableFreeSpace(destination);
        VerifyDiskSpace(plan, stagingFree, destinationFree);
    }

    public static string StagingRoot()
    {
        var baseFolder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseFolder)) baseFolder = Path.GetTempPath();
        return Full(Path.Combine(baseFolder, "PowerBIProjectConverter", "staging"));
    }

    public static string EnsureStagingRoot()
    {
        var root = StagingRoot();
        Directory.CreateDirectory(root);
        NoLinks(root);
        if (OperatingSystem.IsWindows()) ProtectStagingDirectory(root);
        return root;
    }

    [SupportedOSPlatform("windows")]
    static void ProtectStagingDirectory(string root)
    {
        try
        {
            var user = WindowsIdentity.GetCurrent().User ?? throw new IOException("STAGING_PERMISSIONS_FAILED");
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
                AccessControlType.Allow));
            var info = new DirectoryInfo(root);
            info.SetAccessControl(security);
            if (!info.GetAccessControl().AreAccessRulesProtected)
                throw new IOException("STAGING_PERMISSIONS_FAILED");
        }
        catch (IOException) { throw; }
        catch (Exception e) when (e is UnauthorizedAccessException or PrivilegeNotHeldException or
            InvalidOperationException or PlatformNotSupportedException or System.Security.SecurityException)
        {
            throw new IOException("STAGING_PERMISSIONS_FAILED", e);
        }
    }

    public static bool IsOwnedStagingPath(string? path, string? stagingRoot, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            var root = Full(stagingRoot ?? StagingRoot());
            var full = Full(path);
            if (!string.Equals(Full(Path.GetDirectoryName(full) ?? ""), root, Comparison)) return false;
            if (!OwnedStagingName.IsMatch(Path.GetFileName(full))) return false;
            fullPath = full;
            return true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static void DeleteTreeOwned(string directory)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory).ToArray())
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                // Remove the link itself, never its target/tree.
                if ((attributes & FileAttributes.Directory) != 0) Directory.Delete(entry, false);
                else File.Delete(entry);
                continue;
            }
            if ((attributes & FileAttributes.Directory) != 0) DeleteTreeOwned(entry);
            else
            {
                if ((attributes & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
                File.Delete(entry);
            }
        }
        Directory.Delete(directory, false);
    }

    // Deletes only an app-owned work directory directly under the private staging root.
    // Never follows symlinks/reparse children and never deletes destination/user files.
    public static bool TryDeleteOwnedStaging(string? path, string? stagingRoot = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (!IsOwnedStagingPath(path, stagingRoot, out var full)) return false;
        return TryDeleteTree(full);
    }

    // Used only for a newly created app-owned directory that failed verification/rollback.
    internal static bool TryDeleteNewDirectory(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var full = Full(path);
            if (!Directory.Exists(full) && !File.Exists(full)) return true;
            if (Full(Path.GetPathRoot(full) ?? "") == full) return false;
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) return false;
            return TryDeleteTree(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }

    static bool TryDeleteTree(string full)
    {
        try
        {
            if (!Directory.Exists(full)) return !File.Exists(full);
            var attributes = File.GetAttributes(full);
            if ((attributes & FileAttributes.ReparsePoint) != 0) return false;
            DeleteTreeOwned(full);
            return !Directory.Exists(full) && !File.Exists(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public static void PublishOutput(string outputDir, string finalDir, string outputFileName, string expectedHash, CancellationToken token)
    {
        if (Directory.Exists(finalDir) || File.Exists(finalDir)) throw new IOException("OUTPUT_COLLISION");
        NoLinks(Path.GetDirectoryName(finalDir)!);
        token.ThrowIfCancellationRequested();
        if (SameVolume(outputDir, finalDir))
        {
            Directory.Move(outputDir, finalDir);
            return;
        }
        PublishByCopy(outputDir, finalDir, outputFileName, expectedHash, token);
    }

    // Cross-volume publication: copy into an app-owned temp directory on the destination
    // volume, verify the copied output hash, then rename into the unused final directory.
    // On failure/cancel only the app-owned temp copy is removed; staging remains intact.
    public static void PublishByCopy(string sourceDir, string finalDir, string outputFileName, string expectedHash, CancellationToken token)
    {
        var parent = Path.GetDirectoryName(Full(finalDir))!;
        var history = Path.Combine(parent, ".pbi-converter");
        Directory.CreateDirectory(history);
        NoLinks(history);
        var temp = Path.Combine(history, "publish-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var moved = false;
        try
        {
            CopyDirectory(sourceDir, temp, token);
            var copiedOutput = Path.Combine(temp, outputFileName);
            if (!File.Exists(copiedOutput)) throw new IOException("PUBLISH_COPY_INCOMPLETE");
            var copiedHash = ValidateOutput(copiedOutput, token);
            if (!string.Equals(copiedHash, expectedHash, StringComparison.Ordinal))
                throw new IOException("PUBLISH_VERIFICATION_FAILED");
            token.ThrowIfCancellationRequested();
            if (Directory.Exists(finalDir) || File.Exists(finalDir)) throw new IOException("OUTPUT_COLLISION");
            Directory.Move(temp, finalDir);
            moved = true;
        }
        finally
        {
            if (!moved)
            {
                try { if (Directory.Exists(temp)) DeleteTreeOwned(temp); } catch { }
            }
        }
    }

    static void CopyDirectory(string sourceDir, string targetDir, CancellationToken token)
    {
        NoLinks(sourceDir);
        Directory.CreateDirectory(targetDir);
        foreach (var entry in Directory.EnumerateFileSystemEntries(sourceDir).OrderBy(x => x, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            NoLinks(entry);
            var target = Path.Combine(targetDir, Path.GetFileName(entry));
            if (!Within(target, targetDir)) throw new IOException("PATH_ESCAPE");
            if ((File.GetAttributes(entry) & FileAttributes.Directory) != 0) CopyDirectory(entry, target, token);
            else CopyFileCancellable(entry, target, token);
        }
    }
}
