# Tareas 038: Panel de pedidos y ventas (parte API)

Etiquetas: [BE] [MANUAL]. Pruebas primero (constitución III).

## Fase 1: Preparación
- [ ] T001 [MANUAL] Aprobar las decisiones A1–A7 de `research.md`, esta spec, el contrato y estas tareas.

## Fase 2: US1 ver y filtrar (P1)
- [ ] T002 [BE] [US1] Pruebas primero en `src/Pruebas/Pedidos/AdminPedidosPruebas.cs`: `401`/`403`, orden, paginación y límites, filtros combinados, campos exactos de la lista y del detalle, `404`, `no-store`, logs sin domicilio (RF-001 a RF-005, RF-008 a RF-010, CE-001, CE-004).
- [ ] T003 [BE] [US1] `src/Aplicacion/Pedidos/AdminPedidos.cs` (DTOs, listar, detalle, validador, estados de compra), repositorio y dobles.
- [ ] T004 [BE] [US1] `src/Api/Endpoints/PedidosAdminEndpoints.cs`, registro y enum de `estado` en el documento publicado (RF-001 a RF-005).

## Fase 3: US2 entregar (P1)
- [ ] T005 [BE] [US2] Pruebas y luego comando y `POST /admin/pedidos/{id}/entregar`: los 7 estados, `409` con mensaje, conflicto de concurrencia, `404`, `401`/`403` (RF-006, RF-009).

## Fase 4: US3 ventas (P1)
- [ ] T006 [BE] [US3] Pruebas y luego `GET /admin/ventas`: cero pedidos, sin códigos, código sin ventas, cada estado, pedidos sin código solo en el global (RF-007).

## Fase 5: Cierre
- [ ] T007 [BE] Pruebas con SQL Server real en `src/Pruebas/Pedidos/PedidosSqlServerPruebas.cs`: listado, sumas, CE-002, CE-003.
- [ ] T008 [BE] Quitar `x-pendiente`, `src/Pruebas/Api/ContratoAdminPedidosPruebas.cs`, `dotnet build` y `dotnet test` en verde.
- [ ] T009 [BE] Tareas marcadas, fila de `docs/scrum/backlog.md` (parte API; falta la web) y commit `HU-38: panel de pedidos y ventas`.
- [ ] T010 [MANUAL] Tras desplegar: pasos 2 a 6 de `quickstart.md` en producción (en el paso 5 se espera `409`).
- [ ] T011 [MANUAL] Coordinar con la web: copiar el `openapi.json` publicado (su T001) y ajustar su spec a `codigo` + `soloCompras` y `GET /admin/ventas`; desplegar la API primero.
- [ ] T012 [MANUAL] Probar una entrega real cuando HU-32 esté hecha y la confirmación de Printful encendida (**bloqueada**).
- [ ] T013 [MANUAL] Importar las tareas a Jira (BHH).

## Orden y dependencias
T001 → T002 → T003 → T004 → T005 → T006 → T007 → T008 → T009 → T010–T011 → T013. T012 espera a HU-32. T004 a T006 usan el mismo archivo de endpoints: en serie. El contrato sigue con `x-pendiente` hasta T008.

**Trazabilidad**: RF-001→T002,T004–T006; RF-002–RF-005→T002–T004; RF-006→T005; RF-007→T006; RF-008–RF-010→T002,T005; CE-001→T002,T005,T006; CE-002/CE-003→T007; CE-004→T002.
