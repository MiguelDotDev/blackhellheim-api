# Modelo de datos 029
| Tabla | Campos | Restricciones |
|---|---|---|
| `IntentosPago` | Id, PedidoId, SesionStripeId (varchar 100), Url (varchar 2048), Estado (`Creado`/`Pendiente`/`Pagado`/`Fallido`/`Expirado`, varchar 12), Metodo (varchar 30)?, MontoCentavos (bigint), Alerta (`ImporteDistinto`/`PagoDuplicado`/`PedidoNoPagable`, varchar 20)?, MontoCobradoCentavos (bigint)?, MonedaCobrada (varchar 3)?, PaymentIntentId (varchar 100)?, CreadoUtc, ExpiraUtc, ActualizadoUtc | FK a Pedidos (cascada); único (SesionStripeId); único (PedidoId) filtrado a `Estado IN ('Creado','Pendiente')`; índice (PedidoId, Estado). |
| `Pedidos` (HU-28) | sin columnas nuevas | `TotalMxn` pasa a ser token de concurrencia, junto con `Estado`. |

Transiciones: `Creado→Pendiente|Pagado|Fallido|Expirado`, `Pendiente→Pagado|Fallido|Expirado`, `Fallido|Expirado→Pagado` (solo con evidencia de cobro); `Pagado` es final. `Pagado` en el intento significa «Stripe cobró»; si además hay `Alerta`, el cobro no se aplicó al pedido y requiere revisión manual (consulta por `Alerta IS NOT NULL`).

`Url` es de 2048 porque la longitud de la URL de Checkout no está documentada. Migración: `AgregarIntentosPago`. Reutiliza `EventosWebhook` (HU-22) sin cambios de esquema.
