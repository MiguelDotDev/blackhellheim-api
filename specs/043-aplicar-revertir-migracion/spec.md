# Especificación 043: Aplicar y revertir una migración

**Historia**: HU-43 (Sprint 11, api, DB). **Criterio**: «Se aplica y revierte una migración en vivo sin perder datos de prueba».

## Objetivo
Demostrar, de forma repetible y sobre una base local desechable, que la migración `AgregarResenas` se aplica y se revierte sin perder datos.

## Requisitos
- RF-001: la demostración corre con un solo comando sobre un contenedor de SQL Server creado para ella y destruido al terminar.
- RF-002: no usa ninguna cadena de conexión externa (ni `.env`, ni la del entorno, ni la de Azure).
- RF-003: muestra, antes y después de cada paso, el historial de migraciones, la existencia de `dbo.Resenas` y una huella (filas y SHA-256) de cada una de las demás tablas.
- RF-004: aplicar y revertir deja idénticas las demás tablas.
- RF-005: `Down` de `AgregarResenas` **borra la tabla**; para no perder las reseñas se respaldan antes de revertir y se restauran tras volver a aplicar, con contenido idéntico.
- RF-006: una prueba automática en la suite comprueba RF-004 y RF-005 con Testcontainers.

## Fuera de alcance
- Revertir en producción o contra Azure SQL.
- Cambios de esquema o de las migraciones existentes.
- Revertir con el bundle de migraciones o desde el pipeline.

## Qué no se puede probar en local
Base serverless pausada (error 40613) y sus reintentos, cuota gratuita, firewall, permisos y tiempos de Azure SQL, el job `bhh-migraciones`, bloqueos con tráfico real o volúmenes grandes, y la convivencia de la API desplegada con un esquema revertido.
