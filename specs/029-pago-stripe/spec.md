# Especificación 029: Pagar con Stripe (parte API)

**Historia**: HU-29 (Sprint 8) · **Repos**: api + web (**este documento cubre solo la parte API**; la etiqueta CI se cubre con las tareas `[MANUAL]` de secretos) · **Estado**: Parte API implementada · **Creada**: 2026-11-12

**Entrada**: «Como cliente, quiero pagar con Stripe. Criterio: crea la sesión de Stripe Checkout, redirige, valida el webhook y marca el pedido pagado; los pagos diferidos (OXXO, SPEI) quedan pendientes.»

**Depende de**: HU-28 (pedidos, implementada: aporta `Pedido`, `MarcarPedidoPagado`, `RecalcularPedidoPendiente` y el outbox), HU-22 (tabla de eventos e idempotencia, implementada). Cuenta de Stripe, claves y registro del webhook son `[MANUAL]`. **Parte faltante en `blackhellheim-web`**: el botón Pagar, la redirección a Stripe y las páginas de éxito y cancelación. Alimenta a HU-30 (borrador en Printful, consume `pedido.pagado`).

## Escenarios de uso y pruebas

### HU 1 — Iniciar el pago (P1)
1. **Dado** una clienta con sesión y un pedido suyo en `PendientePago` sin intento vigente, **cuando** pide pagar, **entonces** el servidor refresca los montos (RF-008 de HU-28), crea una sesión de Stripe Checkout por ese total en MXN con los métodos configurados (por omisión tarjeta y OXXO), guarda pedido e intento juntos y devuelve la URL de Stripe.
2. Si el pedido tiene una sesión vigente (intento `Creado` sin vencer), se devuelve la misma URL **sin recalcular** montos ni llamar a Stripe. Los montos se recalculan solo al crear una sesión nueva (la anterior venció, expiró o falló).
3. Con un intento `Pendiente` (ficha OXXO emitida), otro «Pagar» responde `409`: sin sesión nueva ni recálculo. Igual si el pedido tiene un cobro marcado para revisión manual (evita cobrar dos veces).
4. Dos «Pagar» simultáneos dejan un solo intento vigente y ambos devuelven su URL; el total del pedido coincide con el monto de esa sesión.
5. Pedido ajeno o inexistente → `404`; pedido que no está en `PendientePago` → `409`; una línea o el método de envío ya no disponible al recalcular → `400`; sin sesión → `401`; Stripe caído → `502`/`504`.

### HU 2 — Recibir y validar el webhook (P1)
1. **Dado** un evento con firma válida de Stripe, **cuando** llega a `POST /webhooks/stripe`, **entonces** se registra una sola vez por su id de evento y se procesa.
2. Firma ausente, mal formada, incorrecta o con marca de tiempo fuera de 5 minutos → `401` sin registrar nada; cuerpo no JSON o sin id/tipo → `400`; más de 1 MB → `413`; sin secreto configurado → `503`.
3. Un evento ya procesado responde `200` sin reprocesar. Un evento **en curso** (otra entrega lo está procesando) responde error (`500`) para que Stripe reintente, nunca `200`. Un error temporal (excepción) deja el evento `Fallido` y responde `500`; un caso definitivo (discrepancia, duplicado, sesión desconocida) se registra y responde `200`.

### HU 3 — Marcar el pedido pagado, con pagos diferidos (P1)
1. `checkout.session.completed` con `payment_status = paid` → el pedido pasa a `Pagado` (montos congelados, mensaje `pedido.pagado`) solo si `currency = mxn` y `amount_total = TotalMxn × 100`, comparados sobre el mismo objeto pedido que se guarda. Si no coincide, no se marca pagado y queda una alerta persistida en el intento para revisión manual.
2. `checkout.session.completed` con `payment_status = unpaid` (OXXO: ficha emitida) → el intento queda `Pendiente` y el pedido sigue en `PendientePago`. Si el intento ya es final (los eventos pueden llegar desordenados), se registra un aviso y no cambia.
3. `checkout.session.async_payment_succeeded` → `Pagado`; `checkout.session.async_payment_failed` → el intento queda `Fallido` y la clienta puede iniciar otro; `checkout.session.expired` → el intento queda `Expirado`.
4. El evento de una sesión sin intento (incluido el que llega antes de que se guarde) se acepta (`200`) sin efectos, con un aviso en el registro que incluye `client_reference_id`.
5. Un evento de pago sobre un pedido ya `Pagado` o posterior (`EnProduccion`, `Enviado`, `Entregado`) nunca produce `500`: si es la misma sesión ya registrada no hace nada; si es otra, queda como pago duplicado. Un pago sobre un pedido `Cancelado` o `Reembolsado` también queda con alerta.
6. La evidencia de cobro manda: un pago sobre un intento `Expirado` o `Fallido` se procesa igual.

### Casos límite
Dos sesiones del mismo pedido pagadas (la segunda queda marcada `PagoDuplicado` con su `PaymentIntent` y monto para reembolsarla a mano, `[MANUAL]`; **OXXO no admite reembolso por Stripe**, se devuelve por fuera); fallo a medias al marcar pagado (pedido, intento y outbox se guardan en una sola transacción); pagar y recalcular a la vez; montos con centavos (se envían en centavos enteros); total fuera de los límites de OXXO (10 a 10 000 MXN: la sesión se crea sin OXXO; si no queda ningún método, `400`).

## Requisitos funcionales
- **RF-001** `POST /pedidos/{id}/pago` (sesión de la dueña) → `{ url, expiraUtc }`; `POST /webhooks/stripe` (público, solo firma).
- **RF-002** Pasarela por el puerto `IPasarelaPago` (crear sesión); Stripe nunca se llama en pruebas.
- **RF-003** Verificación de `Stripe-Signature` sobre el **cuerpo crudo** (HMAC-SHA256 de `marca.cuerpo`, tolerancia 5 min hacia el pasado y el futuro, comparación en tiempo constante, basta un `v1` válido, se ignoran otros esquemas) con el secreto del webhook.
- **RF-004** Idempotencia y reintentos con la tabla de eventos de HU-22 (proveedor `stripe`); un evento en curso deja de responder `200` (cambia `RecibirWebhook`, también para Printful).
- **RF-005** Intentos de pago con estados `Creado`, `Pendiente`, `Pagado`, `Fallido`, `Expirado`; como máximo un intento vigente (`Creado` o `Pendiente`) por pedido, garantizado en la base. Los cobros que requieren revisión guardan alerta (`ImporteDistinto`, `PagoDuplicado`, `PedidoNoPagable`), monto, moneda y `PaymentIntent`.
- **RF-008** `MarcarPedidoPagado` recibe el importe esperado y compara sobre el mismo objeto; `TotalMxn` es además token de concurrencia para que un recálculo simultáneo no pueda cambiarlo entre la comparación y el guardado.
- **RF-006** El monto de la sesión sale del pedido en el servidor; el cliente no envía montos (principio V).
- **RF-009** `success_url` y `cancel_url` son `Stripe__UrlExito` y `Stripe__UrlCancelacion` con el parámetro de consulta `pedido=<id del pedido>`. El id sale del pedido ya validado (de la dueña), nunca de datos del cliente; los demás parámetros de la URL base y su esquema se conservan, y un `pedido` que ya traiga la base se sustituye. La web no debe tratar ese parámetro como prueba de pago.
- **RF-010** La sesión envía `locale` = `Stripe__Idioma` (por omisión `es-419`); un valor fuera de la lista de Stripe impide arrancar.
- **RF-007** Pruebas de éxito, error y validación con dobles; claves y secretos solo por configuración, nunca en el repositorio.

## Criterios de éxito
- **CE-001** El 100 % de las firmas inválidas de la tabla de pruebas se rechaza sin efectos.
- **CE-002** 20 entregas paralelas del mismo evento de pago (con reintento de las que reciban error) dejan un solo pedido pagado y un solo mensaje `pedido.pagado`.
- **CE-003** Ningún pedido pasa a `Pagado` con una moneda distinta de MXN o un monto cobrado distinto de su total.

## Entidades
Intento de pago (pedido, sesión de Stripe, estado, método, monto, alerta) y evento recibido (de HU-22).

## Supuestos y fuera de alcance
Moneda MXN; métodos en una sola variable separada por comas, `Stripe__MetodosPago` (por omisión `card,oxxo`). **SPEI queda fuera**: en Checkout exige un cliente de Stripe (ver [research.md](research.md)). Habilitar los métodos en el panel de Stripe es `[MANUAL]`. Reembolsos automáticos, disputas y facturación (CFDI diferido) quedan fuera. Lo verificado en la documentación y lo que falta probar con una cuenta está en [research.md](research.md). Las URLs de éxito y cancelación las define la web (`Stripe__UrlExito`, `Stripe__UrlCancelacion`). CI no llama a Stripe ni necesita sus secretos.
