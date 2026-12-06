# Plan 037: Reseñas (parte API)

- **D1** Capas como la lista de deseos: `Dominio/Resenas`, `Aplicacion/Resenas`, `Infraestructura/Resenas`, `Api/Endpoints/ResenasEndpoints.cs`.
- **D2** «Disponible» es la misma regla del catálogo (publicado con alguna variante activa).
- **D3** El alta o reemplazo es `UPDATE` y, si no había fila, `INSERT`; ante clave duplicada se reintenta el `UPDATE`. Un `MERGE … WITH (HOLDLOCK)` se descartó: la prueba de concurrencia mostró 500 bajo PUT simultáneos.
- **D4** Borrar una reseña oculta deja una lápida (`EliminadaUtc`) sin texto (RF-010); las demás se borran físicamente.
- **D5** El límite de tasa reutiliza el limitador y la respuesta 429 de HU-31 (contador por instancia).
- **D6** Migración `AgregarResenas`: solo crea tabla e índices. Sin dependencias nuevas.
- **D7** La lista pública no se cachea: ocultar surte efecto de inmediato.
