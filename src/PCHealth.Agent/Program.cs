using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.Extensions.Options;
using PCHealth.Agent;
using PCHealth.Agent.Endpoints;
using PCHealth.Infrastructure.Local;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService(options =>
{
    options.ServiceName = "PCHealthAgent";
});

var agentOptions = builder.Configuration.GetSection(AgentOptions.SectionName).Get<AgentOptions>() ?? new AgentOptions();
builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection(AgentOptions.SectionName));

var auditDir = string.IsNullOrWhiteSpace(agentOptions.AuditLogDirectory)
    ? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "PCHealth",
        "Agent",
        "logs")
    : agentOptions.AuditLogDirectory;

builder.Services.AddPCHealthLocalServices(auditDir);

if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme)
        .AddNegotiate();
}

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(HealthEndpoints.OperatorPolicyName, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(context =>
        {
            if (context.Resource is not HttpContext httpContext)
            {
                return false;
            }

            var currentOptions = httpContext.RequestServices
                .GetRequiredService<IOptionsMonitor<AgentOptions>>()
                .CurrentValue;

            return string.IsNullOrWhiteSpace(currentOptions.AuthorizedRole)
                || context.User.IsInRole(currentOptions.AuthorizedRole);
        });
    });
});

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapSystemInfoEndpoints();
app.MapSoftwareEndpoints();
app.MapWindowsUpdateEndpoints();
app.MapCleanupEndpoints();

app.Run();

public partial class Program;
