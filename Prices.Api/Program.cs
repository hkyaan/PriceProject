using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Prices.Domain;
using Prices.Front;
using Prices.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// База SQLite: по умолчанию App_Data/prices.db рядом с приложением.
var databasePath = builder.Configuration["DatabasePath"] ??
    Path.Combine(builder.Environment.ContentRootPath, "App_Data", "prices.db");
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
builder.Services.AddDbContext<PricesDb>(options =>
    options.UseSqlite(new SqliteConnectionStringBuilder { DataSource = databasePath, ForeignKeys = true }.ToString()));

builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped<IPriceRepository, PriceRepository>();
builder.Services.AddScoped<IRepository<PriceRecord>>(s => s.GetRequiredService<IPriceRepository>());
builder.Services.AddScoped<CsvPriceImporter>();
builder.Services.AddSingleton(new SemaphoreSlim(1, 1));

builder.Services.AddControllersWithViews();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.LoginPath = "/login";
    options.Cookie.SameSite = SameSiteMode.Strict;
    // Для API возвращаем коды 401/403, а не перенаправление на страницу входа.
    options.Events.OnRedirectToLogin = context => Reject(context, StatusCodes.Status401Unauthorized);
    options.Events.OnRedirectToAccessDenied = context => Reject(context, StatusCodes.Status403Forbidden);
});
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddScoped<ApiClient>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PricesDb>();
    await db.Database.MigrateAsync();
    // Пустая база заполняется ценами Росстата за 2022–2025 годы.
    if (app.Configuration.GetValue("SeedData", true))
        await RosstatSeeder.SeedAsync(db, CancellationToken.None);
}

app.UseRequestLocalization("ru-RU");
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapControllers();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();

static Task Reject(Microsoft.AspNetCore.Authentication.RedirectContext<CookieAuthenticationOptions> context, int status)
{
    if (context.Request.Path.StartsWithSegments("/api"))
        context.Response.StatusCode = status;
    else
        context.Response.Redirect(context.RedirectUri);
    return Task.CompletedTask;
}
