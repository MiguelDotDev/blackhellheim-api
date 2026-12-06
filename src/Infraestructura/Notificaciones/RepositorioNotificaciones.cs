using System.Security.Cryptography;
using System.Text;
using BlackHellHeim.Aplicacion.Notificaciones;
using BlackHellHeim.Dominio.Notificaciones;
using BlackHellHeim.Infraestructura.Persistencia;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BlackHellHeim.Infraestructura.Notificaciones;

public sealed class RepositorioNotificaciones(ContextoBlackHellHeim contexto, TimeProvider reloj) : IRepositorioNotificaciones
{
    public async Task<bool> CrearAsync(Notificacion notificacion, CancellationToken cancelacion)
    {
        contexto.Notificaciones.Add(notificacion);
        try
        {
            await contexto.SaveChangesAsync(cancelacion);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            contexto.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<(IReadOnlyList<NotificacionDto> Elementos, int Total, int NoLeidas)> ListarAsync(
        Guid usuarioId, bool soloNoLeidas, int salto, int tamano, CancellationToken cancelacion)
    {
        var mias = contexto.Notificaciones.AsNoTracking().Where(n => n.UsuarioId == usuarioId);
        var noLeidas = await mias.CountAsync(n => n.LeidaUtc == null, cancelacion);
        var filtradas = soloNoLeidas ? mias.Where(n => n.LeidaUtc == null) : mias;
        var total = soloNoLeidas ? noLeidas : await mias.CountAsync(cancelacion);
        var elementos = await filtradas.OrderByDescending(n => n.CreadaUtc).ThenBy(n => n.Id).Skip(salto).Take(tamano)
            .Select(n => new NotificacionDto(n.Id, n.Tipo, n.Titulo, n.Texto, n.PedidoId, n.CreadaUtc, n.LeidaUtc))
            .ToListAsync(cancelacion);
        return (elementos, total, noLeidas);
    }

    public async Task<bool> LeerAsync(Guid usuarioId, Guid id, CancellationToken cancelacion)
    {
        var mia = contexto.Notificaciones.Where(n => n.Id == id && n.UsuarioId == usuarioId);
        var ahora = reloj.GetUtcNow();
        await mia.Where(n => n.LeidaUtc == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.LeidaUtc, ahora), cancelacion);
        return await mia.AnyAsync(cancelacion);
    }

    public Task LeerTodasAsync(Guid usuarioId, CancellationToken cancelacion)
    {
        var ahora = reloj.GetUtcNow();
        return contexto.Notificaciones.Where(n => n.UsuarioId == usuarioId && n.LeidaUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.LeidaUtc, ahora), cancelacion);
    }

    public async Task SuscribirAsync(Guid usuarioId, DestinoPush destino, CancellationToken cancelacion)
    {
        var (hash, ahora, candado) = (Hash(destino.Endpoint), reloj.GetUtcNow(), "push:" + usuarioId);
        for (var intento = 1; ; intento++)
        {
            try
            {
                // El candado por usuaria serializa sus altas (el máximo no se rebasa); el índice único arbitra entre cuentas.
                await contexto.Database.ExecuteSqlAsync($"""
                    SET XACT_ABORT ON;
                    BEGIN TRANSACTION;
                    DECLARE @r int;
                    EXEC @r = sp_getapplock @Resource = {candado}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
                    IF @r < 0 THROW 50000, 'No se obtuvo el candado de suscripciones.', 1;
                    UPDATE dbo.SuscripcionesPush SET UsuarioId = {usuarioId}, P256dh = {destino.P256dh}, Auth = {destino.Auth}, ActualizadaUtc = {ahora}
                    WHERE EndpointHash = {hash};
                    IF @@ROWCOUNT = 0
                        INSERT dbo.SuscripcionesPush (Id, UsuarioId, Endpoint, EndpointHash, P256dh, Auth, ActualizadaUtc)
                        VALUES ({Guid.NewGuid()}, {usuarioId}, {destino.Endpoint}, {hash}, {destino.P256dh}, {destino.Auth}, {ahora});
                    DELETE FROM dbo.SuscripcionesPush WHERE UsuarioId = {usuarioId} AND EndpointHash <> {hash} AND Id NOT IN
                        (SELECT TOP ({SuscripcionPush.Maximo - 1}) Id FROM dbo.SuscripcionesPush
                         WHERE UsuarioId = {usuarioId} AND EndpointHash <> {hash} ORDER BY ActualizadaUtc DESC, Id);
                    COMMIT;
                    """, cancelacion);
                return;
            }
            catch (SqlException e) when (e.Number is 2601 or 2627 or 1205 && intento < 5)
            {
                // Otra cuenta registró el mismo endpoint a la vez: la vuelta siguiente lo actualiza.
            }
        }
    }

    public Task DesuscribirAsync(Guid usuarioId, string endpoint, CancellationToken cancelacion)
    {
        var hash = Hash(endpoint);
        return contexto.SuscripcionesPush.Where(s => s.UsuarioId == usuarioId && s.EndpointHash == hash).ExecuteDeleteAsync(cancelacion);
    }

    public async Task<IReadOnlyList<DestinoPush>> ListarDestinosAsync(Guid usuarioId, CancellationToken cancelacion) =>
        await contexto.SuscripcionesPush.AsNoTracking().Where(s => s.UsuarioId == usuarioId)
            .Select(s => new DestinoPush(s.Endpoint, s.P256dh, s.Auth)).ToListAsync(cancelacion);

    private static string Hash(string endpoint) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));
}
