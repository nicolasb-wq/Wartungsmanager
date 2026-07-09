// AP 0.2 Schritt 3: minimale API mit /health.
// Auth (AP 2.1), DbContext-Registrierung und Controller kommen phasenweise dazu —
// die auskommentierten Blöcke zeigen die vorgesehene Verdrahtung aus AP 1.2.

using Wm.Infrastructure.Tenancy;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddSingleton<TenantScopeRunner>();

// builder.Services.AddDbContext<WmDbContext>((sp, opt) => opt
//     .UseNpgsql(builder.Configuration.GetConnectionString("App"))   // User: wm_app!
//     .AddInterceptors(
//         sp.GetRequiredService<TenantTransactionInterceptor>(),
//         sp.GetRequiredService<TenantSaveChangesInterceptor>()));

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();
