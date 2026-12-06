# Modelo de datos 035

Migración `AgregarNotificaciones` (solo aditiva).

**dbo.Notificaciones**: `Id`, `UsuarioId` (FK AspNetUsers, cascada), `Tipo` nvarchar(20), `Titulo` nvarchar(80), `Texto` nvarchar(200), `PedidoId` null (sin FK), `CreadaUtc`, `LeidaUtc` null.
Índices: único `(PedidoId, Tipo)` filtrado a `PedidoId IS NOT NULL`; `(UsuarioId, CreadaUtc)`; `(UsuarioId)` filtrado a `LeidaUtc IS NULL`.

**dbo.SuscripcionesPush**: `Id`, `UsuarioId` (FK, cascada), `Endpoint` nvarchar(1000), `EndpointHash` char(64), `P256dh` nvarchar(100), `Auth` nvarchar(50), `ActualizadaUtc`.
Índices: único `(EndpointHash)`; `(UsuarioId, ActualizadaUtc)`.
