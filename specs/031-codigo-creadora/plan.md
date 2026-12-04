# Plan 031: Código de creadora (parte API)

**Rama**: `sprint/09` · **Spec**: [spec.md](spec.md) · **Investigación**: [research.md](research.md) · **Modelo**: [modelo-datos.md](modelo-datos.md) · **Contrato**: [contratos/openapi.yaml](contratos/openapi.yaml) y [contratos/cambios-028.md](contratos/cambios-028.md) · **Validación**: [quickstart.md](quickstart.md)

## Contexto técnico
.NET 10, EF Core, Mediator, xUnit. **Dependencias nuevas: ninguna** (el limitador es parte de ASP.NET Core).

## Constitución
I, II, III, IV, VIII y XI cumplen. V: el código no entra en el cálculo. VI: se conserva la idempotencia y el outbox. VII: no se envía a proveedores. IX: sin descuento ni comisión, un código por pedido. X: no aplica.

## Estructura
| Capa | Cambio |
|---|---|
| Dominio | `Creadoras/CodigoCreadora` (entidad y normalización); `Pedido.Crear` recibe el código y lo guarda. |
| Aplicación | `Creadoras/` (puerto `IRepositorioCodigosCreadora`, crear, listar, validar y sus validadores); `Pedidos/Pedidos.cs` (solicitud, DTO, validador, huella, comprobación). |
| Infraestructura | Repositorio, configuración EF, migración `AgregarCodigosCreadora`. |
| Api | `Endpoints/CodigosCreadoraEndpoints.cs`, `Comun/RegistroCreadoras.cs`, limitador en `Program.cs`, `429` en `ErrorUniforme` y `TraductorProblemas`. |

## Camino del dinero (`ManejadorCrearPedido`)
1. La huella sin código queda byte a byte igual: se fija con una prueba de valor literal escrita **antes** de tocar el código.
2. La disponibilidad se comprueba tras la clave y la cotización, antes de `CrearAsync`. Un rechazo no crea pedido, no escribe outbox y no vacía el carrito.
3. `CalculoPedido`, recalcular, pagar y el borrador de Printful no se tocan.

## Riesgos
| # | Riesgo | Mitigación |
|---|---|---|
| R1 | Cambiar la huella de pedidos sin código: reintentos en vuelo darían `409` | Prueba de valor literal. |
| R2 | La web (027, D4) liga la `Idempotency-Key` a líneas, domicilio y método. Si no añade el código a esa firma, cambiarlo da `409` y bloquea la compra | La parte web de HU-31 MUST incluir el código normalizado en la firma; su spec aún no lo dice. |
| R3 | Cambiar el código crea otro pedido; el anterior queda `PendientePago` y pagable desde el historial (igual que al cambiar el domicilio) | Aceptado; la web pide el código antes de pasar al resumen. |
| R4 | Un código desactivado tras validarlo frena la creación | `400` en `codigoCreadora`; la web ofrece quitarlo. |
| R5 | Web desplegada antes que la API: el código se ignora sin aviso | Desplegar primero la API. |

## Pruebas
| Nivel | Casos |
|---|---|
| Unidad | Normalización y formato (límites 3/4/20/21, espacios, guion, `ñ`, `ſ`, salto de línea); validadores de alta, lista, validación y pedido; huella literal sin código; casos 1–9 de idempotencia; montos iguales con y sin código; rechazo sin efectos (sin pedido, sin mensaje, carrito intacto); código no disponible con pedido inválido por método de envío responde por el método; recalcular y pagar conservan el código. |
| HTTP con dobles | Alta, lista y validación: `200/201/400/401/403/409/429`; rol `Cliente` → `403`; inexistente e inactivo dan respuesta idéntica salvo correlación; la validación no devuelve `nombreCreadora`; `GET /pedidos/{id}` con y sin código; ajeno → `404`; el límite es por usuaria. |
| SQL Server real | Migración sobre una base con pedidos previos (quedan en `NULL` y se leen); contador de migraciones 11; alta simultánea del mismo código (una `201`, resto `409`); unicidad sin distinguir mayúsculas; FK; caso 10 de idempotencia; carga del outbox sin cambios. |
| Contrato | El documento publicado coincide con 028 modificado y 031; todas las operaciones nuevas exigen bearer; sin `x-pendiente`. |
| Regresión | Las pruebas anteriores de pedidos, pagos, historial y borrador pasan; la única aserción cambiada es la lista de campos del detalle (`codigoCreadora`, A5); reintento de un pedido previo sin código → `200`. |
