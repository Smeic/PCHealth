using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;

namespace PCHealth.Infrastructure.Local.Adapters;

/// <summary>
/// Abstracción segura para eliminar perfiles de usuario exclusivamente mediante
/// Win32_UserProfile.DeleteInstance o userenv.dll (DeleteProfileW).
/// PROHIBIDO eliminar carpetas de C:\Users manualmente.
/// </summary>
public interface IUserProfileDeleter
{
    Task DeleteProfileBySidAsync(string sid, string? localPath, CancellationToken cancellationToken = default);
}

public sealed partial class WmiUserProfileDeleter : IUserProfileDeleter
{
    public Task DeleteProfileBySidAsync(string sid, string? localPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sid);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 1. Intento principal vía WMI Win32_UserProfile.Delete() verificando Special=False y Loaded=False
            var escapedSid = sid.Replace("'", "''", StringComparison.Ordinal);
            var query = new ObjectQuery($"SELECT * FROM Win32_UserProfile WHERE SID = '{escapedSid}'");
            using var searcher = new ManagementObjectSearcher(new ManagementScope(@"root\cimv2"), query);
            using var results = searcher.Get();

            foreach (var item in results)
            {
                using var profileObj = item as ManagementObject;
                if (profileObj is null)
                {
                    continue;
                }

                var isSpecial = profileObj["Special"] is bool s && s;
                var isLoaded = profileObj["Loaded"] is bool l && l;
                if (isSpecial || isLoaded)
                {
                    throw new InvalidOperationException(
                        $"Bloqueo de seguridad: el perfil '{sid}' tiene Special={isSpecial} o Loaded={isLoaded} y no puede eliminarse.");
                }

                try
                {
                    profileObj.Delete();
                    return;
                }
                catch (ManagementException)
                {
                    // Fallback documentado a API nativa DeleteProfileW de userenv.dll
                    if (!DeleteProfileW(sid, localPath, null))
                    {
                        var win32Error = Marshal.GetLastWin32Error();
                        throw new Win32Exception(win32Error, $"DeleteProfileW falló para el SID '{sid}' (código {win32Error}).");
                    }

                    return;
                }
            }

            throw new InvalidOperationException($"No se encontró el perfil '{sid}' en Win32_UserProfile.");
        }, cancellationToken);
    }

    [LibraryImport("userenv.dll", EntryPoint = "DeleteProfileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteProfileW(string lpSidString, string? lpProfilePath, string? lpComputerName);
}
