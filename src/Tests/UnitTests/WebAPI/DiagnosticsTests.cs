using Microsoft.Extensions.Logging;
using Shouldly;
using TUnit.Core;
using WebAPI;

namespace UnitTests.WebAPI;

public sealed class DiagnosticsTests
{
    [Test]
    public void Log_Retains_Newest_Templates_Without_Arguments()
    {
        using var buffer = new ApplicationLog();
        var logger = buffer.CreateLogger("test");
        logger.LogInformation("First entry");
        for (var i = 0; i < 299; i++) logger.LogInformation("Entry {Number}", i);
        logger.LogWarning(new InvalidOperationException("private"), "Failed for {User}", "private");
        var lines = buffer.Snapshot();
        lines.Length.ShouldBe(300);
        lines[0].Message.ShouldBe("Failed for {User} (InvalidOperationException)");
        lines[0].Level.ShouldBe("Warning");
        lines[^1].Message.ShouldBe("Entry {Number}");
    }

    [Test]
    public void Release_Comparison_Uses_Numeric_Components_And_Accepts_Tag_Prefix()
    {
        DiagnosticsController.ParseVersion("v1.10.0")!.ShouldBeGreaterThan(DiagnosticsController.ParseVersion("1.9.0")!);
        DiagnosticsController.ParseVersion("v1.2").ShouldBe(DiagnosticsController.ParseVersion("1.2.0"));
        DiagnosticsController.ParseVersion("nightly").ShouldBeNull();
    }
}
