using Converter.Tests;

var ctx = new TestContext();
var exitCode = 0;
try
{
    CoreTests.Run(ctx);
    PathAndSpaceTests.Run(ctx);
    ValidationTests.Run(ctx);
    ManifestTests.Run(ctx);
    DialogPolicyTests.Run(ctx);
    LegacyAccessibilityTests.Run(ctx);
    Console.WriteLine($"{ctx.Count} checks passed. Synthetic fixtures, fake adapter and pure MSAA tree/state tests only; no live Power BI Desktop in this suite.");
}
catch (Exception e)
{
    Console.Error.WriteLine("FAIL: " + e);
    exitCode = 1;
}
finally
{
    ctx.Cleanup();
}
return exitCode;
