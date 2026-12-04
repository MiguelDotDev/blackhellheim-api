# Plan 038: Panel de pedidos y ventas (parte API)

**Rama**: `sprint/09` · **Spec**: [spec.md](spec.md) · **Investigación**: [research.md](research.md) · **Modelo**: [modelo-datos.md](modelo-datos.md) · **Contrato**: [contratos/openapi.yaml](contratos/openapi.yaml) · **Validación**: [quickstart.md](quickstart.md)

## Contexto técnico
.NET 10, EF Core, Mediator, xUnit. Sin cambio de esquema ni migración. **Dependencias nuevas: ninguna.**

## Constitución
I, II, III, IV, V, VII, VIII, IX y XI cumplen. VI: entregar no escribe outbox (nadie lo consume aún; HU-35 lo añadirá si lo necesita). X: no aplica.

## Estructura
| Capa | Cambio |
|---|---|
| Dominio | Ninguno: `Pedido.Entregar` ya existe. |
| Aplicación | `Pedidos/AdminPedidos.cs`: DTOs, consultas (listar, detalle, ventas), comando entregar, validador. El conjunto de estados «compra» se define una sola vez y lo usan filtro y resumen. `IRepositorioPedidos` suma listado de administración y totales agrupados por (código, estado). Reutiliza `CalculoPedido.ADtoAsync` para líneas y domicilio y `IRepositorioCodigosCreadora` para los nombres. |
| Infraestructura | Consultas en `RepositorioPedidos`; método sin paginar para los códigos en `RepositorioCodigosCreadora`. |
| Api | `Endpoints/PedidosAdminEndpoints.cs` (grupo `/admin` con `RequireRole(Roles.Administrador)`); corrección del transformador OpenAPI, que ponía el patrón del código de tienda a todo parámetro `codigo`, registro en `RegistroPedidos` y `Program.cs`; enum de `estado` en el documento publicado (DTOs nuevos y parámetro de consulta). |

## Riesgos
| # | Riesgo | Mitigación |
|---|---|---|
| R1 | El panel parece roto en producción: nada llega a `Enviado` y las ventas son cero | Dicho en spec y quickstart; la web muestra el `409` y los ceros. Desbloqueo: HU-32 y encender la confirmación (`[MANUAL]`). |
| R2 | Fuga de domicilios | Rol en el grupo, DTO de lista sin datos personales, `no-store`, pruebas de `403` y de logs. |
| R3 | La cuenta administradora comprometida ve todos los domicilios | Aceptado; sin auditoría de lecturas. |
| R4 | `entregar` es irreversible | La web confirma antes; no hay deshacer. |
| R5 | `porCodigo` sin paginar y listado sin índice por `CreadoUtc` | Volumen pequeño. `shortcut:` en código; paginar o indexar si crecen los códigos o los pedidos. |

## Pruebas
| Nivel | Casos |
|---|---|
| Unidad | Validador (límites 0/1/50/51, `estado` inválido o numérico, `codigo` mal formado); entregar desde los 7 estados; criterio de venta y compra por estado; resumen con cero pedidos y sin códigos. |
| HTTP con dobles | `401`/`403`/`200` en las 4 rutas (clienta también sobre su propio pedido); orden, paginación y filtros combinados; lista de campos exacta de cada DTO (sin datos personales ni internos); `404`; `409` con mensaje; `no-store`; logs capturados sin domicilio. |
| SQL Server real | Listado con varias clientas, filtros y orden; sumas agrupadas con decimales y con tabla vacía; CE-002; 10 entregas concurrentes (CE-003). |
| Contrato | Publicado = contratos compuestos; las 4 operaciones exigen bearer; sin `x-pendiente`. |
