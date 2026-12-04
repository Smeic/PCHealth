using System.Text;
using FluentAssertions;
using PCHealth.Core.Models.Fleet;
using PCHealth.Infrastructure.Remote.Services;
using Xunit;

namespace PCHealth.Tests.RemoteInfrastructure;

public sealed class JsonMachineInventoryStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "PCHealthTests", Guid.NewGuid().ToString("N"));
    private string StoragePath => Path.Combine(_tempDir, "machines.json");

    [Fact]
    public async Task UpsertAndRemove_PersistsNormalizedMachines()
    {
        using var store = new JsonMachineInventoryStore(StoragePath);

        var machine = new MachineTarget(Guid.Empty, " PC-01.corp.local ", " Contabilidad 01 ", 5443, " Finanzas ");
        await store.UpsertAsync(machine);

        var loaded = await store.GetAllAsync();
        loaded.Should().ContainSingle();
        loaded[0].Hostname.Should().Be("PC-01.corp.local");
        loaded[0].DisplayName.Should().Be("Contabilidad 01");
        loaded[0].Group.Should().Be("Finanzas");

        await store.RemoveAsync(loaded[0].Id);
        (await store.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Upsert_RejectsInvalidHostnameOrPort()
    {
        using var store = new JsonMachineInventoryStore(StoragePath);

        var badHost = new MachineTarget(Guid.NewGuid(), "http://bad host", "Bad", 5443);
        var actBadHost = () => store.UpsertAsync(badHost);
        await actBadHost.Should().ThrowAsync<ArgumentException>();

        var badPort = new MachineTarget(Guid.NewGuid(), "PC-01", "PC 01", 70000);
        var actBadPort = () => store.UpsertAsync(badPort);
        await actBadPort.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task ImportFromCsv_HandlesSemicolonsDuplicatesUpdatesAndValidationErrors()
    {
        using var store = new JsonMachineInventoryStore(StoragePath);
        await store.UpsertAsync(new MachineTarget(Guid.NewGuid(), "PC-EXIST.corp", "Nombre antiguo", 5443, "IT"));

        var csv = """
            Hostname;DisplayName;Group;AgentPort;Notes
            PC-01.corp;Recepción 01;Recepción;5443;"Planta baja; turno mañana"
            pc-01.corp;Duplicado en archivo;Recepción;5443;
            PC-EXIST.corp;Nombre actualizado;Sistemas;6443;Actualizado desde CSV
            bad host;Inválido;IT;5443;
            PC-02.corp;Puerto malo;IT;99999;
            """;

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var result = await store.ImportFromCsvAsync(stream);

        result.AddedCount.Should().Be(1);
        result.UpdatedCount.Should().Be(1);
        result.SkippedDuplicateCount.Should().Be(1);
        result.Errors.Should().HaveCount(2);
        result.Errors.Select(e => e.LineNumber).Should().ContainInOrder(5, 6);

        var all = await store.GetAllAsync();
        all.Should().HaveCount(2);
        all.Should().Contain(m => m.Hostname == "PC-01.corp" && m.Notes == "Planta baja; turno mañana");
        all.Should().Contain(m => m.Hostname == "PC-EXIST.corp" && m.DisplayName == "Nombre actualizado" && m.AgentPort == 6443);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
