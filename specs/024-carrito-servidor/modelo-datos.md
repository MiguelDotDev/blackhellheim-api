# Modelo de datos 024
| Tabla | Campos | Restricciones |
|---|---|---|
| `Carritos` | Id, UsuarioId, ActualizadoUtc | FK a usuarios (cascada); único (UsuarioId). |
| `LineasCarrito` | Id, CarritoId, DisenoId, VarianteId, Cantidad (tinyint) | FK a Carritos (cascada), a Disenos y a Variantes; la pareja (DisenoId, VarianteId) debe existir en `DisenosVariantes` (FK compuesta); único (CarritoId, DisenoId, VarianteId); `Cantidad` entre 1 y 10 (restricción CHECK). |

Migración: `AgregarCarrito`. Nada de precios en la base: se calculan al consultar (principio V).
