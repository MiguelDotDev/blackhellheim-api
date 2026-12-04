# Investigación 029 (Fase 0)
Verificada contra la documentación oficial de Stripe el 2026-12-02, sin llamadas a la API. Varias páginas se sirvieron en español y se leyeron mediante un agente de lectura web: las citas de ellas son traducción o paráfrasis.

## Decisiones
| Tema | Decisión | Motivo / alternativas |
|---|---|---|
| Cliente de Stripe | HTTP directo (`POST /v1/checkout/sessions`, formulario, `Authorization: Bearer <clave>`), sin SDK | Sin dependencia nueva (principio IV); `Stripe.net` (MIT) como alternativa. |
| Sesión | `mode=payment`, una línea en `mxn` con el total (`unit_amount` en centavos), `allowed_payment_method_types[]` de `Stripe__MetodosPago`, `client_reference_id` = id del pedido, `metadata[pedido_id]`, `expires_at`, `payment_method_options[oxxo][expires_after_days]`, `success_url`/`cancel_url` | Una línea evita discrepancias de redondeo. |
| Expiración | `Stripe__HorasExpiracion` = 23 (1–23) | Stripe admite de 30 min a 24 h desde la creación; 24 exactas quedan en el límite y un desfase de reloj podría rechazar la sesión. |
| OXXO | `Stripe__DiasVigenciaOxxo` = 3 (1–7; Stripe usa 5 si se omite); se omite OXXO si el total sale de 10–10 000 MXN | Límites documentados. |
| SPEI | Fuera | En Checkout, las transferencias en México (`customer_balance`) requieren indicar un cliente de Stripe y manejan fondos parciales o sobrantes. |
| Firma | `t` y `v1` de `Stripe-Signature`; HMAC-SHA256 de `"{t}.{cuerpo crudo}"` con el secreto `whsec_…` como texto; 5 min en ambos sentidos; tiempo constante | Verificación propia, como HU-22. |
| Idempotencia | `EventosWebhook` y `RecibirWebhook` de HU-22, proveedor `stripe`, id `evt_…` | Constitución VI. |
| Doble «Pagar» | Índice único de intento vigente; la perdedora devuelve la URL ganadora | No depende de `Idempotency-Key` de Stripe, cuyos parámetros (`expires_at`) cambiarían entre peticiones. |

## Verificado en la documentación
| Hecho | Fuente |
|---|---|
| `expires_at`: «anywhere from 30 minutes to 24 hours after Checkout Session creation»; por omisión 24 h | https://docs.stripe.com/api/checkout/sessions/create |
| `payment_status`: `paid`, `unpaid`, `no_payment_required`; `status`: `open`, `complete` (el pago puede seguir en proceso), `expired` | https://docs.stripe.com/api/checkout/sessions/object |
| OXXO: mínimo 10 MXN, máximo 10 000 MXN, solo MXN; confirmación al siguiente día hábil; **sin reembolsos** totales ni parciales | https://docs.stripe.com/payments/oxxo |
| OXXO en Checkout: `checkout.session.completed` al generar el vale; `expires_after_days` 1–7 (5 por omisión), vence 23:59 hora de Ciudad de México; `async_payment_failed` cuando el vale vence o el pago falla | https://docs.stripe.com/payments/oxxo/accept-a-payment?payment-ui=checkout |
| Firma: `t=…,v1=…` (puede haber varios `v1`; `v0` solo en pruebas y se ignora), `t.cuerpo`, HMAC-SHA256, cuerpo sin modificar, tolerancia por omisión de las bibliotecas 5 min, comparación en tiempo constante | https://docs.stripe.com/webhooks y https://docs.stripe.com/webhooks/signature |
| Significado de `checkout.session.completed`, `async_payment_succeeded`, `async_payment_failed`, `expired` | https://docs.stripe.com/api/events/types |
| Entregas duplicadas y sin orden garantizado; solo 2xx cuenta como éxito; reintentos hasta 3 días | https://docs.stripe.com/webhooks |
| Transferencias en Checkout (México) requieren cliente | https://docs.stripe.com/payments/bank-transfers y https://docs.stripe.com/payments/mx-bank-transfers |

## Corrección tras la prueba real (2026-12-03)
Stripe respondió 400 a la primera sesión real: «The payment_method_types parameter is no longer supported when creating a Checkout Session…» (`param: payment_method_types`, registro de Stripe). Lo retiró la versión `2026-09-30.endive` ([cambio](https://docs.stripe.com/changelog/endive/2026-09-30/remove-payment-method-types-checkout-sessions)).

- Sustituto: `allowed_payment_method_types` (lista). **Filtra** los métodos elegibles calculados por Stripe: solo se ofrecen los elegibles que además estén en la lista; los incompatibles se omiten sin error ([referencia](https://docs.stripe.com/api/checkout/sessions/create)). Activar el método en el panel sigue siendo necesario (inferido, no citado).
- `payment_method_options[oxxo][expires_after_days]` y los demás parámetros enviados siguen en la referencia, sin marca de obsoletos.
- El código no fija `Stripe-Version`: rige la versión por omisión de la cuenta. Con una versión anterior a `2026-09-30.endive` el parámetro nuevo podría no existir.
- Sin verificar: qué responde Stripe si ningún método de la lista es elegible, y si se queja de las opciones de OXXO cuando OXXO queda filtrado.

## Confirmado en la prueba real con tarjeta (2026-12-03, modo de pruebas)
El flujo funcionó de punta a punta: sesión creada y reutilizada, pago, webhook aceptado por la verificación de firma y procesado sin alertas, pedido `Pagado`, un mensaje en el outbox y borrador en Printful sin confirmar (evidencia en T024 de [tasks.md](tasks.md)). El evento real fue compatible con `ManejadorPagoStripe`.

**No confirmado**: el tipo exacto del evento y sus campos tal como llegaron (no se leyeron; se infiere `checkout.session.completed` con `payment_status=paid`), el HTTP devuelto a Stripe (se infiere 200), los métodos ofrecidos en la página, OXXO, la expiración, el pago fallido y la reentrega del mismo evento.

## Idioma de Checkout (2026-12-04)
La página salía en inglés: no se enviaba `locale`. [Referencia vigente](https://docs.stripe.com/api/checkout/sessions/create) (ejemplo con `Stripe-Version: 2026-11-18.endive`, la versión actual según [versioning](https://docs.stripe.com/api/versioning)): «The IETF language tag of the locale Checkout is displayed in. If blank or `auto`, the browser's locale is used.» Admite `auto`, `bg`, `cs`, `da`, `de`, `el`, `en`, `en-GB`, `es`, `es-419`, `et`, `fi`, `fil`, `fr`, `fr-CA`, `hr`, `hu`, `id`, `it`, `ja`, `ko`, `lt`, `lv`, `ms`, `mt`, `nb`, `nl`, `pl`, `pt`, `pt-BR`, `ro`, `ru`, `sk`, `sl`, `sv`, `th`, `tr`, `vi`, `zh`, `zh-HK`, `zh-TW`; sin marca de obsoleto ni restricción por versión o `ui_mode`. Se envía como campo de formulario `locale`. En el [changelog](https://docs.stripe.com/changelog) ningún título desde `2026-09-30.endive` menciona `locale` (no se abrió cada entrada).

Valor por omisión `es-419`: la tienda es de México y solo en español; `es` es el de España y `auto` dejaría la página en el idioma del navegador.

**Sin verificar**: la versión por omisión de la cuenta no se leyó. Se infiere que es `2026-09-30.endive` o posterior porque rechazó `payment_method_types`; sin `Stripe-Version` (T027) rige esa.

## Sin verificar (probar con cuenta de prueba, T003)
- Que el `completed` de OXXO traiga exactamente `payment_status=unpaid` y `status=complete` (se infiere de las definiciones; la página de OXXO no lo dice).
- Campos tal como llegan en el evento: `amount_total`, `currency` (minúsculas), `client_reference_id`, `payment_intent`. El pago con tarjeta se procesó bien, pero el cuerpo del evento no se inspeccionó.
- Longitud máxima de la URL de Checkout.
- Qué pasa si se paga un vale OXXO ya vencido (no encontrado).
