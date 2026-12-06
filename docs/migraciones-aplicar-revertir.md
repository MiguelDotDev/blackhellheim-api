# Aplicar y revertir una migración (HU-43)

Demostración con `20261205232014_AgregarResenas`. Spec: `specs/043-aplicar-revertir-migracion`.

> Solo contra una base local desechable. **Nunca** contra producción ni con la cadena de Azure.

## Comando

Requiere Docker y el SDK de `global.json`. Desde la raíz del repositorio:

```bash
./scripts/demo-migracion.sh           # de corrido
PAUSA=1 ./scripts/demo-migracion.sh   # en vivo: espera Enter en cada paso
dotnet test --filter RevertirMigracion  # la misma comprobación, automática
```

El script crea su propio contenedor (puerto aleatorio en 127.0.0.1, contraseña generada), define él mismo
`ConnectionStrings__BlackHellHeim` y borra el contenedor al terminar. No lee `.env`.

## Procedimiento

| Paso | Acción | Qué comprobar |
|---|---|---|
| 1 | `dotnet ef database update AgregarListaDeseos` y `sembrar.sql` | `dbo.Resenas` no existe |
| 2 | `dotnet ef database update AgregarResenas` | La tabla existe, la migración está en el historial, las demás huellas no cambian |
| 3 | `resenas.sql` y `respaldar.sql` | Dos reseñas, copiadas a `respaldo.Resenas` |
| 4 | `dotnet ef database update AgregarListaDeseos` (revierte) | Sin tabla ni fila de historial; el respaldo y las demás tablas intactos |
| 5 | `dotnet ef database update AgregarResenas` y `restaurar.sql` | Las reseñas vuelven con la misma huella |

Los SQL están en `scripts/migracion/`. Revertir se indica con el nombre de la migración **anterior** a la que se quita.

**Advertencia**: el `Down` de `AgregarResenas` borra la tabla. Sin el paso 3 las reseñas se pierden. El respaldo es
específico de esta tabla; revertir otra migración exige revisar su `Down` y preparar el suyo.

## Lo que esto no prueba

- Azure SQL serverless pausada (error 40613), sus reintentos y el tiempo de reanudación.
- Cuota gratuita, firewall, permisos y el job `bhh-migraciones` del pipeline.
- Revertir con el bundle de migraciones (aquí se usa `dotnet ef`).
- Bloqueos con tráfico real, volúmenes grandes o escrituras entre el respaldo y la reversión.
- La API en ejecución contra el esquema revertido (sin la tabla, los endpoints de reseñas fallarían).

El rollback de producción sigue siendo solo de aplicación (ver `despliegue-azure-runbook.md`, sección 9).

## Evidencia

Salida completa de `./scripts/demo-migracion.sh` (el nombre del contenedor y el puerto cambian en cada ejecución).
Cada huella son los primeros 16 caracteres del SHA-256 del contenido de la tabla.

```text
Contenedor desechable bhh-demo-migracion-225315 en 127.0.0.1:32768

Build succeeded.
    0 Warning(s)
    0 Error(s)

Time Elapsed 00:00:03.65

=== 1. Esquema previo y datos de prueba ===
$ dotnet ef database update AgregarListaDeseos -p src/Infraestructura -s src/Infraestructura --no-build
Acquiring an exclusive lock for migration application. See https://aka.ms/efcore-docs-migrations-lock for more information if this takes too long.
Applying migration '20261111083615_MigracionInicial'.
Applying migration '20261111212348_AgregarIdentidad'.
Applying migration '20261111213758_AgregarDominioDisenos'.
Applying migration '20261112010115_AgregarPrecios'.
Applying migration '20261112095741_AgregarEventosWebhook'.
Applying migration '20261112101424_AgregarMockups'.
Applying migration '20261201210613_AgregarCarrito'.
Applying migration '20261202003730_AgregarPedidos'.
Applying migration '20261202194625_AgregarIntentosPago'.
Applying migration '20261203013239_AgregarBorradoresPedido'.
Applying migration '20261204030709_AgregarCodigosCreadora'.
Applying migration '20261204202629_AgregarListaDeseos'.
Done.
-- Historial de migraciones (3 últimas)
MigrationId
-----------
20261203013239_AgregarBorradoresPedido
20261204030709_AgregarCodigosCreadora
20261204202629_AgregarListaDeseos
-- dbo.Resenas: NO existe
-- Tablas (filas, huella)
Tabla Filas Huella
----- ----- ------
[dbo].[ArchivosArte] 0 5EE9173B1B564E61
[dbo].[AspNetRoleClaims] 0 5EE9173B1B564E61
[dbo].[AspNetRoles] 2 AAF61BA3AB705C44
[dbo].[AspNetUserClaims] 0 5EE9173B1B564E61
[dbo].[AspNetUserLogins] 0 5EE9173B1B564E61
[dbo].[AspNetUserRoles] 0 5EE9173B1B564E61
[dbo].[AspNetUsers] 2 2D04A3F01D517546
[dbo].[AspNetUserTokens] 0 5EE9173B1B564E61
[dbo].[BorradoresPedido] 0 5EE9173B1B564E61
[dbo].[Carritos] 0 5EE9173B1B564E61
[dbo].[CodigosCreadora] 0 5EE9173B1B564E61
[dbo].[Disenos] 1 614F9C41A22D4813
[dbo].[DisenosVariantes] 1 9F1F3F2012F49F7A
[dbo].[EventosWebhook] 0 5EE9173B1B564E61
[dbo].[ImagenesMockup] 0 5EE9173B1B564E61
[dbo].[IntentosPago] 0 5EE9173B1B564E61
[dbo].[LineasCarrito] 0 5EE9173B1B564E61
[dbo].[LineasPedido] 1 8A1FAA5B42408741
[dbo].[ListaDeseos] 1 21184E6F02ECE47D
[dbo].[MensajesSalida] 0 5EE9173B1B564E61
[dbo].[ParametrosPrecio] 1 06F14C604EA60642
[dbo].[Pedidos] 1 BA892EBFD9B6D672
[dbo].[ProductosBase] 1 117E0AE559619C3C
[dbo].[TareasMockup] 0 5EE9173B1B564E61
[dbo].[Tiendas] 2 9AAC63E3725C9ED8
[dbo].[TiposCambioDiarios] 0 5EE9173B1B564E61
[dbo].[TokensRefresco] 0 5EE9173B1B564E61
[dbo].[Variantes] 1 2200DE15D71352DA

=== 2. Aplicar AgregarResenas ===
$ dotnet ef database update AgregarResenas -p src/Infraestructura -s src/Infraestructura --no-build
Acquiring an exclusive lock for migration application. See https://aka.ms/efcore-docs-migrations-lock for more information if this takes too long.
Applying migration '20261205232014_AgregarResenas'.
Done.
-- Historial de migraciones (3 últimas)
MigrationId
-----------
20261204030709_AgregarCodigosCreadora
20261204202629_AgregarListaDeseos
20261205232014_AgregarResenas
-- dbo.Resenas: existe
-- Tablas (filas, huella)
Tabla Filas Huella
----- ----- ------
[dbo].[ArchivosArte] 0 5EE9173B1B564E61
[dbo].[AspNetRoleClaims] 0 5EE9173B1B564E61
[dbo].[AspNetRoles] 2 AAF61BA3AB705C44
[dbo].[AspNetUserClaims] 0 5EE9173B1B564E61
[dbo].[AspNetUserLogins] 0 5EE9173B1B564E61
[dbo].[AspNetUserRoles] 0 5EE9173B1B564E61
[dbo].[AspNetUsers] 2 2D04A3F01D517546
[dbo].[AspNetUserTokens] 0 5EE9173B1B564E61
[dbo].[BorradoresPedido] 0 5EE9173B1B564E61
[dbo].[Carritos] 0 5EE9173B1B564E61
[dbo].[CodigosCreadora] 0 5EE9173B1B564E61
[dbo].[Disenos] 1 614F9C41A22D4813
[dbo].[DisenosVariantes] 1 9F1F3F2012F49F7A
[dbo].[EventosWebhook] 0 5EE9173B1B564E61
[dbo].[ImagenesMockup] 0 5EE9173B1B564E61
[dbo].[IntentosPago] 0 5EE9173B1B564E61
[dbo].[LineasCarrito] 0 5EE9173B1B564E61
[dbo].[LineasPedido] 1 8A1FAA5B42408741
[dbo].[ListaDeseos] 1 21184E6F02ECE47D
[dbo].[MensajesSalida] 0 5EE9173B1B564E61
[dbo].[ParametrosPrecio] 1 06F14C604EA60642
[dbo].[Pedidos] 1 BA892EBFD9B6D672
[dbo].[ProductosBase] 1 117E0AE559619C3C
[dbo].[Resenas] 0 5EE9173B1B564E61
[dbo].[TareasMockup] 0 5EE9173B1B564E61
[dbo].[Tiendas] 2 9AAC63E3725C9ED8
[dbo].[TiposCambioDiarios] 0 5EE9173B1B564E61
[dbo].[TokensRefresco] 0 5EE9173B1B564E61
[dbo].[Variantes] 1 2200DE15D71352DA
OK: las demás tablas son idénticas (1-antes vs 2-aplicada).

=== 3. Escribir reseñas y respaldarlas ===
-- Historial de migraciones (3 últimas)
MigrationId
-----------
20261204030709_AgregarCodigosCreadora
20261204202629_AgregarListaDeseos
20261205232014_AgregarResenas
-- dbo.Resenas: existe
-- Tablas (filas, huella)
Tabla Filas Huella
----- ----- ------
[dbo].[ArchivosArte] 0 5EE9173B1B564E61
[dbo].[AspNetRoleClaims] 0 5EE9173B1B564E61
[dbo].[AspNetRoles] 2 AAF61BA3AB705C44
[dbo].[AspNetUserClaims] 0 5EE9173B1B564E61
[dbo].[AspNetUserLogins] 0 5EE9173B1B564E61
[dbo].[AspNetUserRoles] 0 5EE9173B1B564E61
[dbo].[AspNetUsers] 2 2D04A3F01D517546
[dbo].[AspNetUserTokens] 0 5EE9173B1B564E61
[dbo].[BorradoresPedido] 0 5EE9173B1B564E61
[dbo].[Carritos] 0 5EE9173B1B564E61
[dbo].[CodigosCreadora] 0 5EE9173B1B564E61
[dbo].[Disenos] 1 614F9C41A22D4813
[dbo].[DisenosVariantes] 1 9F1F3F2012F49F7A
[dbo].[EventosWebhook] 0 5EE9173B1B564E61
[dbo].[ImagenesMockup] 0 5EE9173B1B564E61
[dbo].[IntentosPago] 0 5EE9173B1B564E61
[dbo].[LineasCarrito] 0 5EE9173B1B564E61
[dbo].[LineasPedido] 1 8A1FAA5B42408741
[dbo].[ListaDeseos] 1 21184E6F02ECE47D
[dbo].[MensajesSalida] 0 5EE9173B1B564E61
[dbo].[ParametrosPrecio] 1 06F14C604EA60642
[dbo].[Pedidos] 1 BA892EBFD9B6D672
[dbo].[ProductosBase] 1 117E0AE559619C3C
[dbo].[Resenas] 2 0AFDC3925B9E8456
[dbo].[TareasMockup] 0 5EE9173B1B564E61
[dbo].[Tiendas] 2 9AAC63E3725C9ED8
[dbo].[TiposCambioDiarios] 0 5EE9173B1B564E61
[dbo].[TokensRefresco] 0 5EE9173B1B564E61
[dbo].[Variantes] 1 2200DE15D71352DA

(2 rows affected)

=== 4. Revertir AgregarResenas ===
$ dotnet ef database update AgregarListaDeseos -p src/Infraestructura -s src/Infraestructura --no-build
Acquiring an exclusive lock for migration application. See https://aka.ms/efcore-docs-migrations-lock for more information if this takes too long.
Reverting migration '20261205232014_AgregarResenas'.
Done.
-- Historial de migraciones (3 últimas)
MigrationId
-----------
20261203013239_AgregarBorradoresPedido
20261204030709_AgregarCodigosCreadora
20261204202629_AgregarListaDeseos
-- dbo.Resenas: NO existe
-- Tablas (filas, huella)
Tabla Filas Huella
----- ----- ------
[dbo].[ArchivosArte] 0 5EE9173B1B564E61
[dbo].[AspNetRoleClaims] 0 5EE9173B1B564E61
[dbo].[AspNetRoles] 2 AAF61BA3AB705C44
[dbo].[AspNetUserClaims] 0 5EE9173B1B564E61
[dbo].[AspNetUserLogins] 0 5EE9173B1B564E61
[dbo].[AspNetUserRoles] 0 5EE9173B1B564E61
[dbo].[AspNetUsers] 2 2D04A3F01D517546
[dbo].[AspNetUserTokens] 0 5EE9173B1B564E61
[dbo].[BorradoresPedido] 0 5EE9173B1B564E61
[dbo].[Carritos] 0 5EE9173B1B564E61
[dbo].[CodigosCreadora] 0 5EE9173B1B564E61
[dbo].[Disenos] 1 614F9C41A22D4813
[dbo].[DisenosVariantes] 1 9F1F3F2012F49F7A
[dbo].[EventosWebhook] 0 5EE9173B1B564E61
[dbo].[ImagenesMockup] 0 5EE9173B1B564E61
[dbo].[IntentosPago] 0 5EE9173B1B564E61
[dbo].[LineasCarrito] 0 5EE9173B1B564E61
[dbo].[LineasPedido] 1 8A1FAA5B42408741
[dbo].[ListaDeseos] 1 21184E6F02ECE47D
[dbo].[MensajesSalida] 0 5EE9173B1B564E61
[dbo].[ParametrosPrecio] 1 06F14C604EA60642
[dbo].[Pedidos] 1 BA892EBFD9B6D672
[dbo].[ProductosBase] 1 117E0AE559619C3C
[dbo].[TareasMockup] 0 5EE9173B1B564E61
[dbo].[Tiendas] 2 9AAC63E3725C9ED8
[dbo].[TiposCambioDiarios] 0 5EE9173B1B564E61
[dbo].[TokensRefresco] 0 5EE9173B1B564E61
[dbo].[Variantes] 1 2200DE15D71352DA
[respaldo].[Resenas] 2 0AFDC3925B9E8456
OK: las demás tablas son idénticas (1-antes vs 4-revertida).

=== 5. Volver a aplicar y restaurar las reseñas ===
$ dotnet ef database update AgregarResenas -p src/Infraestructura -s src/Infraestructura --no-build
Acquiring an exclusive lock for migration application. See https://aka.ms/efcore-docs-migrations-lock for more information if this takes too long.
Applying migration '20261205232014_AgregarResenas'.
Done.

(2 rows affected)
-- Historial de migraciones (3 últimas)
MigrationId
-----------
20261204030709_AgregarCodigosCreadora
20261204202629_AgregarListaDeseos
20261205232014_AgregarResenas
-- dbo.Resenas: existe
-- Tablas (filas, huella)
Tabla Filas Huella
----- ----- ------
[dbo].[ArchivosArte] 0 5EE9173B1B564E61
[dbo].[AspNetRoleClaims] 0 5EE9173B1B564E61
[dbo].[AspNetRoles] 2 AAF61BA3AB705C44
[dbo].[AspNetUserClaims] 0 5EE9173B1B564E61
[dbo].[AspNetUserLogins] 0 5EE9173B1B564E61
[dbo].[AspNetUserRoles] 0 5EE9173B1B564E61
[dbo].[AspNetUsers] 2 2D04A3F01D517546
[dbo].[AspNetUserTokens] 0 5EE9173B1B564E61
[dbo].[BorradoresPedido] 0 5EE9173B1B564E61
[dbo].[Carritos] 0 5EE9173B1B564E61
[dbo].[CodigosCreadora] 0 5EE9173B1B564E61
[dbo].[Disenos] 1 614F9C41A22D4813
[dbo].[DisenosVariantes] 1 9F1F3F2012F49F7A
[dbo].[EventosWebhook] 0 5EE9173B1B564E61
[dbo].[ImagenesMockup] 0 5EE9173B1B564E61
[dbo].[IntentosPago] 0 5EE9173B1B564E61
[dbo].[LineasCarrito] 0 5EE9173B1B564E61
[dbo].[LineasPedido] 1 8A1FAA5B42408741
[dbo].[ListaDeseos] 1 21184E6F02ECE47D
[dbo].[MensajesSalida] 0 5EE9173B1B564E61
[dbo].[ParametrosPrecio] 1 06F14C604EA60642
[dbo].[Pedidos] 1 BA892EBFD9B6D672
[dbo].[ProductosBase] 1 117E0AE559619C3C
[dbo].[Resenas] 2 0AFDC3925B9E8456
[dbo].[TareasMockup] 0 5EE9173B1B564E61
[dbo].[Tiendas] 2 9AAC63E3725C9ED8
[dbo].[TiposCambioDiarios] 0 5EE9173B1B564E61
[dbo].[TokensRefresco] 0 5EE9173B1B564E61
[dbo].[Variantes] 1 2200DE15D71352DA
OK: las demás tablas son idénticas (1-antes vs 5-restaurada).
OK: las reseñas restauradas son idénticas a las de antes de revertir.
```
