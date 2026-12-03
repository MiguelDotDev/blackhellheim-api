# Investigación 030 (Fase 0)
Sin llamadas reales; las rutas y campos de Printful son **suposiciones a verificar** (`[MANUAL]`).

| Tema | Decisión | Motivo / alternativas |
|---|---|---|
| Crear el borrador | `POST /v2/orders` con `external_id` = id del pedido, destinatario, `shipping` = método elegido y `order_items` (`source: catalog`, `catalog_variant_id`, `quantity`, `placements` con la capa de archivo del arte); sin confirmar | Un pedido de Printful nace como borrador y se confirma aparte; es lo que pide el criterio. |
| Confirmar | `POST /v2/orders/{id}/confirmation`, solo con `Printful__ConfirmarPedidosReales = true` | Costo real solo con bandera explícita; apagada por omisión, en desarrollo y en CI. |
| Idempotencia | Antes de crear, buscar por `external_id` (`GET /v2/orders/@{external_id}`); localmente, índice único (PedidoId) en `BorradoresPedido` | Evita duplicados ante reintentos o instancias concurrentes. |
| Despachador | `BackgroundService` que reclama mensajes `pedido.pagado` con actualización condicional (`Intentos`, `ProximoIntentoUtc`) | Constitución VI; seguro con varias instancias, igual que HU-21/22. |
| Reintentos | Espera `30 s × 2^intento` hasta 5 intentos; falla definitiva (diseño sin arte, variante inactiva, domicilio rechazado) no se reintenta | Distingue temporal de definitivo. |
| Dependencias | Ninguna nueva | Principio IV. |

## Contraste con la documentación oficial (2026-12-02)
Fuentes: <https://developers.printful.com/docs/v2-beta/> y su OpenAPI <https://developers.printful.com/docs/v2-beta/openapi.json> (`info.version` 2.0.0-beta). Nada se probó con token real.

| Hecho | Fuente |
|---|---|
| `POST /v2/orders` crea el pedido con estado `draft`; «In V2 API the orders cannot be created immediately in a confirmed state»; los borradores no se cobran ni se fabrican. No existe parámetro `confirm`: no confirmar es no llamar a la confirmación. | Descripción de *Create a new order* y *Use Cases* |
| Cuerpo: obligatorios `recipient` y `order_items`; opcionales `external_id` (cadena, sin máximo ni unicidad documentados) y `shipping` (por omisión `STANDARD`). | `requestBodies/OrderInput` |
| Ítem de catálogo: `source: catalog`, `catalog_variant_id`, `placements` obligatorios; capa `{type: file, url}`. | `schemas/CatalogItem`, `Placement`, `Layer` |
| Consulta y confirmación admiten «Order External ID (string prepended with "@" symbol)»: `GET /v2/orders/@{external_id}`, `POST /v2/orders/@{external_id}/confirmation`. La lista no filtra por `external_id` (sustituye la suposición `?external_id=`). | `parameters/OrderId`, `/v2/orders` |
| No se confirma mientras los costos se calculan o si su cálculo falló. | *Order confirmation* |
| `X-PF-Store-Id`: «required only for account level token». Se reutiliza `Printful__IdTienda`. | `parameters/StoreId` |
| Estados: `draft`, `failed`, `inreview`, `pending`, `canceled`, `onhold`, `inprocess`, `partial`, `fulfilled`. | `schemas/Order.status` |
| Respuestas de crear: 200, 400, 5XX. Error de `external_id` repetido y de confirmar un pedido ya confirmado: **no documentados**. | `/v2/orders` |

### Destinatario de México
El esquema `Address` (`name`, `company`, `address1`, `address2`, `city`, `state_code`, `state_name`, `country_code`, `country_name`, `zip`, `phone`, `email`, `tax_number`) **no marca ningún campo como obligatorio al crear** (solo `tax_number` para Brasil). La regla de `state_code` obligatorio aparece en la sección de tarifas para EE. UU., Canadá y Australia, no para México, y no se publican códigos de estado mexicanos.

**Decisión**: se envían `name`, `address1`, `city`, `state_name` (texto del domicilio), `country_code=MX`, `zip` y `phone`; **no** se envían `state_code` ni `email` (minimizar datos personales). Si falta nombre, calle, ciudad, estado, código postal o teléfono, falla definitiva sin llamar a Printful. Si Printful responde 400, falla definitiva con su motivo. `[MANUAL]`: si exige `state_code` o `email`, habrá que mapearlos.

### Otras decisiones
- `external_id` = id del pedido sin guiones (32 caracteres), por no haber máximo documentado.
- El `POST` de crear no se repite ante 5xx ni fallos de red (pudo crearse); solo ante 429. El reintento posterior busca antes por `external_id`.
- Solo un 400 al crear es definitivo; 401, 403, 404, 429, 5XX y tiempo agotado son temporales. Todo fallo al confirmar es temporal.
