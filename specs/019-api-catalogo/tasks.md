# Tareas 019: API de catálogo

Etiquetas: [BE] [DB]. Pruebas primero.

- [x] T001 [BE] Prueba de contrato contra `contratos/openapi.yaml` (falla); confirmar HU-16 y HU-20 integradas (si HU-20 no, usar `precio=null`).
- [x] T002 [P] [BE] Pruebas de validadores (tamaño 0/51, orden inválido, mín>máx, texto >100) y de manejadores con `IConsultasCatalogo` doble (borrador/archivado excluidos, 404, filtros combinados, orden).
- [x] T003 [BE] Validadores, manejadores y DTOs.
- [x] T004 [P] [BE] Pruebas con Testcontainers: filtros y orden por precio calculado (mín/máx, asc/desc, desempate por id), filtros por color/talla solo de variantes activas, precio mín/máx, paginación fuera de rango, caracteres especiales parametrizados, CE-001 con 1000 diseños sembrados por la prueba.
- [x] T005 [DB] `ConsultasCatalogo` con proyección, cálculo de precio en memoria (filtro/orden/paginación por precio tras calcular) sin migración `IndicesCatalogo`: CE-001 (1000 diseños, 12 elementos, < 300 ms) pasa sin índices nuevos.
- [x] T006 [BE] Pruebas y `CatalogoEndpoints` públicos (sin `RequireAuthorization`), `ETag`, `Cache-Control: public, max-age=60`.
- [x] T007 [BE] Verificar que ningún DTO expone costo base, margen ni ids internos de Printful.
- [x] T008 [BE] `build`/`test` en verde; backlog = Hecha; commit `HU-19: API de catálogo`.

## Ampliación para HU-23 y HU-24
- [x] T009 [BE] Contrato: `varianteId`, `ImagenCatalogoDto` e `imagenesPorColor` en `contratos/openapi.yaml`.
- [x] T010 [P] [BE] Pruebas de manejador y de SQL Server: id de variante, sin mockups, pendiente o fallida ignorada, última completada, color inactivo oculto, sin ids de Printful ni costos.
- [x] T011 [BE] DTOs, consulta de mockups (solo en el detalle) y manejador.
- [x] T012 [BE] `build` y `test` en Release en verde; commit `HU-19: varianteId e imagenesPorColor en el detalle del catálogo`.

**Trazabilidad**: RF-001→T002-6; RF-002→T002,T006; RF-003→T002,T004; RF-004→T007; RF-005→T006; RF-006→T001-2; RF-007→T004-5; CE-001→T004; RF-008→T009-11; RF-009→T009-11.
