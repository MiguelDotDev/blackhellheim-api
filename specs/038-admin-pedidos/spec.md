# Especificación 038: Panel de pedidos y ventas por código de creadora (parte API)

**Historia**: HU-38 (Sprint 9) · **Repos**: api + web (aquí solo la API) · **Creada**: 2026-12-04 · **Estado**: Borrador, pendiente de aprobación (decisiones A1–A7 de [research.md](research.md))

**Entrada**: «Como administradora, quiero ver los pedidos y, por cada código de creadora, cuántas ventas tiene y la lista paginada de sus compras. Criterio: el panel muestra el total de ventas (pedidos entregados) por código y una lista paginada de las compras con ese código; los pedidos se filtran por estado y la administradora puede marcar uno como entregado.»

**Depende de**: HU-13 (roles), HU-28 (pedidos y transiciones), HU-31 (códigos). La consume la parte web (`specs/038-admin-pedidos` en `blackhellheim-web`).

## Alcance parcial y bloqueo conocido
Hoy **ningún pedido puede llegar a `Enviado` en producción**: con `Printful__ConfirmarPedidosReales` apagada el pedido queda en `Pagado` (HU-30), y el paso a `Enviado` es de HU-32 (webhooks de envío, pendiente). Por tanto, en producción:
- `entregar` responde `409` para todos los pedidos existentes;
- las ventas (pedidos entregados) son cero.

Esta historia **no** crea atajos, rutas de prueba, transiciones nuevas ni cambios manuales de estado. La entrega se prueba solo en las pruebas, con dobles y con SQL Server real, avanzando el pedido con los métodos del dominio.

## Escenarios de uso
### US1: Ver y filtrar pedidos (P1)
1. **Dado** pedidos de varias clientas, **cuando** la administradora pide `GET /admin/pedidos`, **entonces** los ve todos, del más reciente al más antiguo, paginados y con el total filtrado.
2. **Dado** `estado`, `codigo` o `soloCompras`, **entonces** la lista y el total respetan los filtros combinados.
3. **Dado** un pedido, **cuando** pide `GET /admin/pedidos/{id}`, **entonces** ve líneas, importes, método de envío, fechas, código y domicilio de entrega. Inexistente → `404`.

### US2: Marcar como entregado (P1)
1. **Dado** un pedido `Enviado`, **cuando** envía `POST /admin/pedidos/{id}/entregar`, **entonces** queda `Entregado` y recibe el detalle actualizado.
2. **Dado** un pedido en cualquier otro estado (incluido `Entregado`), **entonces** `409` `transicion_invalida` con el estado actual en el mensaje, sin cambios.
3. **Dado** dos peticiones simultáneas, **entonces** una responde `200` y las demás `409`.

### US3: Ventas y compras por código (P1)
1. **Dado** pedidos en varios estados, **cuando** pide `GET /admin/ventas`, **entonces** recibe el conteo y la suma de los `Entregado`, y por cada código sus ventas y sus compras.
2. **Dado** que no hay ningún entregado, **entonces** `200` con `pedidosEntregados = 0` y `totalEntregadoMxn = 0`; cada código aparece con sus ventas en cero (sus compras pueden no serlo). Sin códigos, `porCodigo` es `[]`.
3. **Dado** un código, **cuando** pide `GET /admin/pedidos?codigo=X&soloCompras=true`, **entonces** recibe la lista paginada de sus compras, coherente con el conteo del resumen.

## Criterios de conteo
| Concepto | Estados que cuentan | Motivo |
|---|---|---|
| **Venta** | `Entregado` | Constitución IX y criterio del backlog. |
| **Compra** | `Pagado`, `EnProduccion`, `Enviado`, `Entregado` | Hubo cobro y no se ha revertido. |
| No cuentan | `PendientePago` (incluye OXXO/SPEI sin acreditar), `Cancelado`, `Reembolsado` | Sin cobro o revertido. |

Los importes son la suma de `totalMxn` (**incluye el envío**). Un pedido que se reembolsa deja de contar. No hay rango de fechas ni comisiones.

## Requisitos
- **RF-001** Las cuatro rutas exigen rol `Administrador`: sin sesión `401`, rol `Cliente` `403`, ambos como ProblemDetails.
- **RF-002** `GET /admin/pedidos`: `pagina` desde 1 (por omisión 1), `tamano` de 1 a 50 (por omisión 10); orden (`creadoUtc`, `id`) descendente; página más allá de la última → `elementos` vacío con el `total` real.
- **RF-003** Filtros opcionales: `estado` (nombre exacto del enum del dominio), `codigo` (se normaliza como en HU-31; bien formado e inexistente → lista vacía), `soloCompras` (por omisión `false`). Valor inválido → `400` con `errores.<campo>`.
- **RF-004** Cada elemento: `id`, `creadoUtc`, `estado`, `totalMxn`, `piezas`, `codigoCreadora` (nulo si no tiene) y `clienteId`. Sin nombre, correo, teléfono ni domicilio.
- **RF-005** Detalle: lo del elemento más `lineas` (como en HU-34), `subtotalMxn`, `envioMxn`, `metodoEnvioNombre`, `domicilio`, `pagadoUtc` y `actualizadoUtc`.
- **RF-006** Entregar usa `Pedido.Entregar` (solo `Enviado` → `Entregado`); sin cuerpo; respeta el token de concurrencia.
- **RF-007** `GET /admin/ventas`: `pedidosEntregados`, `totalEntregadoMxn` (todos los pedidos, con o sin código) y `porCodigo` (todos los códigos, activos o no, por `codigo` ascendente): `codigo`, `nombreCreadora`, `activo`, `pedidosEntregados`, `totalEntregadoMxn`, `compras`, `totalComprasMxn`. Todo lo calcula el servidor.
- **RF-008** Ninguna respuesta incluye ids de Printful (tampoco `metodoEnvioId`), borradores, intentos de pago, alertas, clave de idempotencia ni huella.
- **RF-009** El domicilio nunca se escribe en logs ni en mensajes de error; el detalle y `entregar` responden con `Cache-Control: no-store`.
- **RF-010** Una clienta no obtiene datos de pedidos ajenos por ninguna ruta: `403` en `/admin/*` (aun sobre un pedido propio) y `404` en `/pedidos/{id}` ajeno (HU-34, sin cambios).

## Criterios de éxito
- **CE-001** 100 % de las rutas nuevas rechazan sin sesión y con rol `Cliente`, sin datos en el cuerpo.
- **CE-002** Para cada código, `compras` es igual al `total` de `GET /admin/pedidos?codigo=X&soloCompras=true`.
- **CE-003** 10 entregas simultáneas del mismo pedido: exactamente una `200`.
- **CE-004** 0 apariciones de datos del domicilio en los logs capturados durante las pruebas.

## Supuestos y fuera de alcance
Nombre, color y talla se leen del catálogo vigente (como HU-34). No hay columna de fecha de entrega: en un pedido `Entregado` (estado final) `actualizadoUtc` es el momento en que se marcó. Fuera: número y enlace de guía (HU-32), deshacer una entrega, cancelar o reembolsar, rango de fechas, exportación, búsqueda por clienta, notificaciones (HU-35), registro de quién marcó la entrega.
