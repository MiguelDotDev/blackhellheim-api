# Investigación 028 (Fase 0)
| Tema | Decisión | Motivo / alternativas |
|---|---|---|
| Idempotencia | Cabecera `Idempotency-Key` (1 a 64 caracteres) obligatoria; índice único (UsuarioId, ClaveIdempotencia) y huella SHA-256 del cuerpo normalizado | Reintentos de red no duplican pedidos; misma clave con otro cuerpo → 409. Alternativa: clave en el cuerpo, descartada por convención HTTP. |
| Montos | El servidor calcula con `ICalculadoraPrecios` y recotiza el envío con el puerto de HU-26 (método elegido por `id`); si el método ya no existe → 400 | El cliente no confía su precio (principio V). Alternativa: aceptar el costo de envío del cliente, descartada. |
| Congelación | `Pagado` hace inmutables líneas, envío y total (método de dominio que lo impide) | Principio V: el precio se congela al confirmarse el pago. |
| Outbox | Tabla `MensajesSalida` (Tipo, Carga JSON, CreadoUtc, ProcesadoUtc?, Intentos, Error?) escrita con `SaveChanges` en la misma transacción | Constitución VI. Despachador en cada consumidor (HU-30 el primero), con reclamo condicional como en HU-22. |
| Estados | `PendientePago, Pagado, EnProduccion, Enviado, Entregado, Cancelado, Reembolsado` como texto en base de datos | Legibles y estables; transiciones en el dominio. |
| Concurrencia | Violación del índice único → releer y devolver el existente | Mismo patrón que HU-22 y HU-17. |
| Dependencias | Ninguna nueva | Principio IV. |

## Decisiones de la implementación (fuera de la letra de la spec)
- **HU-24 y HU-26 ya existen**: se reutiliza `IRepositorioCarritos` (resolución diseño+variante, `MotivosLinea`, `DetallarAsync`, vaciado del carrito) y `ManejadorCotizarEnvio` (recotización con caché y tipo de cambio de HU-20), sin duplicar reglas. Al crear, el carrito del servidor se vacía solo si la creación fue la primera.
- **Líneas**: la misma pareja (diseño, variante) repetida suma cantidades y el total no puede pasar de `Carrito__MaxCantidad`.
- **Huella**: SHA-256 de método, domicilio recortado y líneas fusionadas y ordenadas (slug en minúsculas); el orden de las líneas no cambia la huella.
- **Repetición**: con clave ya usada y misma huella se devuelve el pedido guardado sin recalcular (aunque cambien precios o el tipo de cambio); con otra huella, 409.
- **Concurrencia**: el estado del pedido es token de concurrencia; pagar dos veces a la vez escribe un solo `pedido.pagado`, y refrescar montos no puede pisar un pago simultáneo.
- **Contrato**: se añadieron `502` y `504` a `POST /pedidos` (fallas de Printful al recotizar, igual que en HU-26), `format: double` en los montos, y los campos obligatorios del cuerpo se declaran `[tipo, 'null']` para que un campo faltante dé 400 con ProblemDetails (igual que en 013, 016, 024 y 026). `Idempotency-Key` es obligatoria en el contrato; se lee como opcional y un transformador la marca `required` para que su ausencia sea un 400 uniforme.
- **Estado del domicilio**: obligatorio aquí (HU-30 lo usará para Printful), a diferencia de la cotización.
- **Teléfono**: solo se exige que no esté vacío y que quepa en 20 caracteres; el formato queda para T002 `[MANUAL]`.
- **Sin servicios externos**: esta HU solo llama a Printful para recotizar el envío (cotización de solo lectura de HU-26); no crea borradores ni toca Stripe.
