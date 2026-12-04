# Tareas 031: Código de creadora (parte API)

Etiquetas: [BE] [DB] [MANUAL]. Pruebas primero (constitución III).

## Fase 1: Preparación
- [x] T001 [MANUAL] Aprobar las decisiones A1–A6 de `research.md`, esta spec y estas tareas.
- [x] T002 [BE] Antes de cambiar código: prueba en `src/Pruebas/Pedidos/PedidosCasosDeUsoPruebas.cs` que fija como literal la huella de un pedido sin código (ids fijos); debe pasar con el código actual (RF-008, CE-002).

## Fase 2: Base común
- [x] T003 [DB] Pruebas y luego `src/Dominio/Creadoras/CodigoCreadora.cs` (formato, normalización, alta activa) (RF-001, RF-002, RF-004).
- [x] T004 [DB] Configuración EF, `Pedido.CodigoCreadora` y migración `AgregarCodigosCreadora` según `modelo-datos.md`; actualizar el contador en `ContextoBlackHellHeimPruebas` (11) y probar la migración sobre pedidos previos (RF-003).

## Fase 3: US2 administración
- [x] T005 [BE] [US2] Pruebas y luego puerto, repositorio, `CrearCodigoCreadora` y `ListarCodigosCreadora` en `Creadoras/`; duplicado → `409` capturando la violación de la clave (RF-012, CE-003 con SQL Server real).
- [x] T006 [BE] [US2] Pruebas HTTP y luego `POST`/`GET /admin/codigos-creadora` con `RequireRole(Administrador)` y `Api/Comun/RegistroCreadoras.cs`.

## Fase 4: US1 validar y guardar
- [x] T007 [BE] [US1] Pruebas y luego `POST /codigos-creadora/validar` con limitador por usuaria y `429` como ProblemDetails (revisar `OrdenDelPipelinePruebas`) (RF-005, RF-011).
- [x] T008 [BE] [US1] Aplicar `contratos/cambios-028.md` a `specs/028-pedidos/contratos/openapi.yaml` (contrato antes del código).
- [x] T009 [BE] [US1] Pruebas y luego `codigoCreadora` en `CrearPedidoSolicitud`, validador, huella, comprobación tras la cotización, `Pedido.Crear` y `PedidoDto` (RF-006 a RF-010, casos 1–9 y 11).
- [x] T010 [BE] [US1] Pruebas con SQL Server real: caso 10, FK, outbox sin cambios, recalcular y pagar conservan el código (CE-001).

## Fase 5: Cierre
- [x] T011 [BE] Quitar `x-pendiente`, añadir `src/Pruebas/Api/ContratoCreadorasPruebas.cs`, `dotnet build` y `dotnet test` en verde.
- [x] T012 [BE] Tareas marcadas, fila de `docs/scrum/backlog.md` (parte API; falta la web) y commit `HU-31: código de creadora`.
- [ ] T013 [MANUAL] Pasos 5 y 6 de `quickstart.md` y nota en `docs/despliegue-azure-runbook.md` sobre cómo desactivar un código.
- [ ] T014 [MANUAL] Coordinar con la web: copiar el `openapi.json` publicado; añadir a su spec 031 la firma de idempotencia con el código (R2), el `429` y que no hay editar ni desactivar; desplegar la API primero.
- [ ] T015 [MANUAL] Importar las tareas a Jira (BHH).

## Fase 6: pulido tras la verificación (2026-12-04)
- [x] T016 [BE] [US1] Declarar `retryAfter` del `429` de validar (esquema `ProblemDetailsReintento` en el contrato y en el documento publicado), con prueba de contrato (RF-011).

## Orden y dependencias
T001 → T002 → T003 → T004 → T005 → T006 → T007 → T008 → T009 → T010 → T011 → T012 → T013–T015. T008 y T009 van en el mismo commit: el contrato 028 modificado sin el código deja en rojo la prueba de contrato.

**Trazabilidad**: RF-001/002→T003; RF-003→T004,T005; RF-004→T003; RF-005→T007,T009; RF-006–RF-010→T008–T010; RF-011→T007; RF-012→T005–T006; CE-001→T009–T010; CE-002→T002,T009; CE-003→T005.
