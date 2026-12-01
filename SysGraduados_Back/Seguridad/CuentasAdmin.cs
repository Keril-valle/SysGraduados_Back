using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.AspNetCore.Identity;
using SysGraduados_Back.Importaciones;

namespace SysGraduados_Back.Seguridad;

internal sealed record CuentaAdmin(int IdUsuario, string Usuario, string Hash, string Rol, bool Activo);
public sealed record IdentidadAdmin(int IdUsuario, string Usuario, string Rol);

internal sealed class CuentasAdmin(EtlSql sql, TimeProvider reloj)
{
    public const string Rol = "Admin";
    private readonly PasswordHasher<string> contrasenas = new();
    private static readonly string HashSimulado = new PasswordHasher<string>().HashPassword("admin",
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    private static readonly TimeSpan Ventana = TimeSpan.FromMinutes(15);

    public static IdentidadAdmin Identidad(ClaimsPrincipal usuario) =>
        new(int.Parse(usuario.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture),
            usuario.Identity!.Name!, usuario.FindFirstValue(ClaimTypes.Role)!);

    public static string? Normalizar(string? usuario)
    {
        if (usuario is null || usuario.Length > 128)
            return null;
        var clave = usuario.Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant();
        return clave.Length is > 0 and <= 128 && clave.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '@')
            ? clave : null;
    }

    public async Task<bool> AprovisionarAsync(string usuario, string contrasena, CancellationToken ct)
    {
        var normalizado = Normalizar(usuario) ?? throw new ArgumentException("Identificador de usuario inválido.");
        if (contrasena.Length is < 15 or > 256)
            throw new ArgumentException("Usá una contraseña de 15 a 256 caracteres.");
        var hash = contrasenas.HashPassword(normalizado, contrasena);
        await using var conexion = await sql.Conectar(ct);
        return await conexion.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.usuario_administrativo (usuario, usuario_normalizado, hash_contrasena, rol, activo)
            SELECT @usuario,@normalizado,@hash,'Admin',1
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.usuario_administrativo WITH (UPDLOCK,HOLDLOCK)
                WHERE usuario_normalizado=@normalizado
            );
            """, new { usuario = usuario.Trim(), normalizado, hash }, cancellationToken: ct)) == 1;
    }

    public async Task<bool> DesactivarAsync(string usuario, CancellationToken ct)
    {
        var normalizado = Normalizar(usuario) ?? throw new ArgumentException("Identificador de usuario inválido.");
        await using var conexion = await sql.Conectar(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var id = await conexion.QuerySingleOrDefaultAsync<int?>(new CommandDefinition("""
            UPDATE dbo.usuario_administrativo SET activo=0
            OUTPUT inserted.id_usuario
            WHERE usuario_normalizado=@normalizado AND activo=1;
            """, new { normalizado }, transaccion, cancellationToken: ct));
        if (id is null)
            return false;
        await conexion.ExecuteAsync(new CommandDefinition("DELETE dbo.sesion_administrativa WHERE id_usuario=@id;",
            new { id }, transaccion, cancellationToken: ct));
        await transaccion.CommitAsync(ct);
        return true;
    }

    public async Task<(IdentidadAdmin? Cuenta, int? Reintentar)> AutenticarAsync(string? usuario, string? contrasena,
        string origen, CancellationToken ct)
    {
        var normalizado = Normalizar(usuario);
        var ahora = reloj.GetUtcNow();
        await using var conexion = await sql.Conectar(ct);
        var desde = ahora - Ventana;
        var porOrigen = Clave("origen:" + origen);
        var porUsuario = Clave("usuario:" + (normalizado ?? "!"));
        var limiteOrigen = await ReservarAsync(conexion, porOrigen, 60, ahora, desde, ct);
        if (!limiteOrigen.Permitido)
            return (null, Segundos(limiteOrigen.Inicio, ahora));

        // Borrar ventanas vencidas en lotes pequeños, sin prolongar el bloqueo de cada clave.
        await conexion.ExecuteAsync(new CommandDefinition(
            "DELETE TOP(32) dbo.intento_login WHERE inicio_utc < @desde;", new { desde }, cancellationToken: ct));
        var limiteUsuario = await ReservarAsync(conexion, porUsuario, 5, ahora, desde, ct);
        if (!limiteUsuario.Permitido)
            return (null, Segundos(limiteUsuario.Inicio, ahora));

        var cuenta = await conexion.QuerySingleOrDefaultAsync<CuentaAdmin>(new CommandDefinition("""
            SELECT id_usuario AS IdUsuario, usuario, hash_contrasena AS Hash, rol, activo
            FROM dbo.usuario_administrativo WHERE usuario_normalizado=@normalizado;
            """, new { normalizado }, cancellationToken: ct));
        var formatoValido = contrasena is { Length: > 0 and <= 256 };
        var hash = cuenta is { Activo: true } ? cuenta.Hash : HashSimulado;
        var resultado = contrasenas.VerifyHashedPassword(normalizado ?? "", hash, formatoValido ? contrasena! : "");
        if (!formatoValido || cuenta is not { Activo: true } || resultado == PasswordVerificationResult.Failed)
            return (null, null);

        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.intento_login SET intentos=intentos-1
            WHERE clave=@porUsuario AND inicio_utc=@inicio AND intentos>0;
            """, new { porUsuario, inicio = limiteUsuario.Inicio }, cancellationToken: ct));
        return (new(cuenta.IdUsuario, cuenta.Usuario, cuenta.Rol), null);
    }

    private static string Clave(string valor) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));
    private static int Segundos(DateTimeOffset inicio, DateTimeOffset ahora) =>
        Math.Max(1, (int)Math.Ceiling((inicio + Ventana - ahora).TotalSeconds));

    private sealed record Reserva(bool Permitido, DateTimeOffset Inicio);

    private static async Task<Reserva> ReservarAsync(System.Data.Common.DbConnection conexion, string clave, int maximo,
        DateTimeOffset ahora, DateTimeOffset desde, CancellationToken ct)
    {
        await using var tx = await conexion.BeginTransactionAsync(ct);
        var reserva = await conexion.QuerySingleAsync<Reserva>(new CommandDefinition("""
            DECLARE @inicio datetimeoffset(7), @intentos int=0;
            SELECT @inicio=inicio_utc,@intentos=intentos FROM dbo.intento_login WITH (UPDLOCK,HOLDLOCK) WHERE clave=@clave;
            IF @inicio IS NULL
            BEGIN
                SET @inicio=@ahora;
                INSERT dbo.intento_login(clave,inicio_utc,intentos) VALUES(@clave,@inicio,1);
            END
            ELSE IF @inicio<=@desde
            BEGIN
                SET @inicio=@ahora;
                SET @intentos=0;
                UPDATE dbo.intento_login SET inicio_utc=@inicio,intentos=1 WHERE clave=@clave;
            END
            ELSE IF @intentos<@maximo
                UPDATE dbo.intento_login SET intentos=intentos+1 WHERE clave=@clave;
            SELECT CONVERT(bit,CASE WHEN @intentos<@maximo THEN 1 ELSE 0 END) AS Permitido,@inicio AS Inicio;
            """, new { clave = new DbString { Value = clave, IsAnsi = true, IsFixedLength = true, Length = 64 },
                maximo, ahora, desde }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return reserva;
    }
}
