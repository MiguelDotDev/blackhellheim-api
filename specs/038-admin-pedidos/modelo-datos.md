# Modelo de datos 038

Sin tablas, columnas, índices ni migraciones nuevas. Se leen `Pedidos`, `LineasPedido`, `CodigosCreadora` y el catálogo.

## Transiciones usadas
| Desde | Acción | Hasta | Quién |
|---|---|---|---|
| `Enviado` | `Pedido.Entregar` | `Entregado` | Administradora (esta historia). |

Cualquier otro origen lanza `transicion_invalida`. Camino previo, sin cambios: `PendientePago` → `Pagado` (HU-29) → `EnProduccion` (HU-30, solo con la bandera real) → `Enviado` (HU-32, pendiente).

## Escritura
`Entregar` cambia `Estado` y `ActualizadoUtc`. `Estado` y `TotalMxn` son tokens de concurrencia.
