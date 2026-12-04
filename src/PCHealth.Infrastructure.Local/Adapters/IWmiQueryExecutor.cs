using System.Management;

namespace PCHealth.Infrastructure.Local.Adapters;

public interface IWmiQueryExecutor
{
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(
        string wqlQuery,
        string scope = @"root\cimv2",
        CancellationToken cancellationToken = default);
}

public sealed class SystemManagementWmiQueryExecutor : IWmiQueryExecutor
{
    public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(
        string wqlQuery,
        string scope = @"root\cimv2",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wqlQuery);

        return Task.Run<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            var managementScope = new ManagementScope(scope);
            var query = new ObjectQuery(wqlQuery);
            using var searcher = new ManagementObjectSearcher(managementScope, query);
            using var results = searcher.Get();

            var rows = new List<IReadOnlyDictionary<string, object?>>();
            foreach (var obj in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var mo = obj as ManagementBaseObject;
                if (mo is null)
                {
                    continue;
                }

                var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in mo.Properties)
                {
                    dict[prop.Name] = prop.Value;
                }

                rows.Add(dict);
            }

            return rows;
        }, cancellationToken);
    }
}
