# Especificación 031: Código de creadora (parte API)

**Historia**: HU-31 (Sprint 9) · **Repos**: api + web · **Componente**: BE, DB · **Estado**: Implementada (parte API); A1–A6 aprobadas el 2026-12-03 · **Creada**: 2026-12-03

**Entrada**: «Como administradora, quiero crear códigos de creadora y que la cliente los escriba en el checkout, para saber cuántas ventas trae cada una. Criterio: el código se valida al aplicarlo y el pedido lo guarda; no cambia el precio ni genera comisión.»

**Depende de**: HU-13, HU-28, HU-29, HU-34 (implementadas). **Alimenta a**: HU-38 (ventas por código). **Contraparte**: `blackhellheim-web`, `specs/031-codigo-creadora`. El backend es dueño del contrato.

## Escenarios y pruebas

### HU 1: La cliente aplica un código y el pedido lo guarda (P1)
1. **Dado** una clienta con sesión y un código activo, **cuando** lo valida (`POST /codigos-creadora/validar`), **entonces** responde `200` con el código normalizado.
2. **Dado** un código inexistente o inactivo, **cuando** lo valida o crea un pedido con él, **entonces** responde `400` con el mismo mensaje en ambos casos y no se crea nada.
3. **Dado** un código activo, **cuando** crea el pedido, **entonces** el pedido lo guarda normalizado y sus montos son idénticos a los del mismo pedido sin código.
4. **Dado** un pedido sin código (campo ausente, `null`, vacío o solo espacios), **entonces** todo funciona como antes de esta historia.

### HU 2: La administradora crea y lista códigos (P1)
1. **Dado** el rol `Administrador`, **cuando** crea un código con el nombre de la creadora, **entonces** responde `201`, queda activo y aparece en la lista paginada, del más reciente al más antiguo.
2. Código que ya existe (sin distinguir mayúsculas) → `409`. Formato inválido o nombre vacío → `400`.
3. Sin sesión → `401`; sesión sin el rol → `403`.

## Requisitos funcionales
- **RF-001 Formato**: tras recortar espacios de los extremos, de 4 a 20 caracteres, solo letras `A–Z` (sin acentos ni `ñ`) y dígitos `0–9`. Espacios interiores, guiones y otros signos se rechazan.
- **RF-002 Normalización**: se recortan los extremos, se valida el formato y se pasa a mayúsculas invariantes. Se guarda, compara, responde y entra en la huella siempre normalizado.
- **RF-003 Unicidad**: el código normalizado es único para siempre, esté activo o no.
- **RF-004 Estado**: cada código tiene `activo` (nace en `true`). Esta historia no ofrece endpoint para cambiarlo, editar ni borrar.
- **RF-005 Código no disponible**: inexistente e inactivo se rechazan con `400`, el mismo `codigo` de error y el mismo texto: «Ese código no está disponible.».
- **RF-006 Pedido**: `POST /pedidos` acepta `codigoCreadora` opcional (uno por pedido), lo valida y lo guarda. No participa en precios, envío ni total, no genera comisión y no se envía a Stripe ni a Printful.
- **RF-007 Inmutabilidad**: el código del pedido se fija al crearlo. Recalcular, pagar o desactivar el código después no lo cambia.
- **RF-008 Idempotencia**: el código normalizado forma parte de la huella de `POST /pedidos`. La huella de una petición sin código es idéntica a la anterior a esta historia.
- **RF-009 Repetición**: repetir una creación ya hecha devuelve el pedido guardado (`200`) aunque el código se haya desactivado después.
- **RF-010 Lectura**: `PedidoDto` (respuesta de `POST /pedidos` y `GET /pedidos/{id}`) expone `codigoCreadora` (`string` o `null`) a la dueña del pedido. El resumen del historial no cambia.
- **RF-011 Validación previa**: `POST /codigos-creadora/validar`, con sesión, limitado a 10 solicitudes por minuto y usuaria (`429`, con `retryAfter` en segundos en el cuerpo, declarado en el contrato). No reserva nada ni revela el nombre de la creadora.
- **RF-012 Administración**: `POST` y `GET /admin/codigos-creadora`, solo rol `Administrador`.

## Casos de idempotencia (misma usuaria y misma `Idempotency-Key`)

| # | Primera petición | Segunda petición | Resultado |
|---|---|---|---|
| 1 | `ANA10` | `ANA10` | `200`, mismo pedido |
| 2 | `ANA10` | ` ana10 ` | `200`, mismo pedido |
| 3 | `ANA10` | `LUZ20` (activo) | `409` |
| 4 | `ANA10` | código inexistente | `409` (no `400`: la clave se compara antes de buscar el código) |
| 5 | `ANA10` | sin código | `409` |
| 6 | sin código | `ANA10` | `409` |
| 7 | campo ausente | `null`, `""` o `"   "` | `200`, mismo pedido |
| 8 | `ANA10`, creado; luego se desactiva | `ANA10` | `200`, mismo pedido con su código |
| 9 | código no disponible (`400`, nada guardado) | misma clave, corregido o sin código | `201` |
| 10 | `ANA10` y `LUZ20` simultáneas | | un `201` y un `409`; un solo pedido |
| 11 | sin código, creado antes del despliegue | reintento después del despliegue | `200`, mismo pedido |

Se mantiene la regla actual del repositorio: la resolución del catálogo ocurre antes de mirar la clave, así que un reintento sobre un diseño ya despublicado sigue respondiendo `400`.

## Seguridad
- Los endpoints de administración exigen rol `Administrador`; la validación y los pedidos exigen sesión.
- Nunca se exponen a la clienta: nombre de la creadora, estado `activo`, fecha de alta, lista de códigos, ni la diferencia entre inexistente e inactivo. Un pedido ajeno sigue siendo `404`.
- El código viaja en el cuerpo (`POST`), no en la URL, para que no quede en registros de acceso.
- **Límite conocido**: validar un código revela por fuerza si está disponible. Se mitiga con la sesión y el límite de 10/min; el mensaje no distingue causas. Un código no da dinero ni descuento: lo peor es atribuir ventas a una creadora ajena.

## Criterios de éxito
- **CE-001** En el 100 % de las pruebas, subtotal, envío y total son iguales con y sin código.
- **CE-002** El 100 % de los reintentos de pedidos sin código creados antes del cambio sigue respondiendo `200`.
- **CE-003** Dos altas simultáneas del mismo código producen exactamente un código.

## Fuera de alcance
Editar, borrar o activar/desactivar por API; conteo y listado de ventas por código (HU-38; constitución IX: solo cuenta `Entregado`); descuentos y comisiones; guardar el código en el carrito; cambiar el código de un pedido ya creado; mostrarlo en el historial resumido.

## Decisiones aprobadas
A1–A6 de [research.md](research.md), aprobadas tal como se propusieron.
