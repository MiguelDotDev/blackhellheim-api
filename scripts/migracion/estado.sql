-- Historial, existencia de dbo.Resenas y huella (filas y SHA-256 del contenido) de cada tabla.
SET NOCOUNT ON; SET QUOTED_IDENTIFIER ON;
PRINT '-- Historial de migraciones (3 últimas)';
SELECT MigrationId FROM (SELECT TOP 3 MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId DESC) h ORDER BY MigrationId;
PRINT CASE WHEN OBJECT_ID('dbo.Resenas') IS NULL THEN '-- dbo.Resenas: NO existe' ELSE '-- dbo.Resenas: existe' END;
DECLARE @r TABLE (Tabla sysname, Filas int, Huella char(16));
DECLARE @t nvarchar(300), @q nvarchar(max);
DECLARE c CURSOR LOCAL FAST_FORWARD FOR
  SELECT QUOTENAME(SCHEMA_NAME(schema_id)) + '.' + QUOTENAME(name) FROM sys.tables WHERE name <> '__EFMigrationsHistory';
OPEN c; FETCH NEXT FROM c INTO @t;
WHILE @@FETCH_STATUS = 0
BEGIN
  SET @q = N'SELECT @n, COUNT(*), CONVERT(char(16), HASHBYTES(''SHA2_256'', ISNULL((SELECT * FROM ' + @t
         + N' ORDER BY 1, 2 FOR JSON PATH, INCLUDE_NULL_VALUES), N''[]'')), 2) FROM ' + @t;
  INSERT @r EXEC sp_executesql @q, N'@n sysname', @n = @t;
  FETCH NEXT FROM c INTO @t;
END;
PRINT '-- Tablas (filas, huella)';
SELECT CAST(Tabla AS varchar(40)) AS Tabla, Filas, Huella FROM @r ORDER BY Tabla;
