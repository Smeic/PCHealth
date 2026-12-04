using FluentAssertions;
using Moq;
using PCHealth.Core.Interfaces;
using PCHealth.Core.Models.Audit;
using PCHealth.Core.Models.Cleanup;
using PCHealth.Core.Models.Fleet;
using PCHealth.Infrastructure.Local.Adapters;
using PCHealth.Infrastructure.Local.Services;
using Xunit;

namespace PCHealth.Tests.LocalInfrastructure;

public sealed class LocalCleanupServiceTests
{
    private static readonly MachineTarget DummyTarget = new(Guid.NewGuid(), "PC-CLN-01", "PC Limpieza");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CleanTemporaryFilesAsync_DryRunTrue_NeverDeletesFilesAndLogsSimulation()
    {
        var tempRoot = Path.GetFullPath(@"C:\TempTestRoot");
        var fsMock = new Mock<IFileSystemAdapter>();
        fsMock.Setup(f => f.DirectoryExists(tempRoot)).Returns(true);
        fsMock.Setup(f => f.IsReparsePoint(tempRoot)).Returns(false);
        fsMock.Setup(f => f.EnumerateFilesSafely(tempRoot, It.IsAny<CancellationToken>()))
            .Returns(new[]
            {
                new FileEntryInfo(Path.Combine(tempRoot, "a.tmp"), 1000, false),
                new FileEntryInfo(Path.Combine(tempRoot, "b.tmp"), 2500, false),
                new FileEntryInfo(Path.Combine(tempRoot, "symlink.tmp"), 500, true) // reparse point omitido
            });

        var auditMock = new Mock<IMaintenanceAuditLogger>();
        var service = new LocalCleanupService(
            fsMock.Object,
            Mock.Of<IWmiQueryExecutor>(),
            Mock.Of<IUserProfileDeleter>(),
            auditMock.Object,
            () => FixedNow,
            _ => [tempRoot]);

        var report = await service.CleanTemporaryFilesAsync(DummyTarget, TempCleanupScope.SystemTemp, dryRun: true);

        report.DryRun.Should().BeTrue();
        report.FilesEvaluated.Should().Be(3);
        report.FilesDeleted.Should().Be(2);
        report.FilesSkipped.Should().Be(1);
        report.ReclaimedBytes.Should().Be(3500);

        fsMock.Verify(f => f.DeleteFile(It.IsAny<string>()), Times.Never);
        fsMock.Verify(f => f.TryDeleteEmptyDirectory(It.IsAny<string>()), Times.Never);
        auditMock.Verify(a => a.LogAsync(
            It.Is<MaintenanceAuditEntry>(e => e.ActionType == MaintenanceActionType.TempCleanup && e.DryRun),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CleanTemporaryFilesAsync_DryRunFalse_SkipsLockedAndEscapedPathsWithoutAborting()
    {
        var tempRoot = Path.GetFullPath(@"C:\TempTestRoot");
        var okFile = Path.Combine(tempRoot, "ok.tmp");
        var lockedFile = Path.Combine(tempRoot, "locked.tmp");
        var escapedFile = Path.GetFullPath(@"C:\Windows\System32\kernel32.dll");

        var fsMock = new Mock<IFileSystemAdapter>();
        fsMock.Setup(f => f.DirectoryExists(tempRoot)).Returns(true);
        fsMock.Setup(f => f.IsReparsePoint(tempRoot)).Returns(false);
        fsMock.Setup(f => f.EnumerateFilesSafely(tempRoot, It.IsAny<CancellationToken>()))
            .Returns(new[]
            {
                new FileEntryInfo(okFile, 4096, false),
                new FileEntryInfo(lockedFile, 8192, false),
                new FileEntryInfo(escapedFile, 99999, false)
            });
        fsMock.Setup(f => f.EnumerateSubdirectoriesBottomUp(tempRoot, It.IsAny<CancellationToken>()))
            .Returns(Array.Empty<string>());
        fsMock.Setup(f => f.DeleteFile(lockedFile)).Throws(new IOException("Archivo en uso"));

        var service = new LocalCleanupService(
            fsMock.Object,
            Mock.Of<IWmiQueryExecutor>(),
            Mock.Of<IUserProfileDeleter>(),
            Mock.Of<IMaintenanceAuditLogger>(),
            () => FixedNow,
            _ => [tempRoot]);

        var report = await service.CleanTemporaryFilesAsync(DummyTarget, TempCleanupScope.All, dryRun: false);

        report.DryRun.Should().BeFalse();
        report.FilesDeleted.Should().Be(1);
        report.FilesSkipped.Should().Be(2);
        report.ReclaimedBytes.Should().Be(4096);

        fsMock.Verify(f => f.DeleteFile(okFile), Times.Once);
        fsMock.Verify(f => f.DeleteFile(escapedFile), Times.Never);
    }

    [Fact]
    public async Task InactiveProfiles_StrictlyEnforcesSpecialFalseLoadedFalseAndUsesProfileDeleter()
    {
        var wmiMock = new Mock<IWmiQueryExecutor>();
        wmiMock.Setup(w => w.QueryAsync(It.Is<string>(q => q.Contains("Win32_UserProfile")), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IReadOnlyDictionary<string, object?>[]
            {
                // Elegible: Special=False, Loaded=False, 120 días inactivo
                new Dictionary<string, object?>
                {
                    ["SID"] = "S-1-5-21-1000-2000-3000-1005",
                    ["LocalPath"] = @"C:\Users\antiguo.usuario",
                    ["LastUseTime"] = "20260801120000.000000+000",
                    ["Special"] = false,
                    ["Loaded"] = false
                },
                // NO elegible: Loaded=True (sesión activa)
                new Dictionary<string, object?>
                {
                    ["SID"] = "S-1-5-21-1000-2000-3000-1006",
                    ["LocalPath"] = @"C:\Users\activo.usuario",
                    ["LastUseTime"] = "20250101120000.000000+000",
                    ["Special"] = false,
                    ["Loaded"] = true
                },
                // NO elegible: Special=True
                new Dictionary<string, object?>
                {
                    ["SID"] = "S-1-5-21-1000-2000-3000-1007",
                    ["LocalPath"] = @"C:\Users\especial",
                    ["LastUseTime"] = "20250101120000.000000+000",
                    ["Special"] = true,
                    ["Loaded"] = false
                },
                // NO elegible: Administrador integrado (-500)
                new Dictionary<string, object?>
                {
                    ["SID"] = "S-1-5-21-1000-2000-3000-500",
                    ["LocalPath"] = @"C:\Users\Administrator",
                    ["LastUseTime"] = "20250101120000.000000+000",
                    ["Special"] = false,
                    ["Loaded"] = false
                },
                // NO elegible: solo 10 días inactivo (< 90)
                new Dictionary<string, object?>
                {
                    ["SID"] = "S-1-5-21-1000-2000-3000-1008",
                    ["LocalPath"] = @"C:\Users\reciente",
                    ["LastUseTime"] = "20261124120000.000000+000",
                    ["Special"] = false,
                    ["Loaded"] = false
                }
            });

        var fsMock = new Mock<IFileSystemAdapter>();
        fsMock.Setup(f => f.CalculateDirectorySizeSafely(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(500_000_000L);

        var deleterMock = new Mock<IUserProfileDeleter>();
        var auditMock = new Mock<IMaintenanceAuditLogger>();

        var service = new LocalCleanupService(
            fsMock.Object,
            wmiMock.Object,
            deleterMock.Object,
            auditMock.Object,
            () => FixedNow);

        var eligible = await service.GetInactiveUserProfilesAsync(DummyTarget, minInactiveDays: 90);
        eligible.Should().ContainSingle(p => p.Sid == "S-1-5-21-1000-2000-3000-1005");

        // DryRun nunca debe llamar al deleter
        var dryReport = await service.DeleteInactiveProfilesAsync(
            DummyTarget,
            ["S-1-5-21-1000-2000-3000-1005"],
            minInactiveDays: 90,
            dryRun: true);
        dryReport.ProfilesDeleted.Should().Be(1);
        deleterMock.Verify(d => d.DeleteProfileBySidAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

        // Ejecución real: si alguien fuerza el SID de un perfil Loaded=True o Admin (-500), se rechaza
        var realReport = await service.DeleteInactiveProfilesAsync(
            DummyTarget,
            ["S-1-5-21-1000-2000-3000-1005", "S-1-5-21-1000-2000-3000-1006", "S-1-5-21-1000-2000-3000-500"],
            minInactiveDays: 90,
            dryRun: false);

        realReport.ProfilesDeleted.Should().Be(1);
        realReport.Results.Should().ContainSingle(r => r.Sid == "S-1-5-21-1000-2000-3000-1005" && r.Deleted);
        realReport.Results.Should().Contain(r => r.Sid == "S-1-5-21-1000-2000-3000-1006" && !r.Deleted && r.ErrorMessage != null);
        realReport.Results.Should().Contain(r => r.Sid == "S-1-5-21-1000-2000-3000-500" && !r.Deleted && r.ErrorMessage != null);

        deleterMock.Verify(d => d.DeleteProfileBySidAsync("S-1-5-21-1000-2000-3000-1005", @"C:\Users\antiguo.usuario", It.IsAny<CancellationToken>()), Times.Once);
        deleterMock.Verify(d => d.DeleteProfileBySidAsync("S-1-5-21-1000-2000-3000-1006", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        deleterMock.Verify(d => d.DeleteProfileBySidAsync("S-1-5-21-1000-2000-3000-500", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void ProfileDeletionCode_MustNeverUseDirectoryDelete()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PCHealth.sln")))
        {
            dir = dir.Parent;
        }

        dir.Should().NotBeNull();
        var profileDeleterFile = Path.Combine(dir!.FullName, "src", "PCHealth.Infrastructure.Local", "Adapters", "IUserProfileDeleter.cs");
        var cleanupServiceFile = Path.Combine(dir.FullName, "src", "PCHealth.Infrastructure.Local", "Services", "LocalCleanupService.cs");

        File.ReadAllText(profileDeleterFile).Should().NotContain("Directory.Delete");
        File.ReadAllText(cleanupServiceFile).Should().NotContain("Directory.Delete");
    }
}
