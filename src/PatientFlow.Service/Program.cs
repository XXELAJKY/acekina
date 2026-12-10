using Microsoft.Extensions.Hosting.WindowsServices;
using PatientFlow.Core;
using PatientFlow.Service.Api;
using PatientFlow.Service.Services;

// PatientFlow Čakáreň – Windows služba: číta XML z NIS, drží stav vyvolaní, REST API, webová konzola, heartbeat.
var options = new WebApplicationOptions
{
    Args = args,
    // pri behu ako služba je pracovný adresár C:\Windows\System32
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : default,
};
var builder = WebApplication.CreateBuilder(options);
builder.Host.UseWindowsService(o => o.ServiceName = "PatientFlow");

var dataDir = builder.Configuration["PatientFlow:DataDir"];
var paths = string.IsNullOrWhiteSpace(dataDir) ? DataPaths.Default() : new DataPaths(dataDir);
paths.EnsureCreated();
var store = new Store(paths.Database);

if (!store.HasSettings())
{
    // prvé spustenie: ak je na PC stará ACekarna a inštalátor ju nemigroval, prevezmeme aspoň nastavenia
    var settings = new AppSettings { ApiKey = AppSettings.NewApiKey(), SiteName = Environment.MachineName };
    var legacy = Migrator.FindLegacyIni(builder.Configuration["PatientFlow:LegacyDir"]);
    if (legacy is not null)
    {
        try { CekarnaIni.Load(legacy).ApplyTo(settings); }
        catch { /* poškodený INI – ostanú predvolené hodnoty */ }
    }
    store.SaveSettings(settings);
}

var startup = store.GetSettings();
builder.WebHost.ConfigureKestrel(k =>
{
    if (startup.AllowRemote) k.ListenAnyIP(startup.ConsolePort);
    else k.ListenLocalhost(startup.ConsolePort);
});

builder.Services.AddSingleton(paths);
builder.Services.AddSingleton(store);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AppState>();
builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton<CallService>();
builder.Services.AddSingleton<StatusBuilder>();
builder.Services.AddSingleton<SlideConverter>();
builder.Services.AddSingleton<NisWatcher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<NisWatcher>());
builder.Services.AddSingleton<MediaLibrary>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MediaLibrary>());
builder.Services.AddSingleton<ImportWatcher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ImportWatcher>());
builder.Services.AddHostedService<DisplayTicker>();
builder.Services.AddHostedService<HeartbeatService>();
builder.Services.AddHostedService<MaintenanceService>();
builder.Services.AddHostedService<PlayerSupervisor>();
builder.Services.AddHttpClient("central", c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
});
if (OperatingSystem.IsWindows())
    builder.Logging.AddEventLog();

var app = builder.Build();

app.UseMiddleware<ApiKeyMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapPatientFlowApi();

var state = app.Services.GetRequiredService<AppState>();
// prehrávač si odtiaľto zistí adresu služby (port sa dá zmeniť v konzole)
try
{
    File.WriteAllText(Path.Combine(paths.Root, "endpoint.json"),
        System.Text.Json.JsonSerializer.Serialize(new { url = $"http://localhost:{startup.ConsolePort}" }));
}
catch (Exception ex)
{
    app.Logger.LogWarning("endpoint.json sa nedá zapísať: {Msg}", ex.Message);
}
state.LogEvent("service", "info", $"Služba spustená, verzia {AppState.Version}.");
app.Lifetime.ApplicationStopping.Register(() => state.LogEvent("service", "info", "Služba sa zastavuje."));

app.Run();

public partial class Program;
