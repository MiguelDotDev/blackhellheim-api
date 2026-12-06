# Tareas 029: Pagar con Stripe (parte API)

Etiquetas: [BE] [DB] [CI] [MANUAL]. Pruebas primero (constitución III). Formato: `- [ ] Tnnn [P] [USn] [etiqueta] descripción con ruta`.

## Fase 1: Preparación
- [x] T001 [BE] Prueba de contrato de `contratos/openapi.yaml` en `src/Pruebas/Api` (falla hasta tener los endpoints); al final quitar `x-pendiente`.
- [x] T002 [BE] Antes de codificar, releer `research.md`: lo marcado como no verificado se aísla en el adaptador o se prueba en T003.
- [ ] T003 [MANUAL] Crear la cuenta de Stripe, obtener claves de prueba, activar tarjeta y OXXO (SPEI no) y registrar el webhook en `https://bhh-api.nicedune-918af756.westus3.azurecontainerapps.io/webhooks/stripe` con los cuatro eventos `checkout.session.*`. Cargar en Azure los secretos `stripe-clave` y `stripe-webhook` enlazados como `Stripe__ClaveSecreta` y `Stripe__SecretoWebhook` (`secretref`); en local, `BHH_STRIPE_CLAVE` y `BHH_STRIPE_SECRETO_WEBHOOK` (runbook, paso 3). Nada en GitHub ni en el repositorio. **[MANUAL] pendiente**: confirmar con esos eventos reales los puntos sin verificar de `research.md` (las pruebas usan la forma documentada, no capturada). El flujo con tarjeta se probó en producción (T024); sigue pendiente lo que allí figura como no confirmado en research.md.

## Fase 2: Base común
- [x] T004 [P] [DB] Pruebas: transiciones de `IntentoPago`; migración aplicada (cuenta de migraciones), `SesionStripeId` único y un solo intento vigente por pedido (SQL Server real).
- [x] T005 [DB] Dominio `src/Dominio/Pagos`: `IntentoPago` (transiciones y alerta de `modelo-datos.md`).
- [x] T006 [DB] Configuración EF y migración `AgregarIntentosPago`; `Pedido.TotalMxn` como token de concurrencia.
- [x] T007 [BE] Puerto `IPasarelaPago` en `src/Aplicacion/Pagos`, opciones `Stripe__*` con pruebas de validación (rangos, `Stripe__MetodosPago` = "card,oxxo") y `src/Api/Comun/RegistroPagos.cs`.

## Fase 3: US1 iniciar el pago (P1)
Criterio independiente: con pasarela doble, pagar un pedido pendiente devuelve la URL y reutiliza la sesión vigente.
- [x] T008 [P] [BE] [US1] Pruebas de `IniciarPago` y del endpoint: éxito (monto = total recalculado en centavos); sesión vigente reutilizada sin recalcular ni llamar a Stripe; sesión vencida, expirada o fallida → recalcula y crea otra; intento `Pendiente` → 409 sin sesión ni recálculo; pedido con alerta → 409; ajeno o inexistente → 404; no `PendientePago` → 409; línea o método no disponible → 400; total fuera de límites de OXXO → sesión solo con tarjeta; sin sesión → 401; Stripe caído → 502/504 sin cambios en el pedido; sin clave → 503.
- [x] T009 [P] [BE] [US1] Pruebas con SQL Server real: dos «Pagar» simultáneos → un solo intento vigente y la misma URL; pagar y recalcular a la vez → nunca queda un pedido pagado con total distinto de lo cobrado.
- [x] T010 [BE] [US1] Adaptador `PasarelaPagoStripe` en `src/Infraestructura/Pagos` (HTTP directo, formulario, sin dependencias nuevas) con pruebas de la petición y de JSON de ejemplo escritas antes.
- [x] T011 [BE] [US1] `IniciarPago`, refactor del recálculo de HU-28 para guardar pedido e intento juntos y `src/Api/Endpoints/PagosEndpoints.cs`.

## Fase 4: US2 webhook firmado (P1)
Criterio independiente: la firma inválida se rechaza y el evento repetido no se reprocesa.
- [x] T012 [P] [BE] [US2] Pruebas de `VerificadorFirmaStripe`: válida, alterada, ausente, mal formada, vieja y futura (más de 5 min), varios `v1` (uno válido), `v0` ignorado, cuerpo crudo (reformatear el JSON la invalida). La comparación usa `CryptographicOperations.FixedTimeEquals` (se revisa en código).
- [x] T013 [P] [BE] [US2] Pruebas del endpoint (200/400/401/413/500/503) y de `RecibirWebhook`: evento en curso → error, huérfano → se reclama; actualizar las pruebas de HU-22 que esperaban 200 en curso.
- [x] T014 [BE] [US2] `VerificadorFirmaStripe`, `POST /webhooks/stripe` y el cambio de `RecibirWebhook`.

## Fase 5: US3 marcar pagado y pagos diferidos (P1)
Criterio independiente: cada evento deja el intento y el pedido en el estado esperado, sin duplicar.
- [x] T015 [P] [BE] [US3] Pruebas de `MarcarPedidoPagado` con importe esperado: coincide → `Marcado`; distinto → `ImporteDistinto` sin cambios; recálculo entre lectura y guardado → relee y vuelve a comparar; `Pagado`, `EnProduccion`, `Enviado`, `Entregado` → `YaEstabaPagado`; `Cancelado`, `Reembolsado` → `NoPagable`.
- [x] T016 [P] [BE] [US3] Pruebas de `ManejadorPagoStripe`: completed `paid` → `Pagado`; completed `unpaid` → `Pendiente`; `unpaid` sobre intento final → aviso sin cambios; async éxito (también sobre intento `Expirado`) → `Pagado`; async fallo → `Fallido`; expired → `Expirado`; moneda o monto distinto → alerta persistida sin marcar pagado; sesión desconocida o evento antes que el pedido → 200 con aviso y `client_reference_id`; segunda sesión pagada → `PagoDuplicado` con `PaymentIntent` y monto; pedido en producción → sin 500; pedido cancelado → alerta; fallo al guardar → nada queda a medias y el reintento completa.
- [x] T017 [BE] [US3] `ManejadorPagoStripe : IManejadorEventoProveedor` (proveedor `stripe`, cuatro eventos) y el cambio de `MarcarPedidoPagadoComando` (actualizar sus llamadores y pruebas de HU-28).
- [x] T018 [P] [BE] [US3] SQL Server real en `src/Pruebas/Pagos`: 20 entregas paralelas del mismo evento (reintentando las que den error) → un pedido pagado y un `pedido.pagado` (CE-002); dos sesiones pagadas a la vez → un pagado y un `PagoDuplicado`.

## Fase 6: Cierre
- [x] T019 [BE] [CI] Quitar `x-pendiente`, `dotnet build`/`dotnet test` en verde, `Stripe__*` en `compose.yaml` (`${BHH_STRIPE_CLAVE:-}`, `${BHH_STRIPE_SECRETO_WEBHOOK:-}`) y `.env.example` sin valores; sin secretos nuevos en los flujos de CI. Tareas marcadas, fila de `docs/scrum/backlog.md` en Hecha para la parte API y commit `HU-29: pago con Stripe`.

## Fase 7: id del pedido en las URLs de retorno (RF-009)
- [x] T020 [BE] Pruebas primero en `src/Pruebas/Pagos`: URL base sin parámetros, con parámetros previos (y con un `pedido` previo, que se sustituye) y petición del cliente con otro id que no llega a las URLs.
- [x] T021 [BE] `PasarelaPagoStripe`: construir `success_url` y `cancel_url` con `UriBuilder` añadiendo `pedido`.

## Fase 8: hallazgo de la prueba real (2026-12-03)
- [x] T022 [BE] Stripe rechaza `payment_method_types` (400): pruebas del cuerpo enviado y `PasarelaPagoStripe` con `allowed_payment_method_types[]`.
- [x] T023 [BE] El 400 no se podía diagnosticar: registrar tipo, código, parámetro y mensaje recortado del error de Stripe, sin claves ni petición.
- [x] T024 [MANUAL] Repetir en producción el inicio del pago. **Evidencia (2026-12-03, modo de pruebas, tarjeta, revisión `bhh-api--r15-fad3a64`)**, pedido `bf825c8c-24bb-43f4-95f9-6f8d369029e7`: sesión `cs_test_…` creada (200) y reutilizada en el segundo intento; pedido `Pagado` (699 MXN); un webhook procesado, sin alertas, avisos ni errores en los logs; un evento guardado, un mensaje en el outbox y un solo `POST /v2/orders` a Printful; borrador registrado como `Creado`, sin llamada de confirmación. **No confirmado**: los métodos que ofreció la página (queda en T025).

## Fase 9: pendientes y mejoras tras la prueba real (sin implementar)
- [ ] T025 [MANUAL] Confirmar qué métodos ofrece la página de Checkout (en particular, si aparece OXXO).
- [x] T026 [BE] Registrar en el webhook de Stripe el tipo de evento, el id `evt_…` y el resultado del procesamiento (estado del evento o código de error), sin cuerpo, firma ni secretos; la firma inválida se registra sin cuerpo.
- [ ] T027 [BE] Fijar la cabecera `Stripe-Version` en `PasarelaPagoStripe` (al menos `2026-09-30.endive`) para que un cambio de versión de la cuenta no altere la petición; revisar aparte la versión del endpoint del webhook.

## Fase 10: idioma de Checkout (2026-12-04)
- [x] T028 [BE] Pruebas primero (cuerpo exacto enviado a Stripe y valor no admitido) y `locale` configurable con `Stripe__Idioma` (`es-419`) (RF-010).
- [ ] T029 [MANUAL] Tras desplegar, iniciar el pago de un pedido nuevo y comprobar que Stripe responde 200 y la página sale en español.

## Dependencias y paralelismo
HU-28 implementada. Fase 2 bloquea el resto; US2 es independiente de US1; US3 necesita ambas. MVP = fases 1–5.

**Trazabilidad**: RF-001→T008,T011,T013–T014; RF-002→T007,T010; RF-003→T012,T014; RF-004→T013–T014,T018; RF-005→T004–T006,T009,T016–T017; RF-006→T008,T011; RF-007→todas; RF-008→T006,T009,T015,T017; RF-009→T020–T021; RF-010→T028–T029; CE-001→T012; CE-002→T018; CE-003→T015–T016.
