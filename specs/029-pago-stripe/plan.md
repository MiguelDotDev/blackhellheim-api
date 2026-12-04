# Plan 029: Pagar con Stripe (parte API)

**Spec**: [spec.md](spec.md) · **Investigación**: [research.md](research.md) · **Modelo**: [modelo-datos.md](modelo-datos.md) · **Contrato**: [contratos/openapi.yaml](contratos/openapi.yaml) · **Validación**: [quickstart.md](quickstart.md)

## Contexto técnico
.NET 10, EF Core, Mediator, `HttpClient`, xUnit; reutiliza HU-22 (eventos) y HU-28 (pedidos). **Dependencias nuevas: ninguna.**

## Revisión de la constitución
| Principio | Resultado |
|---|---|
| I | Cumple: `Dominio/Pagos`, `Aplicacion/Pagos`, adaptador en Infraestructura, DTO en la API. |
| II | Cumple: contrato completo antes del código. |
| III | Cumple (ver Pruebas). |
| IV | Cumple: HTTP directo, sin SDK. |
| V | Cumple: el monto sale del pedido; moneda y monto cobrados se comparan antes de marcar pagado. |
| VI | Cumple: firma verificada, evento idempotente, outbox al pagar. |
| VII | Cumple: Stripe solo por `IPasarelaPago`; pruebas con doble. |
| VIII | Cumple: clave y secreto solo por configuración (`Stripe__ClaveSecreta`, `Stripe__SecretoWebhook`); pago solo con sesión. |
| IX–XI | No aplica / cumple. |

## Decisiones
1. `IPasarelaPago.CrearSesionAsync(SolicitudSesionPago)` → `SesionPago(Id, Url, ExpiraUtc)`; adaptador `PasarelaPagoStripe` con `HttpClient` y manejo de errores como el de Printful (502/503/504).
2. `IniciarPago`: valida dueña y estado; con intento `Pendiente` o alerta → 409; con intento `Creado` sin vencer devuelve su URL sin recalcular. Solo si va a crear sesión recalcula (cálculo de `RecalcularPedidoPendiente`, refactorizado para no guardar por separado), crea la sesión y guarda **en un solo `SaveChanges`** el pedido refrescado, el intento nuevo y el anterior vencido como `Expirado`. El índice único de intento vigente hace perder a la petición simultánea completa (también su total); esta relee y devuelve la URL ganadora. Su sesión huérfana nunca se entrega a nadie y vence sola.
3. Endpoint `POST /webhooks/stripe` con `VerificadorFirmaStripe` sobre los bytes crudos; reutiliza `RecibirWebhook` y la tabla de eventos de HU-22. `RecibirWebhook` cambia: evento no procesado que no se puede reclamar → fallo (500), no `Repetido` con 200; se ajustan sus pruebas.
4. `ManejadorPagoStripe`: busca el intento por `SesionStripeId` y llama a `MarcarPedidoPagadoComando(PedidoId, ImporteEsperadoCentavos)` (solo tras comprobar `currency = mxn`). El comando distingue `Marcado`, `YaEstabaPagado` (Pagado o posterior), `ImporteDistinto` y `NoPagable`; pedido, mensaje outbox e intento se guardan en una sola transacción y cada reintento por concurrencia relee pedido e intento. Errores temporales → excepción (500); definitivos → alerta o aviso y 200.
5. Concurrencia: `Pedido.Estado` y `Pedido.TotalMxn` son tokens de concurrencia.
6. Opciones validadas al arrancar: `Stripe__ClaveSecreta`, `Stripe__SecretoWebhook`, `Stripe__UrlExito`, `Stripe__UrlCancelacion`, `Stripe__MetodosPago` (una sola variable separada por comas, `card,oxxo`; solo se admiten esos dos), `Stripe__DiasVigenciaOxxo` (3; rango 1–7), `Stripe__HorasExpiracion` (23; rango 1–23: Stripe admite hasta 24 h y 24 queda en el límite). Sin clave el pago responde 503; sin secreto el webhook responde 503.
7. URLs de retorno (RF-009): el adaptador las arma con `UriBuilder` a partir de la URL base y de `SolicitudSesionPago.PedidoId`; quita cualquier `pedido` previo y añade el del pedido. La validación de arranque de las URLs base no cambia. Sin migración ni dependencias.

Decisiones tomadas al implementar:
- `IntentoPago.Estado` es token de concurrencia: un `completed` sin pagar que llegue a la vez que el cobro no puede pisarlo.
- Sin `Stripe__UrlExito` o `Stripe__UrlCancelacion` el pago responde 503 (no impide arrancar); una URL no vacía e inválida sí.
- La pasarela no reintenta: repetir la creación dejaría sesiones de más.
- Un interbloqueo (1205) al guardar el inicio del pago cuenta como carrera perdida.

## Corrección tras la prueba real (2026-12-03)
Stripe ya no admite `payment_method_types` al crear la sesión (400 en producción). El adaptador envía `allowed_payment_method_types[]` con la misma lista de `Stripe__MetodosPago`; la regla de OXXO por importe no cambia. Las pruebas no lo detectaron porque comprobaban la forma documentada antes del cambio. Además, ante un error se registran `error.type`, `error.code`, `error.param` y `error.message` (recortado y sin claves). Detalle en [research.md](research.md).

## Idioma de Checkout (2026-12-04, RF-010)
`PasarelaPagoStripe` envía `locale` desde `Stripe__Idioma` (`es-419`). Sin migración ni dependencias. Las sesiones ya creadas conservan su idioma hasta vencer.

**Reversión**: devolver el 100 % del tráfico a la revisión anterior (*Actions → Revertir despliegue*, con `revision` = la que tenía el tráfico antes, o `./scripts/azure/revertir.sh <revisión>`) y comprobar `/salud`. No hay esquema que revertir por este cambio. Si solo falla el idioma, basta `az containerapp update` con `Stripe__Idioma=auto`, que crea una revisión nueva.

## Estructura
`Dominio/Pagos`, `Aplicacion/Pagos`, `Infraestructura/Pagos` (adaptador, verificador, repositorio), `Api/Endpoints/PagosEndpoints.cs`, migración `AgregarIntentosPago`. Se tocan además `Aplicacion/Pedidos` (comando y recálculo), `Aplicacion/Webhooks` y la configuración EF de `Pedido`.

## Pruebas
Primero las pruebas: firma (válida, alterada, ausente, mal formada, vieja, futura, varios `v1`; cuerpo crudo), `IniciarPago` con pasarela doble, dos «Pagar» simultáneos, pagar y recalcular a la vez, consumidores por evento, evento en curso, endpoint (200/400/401/413/500/503), SQL Server (20 entregas paralelas, índices únicos), migración y contrato.

## Dependencias y [MANUAL]
HU-28 está implementada. `[MANUAL]`: cuenta de Stripe, claves (prueba y reales), activar tarjeta y OXXO, registrar el webhook en `https://bhh-api.nicedune-918af756.westus3.azurecontainerapps.io/webhooks/stripe` y cargar los secretos en Azure y local (runbook, paso 3). Sin secretos en GitHub: CI no llama a Stripe y el despliegue usa OIDC.
