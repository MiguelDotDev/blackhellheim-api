-- Devuelve las reseñas tras volver a aplicar AgregarResenas. El respaldo se borra solo si la inserción termina bien.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
INSERT dbo.Resenas (Id, UsuarioId, DisenoId, Estrellas, Comentario, Alias, Oculta, CreadaUtc, ActualizadaUtc, EliminadaUtc)
SELECT Id, UsuarioId, DisenoId, Estrellas, Comentario, Alias, Oculta, CreadaUtc, ActualizadaUtc, EliminadaUtc FROM respaldo.Resenas;
DROP TABLE respaldo.Resenas;
DROP SCHEMA respaldo;
COMMIT;
