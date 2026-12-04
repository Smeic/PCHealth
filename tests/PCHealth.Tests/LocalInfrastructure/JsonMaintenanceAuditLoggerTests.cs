using FluentAssertions;
using PCHealth.Core.Models.Audit;
using PCHealth.Infrastructure.Local.Services;
using Xunit;

namespace PCHealth.Tests.LocalInfrastructure;

public sealed class JsonMaintenanceAuditLoggerTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "PCHealthTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task LogAndGetRecentEntries_ReturnsNewestFirstAndIgnoresCorruptLines()
    {
        using var logger = new JsonMaintenanceAuditLogger(_tempDir);

        var older = new MaintenanceAuditEntry(
            Guid.NewGuid(),
            new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero),
            "DOM\\admin",
            "PC-01",
            MaintenanceActionType.HealthCheck,
            DryRun: false,
            Succeeded: true,
            AuditSeverity.Information,
            "Health ok");

        var newer = new MaintenanceAuditEntry(
            Guid.NewGuid(),
            new DateTimeOffset(2026, 12, 4, 11, 0, 0, TimeSpan.Zero),
            "DOM\\admin",
            "PC-02",
            MaintenanceActionType.TempCleanup,
            DryRun: true,
            Succeeded: true,
            AuditSeverity.Warning,
            "Simulación completada");

        await logger.LogAsync(older);
        await logger.LogAsync(newer);

        var logFile = Path.Combine(_tempDir, "audit-20261204.jsonl");
        await File.AppendAllTextAsync(logFile, "{corrupt json line" + Environment.NewLine);

        var recent = await logger.GetRecentEntriesAsync(maxEntries: 10);

        recent.Should().HaveCount(2);
        recent[0].Id.Should().Be(newer.Id);
        recent[1].Id.Should().Be(older.Id);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
