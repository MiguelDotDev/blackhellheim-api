# Especificación 032: Webhooks de envío de Printful (parte API)

**Historia**: HU-32 (Sprint 9) · **Repos**: api (la web solo lee el campo nuevo) · **Creada**: 2026-12-06 · **Estado**: Implementada (parte API), pendiente de revisión
**Criterio del backlog**: «El pedido pasa a enviado con número y enlace de guía.» (se sigue tal cual; lo demás son decisiones listadas abajo).
**Depende de**: HU-22 (webhook firmado e idempotente, se usa sin cambios), HU-30 (`external_id` = id del pedido sin guiones), HU-35 (aviso «Enviado» al guardar por `IRepositorioPedidos.GuardarAsync`), HU-38 (`entregar` exige `Enviado`).

## Documentación consultada (Printful API v2, 2026-12-06)
Fuente: https://developers.printful.com/docs/v2-beta/ (secciones «Webhook v2» y «Orders v2»).
- Evento de envío v2: **`shipment_sent`**. «If the order is shipped in multiple shipments, this event will be called for every shipment sent.» Los eventos de v1 (`package_shipped`) no se usan: el cliente del proyecto es v2.
- Raíz: `type`, `occurred_at`, `retries`, `store_id`, `data`.
- `data.shipment`: `id`, `status`, `store_id`, `tracking_number`, `tracking_url`, `created_at`, `ship_date` (fecha), `shipped_at`, `delivered_at`, `reshipment`.
- `data.order`: `id`, `external_id`, `status`, `store_id`, `dashboard_url`, `created_at`, `updated_at`.
- **NO documentado en el webhook v2**: transportista (`carrier`) ni servicio; solo aparecen en `GET /v2/orders/{id}/shipments`. Tampoco los valores de `status`.
- Los ejemplos de la doc son marcadores («string», 0): la forma real **no se ha visto** con un evento real.

## Escenarios
1. **Envío de un pedido Pagado/EnProduccion**: pasa a `Enviado`, se guarda un seguimiento y se crea el aviso «Enviado» una sola vez.
2. **Reentrega o evento repetido** (mismo `shipment.id`): sin cambios, sin segundo aviso.
3. **Varios paquetes**: un seguimiento por `shipment.id`; el estado no cambia en los siguientes y no hay avisos nuevos.
4. **Fuera de orden / estados finales**: `Enviado` y `Entregado` solo agregan seguimiento (nunca retroceden); `PendientePago`, `Cancelado` y `Reembolsado` ignoran el evento.
5. **Pedido desconocido** o `external_id` que no es un id de pedido: se acepta (200), se registra sin datos personales.
6. **Firma inválida**: `401` (HU-22, sin cambios).
7. **URL de rastreo**: se guarda solo si es `https`, sin credenciales y ≤ 500 caracteres; si no, se descarta y el resto se guarda.
8. **Concurrencia**: eventos simultáneos del mismo pedido no dan 500 ni duplican.
9. `GET /pedidos/{id}` incluye `envios` (arreglo, vacío si no hay). El listado no cambia.

## Decisiones (D)
- D1 Transportista: columna opcional; se lee `data.shipment.carrier` solo si viene (no está documentado), si no queda `null`.
- D2 Fecha de envío: `shipped_at`, si no `ship_date`, si no la hora de recepción.
- D3 Solo `shipment_sent`. `shipment_delivered` y `shipment_returned` no se atienden: la entrega la marca la administradora (constitución IX).
- D4 `Pagado → Enviado` directo (con confirmación apagada el pedido nunca pasa por `EnProduccion`).
