using Microsoft.AspNetCore.DataProtection;
using MSRulesEngine.Demo.Studio;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.AddProblemDetails();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.ConfigureHttpJsonOptions(options => StudioJson.Configure(options.SerializerOptions));
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 256 * 1024);
builder.Services.AddSingleton<IStudioRepository>(services =>
{
    var storagePath = services.GetRequiredService<IConfiguration>()["Studio:StoragePath"] ?? "App_Data/studio.json";
    return new JsonStudioRepository(Path.GetFullPath(storagePath, builder.Environment.ContentRootPath));
});

var app = builder.Build();
app.Services.GetRequiredService<IStudioRepository>();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();
app.MapStudioApi();

app.Run();

public partial class Program;
