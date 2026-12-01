using System.Security.Cryptography;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using SysGraduados_Back.Importaciones;

namespace SysGraduados_Back.Seguridad;

internal sealed class CuentaDesactivadaException : Exception;

internal sealed class SesionesSql(EtlSql sql, TimeProvider reloj, IDataProtectionProvider proteccion) : ITicketStore
{
    private readonly IDataProtector protector = proteccion.CreateProtector("SysGraduados.Admin.Sesion.v1");

    public Task<string> StoreAsync(AuthenticationTicket ticket) => StoreAsync(ticket, CancellationToken.None);

    public async Task<string> StoreAsync(AuthenticationTicket ticket, CancellationToken ct)
    {
        var clave = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var id = CuentasAdmin.Identidad(ticket.Principal).IdUsuario;
        await using var conexion = await sql.Conectar(ct);
        var guardada = await conexion.QuerySingleAsync<int>(new CommandDefinition("""
            DELETE TOP(32) dbo.sesion_administrativa WHERE expira_utc<=@ahora;
            INSERT dbo.sesion_administrativa (id_sesion,id_usuario,ticket,expira_utc)
            SELECT @clave,id_usuario,@datos,@expira FROM dbo.usuario_administrativo WITH (HOLDLOCK)
            WHERE id_usuario=@id AND activo=1;
            SELECT @@ROWCOUNT;
            """, new { clave = ClaveSql(clave), id, datos = Serializar(ticket), expira = ticket.Properties.ExpiresUtc,
                ahora = reloj.GetUtcNow() }, cancellationToken: ct));
        if (guardada != 1)
            throw new CuentaDesactivadaException();
        return clave;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket) => RenewAsync(key, ticket, CancellationToken.None);

    public async Task RenewAsync(string key, AuthenticationTicket ticket, CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.sesion_administrativa SET ticket=@datos,expira_utc=@expira
            WHERE id_sesion=@clave AND id_usuario=@id AND expira_utc>@ahora;
            """, new { clave = ClaveSql(key), id = CuentasAdmin.Identidad(ticket.Principal).IdUsuario,
                datos = Serializar(ticket), expira = ticket.Properties.ExpiresUtc, ahora = reloj.GetUtcNow() },
            cancellationToken: ct));
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key) => RetrieveAsync(key, CancellationToken.None);

    public async Task<AuthenticationTicket?> RetrieveAsync(string key, CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        var datos = await conexion.QuerySingleOrDefaultAsync<byte[]>(new CommandDefinition("""
            SELECT s.ticket FROM dbo.sesion_administrativa s
            JOIN dbo.usuario_administrativo u ON u.id_usuario=s.id_usuario
            WHERE s.id_sesion=@clave AND s.expira_utc>@ahora AND u.activo=1 AND u.rol='Admin';
            """, new { clave = ClaveSql(key), ahora = reloj.GetUtcNow() }, cancellationToken: ct));
        if (datos is null)
            return null;
        try { return TicketSerializer.Default.Deserialize(protector.Unprotect(datos)); }
        catch (CryptographicException) { return null; }
    }

    public Task RemoveAsync(string key) => RemoveAsync(key, CancellationToken.None);

    public async Task RemoveAsync(string key, CancellationToken ct)
    {
        await using var conexion = await sql.Conectar(ct);
        await conexion.ExecuteAsync(new CommandDefinition(
            "DELETE dbo.sesion_administrativa WHERE id_sesion=@clave;", new { clave = ClaveSql(key) },
            cancellationToken: ct));
    }

    private static DbString ClaveSql(string clave) => new() { Value = clave, IsAnsi = true, IsFixedLength = true, Length = 64 };
    private byte[] Serializar(AuthenticationTicket ticket) => protector.Protect(TicketSerializer.Default.Serialize(ticket));
}
