# Tareas 020: Motor de precios

Etiquetas: [BE] [DB] [MANUAL]. Pruebas primero.

## Fase 1
- [x] T001 [BE] Prueba de contrato contra `contratos/openapi.yaml` (falla).
- [x] T002 [BE] Verificar ruta, serie y términos de la API SIE de Banxico; anotar en `investigacion.md`. Sin dependencias nuevas (licencia: N/A).
- [x] ~~Confirmar la lectura del redondeo~~ (cerrado el 2026-11-11: entero terminado en 9, siempre hacia arriba).
- [x] T003 [MANUAL] Obtener token de Banxico; `Banxico__Token` en `.env` local y en secretos de Azure (HU-25); confirmar parámetros iniciales (colchón, margen, comisión). Evidencia (prueba manual 2026-11-13): `GET /admin/precios/simular` 200, tipoCambio 18.5525 del 2026-11-13, tipoCambioObsoleto false; costo 13.25 USD → costoMxn 253.20, precioBruto 448.93, precioFinal 449. Parámetros confirmados por el administrador: colchón 3 %, margen 40 %, comisión 3.6 %, extra 0, redondeo Entero9. Pendiente (HU-25): cargar el token de Banxico (y el de Printful) como secretos de Azure; no está hecho.
## Fase 2: Dominio
- [x] T004 [P] [BE] Pruebas del redondeo (tabla con límites: 412.30→419, 449.01→459, 489.99→499, 490.00→499, 499.00→499, 499.01→509, 0→9) y de la fórmula (≥20 casos, validación de margen+comisión ≥1, costos negativos, tipo de cambio ≤0).
- [x] T005 [BE] `RedondeoComercial` y `CalculadoraPrecios` con `decimal`.
## Fase 3: Tipo de cambio
- [x] T006 [P] [BE] Pruebas de `ObtenerTipoCambioDelDia`: éxito y guarda, reutiliza el del día, falla→reserva obsoleta, rango ±20 %, sin dato→503, concurrencia y cambio de día en zona de Ciudad de México (23:59→00:00).
- [x] T007 [DB] Entidades, configuración EF y migración `AgregarPrecios` (índice único por fecha, semilla de parámetros).
- [x] T008 [BE] Puerto, adaptador Banxico (con pruebas de mapeo sobre JSON de ejemplo y sin red) y servicio.
## Fase 4: Aplicación y API
- [x] T009 [P] [BE] Pruebas de `Simular` y `ActualizarParametros` (éxito, validación, 403, 404, 503).
- [x] T010 [BE] Manejadores, `ICalculadoraPrecios` y `PreciosAdminEndpoints`.
## Fase 5: Cierre
- [x] T011 [BE] Verificar CE-002 con una propiedad aleatoria (1000 entradas) y que `build`/`test` están en verde.
- [x] T012 [BE] Backlog = Hecha; commit `HU-20: motor de precios`.

## Fase 6: correcciones (2026-12-04)
- [x] T013 [BE] Hallazgo en producción: `DbUpdateException` por `IX_TiposCambioDiarios_Fecha`. El duplicado ya se atrapaba, pero EF lo registraba como error antes; ocurre con peticiones simultáneas y también en secuencia cuando el proveedor repite una fecha anterior ya guardada. Pruebas contra SQL Server real (fallaban primero) e inserción condicional (`UPDLOCK, HOLDLOCK`) en `RepositorioPrecios`; si la fecha existe, se relee. Sin cambios de cálculo ni de frecuencia de consulta.

**Trazabilidad**: RF-001/002→T004-5; RF-003→T006,T008; RF-004→T007; RF-005→T006; RF-006→T009-10; RF-007→T010; RF-008→todas; CE-001→T004; CE-002→T011; CE-003→T006-7.
