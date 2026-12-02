# Investigación 026 (Fase 0)
Sin llamadas reales. Lo de Printful se contrastó con la **documentación oficial** (sección siguiente) el 2026-12-01; **no** se ha probado con un token real (`[MANUAL]`, T003).

| Tema | Decisión | Motivo / alternativas |
|---|---|---|
| Tarifas | `POST /v2/shipping-rates` con destinatario (país MX, estado, ciudad, código postal) y `order_items` (id de variante de catálogo, cantidad); respuesta con lista de tarifas (método, nombre, importe, moneda, días mínimo y máximo) | API v2 que ya usa HU-15. Alternativa: tarifa fija propia, descartada por no reflejar el costo real. |
| Puerto | `IProveedorImpresion.CotizarEnvioAsync(SolicitudCotizacion)` → lista de `TarifaProveedor` (moneda original) | Principio VII; la conversión a MXN va en Aplicación. |
| Conversión | `costoMxn = ceil(importeUsd × tipoCambio × (1 + colchón))`, sin margen ni comisión | Reutiliza `ServicioTipoCambio` y el colchón de HU-20; si el proveedor responde en otra moneda distinta de USD → 502 (igual que el catálogo). Margen sobre el envío queda como decisión `[MANUAL]`. |
| Aviso aduanal | Bandera `Envio__AvisoAduanal` (por omisión `true`) y texto fijo en español | No se sabe de dónde despacha cada producto; avisar de más es lo seguro. |
| Caché | `IMemoryCache` 5 min por huella (código postal + líneas ordenadas) | Evita repetir llamadas y respeta límites de Printful. |
| Línea | Pareja (`disenoSlug`, `varianteId`); el servidor resuelve `DisenoId` y valida `DisenosVariantes` | Las variantes se comparten entre diseños; mismo criterio que HU-24. |
| Sesión | Requerida | El checkout exige sesión (principio VIII). |
| Dependencias | Ninguna nueva | Principio IV. |

## Verificación contra la documentación de Printful v2 (T002, 2026-12-01)
Fuente: <https://developers.printful.com/docs/v2-beta/#tag/Shipping-Rates-API> (operación «Calculate shipping rates»; la página advierte que la v2 es beta y que su forma «might slightly vary»). La página general <https://developers.printful.com/docs/> (v1) solo se usó para límites de uso y `X-PF-Store-Id`. Leída con un agente de lectura web; no se llamó a la API.

| Tema | Documentación | Qué hace la implementación |
|---|---|---|
| Ruta | `POST /v2/shipping-rates` (supuesto confirmado) | `ProveedorImpresionPrintful.CotizarEnvioAsync` |
| Destinatario | Solo `recipient.country_code` es obligatorio; `state_code` solo para US/CA/AU; el resto, cadena o nulo (un `zip` numérico da 400); se pide al menos `zip` | Se envía `country_code: "MX"`, `city` y `zip` (cadena). **No** se envía `state_code`: el estado se valida como campo obligatorio de la solicitud pero Printful no lo exige para México |
| Líneas | `order_items[]` con `source: "catalog"`, `catalog_variant_id` (entero), `quantity`; máximo 100 | Una línea por pareja (diseño, variante) con el id de variante de Printful (`Variantes.PrintfulVarianteId`); la misma pareja repetida suma cantidades |
| Moneda | `currency` opcional (por omisión la de la tienda) | Se pide `USD` y se rechaza cualquier tarifa en otra moneda (502), igual que el catálogo |
| Tienda | `X-PF-Store-Id` obligatorio con token de cuenta (si no, 400 «requires `store_id`»); 404 si la tienda no es accesible | Se reutiliza `Printful__IdTienda` (misma cabecera que los mockups) |
| Respuesta | `data[]` con `shipping` (id), `shipping_method_name`, `rate` (**cadena**), `currency`, `min_delivery_days`/`max_delivery_days` (enteros; **se omiten** si no hay estimación), fechas, `shipments[].customs_fees_possible` | Se lee `rate` como decimal invariante; una tarifa sin días, sin id o con importe no válido se **omite** (no se inventan días ni costos) |
| Sin métodos | 400 con «No rates could be calculated for the request» | Se trata como lista vacía (200 `[]`); cualquier otro 400/401/404/5xx → 502 sin exponer el cuerpo |
| Límites | 120 solicitudes/60 s (5 por 5 min si hay más de 100 unidades); 429 con `Retry-After` | 429 → 503 con `retryAfter` (mapeo existente); la caché de 5 min reduce las llamadas |

Decisiones fuera de la letra de la spec:
- **Aviso aduanal**: Printful sí publica `shipments[].customs_fees_possible`, pero no se verificó qué valor devuelve para México, así que se mantiene la decisión de la spec (aviso siempre, `Envio__AvisoAduanal`). Aprovechar la bandera real queda para T003.
- **Orden**: los métodos salen del más barato al más caro (luego menos días, luego id).
- **Caché**: guarda las tarifas del proveedor (USD); el tipo de cambio se aplica en cada petición, y sin él se responde 503 aunque haya caché.
- **Contrato**: igual que en 013, 016 y 024, los campos obligatorios del cuerpo se declaran `[tipo, 'null']` para que un campo faltante dé 400 con ProblemDetails y no un error de deserialización; el domicilio faltante se reporta campo por campo.
- **Lista vacía sin mensaje**: el contrato devuelve un arreglo; «no hay métodos» es `[]` (sin campo de mensaje).
- **Estado**: opcional; no se envía a Printful ni forma parte de la huella de la caché, pero se conserva en el modelo para HU-30.
- **Nombres**: el servidor traduce por id (`STANDARD` → «Envío estándar», `STANDARD_CARBON_OFFSET` → «Envío estándar con compensación de CO₂»); para otro id usa el nombre de Printful sin el paréntesis «(Estimated delivery: …)». Los días van solo en sus campos.

## Verificación con Printful real (T003)
Hecha en producción contra Printful real: `X-PF-Store-Id` y el token aceptan `shipping-rates`; MX tarifa sin `state_code`; ids `STANDARD` y `STANDARD_CARBON_OFFSET`; 1 playera 258 y 259 MXN, 5 playeras 751 y 760 MXN; 6 a 8 días; caché 2.97 s → 0.29 s. Los nombres de Printful traen fechas estimadas, por eso se traducen (ver «Nombres»). Política: aviso aduanal siempre y ambos métodos mostrados.

**No verificado**: el tipo de cambio exacto aplicado en esa corrida; las respuestas 4xx y 5xx reales de Printful (solo hay pruebas con dobles); el valor de `customs_fees_possible` para México.
