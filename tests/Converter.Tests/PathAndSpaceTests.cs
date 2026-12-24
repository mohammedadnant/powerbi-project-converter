using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Converter.Core;

namespace Converter.Tests;

internal static class PathAndSpaceTests
{
    public static void Run(TestContext t)
    {
        var root = t.Root;
        var stagingRoot = t.StagingRoot;

        // Unsafe attribute parsing.
        t.Assert(ProjectFiles.UnsafePathCode(FileAttributes.Normal) == null &&
                 ProjectFiles.UnsafePathCode(FileAttributes.Directory) == null,
            "normal file/directory attributes are allowed");
        t.Assert(ProjectFiles.UnsafePathCode(FileAttributes.ReparsePoint) == "REPARSE_POINT_NOT_SUPPORTED",
            "reparse point attribute is rejected");
        t.Assert(ProjectFiles.UnsafePathCode(FileAttributes.Offline) == "CLOUD_PLACEHOLDER_NOT_SUPPORTED",
            "offline cloud attribute is rejected");
        t.Assert(ProjectFiles.UnsafePathCode((FileAttributes)0x00040000) == "CLOUD_PLACEHOLDER_NOT_SUPPORTED",
            "recall-on-open cloud attribute is rejected");
        t.Assert(ProjectFiles.UnsafePathCode((FileAttributes)0x00400000) == "CLOUD_PLACEHOLDER_NOT_SUPPORTED",
            "recall-on-data-access cloud attribute is rejected");

        // Unicode, spaces, and long paths through discovery and conversion.
        var pathSrc = Directory.CreateDirectory(Path.Combine(root, "Paths Source 数据 2026")).FullName;
        var unicodeFile = t.W(Path.Combine(pathSrc, "Résumé – 报告 2026.pbix"), "synthetic unicode source");
        var deep = pathSrc;
        for (var d = 0; d < 5; d++) deep = Path.Combine(deep, "Long Folder Segment 2026 " + d);
        var longFile = t.W(Path.Combine(deep, "Very Long Report Name " + new string('x', 80) + " – 报告.pbix"),
            "synthetic long-path source");
        t.Assert(longFile.Length > 260, "long-path fixture exceeds legacy MAX_PATH");
        var pathDest = Path.Combine(root, "Paths Output 结果");
        var pathReq = new Request(pathSrc, pathDest, Direction.PbixToPbip, Recursive: true);
        var pathInputs = ProjectFiles.Discover(pathReq);
        t.Assert(pathInputs.Count == 2 && pathInputs.Contains(unicodeFile) && pathInputs.Contains(longFile),
            "discovery finds spaces/Unicode/long-path inputs without omission");
        var pathResult = new Engine(new Fake()).Run(pathReq, _ => { }, default);
        t.Assert(pathResult.ExitCode == 0 && pathResult.Entries.Count == 2 &&
                 pathResult.Entries.All(e => e.Status == Status.Completed && File.Exists(e.Output)),
            "engine converts spaces/Unicode/long-path inputs");
        t.Assert(pathResult.Entries.Any(e => e.Output!.Contains("报告", StringComparison.Ordinal)) &&
                 pathResult.Entries.All(e => e.Output!.StartsWith(Path.GetFullPath(pathDest), StringComparison.OrdinalIgnoreCase)),
            "Unicode/long-path outputs are published under the destination");
        t.Assert(File.ReadAllText(unicodeFile) == "synthetic unicode source" &&
                 File.ReadAllText(longFile) == "synthetic long-path source",
            "Unicode/long-path sources remain unchanged");

        // Duplicate file names in different subfolders get unique non-overwriting outputs.
        var dupSrc = Directory.CreateDirectory(Path.Combine(root, "dupes")).FullName;
        t.W(Path.Combine(dupSrc, "a", "Same.pbix"), "dup a");
        t.W(Path.Combine(dupSrc, "b", "Same.pbix"), "dup b");
        var dupDest = Path.Combine(root, "dupes-out");
        var dupRes = new Engine(new Fake()).Run(new Request(dupSrc, dupDest, Direction.PbixToPbip, Recursive: true), _ => { }, default);
        t.Assert(dupRes.ExitCode == 0 && dupRes.Entries.Count == 2 && dupRes.Entries.All(e => e.Status == Status.Completed),
            "duplicate filenames across subfolders both convert");
        t.Assert(dupRes.Entries[0].Output != dupRes.Entries[1].Output && dupRes.Entries.All(e => File.Exists(e.Output)),
            "duplicate filenames produce separate non-overwriting outputs");

        // Junctions are rejected explicitly, never traversed or silently omitted.
        var junctionTarget = Directory.CreateDirectory(Path.Combine(root, "junction-target")).FullName;
        t.W(Path.Combine(junctionTarget, "Outside.pbix"), "outside");
        var linkSrc = Directory.CreateDirectory(Path.Combine(root, "link-source")).FullName;
        t.W(Path.Combine(linkSrc, "Real.pbix"), "real");
        var junction = Path.Combine(linkSrc, "Linked");
        t.Assert(t.TryCreateJunction(junction, junctionTarget), "junction fixture created");
        t.CreatedJunctions.Add(junction);
        t.Reject(() => ProjectFiles.Discover(new Request(linkSrc, Path.Combine(root, "link-dest"), Direction.PbixToPbip, Recursive: true)),
            "discovery rejects a junction without traversing or omitting it", "REPARSE_POINT_NOT_SUPPORTED");
        t.Reject(() => ProjectFiles.Discover(new Request(junction, Path.Combine(root, "link-dest"), Direction.PbixToPbip)),
            "discovery rejects a junction used directly as source", "REPARSE_POINT_NOT_SUPPORTED");
        t.Reject(() => ProjectFiles.NoLinks(junction), "NoLinks rejects junction path", "REPARSE_POINT_NOT_SUPPORTED");

        // Publish collision refusal.
        var collisionOut = Directory.CreateDirectory(Path.Combine(root, "collision-source")).FullName;
        new Fake().Convert(Path.Combine(root, "dummy.pbix"), Path.Combine(collisionOut, "Coll.pbip"), TimeSpan.FromMinutes(1), default, _ => { });
        var existingFinal = Directory.CreateDirectory(Path.Combine(root, "collision-final")).FullName;
        t.W(Path.Combine(existingFinal, "keep.txt"), "keep");
        t.Reject(() => ProjectFiles.PublishOutput(collisionOut, existingFinal, "Coll.pbip", "hash", default),
            "publish refuses existing final folder", "OUTPUT_COLLISION");
        t.Assert(File.ReadAllText(Path.Combine(existingFinal, "keep.txt")) == "keep" && Directory.Exists(collisionOut),
            "publish collision leaves existing destination and staging intact");

        // Cross-volume style copy publish validates hash and cleans only app-owned temp.
        var crossDest = Directory.CreateDirectory(Path.Combine(root, "cross-dest")).FullName;
        var crossSource = Directory.CreateDirectory(Path.Combine(root, "cross-source")).FullName;
        new Fake().Convert(Path.Combine(root, "dummy.pbix"), Path.Combine(crossSource, "Cross.pbip"), TimeSpan.FromMinutes(1), default, _ => { });
        var crossFile = Path.Combine(crossSource, "Cross.pbip");
        var crossHash = ProjectFiles.ValidateOutput(crossFile);
        var crossFinal = Path.Combine(crossDest, "Cross");
        ProjectFiles.PublishByCopy(crossSource, crossFinal, "Cross.pbip", crossHash, default);
        t.Assert(File.Exists(Path.Combine(crossFinal, "Cross.pbip")) &&
                 ProjectFiles.ValidateOutput(Path.Combine(crossFinal, "Cross.pbip")) == crossHash,
            "cross-volume publish copies, verifies and publishes output");
        t.Assert(Directory.Exists(crossSource) && File.Exists(crossFile), "cross-volume publish keeps staging source until caller cleanup");
        t.Assert(Directory.GetDirectories(Path.Combine(crossDest, ".pbi-converter"), "publish-*").Length == 0,
            "cross-volume publish cleans its temp directory");

        var crossSource2 = Directory.CreateDirectory(Path.Combine(root, "cross-source-bad")).FullName;
        new Fake().Convert(Path.Combine(root, "dummy.pbix"), Path.Combine(crossSource2, "Bad.pbip"), TimeSpan.FromMinutes(1), default, _ => { });
        var badCrossFinal = Path.Combine(crossDest, "Bad");
        t.Reject(() => ProjectFiles.PublishByCopy(crossSource2, badCrossFinal, "Bad.pbip", new string('0', 64), default),
            "cross-volume publish rejects fingerprint mismatch", "PUBLISH_VERIFICATION_FAILED");
        t.Assert(!Directory.Exists(badCrossFinal) && File.Exists(Path.Combine(crossSource2, "Bad.pbip")),
            "failed cross-volume publish leaves final absent and staging intact");
        t.Assert(Directory.GetDirectories(Path.Combine(crossDest, ".pbi-converter"), "publish-*").Length == 0,
            "failed cross-volume publish cleans its temp directory");

        // Staging cleanup scope.
        var fakeStagingRoot = Directory.CreateDirectory(Path.Combine(root, "fake-staging-root")).FullName;
        var ownedWork = Path.Combine(fakeStagingRoot, "work-" + Guid.NewGuid().ToString("N"));
        var roFile = t.W(Path.Combine(ownedWork, "input", "read-only.txt"), "read-only");
        File.SetAttributes(roFile, FileAttributes.ReadOnly);
        t.Assert(ProjectFiles.TryDeleteOwnedStaging(ownedWork, fakeStagingRoot) && !Directory.Exists(ownedWork),
            "owned staging cleanup removes read-only trees");
        t.Assert(!ProjectFiles.TryDeleteOwnedStaging(fakeStagingRoot, fakeStagingRoot), "cleanup refuses the staging root itself");
        t.Assert(!ProjectFiles.TryDeleteOwnedStaging(Path.Combine(fakeStagingRoot, "work-not-a-guid"), fakeStagingRoot),
            "cleanup refuses non-owned folder names");
        t.Assert(!ProjectFiles.TryDeleteOwnedStaging(Path.Combine(fakeStagingRoot, "nested", "work-" + Guid.NewGuid().ToString("N")), fakeStagingRoot),
            "cleanup only accepts direct children of the staging root");
        var keepDir = Directory.CreateDirectory(Path.Combine(root, "keep-user-data")).FullName;
        var keepFile = t.W(Path.Combine(keepDir, "keep.txt"), "keep");
        t.Assert(!ProjectFiles.TryDeleteOwnedStaging(keepDir, fakeStagingRoot) && File.Exists(keepFile),
            "cleanup refuses destination/user files");
        var otherRoot = Directory.CreateDirectory(Path.Combine(root, "other-root")).FullName;
        var otherWork = Directory.CreateDirectory(Path.Combine(otherRoot, "work-" + Guid.NewGuid().ToString("N"))).FullName;
        t.Assert(!ProjectFiles.TryDeleteOwnedStaging(otherWork, fakeStagingRoot) && Directory.Exists(otherWork),
            "cleanup refuses work folders outside the supplied staging root");

        // Private local staging root and ACL.
        var ensured = ProjectFiles.EnsureStagingRoot();
        var expectedRoot = Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerBIProjectConverter", "staging"));
        t.Assert(string.Equals(Path.GetFullPath(ensured), expectedRoot, StringComparison.OrdinalIgnoreCase),
            "staging root is private local %LOCALAPPDATA%\\PowerBIProjectConverter\\staging");
        var security = new DirectoryInfo(ensured).GetAccessControl();
        t.Assert(security.AreAccessRulesProtected, "staging root ACL has inheritance protection enabled");
        var user = WindowsIdentity.GetCurrent().User!;
        var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        t.Assert(rules.Count > 0 && rules.All(r =>
                r.AccessControlType == AccessControlType.Allow &&
                r.IdentityReference is SecurityIdentifier sid && sid.Equals(user) &&
                (r.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl),
            "staging root grants full control only to the current user");

        // Disk-space planning and checks.
        const long MB = 1024 * 1024;
        var same = ProjectFiles.PlanDiskSpace([100 * MB], true);
        t.Assert(same.StagingBytes == 2 * 100 * MB + 64 * MB &&
                 same.DestinationBytes == 2 * 100 * MB + 64 * MB && same.SameVolume,
            "disk plan reserves copy/output overhead on same volume");
        ProjectFiles.VerifyDiskSpace(same, same.StagingBytes + same.DestinationBytes, same.StagingBytes + same.DestinationBytes);
        t.Assert(true, "disk plan passes when combined free space is sufficient");
        t.Reject(() => ProjectFiles.VerifyDiskSpace(same, same.StagingBytes + same.DestinationBytes - 1, long.MaxValue),
            "same-volume plan requires combined free space", "INSUFFICIENT_DISK_SPACE");
        var diff = ProjectFiles.PlanDiskSpace([50 * MB], false);
        ProjectFiles.VerifyDiskSpace(diff, diff.StagingBytes, diff.DestinationBytes);
        t.Assert(true, "different-volume plan passes when both volumes suffice");
        t.Reject(() => ProjectFiles.VerifyDiskSpace(diff, diff.StagingBytes - 1, diff.DestinationBytes),
            "different-volume plan checks staging volume", "INSUFFICIENT_DISK_SPACE_STAGING");
        t.Reject(() => ProjectFiles.VerifyDiskSpace(diff, diff.StagingBytes, diff.DestinationBytes - 1),
            "different-volume plan checks destination volume", "INSUFFICIENT_DISK_SPACE_DESTINATION");
        t.Reject(() => ProjectFiles.PlanDiskSpace([-1], true), "negative byte count rejected", "ArgumentOutOfRangeException");
        var huge = ProjectFiles.PlanDiskSpace([long.MaxValue / 2], true);
        t.Assert(huge.StagingBytes == long.MaxValue && huge.DestinationBytes == long.MaxValue,
            "disk plan saturates instead of overflowing");
        t.Assert(ProjectFiles.SameVolumeRoots("C:\\", "c:") && !ProjectFiles.SameVolumeRoots("C:\\", "D:\\"),
            "volume comparison normalizes root paths");
        var tiny = ProjectFiles.PlanDiskSpace([4 * MB], ProjectFiles.SameVolume(ensured, root));
        ProjectFiles.EnsureDiskSpace(ensured, Path.Combine(root, "space-check-dest"), tiny);
        t.Assert(true, "current machine free-space preflight passes for a small job");
    }
}
