# Modelo de datos 031

| Tabla | Campos | Restricciones |
|---|---|---|
| `CodigosCreadora` (nueva) | Codigo (varchar 20), NombreCreadora (nvarchar 120), Activo (bit), CreadoUtc (datetimeoffset) | PK `Codigo`; `CK_CodigosCreadora_Codigo`: `LEN([Codigo]) >= 4`; índice (`CreadoUtc`). |
| `Pedidos` (cambia) | + `CodigoCreadora` (varchar 20, **NULL**) | FK a `CodigosCreadora(Codigo)` con `Restrict`; índice (`CodigoCreadora`). |

## Impacto en lo existente
- Solo cambia `Pedidos`. `LineasPedido`, `MensajesSalida`, `IntentosPago`, `BorradoresPedido`, carrito y catálogo no cambian.
- `HuellaCuerpo` no se recalcula ni cambia de formato para pedidos sin código.
- La carga de `pedido.creado` y `pedido.pagado` no cambia.

## Migración `AgregarCodigosCreadora`
Aditiva: tabla nueva, columna anulable sin valor por omisión (no reescribe filas), índice y FK que las filas actuales (todas `NULL`) cumplen. La revisión anterior de la API sigue funcionando con el esquema nuevo, así que sirve el rollback de aplicación del runbook. No hay datos que rellenar. `Down` borra los códigos y la atribución: no se usa en producción.

Desactivar un código (`[MANUAL]`): `UPDATE dbo.CodigosCreadora SET Activo = 0 WHERE Codigo = '<CODIGO>';`
