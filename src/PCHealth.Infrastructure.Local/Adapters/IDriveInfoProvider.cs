namespace PCHealth.Infrastructure.Local.Adapters;

public sealed record RawDriveSnapshot(
    string Name,
    string VolumeLabel,
    string DriveFormat,
    string DriveType,
    bool IsReady,
    long TotalSizeBytes,
    long AvailableFreeSpaceBytes);

public interface IDriveInfoProvider
{
    IReadOnlyList<RawDriveSnapshot> GetDrives();
}

public sealed class SystemDriveInfoProvider : IDriveInfoProvider
{
    public IReadOnlyList<RawDriveSnapshot> GetDrives()
    {
        var list = new List<RawDriveSnapshot>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                {
                    list.Add(new RawDriveSnapshot(
                        drive.Name,
                        string.Empty,
                        string.Empty,
                        drive.DriveType.ToString(),
                        false,
                        0,
                        0));
                    continue;
                }

                list.Add(new RawDriveSnapshot(
                    drive.Name,
                    drive.VolumeLabel,
                    drive.DriveFormat,
                    drive.DriveType.ToString(),
                    true,
                    drive.TotalSize,
                    drive.AvailableFreeSpace));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Omitir unidades temporalmente inaccesibles sin abortar la lectura de las demás.
            }
        }

        return list;
    }
}
