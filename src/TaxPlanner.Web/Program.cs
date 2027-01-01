using Microsoft.AspNetCore.DataProtection;
using TaxPlanner.Application;
using TaxPlanner.Infrastructure;
using TaxPlanner.Web.Infrastructure;
using TaxPlanner.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var repoRoot = FindRepoRoot(builder.Environment.ContentRootPath);
var rulesDir = builder.Configuration["TaxPlanner:RulesDir"] ?? Path.Combine(repoRoot, "rules");
var dataDir = Environment.GetEnvironmentVariable("TAXPLANNER_DATA_DIR")
    ?? builder.Configuration["TaxPlanner:DataDir"]
    ?? Path.Combine(repoRoot, "data");

// Composition root: Application use cases + Infrastructure adapters.
builder.Services.AddApplication();
builder.Services.AddInfrastructure(dataDir, rulesDir);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped(sp =>
    sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.Items[PersonContext.StoreKey] as DataStoreOptions
    ?? DataStoreOptions.Create(dataDir));
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(dataDir, "keys")))
    .SetApplicationName("TaxPlanner.Web");
builder.Services.AddHostedService<DatabaseInitializer>();
builder.Services.AddRazorPages();

// Bind strictly to loopback for private local use unless explicitly overridden.
if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls("http://127.0.0.1:5080");
}

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseStaticFiles();
app.UseRouting();
app.Use(PersonContext.SelectAsync);
app.UseAuthorization();
app.MapRazorPages();

await app.RunAsync();

static string FindRepoRoot(string startPath)
{
    var dir = Path.GetFullPath(startPath);
    while (!string.IsNullOrEmpty(dir))
    {
        if (Directory.Exists(Path.Combine(dir, "rules")) && File.Exists(Path.Combine(dir, "personal-tax-planner.slnx")))
            return dir;
        var parent = Directory.GetParent(dir)?.FullName;
        if (parent == dir) break;
        dir = parent ?? string.Empty;
    }
    return Path.GetFullPath(startPath);
}

// Expose Program class for WebApplicationFactory in integration tests.
public partial class Program;
