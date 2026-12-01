# Modelo de datos 019
Solo lectura sobre HU-16 (`Disenos`, `Variantes`, `DisenosVariantes`, `ArchivosArte`) y HU-20 (precio). Posible migración `IndicesCatalogo`: índice en `Disenos(Estado, CreadoUtc)` y en `Variantes(Activa, Color, Talla)`. Vista lógica `PlayeraResumen {Slug, Nombre, ImagenUrl, PrecioDesdeMxn, Colores[]}` y `PlayeraDetalle` (+ Descripcion, Imagenes[], Variantes[{VarianteId,Color,CodigoColor,Talla,PrecioMxn,Disponible}]).

El detalle lee además `TareasMockup` e `ImagenesMockup` (HU-21), sin migración: `ImagenesPorColor[{Color,Posicion,Url}]` sale de la tarea `Completada` con `FinalizadaUtc` más reciente.
