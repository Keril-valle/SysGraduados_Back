using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using SysGraduados_Back.Seguridad;

var comandoAdmin = args.FirstOrDefault() is "--crear-admin" or "--desactivar-admin";
var builder = WebApplication.CreateBuilder(comandoAdmin ? [] : args);

// Add services to the container.

builder.Services.AddControllersWithViews(opciones =>
    opciones.InputFormatters.Insert(0, new SysGraduados_Back.Graduados.EntradaAltaGraduados()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<CuentasAdmin>();
builder.Services.AddSingleton<SesionesSql>();
var proteccion = builder.Services.AddDataProtection().SetApplicationName("SysGraduados");
if (builder.Configuration["Seguridad:DirectorioClaves"] is { Length: > 0 } directorioClaves)
    proteccion.PersistKeysToFileSystem(new DirectoryInfo(directorioClaves));
builder.Services.AddAntiforgery(opciones =>
{
    opciones.HeaderName = "X-CSRF-TOKEN";
    opciones.SuppressReadingTokenFromFormBody = true;
    opciones.Cookie.SecurePolicy = CookieSecurePolicy.Always;
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(opciones =>
{
    opciones.Cookie.Name = "__Secure-SysGraduados.Admin";
    opciones.Cookie.Path = "/api";
    opciones.Cookie.HttpOnly = true;
    opciones.Cookie.SameSite = SameSiteMode.Lax;
    opciones.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    opciones.ExpireTimeSpan = TimeSpan.FromHours(8);
    opciones.SlidingExpiration = false;
    opciones.Events.OnRedirectToLogin = contexto =>
    {
        contexto.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    opciones.Events.OnRedirectToAccessDenied = contexto =>
    {
        contexto.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
builder.Services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
    .Configure<SesionesSql, TimeProvider>((opciones, sesiones, reloj) =>
    {
        opciones.SessionStore = sesiones;
        opciones.TimeProvider = reloj;
    });
builder.Services.AddScoped<SysGraduados_Back.Graduados.RegistrarGraduados>();
builder.Services.AddScoped<SysGraduados_Back.Graduados.CatalogosAcademicos>();
builder.Services.AddScoped<SysGraduados_Back.Graduados.EditarExpedientes>();
builder.Services.AddScoped<SysGraduados_Back.Estadisticas.ConsultasEstadisticas>();
builder.Services.AddHttpClient<SysGraduados_Back.Graduados.ConsultaCedula>(cliente =>
{
    cliente.BaseAddress = new Uri("https://apis.gometa.org/");
    cliente.Timeout = TimeSpan.FromSeconds(7);
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    // Las rutas del proveedor incluyen una cédula.
    .RemoveAllLoggers();
builder.Services.AddSingleton<SysGraduados_Back.Importaciones.EtlSql>();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();
if (comandoAdmin)
{
    Environment.ExitCode = await ComandoAdmin.EjecutarAsync(app.Services.GetRequiredService<CuentasAdmin>(), args);
    await app.DisposeAsync();
    return;
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();


public partial class Program { }
