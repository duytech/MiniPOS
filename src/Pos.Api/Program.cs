using Pos.Api;
using Pos.Application;
using Pos.Application.Orders;
using Pos.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
var pricingOptions = builder.Configuration.GetSection(PricingOptions.SectionName).Get<PricingOptions>()
    ?? throw new InvalidOperationException($"The '{PricingOptions.SectionName}' configuration section is missing.");
builder.Services.AddSingleton(pricingOptions);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Development always migrates; elsewhere (the Docker image) only when Database:MigrateOnStartup is true.
var isMigrateOnStartup = app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Database:MigrateOnStartup");
if (isMigrateOnStartup)
{
    await app.Services.MigrateDatabaseAsync();
}

app.MapControllers();

await app.RunAsync();

// WebApplicationFactory<Program> in the integration tests needs a public Program type; nothing constructs it.
public partial class Program
{
    protected Program()
    {
    }
}
