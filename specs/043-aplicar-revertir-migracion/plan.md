# Plan 043

- Migración: `20261205232014_AgregarResenas` (la última del historial); destino de la reversión: `AgregarListaDeseos`.
- Demostración: `scripts/demo-migracion.sh` (Docker + `dotnet ef database update`), con SQL en `scripts/migracion/`.
- Prueba: `src/Pruebas/Infraestructura/Persistencia/RevertirMigracionPruebas.cs`, con el `ContenedorSqlServer` existente.
- Procedimiento y evidencia: `docs/migraciones-aplicar-revertir.md`.
- Sin migraciones nuevas, sin endpoints (no hay OpenAPI) y sin dependencias nuevas.
- La migración ya existe: la prueba caracteriza su comportamiento y se espera que pase sin cambiar código de producción.
