# Modelo de datos 036

`dbo.ListaDeseos`

| Columna | Tipo | Notas |
|---|---|---|
| UsuarioId | uniqueidentifier | PK (1), FK AspNetUsers, borrado en cascada |
| DisenoId | uniqueidentifier | PK (2), FK Disenos, sin cascada |
| CreadoUtc | datetimeoffset | fecha de alta |

Índices: `IX_ListaDeseos_DisenoId`, `IX_ListaDeseos_UsuarioId_CreadoUtc`.
