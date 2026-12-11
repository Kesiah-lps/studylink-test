using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using StudyLink.Api;
using StudyLink.Data;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------
//  Base de données : le moteur se choisit dans appsettings.json
//    "Database": { "Provider": "Sqlite" | "SqlServer" | "PostgreSQL" | "MySql" }
//    "ConnectionStrings": { "StudyLink": "..." }
// ---------------------------------------------------------------------
var provider = builder.Configuration["Database:Provider"] ?? "Sqlite";
var connectionString = builder.Configuration.GetConnectionString("StudyLink")
    ?? throw new InvalidOperationException("ConnectionStrings:StudyLink manquante dans appsettings.json");

// Render (et d'autres hébergeurs) donnent l'adresse PostgreSQL sous forme d'URL :
//   postgresql://user:motdepasse@hote:5432/base  → on la convertit au format Npgsql
if (connectionString.StartsWith("postgres://") || connectionString.StartsWith("postgresql://"))
{
    var uri = new Uri(connectionString);
    var userInfo = uri.UserInfo.Split(':', 2);
    connectionString = $"Host={uri.Host};Port={(uri.Port > 0 ? uri.Port : 5432)};Database={uri.AbsolutePath.TrimStart('/')};" +
                       $"Username={Uri.UnescapeDataString(userInfo[0])};Password={(userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "")};" +
                       "SSL Mode=Prefer";
    provider = "PostgreSQL";
}

// Render impose le port d'écoute via la variable d'environnement PORT
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port)) builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

builder.Services.AddDbContext<StudyLinkContext>(options =>
{
    switch (provider.Trim().ToLowerInvariant())
    {
        case "sqlite":
            options.UseSqlite(connectionString);
            break;
        case "sqlserver":
            options.UseSqlServer(connectionString);
            break;
        case "postgresql":
        case "postgres":
            options.UseNpgsql(connectionString);
            break;
        case "mysql":
        case "mariadb":
            options.UseMySQL(connectionString);
            break;
        default:
            throw new InvalidOperationException($"Database:Provider inconnu : « {provider} » (Sqlite, SqlServer, PostgreSQL ou MySql)");
    }
});

// ---------------------------------------------------------------------
//  Connexion des étudiants : cookie de session (HttpOnly)
// ---------------------------------------------------------------------
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "studylink_auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.ExpireTimeSpan = TimeSpan.FromDays(14);
        o.SlidingExpiration = true;
        // C'est une API : on répond 401/403 au lieu de rediriger vers une page de login
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
    });
builder.Services.AddAuthorization();

// Derrière un reverse proxy (Apache / Nginx / IIS) : récupérer le vrai schéma https et l'IP du client
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
#pragma warning disable CS0618, ASPDEPR005 // KnownNetworks est marqué obsolète en .NET 10 mais reste fonctionnel
    o.KnownNetworks.Clear();
#pragma warning restore CS0618, ASPDEPR005
    o.KnownProxies.Clear();
});

// Fuseau horaire des créneaux (par défaut : Paris)
var tz = builder.Configuration["TimeZone"] ?? "Europe/Paris";
try { Clock.Zone = TimeZoneInfo.FindSystemTimeZoneById(tz); }
catch (TimeZoneNotFoundException) { Clock.Zone = TimeZoneInfo.Local; }

// Suppression automatique des créneaux passés depuis plus de 7 jours (Data/NettoyageSeances.cs)
builder.Services.AddHostedService<NettoyageSeances>();

var app = builder.Build();

app.UseForwardedHeaders();

// Si le site est publié dans un sous-dossier (ex. https://serveur.ecole.fr/studylink), mettre "PathBase": "/studylink"
var pathBase = builder.Configuration["PathBase"];
if (!string.IsNullOrWhiteSpace(pathBase)) app.UsePathBase(pathBase);

// ---------------------------------------------------------------------
//  Création des tables au démarrage + données de démo si la base est vide
// ---------------------------------------------------------------------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<StudyLinkContext>();
    db.Database.EnsureCreated();
    if (app.Configuration.GetValue("Demo:Seed", true))
        await DemoData.SeedAsync(db);
}

app.UseDefaultFiles();   // "/" → wwwroot/index.html
// Pages HTML, CSS, JS (dossier wwwroot).
// « no-cache » : le navigateur revérifie chaque fichier à chaque visite (réponse 304 rapide s'il n'a pas changé),
// pour que les mises à jour du site soient prises en compte tout de suite, sans Ctrl+F5.
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
});

app.UseAuthentication();
app.UseAuthorization();

app.MapStudyLinkApi();   // routes /api/... (Api/ApiEndpoints.cs)

app.Run();
