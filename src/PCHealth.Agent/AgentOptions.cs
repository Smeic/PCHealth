namespace PCHealth.Agent;

public sealed class AgentOptions
{
    public const string SectionName = "Agent";

    public int Port { get; set; } = 5443;

    /// <summary>
    /// Grupo o rol autorizado en dominio (por ejemplo, "DOMINIO\PCHealth-Admins" o "BUILTIN\Administrators").
    /// Si se deja vacío, solo se exige autenticación Windows válida.
    /// </summary>
    public string? AuthorizedRole { get; set; }

    public string? AuditLogDirectory { get; set; }
}
