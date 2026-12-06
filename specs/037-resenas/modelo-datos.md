# Modelo de datos 037

`dbo.Resenas`

| Columna | Tipo | Notas |
|---|---|---|
| Id | uniqueidentifier | PK |
| UsuarioId | uniqueidentifier | FK AspNetUsers, borrado en cascada |
| DisenoId | uniqueidentifier | FK Disenos, sin cascada |
| Estrellas | tinyint | CHECK 1 a 5 |
| Comentario | nvarchar(1000) null | |
| Alias | nvarchar(40) null | |
| Oculta | bit | marca de la administradora |
| CreadaUtc / ActualizadaUtc | datetimeoffset | |
| EliminadaUtc | datetimeoffset null | solo lápida de una oculta borrada |

Índices: único `(UsuarioId, DisenoId)`; `(DisenoId, CreadaUtc)`.
