# Plan 032
- **Dominio** (`Pedidos.cs`): `SeguimientoEnvio` (hijo de `Pedido`, constructor público para EF) y `Pedido.RegistrarEnvio(DatosEnvio, ahora)` → `Registrado | Repetido | Ignorado`. Saneo de URL/campos ahí.
- **Aplicación**: `ManejadorEnvioPrintful : IManejadorEventoProveedor` (tipo `shipment_sent`); localiza por `external_id` (Guid formato N); hasta 3 intentos si `GuardarAsync` devuelve `false` (concurrencia), luego lanza → HU-22 marca `Fallido` y Printful reintenta. Registra tipo, id del evento y resultado.
- **Infraestructura**: tabla `SeguimientosEnvio` (FK cascada a `Pedidos`, índice único `(PedidoId, EnvioIdExterno)`), migración aditiva `AgregarSeguimientosEnvio`; `GuardarAsync` trata la violación única de un seguimiento nuevo como conflicto (`false`); los `Obtener*` incluyen `Seguimientos`.
- **Api/contrato**: `PedidoDto.Envios` (`SeguimientoEnvioDto`), `specs/028-pedidos/contratos/openapi.yaml` actualizado antes del código; HU-22 no se toca.
- Sin dependencias nuevas.
