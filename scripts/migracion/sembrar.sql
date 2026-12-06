-- Datos de prueba ficticios, sobre el esquema AgregarListaDeseos (HU-43).
SET NOCOUNT ON; SET XACT_ABORT ON; SET QUOTED_IDENTIFIER ON;
DECLARE @u uniqueidentifier = '11111111-1111-1111-1111-111111111111',
        @u2 uniqueidentifier = '22222222-2222-2222-2222-222222222222',
        @d uniqueidentifier = '33333333-3333-3333-3333-333333333333',
        @p uniqueidentifier = '44444444-4444-4444-4444-444444444444',
        @v uniqueidentifier = '55555555-5555-5555-5555-555555555555',
        @o uniqueidentifier = '66666666-6666-6666-6666-666666666666',
        @t datetimeoffset = '2026-11-01T12:00:00+00:00';
INSERT dbo.AspNetUsers (Id, FechaCreacionUtc, UserName, Email, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
VALUES (@u, @t, 'ana@ejemplo.test', 'ana@ejemplo.test', 0, 0, 0, 0, 0), (@u2, @t, 'eva@ejemplo.test', 'eva@ejemplo.test', 0, 0, 0, 0, 0);
INSERT dbo.ProductosBase (Id, PrintfulProductoId, Nombre, Tipo) VALUES (@p, 71, N'Playera de prueba', 'T-SHIRT');
INSERT dbo.Disenos (Id, Nombre, Slug, Estado, CreadoUtc, ActualizadoUtc) VALUES (@d, N'Lobo de prueba', 'lobo-prueba', 'Publicado', @t, @t);
INSERT dbo.Variantes (Id, ProductoBaseId, PrintfulVarianteId, Color, CodigoColor, Talla, CostoBaseUsd, Activa) VALUES (@v, @p, 7000, 'Black', '#111111', 'M', 10, 1);
INSERT dbo.DisenosVariantes (DisenoId, VarianteId) VALUES (@d, @v);
INSERT dbo.ListaDeseos (UsuarioId, DisenoId, CreadoUtc) VALUES (@u, @d, @t);
INSERT dbo.Pedidos (Id, UsuarioId, Estado, ClaveIdempotencia, HuellaCuerpo, SubtotalMxn, EnvioMxn, TotalMxn, MetodoEnvioId, MetodoEnvioNombre, DiasEnvioMin, DiasEnvioMax,
                    DestinatarioNombre, Telefono, Calle, Ciudad, EstadoDomicilio, CodigoPostal, CreadoUtc, ActualizadoUtc)
VALUES (@o, @u, 'Pagado', 'demo-hu43', REPLICATE('a', 64), 299, 99, 398, 'STANDARD', N'Estándar', 3, 7, N'Persona Ficticia', '5500000000', N'Calle Falsa 1', 'CDMX', 'CDMX', '01000', @t, @t);
INSERT dbo.LineasPedido (Id, PedidoId, DisenoId, VarianteId, Cantidad, PrecioUnitarioMxn) VALUES (NEWID(), @o, @d, @v, 1, 299);
