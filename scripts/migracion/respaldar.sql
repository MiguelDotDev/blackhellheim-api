-- Copia las reseñas fuera de dbo antes de revertir (el Down borra la tabla). Falla si ya hay un respaldo.
SET XACT_ABORT ON;
IF SCHEMA_ID('respaldo') IS NULL EXEC('CREATE SCHEMA respaldo');
SELECT * INTO respaldo.Resenas FROM dbo.Resenas;
