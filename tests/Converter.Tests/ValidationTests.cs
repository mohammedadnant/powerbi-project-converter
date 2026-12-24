using System.IO;
using Converter.Core;

namespace Converter.Tests;

internal static class ValidationTests
{
    public static void Run(TestContext t)
    {
        var root = t.Root;
        var v = Directory.CreateDirectory(Path.Combine(root, "validation")).FullName;
        string Make(string name, bool enhanced, bool tmdl, Action<string> mutate) =>
            t.MakePbip(v, name, enhanced, tmdl, mutate);

        // Valid structures.
        var legacy = t.MakePbip(v, "LegacyPbip", enhanced: false, tmdl: false);
        t.Assert(ProjectFiles.Members(legacy).Count == 5, "legacy PBIR + TMSL PBIP members validated");
        var legacyHash = ProjectFiles.ValidateOutput(legacy);
        t.Assert(legacyHash.Length == 64 && legacyHash == ProjectFiles.ValidateOutput(legacy),
            "output validation returns a stable SHA-256 fingerprint");
        var enhanced = t.MakePbip(v, "EnhancedPbip", enhanced: true, tmdl: true);
        t.Assert(ProjectFiles.Members(enhanced).Count == 9, "enhanced PBIR + TMDL PBIP members validated");
        var beforeChange = ProjectFiles.ValidateOutput(legacy);
        File.AppendAllText(Path.Combine(v, "LegacyPbip", "LegacyPbip.Report", "report.json"), " ");
        t.Assert(ProjectFiles.ValidateOutput(legacy) != beforeChange, "output fingerprint changes when validated content changes");

        // Legacy PBIR failures.
        var badLegacy = Make("BadLegacyArray", false, false, p =>
            t.W(Path.Combine(p, "BadLegacyArray.Report", "report.json"), "[1,2]"));
        t.Reject(() => ProjectFiles.Members(badLegacy), "legacy report.json must be a JSON object", "INVALID_LEGACY_PBIR");
        var badJson = Make("BadLegacyJson", false, false, p =>
            t.W(Path.Combine(p, "BadLegacyJson.Report", "report.json"), "{not json"));
        t.Reject(() => ProjectFiles.Members(badJson), "malformed legacy report.json rejected", "INVALID_LEGACY_PBIR");
        var extraJson = Make("BadExtraJson", false, false, p =>
            t.W(Path.Combine(p, "BadExtraJson.Report", "extra.json"), "{not json"));
        t.Reject(() => ProjectFiles.Members(extraJson), "invalid JSON anywhere in project rejected", "INVALID_PROJECT_JSON");
        var noReport = t.MakePbip(v, "NoReport", false, false);
        File.Delete(Path.Combine(v, "NoReport", "NoReport.Report", "report.json"));
        t.Reject(() => ProjectFiles.Members(noReport), "missing report definition rejected", "REPORT_DEFINITION_MISSING");

        // Enhanced PBIR failures.
        var missingPage = Make("MissingPage", true, true, p =>
            File.Delete(Path.Combine(p, "MissingPage.Report", "definition", "pages", "p1", "page.json")));
        t.Reject(() => ProjectFiles.Members(missingPage), "enhanced PBIR missing listed page rejected", "ENHANCED_PBIR_PAGE_MISSING");
        var missingPages = Make("MissingPagesJson", true, true, p =>
            File.Delete(Path.Combine(p, "MissingPagesJson.Report", "definition", "pages", "pages.json")));
        t.Reject(() => ProjectFiles.Members(missingPages), "enhanced PBIR missing pages.json rejected", "ENHANCED_PBIR_INCOMPLETE");
        var missingVersion = Make("MissingVersion", true, true, p =>
            File.Delete(Path.Combine(p, "MissingVersion.Report", "definition", "version.json")));
        t.Reject(() => ProjectFiles.Members(missingVersion), "enhanced PBIR missing version.json rejected", "ENHANCED_PBIR_INCOMPLETE");
        var traversalPage = Make("TraversalPage", true, true, p =>
            t.W(Path.Combine(p, "TraversalPage.Report", "definition", "pages", "pages.json"),
                "{\"pageOrder\":[\"../escape\"]}"));
        t.Reject(() => ProjectFiles.Members(traversalPage), "enhanced PBIR page name traversal rejected", "INVALID_ENHANCED_PBIR_PAGE");
        var badOrder = Make("BadPageOrder", true, true, p =>
            t.W(Path.Combine(p, "BadPageOrder.Report", "definition", "pages", "pages.json"),
                "{\"pageOrder\":\"p1\"}"));
        t.Reject(() => ProjectFiles.Members(badOrder), "enhanced PBIR pageOrder must be an array", "INVALID_ENHANCED_PBIR");

        // definition.pbir references.
        var noPbir = t.MakePbip(v, "NoPbir", false, false);
        File.Delete(Path.Combine(v, "NoPbir", "NoPbir.Report", "definition.pbir"));
        t.Reject(() => ProjectFiles.Members(noPbir), "missing definition.pbir rejected", "REPORT_DEFINITION_MISSING");
        var badPbir = Make("BadPbir", false, false, p =>
            t.W(Path.Combine(p, "BadPbir.Report", "definition.pbir"), "[1]"));
        t.Reject(() => ProjectFiles.Members(badPbir), "definition.pbir must be a JSON object", "INVALID_REPORT_DEFINITION");
        var noRef = Make("NoRef", false, false, p =>
            t.W(Path.Combine(p, "NoRef.Report", "definition.pbir"), "{}"));
        t.Reject(() => ProjectFiles.Members(noRef), "datasetReference is required", "MODEL_REFERENCE_MISSING");
        var bothRef = Make("BothRef", false, false, p =>
            t.W(Path.Combine(p, "BothRef.Report", "definition.pbir"),
                "{\"datasetReference\":{\"byPath\":{\"path\":\"../BothRef.SemanticModel\"},\"byConnection\":{\"connectionString\":\"x\"}}}"));
        t.Reject(() => ProjectFiles.Members(bothRef), "ambiguous byPath+byConnection rejected", "AMBIGUOUS_MODEL_REFERENCE");
        var absModel = Make("AbsModel", false, false, p =>
            t.W(Path.Combine(p, "AbsModel.Report", "definition.pbir"),
                "{\"datasetReference\":{\"byPath\":{\"path\":\"C:/Outside/Model\"}}}"));
        t.Reject(() => ProjectFiles.Members(absModel), "absolute model reference rejected", "ABSOLUTE_MODEL_REFERENCE");
        var outModel = Make("OutsideModel", false, false, p =>
            t.W(Path.Combine(p, "OutsideModel.Report", "definition.pbir"),
                "{\"datasetReference\":{\"byPath\":{\"path\":\"../../OutsideModelDir\"}}}"));
        t.Reject(() => ProjectFiles.Members(outModel), "model reference outside project rejected", "UNSUPPORTED_PROJECT_REFERENCE");
        var emptyModelRef = Make("EmptyModelRef", false, false, p =>
            t.W(Path.Combine(p, "EmptyModelRef.Report", "definition.pbir"),
                "{\"datasetReference\":{\"byPath\":{\"path\":\"  \"}}}"));
        t.Reject(() => ProjectFiles.Members(emptyModelRef), "empty model path rejected", "MODEL_REFERENCE_MISSING");
        var emptyConn = Make("EmptyConn", false, false, p =>
            t.W(Path.Combine(p, "EmptyConn.Report", "definition.pbir"),
                "{\"datasetReference\":{\"byConnection\":{}}}"));
        t.Reject(() => ProjectFiles.Members(emptyConn), "empty live connection reference rejected", "UNSUPPORTED_MODEL_REFERENCE");
        var liveConn = Make("LiveConn", false, false, p =>
            t.W(Path.Combine(p, "LiveConn.Report", "definition.pbir"),
                "{\"datasetReference\":{\"byConnection\":{\"connectionString\":\"Provider=fake\"}}}"));
        t.Assert(ProjectFiles.Members(liveConn).Count == 3, "live-connected report reference structurally accepted for Desktop");

        // Semantic model discovery.
        var noPbism = t.MakePbip(v, "NoPbism", false, false);
        File.Delete(Path.Combine(v, "NoPbism", "NoPbism.SemanticModel", "definition.pbism"));
        t.Reject(() => ProjectFiles.Members(noPbism), "missing definition.pbism rejected", "MODEL_DEFINITION_MISSING");
        var noModel = t.MakePbip(v, "NoModelFormat", false, false);
        File.Delete(Path.Combine(v, "NoModelFormat", "NoModelFormat.SemanticModel", "model.bim"));
        t.Reject(() => ProjectFiles.Members(noModel), "model without TMSL or TMDL rejected", "MODEL_DEFINITION_MISSING");

        // TMSL failures.
        var badTmsl = Make("BadTmsl", false, false, p =>
            t.W(Path.Combine(p, "BadTmsl.SemanticModel", "model.bim"), "{}"));
        t.Reject(() => ProjectFiles.Members(badTmsl), "TMSL missing model object rejected", "INVALID_TMSL_MODEL");
        var badTmslJson = Make("BadTmslJson", false, false, p =>
            t.W(Path.Combine(p, "BadTmslJson.SemanticModel", "model.bim"), "{"));
        t.Reject(() => ProjectFiles.Members(badTmslJson), "malformed TMSL JSON rejected", "INVALID_TMSL_MODEL");
        var badTmslType = Make("BadTmslType", false, false, p =>
            t.W(Path.Combine(p, "BadTmslType.SemanticModel", "model.bim"), "{\"model\":[]}"));
        t.Reject(() => ProjectFiles.Members(badTmslType), "TMSL model must be an object", "INVALID_TMSL_MODEL");

        // TMDL failures.
        var missingDb = Make("MissingDbTmdl", true, true, p =>
            File.Delete(Path.Combine(p, "MissingDbTmdl.SemanticModel", "definition", "database.tmdl")));
        t.Reject(() => ProjectFiles.Members(missingDb), "TMDL missing database.tmdl rejected", "TMDL_STRUCTURE_INVALID");
        var wrongModel = Make("WrongModelTmdl", true, true, p =>
            t.W(Path.Combine(p, "WrongModelTmdl.SemanticModel", "definition", "model.tmdl"), "notmodel\n"));
        t.Reject(() => ProjectFiles.Members(wrongModel), "TMDL model declaration required", "TMDL_STRUCTURE_INVALID");
        var wrongDatabase = Make("WrongDatabaseTmdl", true, true, p =>
            t.W(Path.Combine(p, "WrongDatabaseTmdl.SemanticModel", "definition", "database.tmdl"), "notdatabase\n"));
        t.Reject(() => ProjectFiles.Members(wrongDatabase), "TMDL database declaration required", "TMDL_STRUCTURE_INVALID");
        var prefixModel = Make("PrefixModelTmdl", true, true, p =>
            t.W(Path.Combine(p, "PrefixModelTmdl.SemanticModel", "definition", "model.tmdl"), "modelX\n"));
        t.Reject(() => ProjectFiles.Members(prefixModel), "TMDL keyword must be token-delimited", "TMDL_STRUCTURE_INVALID");
        var emptyTmdl = Make("EmptyTableTmdl", true, true, p =>
            t.W(Path.Combine(p, "EmptyTableTmdl.SemanticModel", "definition", "tables", "Empty.tmdl"), ""));
        t.Reject(() => ProjectFiles.Members(emptyTmdl), "empty TMDL file rejected", "TMDL_STRUCTURE_INVALID");
        var badUtf8 = Make("BadUtf8Tmdl", true, true, p =>
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(p, "BadUtf8Tmdl.SemanticModel", "definition", "tables")).FullName, "Bad.tmdl"),
                new byte[] { 0xC3, 0x28 }));
        t.Reject(() => ProjectFiles.Members(badUtf8), "invalid UTF-8 TMDL rejected", "TMDL_STRUCTURE_INVALID");
        var nulTmdl = Make("NulTmdl", true, true, p =>
            t.W(Path.Combine(p, "NulTmdl.SemanticModel", "definition", "tables", "Nul.tmdl"), "table T\0"));
        t.Reject(() => ProjectFiles.Members(nulTmdl), "TMDL containing NUL rejected", "TMDL_STRUCTURE_INVALID");

        // Top-level PBIP failures.
        var noArtifacts = t.MakePbip(v, "NoArtifacts", false, false);
        File.WriteAllText(noArtifacts, "{\"artifacts\":[]}");
        t.Reject(() => ProjectFiles.Members(noArtifacts), "PBIP without report artifacts rejected", "NO_REPORT_ARTIFACT");
        var noReportProp = t.MakePbip(v, "NoReportProp", false, false);
        File.WriteAllText(noReportProp, "{\"artifacts\":[{}]}");
        t.Reject(() => ProjectFiles.Members(noReportProp), "PBIP artifact without report rejected", "UNSUPPORTED_PROJECT_REFERENCE");
        var absReport = t.MakePbip(v, "AbsReport", false, false);
        File.WriteAllText(absReport, "{\"artifacts\":[{\"report\":{\"path\":\"C:/AbsReport\"}}]}");
        t.Reject(() => ProjectFiles.Members(absReport), "absolute report path rejected", "ABSOLUTE_PROJECT_REFERENCE");
        var escapeReport = t.MakePbip(v, "EscapeReport", false, false);
        File.WriteAllText(escapeReport, "{\"artifacts\":[{\"report\":{\"path\":\"../outside\"}}]}");
        t.Reject(() => ProjectFiles.Members(escapeReport), "PBIP report path escaping project rejected", "UNSUPPORTED_PROJECT_REFERENCE");
        var nestedReport = t.MakePbip(v, "NestedReport", false, false);
        File.WriteAllText(nestedReport, "{\"artifacts\":[{\"report\":{\"path\":\"sub/Report\"}}]}");
        t.Reject(() => ProjectFiles.Members(nestedReport), "non-sibling report path rejected", "UNSUPPORTED_PROJECT_REFERENCE");
        var badPbip = t.MakePbip(v, "BadPbipJson", false, false);
        File.WriteAllText(badPbip, "{oops");
        t.Reject(() => ProjectFiles.Members(badPbip), "malformed PBIP JSON rejected", "INVALID_PBIP");

        // PBIX: stable/non-empty only, no binary parsing.
        var emptyPbix = t.W(Path.Combine(v, "Empty.pbix"), "");
        t.Reject(() => ProjectFiles.Fingerprint(emptyPbix), "empty PBIX rejected", "EMPTY_OR_MISSING_SOURCE");
        t.Reject(() => ProjectFiles.Members(Path.Combine(v, "Missing.pbip")), "missing PBIP rejected", "EMPTY_OR_MISSING_SOURCE");
        t.Reject(() => ProjectFiles.Members(Path.Combine(root, "wrong.txt")), "wrong extension rejected", "WRONG_SOURCE_EXTENSION");
        var syntheticPbix = t.W(Path.Combine(v, "Synthetic.pbix"), "not a real archive; non-empty stable bytes");
        t.Assert(ProjectFiles.ValidateOutput(syntheticPbix).Length == 64, "non-empty PBIX structurally accepted without binary parsing");
    }
}
